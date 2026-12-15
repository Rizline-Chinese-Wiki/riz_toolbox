using RizToolbox.Core.Diagnostics;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

namespace RizToolbox.Loader;

internal sealed partial class ToolboxHost
{
    // WatchCommands is the single reader. All file work stays off the Unity thread.
    // The resulting bytes are a detached snapshot even if a rebuild starts meanwhile.
    private (PluginPackageLoader.ReloadImage? Image, OperationError? Error) PrepareReload(Command command)
    {
        var id = command.PluginId;
        if (!_configuration.AllowOptionalWrites || _configuration.Mode != RuntimeMode.Developer ||
            _configuration.EnableProofPlugins || command.ExpectedSessionId != _log.SessionId)
            return (null, new(ErrorCode.OperationUnsupported, "Reload requires this Developer session without validation plugins.", TargetId: id));
        var current = _packages.Packages.FirstOrDefault(p => p.Metadata.Manifest.Id == id);
        if (current is null)
            return (null, new(ErrorCode.TargetMissing, "No loaded package with this ID.", TargetId: id));
        if (!current.Metadata.Reloadable || IsBundledValidationPackage(current.Metadata))
            return (null, new(ErrorCode.OperationUnsupported, "Only opt-in, external managed packages can reload.", TargetId: id));
        try { return (PluginPackageLoader.StageReload(current), null); }
        catch (Exception ex)
        {
            return (null, new(ErrorCode.InvalidArgument, StatusCopyBudget.SafeError(ex), TargetId: id));
        }
    }

    private CommandExecution CommitReload(PluginPackageLoader.ReloadImage image)
    {
        var old = image.Previous;
        var id = old.Metadata.Manifest.Id;
        var check = _plugins.CheckReplacement(id, old.Plugin);
        if (!check.Success) return new("rejected", check.Error);
        var packages = _packages.Packages.ToArray();
        var index = Array.IndexOf(packages, old);
        if (index < 0) return new("rejected", new(ErrorCode.TargetExpired, "The package instance changed during reload.", TargetId: id));

        LoadedPluginPackage? next = null;
        try
        {
            next = PluginPackageLoader.LoadReplacement(image);
            packages[index] = next;
            var replacement = new PluginLoadResult(packages, _packages.Diagnostics);
            var updates = Array.AsReadOnly(_packageUpdates.Select(p => p.PluginId != id ? p :
                new PackageUpdateView(id, null, Array.Empty<string>(), "Reloaded in memory. Pending disk comparison.")).ToArray());
            // Recheck after invoking untrusted constructor/manifest code. The host
            // retains its frozen dependency graph, activation intent and storage.
            var swap = _plugins.ReplaceDisabled(id, old.Plugin, next.Plugin);
            if (!swap.Success) return new("rejected", swap.Error);
            _packages = replacement;
            _packageUpdates = updates;
            next = null;
        }
        catch (Exception ex)
        {
            return new("failed", new(ErrorCode.InternalError, StatusCopyBudget.SafeError(ex), TargetId: id));
        }
        finally { next?.Dispose(); }

        try { old.Dispose(); }
        catch (Exception ex) { _log.TryLog(LogLevel.Warning, $"Previous context for '{id}' failed to unload.", ex); }
        _log.TryLog(LogLevel.Info, $"Reloaded '{id}' in a new managed context. The plugin remains disabled.");
        return new("succeeded", Plugin: _plugins.Statuses.First(p => p.Id == id), IntentRecorded: false);
    }
}
