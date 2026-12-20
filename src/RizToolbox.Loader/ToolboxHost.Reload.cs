using RizToolbox.Core;
using RizToolbox.Core.Diagnostics;
using Staged = RizToolbox.Sdk.OperationResult<RizToolbox.Core.InstalledModManager.StagedReload>;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

namespace RizToolbox.Loader;

internal sealed partial class ToolboxHost
{
    private InstalledModManager CreateModManager() => new(_plugins, () => _activationSaveFailure)
    {
        PrepareReplacement = _developer is null ? null : PreparePanelReload
    };

    private (LoadedPluginPackage? Package, OperationError? Error) ResolveReload(string? id, string? session)
    {
        if (_stopped || !_configuration.AllowOptionalWrites || _configuration.Mode != RuntimeMode.Developer ||
            _configuration.EnableProofPlugins || session != _log.SessionId)
            return (null, new(ErrorCode.OperationUnsupported, "Reload requires this Developer session without validation plugins.", TargetId: id));
        var current = _packages.Packages.FirstOrDefault(p => p.Metadata.Manifest.Id == id);
        if (current is null)
            return (null, new(ErrorCode.TargetMissing, "No loaded package with this ID.", TargetId: id));
        if (id == "riz.developer-panel" || !current.Metadata.Reloadable || IsBundledValidationPackage(current.Metadata))
            return (null, new(ErrorCode.OperationUnsupported, "Only opt-in, external managed packages can reload.", TargetId: id));
        return (current, null);
    }

    // The CLI runs on the command worker. The panel captures the target on the
    // main thread and schedules the same file and manifest checks off-thread.
    private (PluginPackageLoader.ReloadImage? Image, OperationError? Error) PrepareReload(Command command)
    {
        var target = ResolveReload(command.PluginId, command.ExpectedSessionId);
        return target.Package is { } package ? ReadReload(package) : (null, target.Error);
    }

    private static (PluginPackageLoader.ReloadImage? Image, OperationError? Error) ReadReload(LoadedPluginPackage current)
    {
        var id = current.Metadata.Manifest.Id;
        try { return (PluginPackageLoader.StageReload(current), null); }
        catch (Exception ex)
        {
            return (null, new(ErrorCode.InvalidArgument, StatusCopyBudget.SafeError(ex), TargetId: id));
        }
    }

    private Task<Staged> PreparePanelReload(string id)
    {
        var target = ResolveReload(id, _log.SessionId);
        if (target.Package is not { } current) return Task.FromResult(Staged.Fail(target.Error!));
        var ready = _plugins.CheckReplacement(id, current.Plugin);
        if (!ready.Success) return Task.FromResult(Staged.Fail(ready.Error!));
        return Task.Run(() =>
        {
            var load = ReadReload(current);
            if (load.Image is not { } image) return Staged.Fail(load.Error!);
            var hash = image.Candidate.Fingerprints[current.Metadata.EntryAssembly];
            if (hash == current.EntryHash)
                return Staged.Fail(ErrorCode.Conflict, "The installed DLL has not changed.", targetId:id);
            return Staged.Ok(new(id, hash, () =>
            {
                // Recheck in case a command or shutdown ran while the prompt was open.
                var latest = ResolveReload(id, _log.SessionId);
                if (latest.Error is not null) return OperationResult.Fail(latest.Error);
                var applied = CommitReload(image);
                return applied.Error is null ? OperationResult.Ok() : OperationResult.Fail(applied.Error);
            }));
        });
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
