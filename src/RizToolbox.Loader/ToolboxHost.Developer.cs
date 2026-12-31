using RizToolbox.Adapter;
using RizToolbox.Sdk;

namespace RizToolbox.Loader;

internal sealed partial class ToolboxHost
{
    private DeveloperView? _developer;

    private void RegisterDeveloperView()
    {
        if (_configuration.Mode != RuntimeMode.Developer || !_configuration.IsValid || _configuration.EnableProofPlugins)
            return;
        _developer = new(_plugins, ReadDeveloperVolumes);
        _capabilities.Register<IDeveloperDiagnosticsService>(DeveloperCapabilityIds.Inspect, _developer);
        DeclareHostCapability(DeveloperCapabilityIds.Inspect, "read-published-snapshot",
            "Developer only. Detached status, dependencies, conflicts and on-demand volume inspection.");
    }

    private Result<IReadOnlyList<DeveloperVolumeInfo>> ReadDeveloperVolumes()
    {
        if (!_main.IsMainThread)
            return Result<IReadOnlyList<DeveloperVolumeInfo>>.Fail(ErrorCode.WrongThread, "Use the game thread.");
        if (_stopped || _adapter is not RizlineAdapter game)
            return Result<IReadOnlyList<DeveloperVolumeInfo>>.Fail(ErrorCode.NotReady,
                "No active settings reader.", retryable: true);
        var result = game.ReadDeveloperVolumes();
        return result.Success ? Result<IReadOnlyList<DeveloperVolumeInfo>>.Ok(result.Value!)
            : Result<IReadOnlyList<DeveloperVolumeInfo>>.Fail(result.Error!);
    }

    // Keep one reference to the copy the host is already publishing. Build the
    // smaller public projection only if the panel is open, once per revision.
    private sealed class DeveloperView : IDeveloperDiagnosticsService
    {
        private readonly Core.PluginHost _plugins;
        private Func<Result<IReadOnlyList<DeveloperVolumeInfo>>>? _readVolumes;
        internal DeveloperView(Core.PluginHost plugins, Func<Result<IReadOnlyList<DeveloperVolumeInfo>>> readVolumes)
            => (_plugins, _readVolumes) = (plugins, readVolumes);
        private HostStatusCopy? _source;
        private DeveloperSnapshot? _snapshot;
        internal string? ObserverStatus { get; set; }

        internal void Publish(HostStatusCopy value)
        {
            _source = value.Stopped ? null : value;
            if (value.Stopped) _readVolumes = null;
            _snapshot = null;
        }

        public Result<DeveloperSnapshot> Read()
        {
            if (_source is not { } copy)
                return Result<DeveloperSnapshot>.Fail(ErrorCode.NotReady, "Waiting for host status.", retryable:true);
            return Result<DeveloperSnapshot>.Ok(_snapshot ??= Project(copy) with { ObserverStatus = ObserverStatus });
        }

        public Result<DeveloperModRelations> ReadRelations(string modId) =>
            _source is null ? Result<DeveloperModRelations>.Fail(
                ErrorCode.NotReady, "Waiting for host status.", retryable:true) : _plugins.ReadRelations(modId);

        public Result<IReadOnlyList<DeveloperVolumeInfo>> ReadVolumes() =>
            _source is not null && _readVolumes is { } read ? read()
                : Result<IReadOnlyList<DeveloperVolumeInfo>>.Fail(ErrorCode.NotReady,
                    "Waiting for host status.", retryable: true);

        private static DeveloperSnapshot Project(HostStatusCopy copy)
        {
            var scene = copy.Scene;
            var dev = scene.Developer;
            var resources = copy.PluginResources.ToLookup(x => x.PluginId, StringComparer.Ordinal);
            var updates = copy.PackageUpdates.ToLookup(x => x.PluginId, StringComparer.Ordinal);
            var mods = copy.Plugins.Select(x =>
            {
                var usage = resources[x.Id].FirstOrDefault();
                var update = updates[x.Id].FirstOrDefault();
                return new DeveloperModInfo(x.Id, Enum.Parse<InstalledModState>(x.State.ToString()), x.DesiredEnabled, usage?.Scopes,
                    usage?.RetainedOwnedResources, usage?.CachedServiceViews, x.Failure?.Code,
                    x.Failure?.Message ?? x.LastError, update?.RestartRequired)
                {
                    EntryChanged = update is { RestartRequired:false, ChangedFiles.Count:>0 }
                };
            }).ToArray();
            var capabilities = copy.CapabilityDetails.Select(x =>
                new DeveloperCapabilityInfo(x.Id, x.Version, x.Available, x.Generation, x.UnavailableReason)).ToArray();
            var modules = copy.AdapterModules.Select(x => new DeveloperModuleInfo(x.Manifest.Id, x.State,
                x.VerificationTier, x.ProbeAttempts, x.FailureCode, x.Failure)).ToArray();
            var events = dev?.Changes.Select(x => new DeveloperLifecycleInfo(x.Revision, x.SceneGeneration, x.Kind,
                x.Phase, x.Source, x.EndReason)).ToArray() ?? Array.Empty<DeveloperLifecycleInfo>();
            return new(copy.Revision, copy.HostTickSequence, scene.Name, scene.SceneGeneration, dev?.RunId,
                dev?.ChartId, dev?.Phase, dev?.Paused, dev?.ControllerObserved, dev?.InformationObserved,
                copy.CaptureLimits.TruncatedValues, Array.AsReadOnly(mods), Array.AsReadOnly(capabilities),
                Array.AsReadOnly(modules), Array.AsReadOnly(events));
        }
    }
}
