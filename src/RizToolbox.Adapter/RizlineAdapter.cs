using System.Diagnostics;
using RizToolbox.Core;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Core.Hooks;
using RizToolbox.Runtime;
using RizToolbox.Sdk;
using RizToolbox.Adapter.Modules;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Adapter.Settings;
using RizToolbox.Adapter.Visual;
using RizToolbox.Adapter.UiInput;
using RizToolbox.Adapter.AudioContent;
using RizToolbox.Adapter.Judgements;

namespace RizToolbox.Adapter;

public interface IGameAdapter : IDisposable, IAdapterModuleStatusProvider
{
    GameBuildDescriptor Build { get; }
    IReadOnlyList<string> SupportedCapabilities { get; }
    /// <summary>Schedules capability demand for the next tick. Null selects explicit full diagnostics.</summary>
    void SetCapabilityDemand(IReadOnlyCollection<string>? capabilityIds) { }
    void FlushBoundaryObservations();
    void PumpCommands();
    void Tick(long hostTickSequence);
}

internal interface ISceneStatusSource
{
    SceneStatus CaptureSceneStatus(bool developer);
}

internal static class AdapterFactory
{
    internal static IGameAdapter Create(NativeRuntime api, AdapterBuildProfile profile, MainThreadDispatcher main,
        CapabilityRegistry capabilities, EventHub events, ExtensionPointRegistry extensions, ILogger log,
        Action<string, Exception>? onPluginFault = null,
        Func<string, string?>? packageDirectoryByPluginId = null, Func<string, string?>? dataDirectoryByPluginId = null,
        bool developerDiagnostics = false)
        => new RizlineAdapter(api, profile, main, capabilities, events, extensions, log, onPluginFault,
            packageDirectoryByPluginId, dataDirectoryByPluginId, developerDiagnostics);
}

internal sealed class RizlineAdapter : IGameAdapter, ISceneStatusSource
{
    private readonly ModuleManager _modules;
    private readonly CapabilityRegistry _capabilities;
    private readonly ILogger _log;
    private readonly AdapterSlowDiagnostics _slowDiagnostics;
    private readonly GameEventState _state = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly HookDispatcher _hooks;
    private readonly RunModificationJournal _modifications;
    private readonly ExactRunCancellationModule _runCancellation;
    private readonly ExactBackCancellationModule _backCancellation;
    private readonly ExactSkipTerminationModule _skipTermination;
    private readonly GameplayModule _gameplay;
    private readonly SettingsModule _settings;
    private readonly NativePlaybackStockRateHost _playback;
    private readonly AudioContentModules _audioContent;
    private bool _disposed;
    public GameBuildDescriptor Build { get; }
    public IReadOnlyList<string> SupportedCapabilities => Array.AsReadOnly(CapabilityList.Concat(
        _modules.GetModules().SelectMany(x => x.Manifest.Capabilities)).Distinct(StringComparer.Ordinal).ToArray());
    internal static readonly string[] CapabilityList = {
        CapabilityIds.Catalog, CapabilityIds.Scores, CapabilityIds.Ui, CapabilityIds.Resources, CapabilityIds.Practice,
        GameCapabilityIds.Resources, GameCapabilityIds.Scenes, GameCapabilityIds.Runs, CapabilityIds.Extensions, CapabilityIds.Metadata, DataCapabilityIds.Read,
        TargetCapabilityIds.Targets,TargetCapabilityIds.Mutations
    };

    internal RizlineAdapter(NativeRuntime api, AdapterBuildProfile profile, MainThreadDispatcher main,
        CapabilityRegistry capabilities, EventHub events, ExtensionPointRegistry extensions, ILogger log,
        Action<string, Exception>? onPluginFault = null,
        Func<string, string?>? packageDirectoryByPluginId = null, Func<string, string?>? dataDirectoryByPluginId = null,
        bool developerDiagnostics = false)
    {
        _capabilities = capabilities;
        _log = log;
        _slowDiagnostics = new(log);
        Build = capabilities.GameBuild;
        AdapterCapabilityMetadata.Declare(capabilities, LocalContentBuild.HasPlayBackend(Build.Fingerprint));
        _modifications = new(main, log, _state);
        _hooks = new HookDispatcher(main, log) { Performance = events.Performance };
        if (onPluginFault is not null) _hooks.ProviderFaulted += onPluginFault;

        var binding = profile.Types[profile.TickType];
        var manager = api.Class(binding.Assembly, binding.Namespace, binding.Name);
        api.Field(manager, "Instance"); api.Method(manager, profile.TickMethod, 0);
        capabilities.SetUnavailable(CapabilityIds.Practice, "No verified practice adapter in this profile.");
        _modules = new(capabilities, new NativeModuleSymbolResolver(api), log, profile.Id, profile.GameAssemblySha256, _slowDiagnostics);
        var dobbyPath = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!, "BepInEx", "core", "dobby.dll");
        RegisterModule(new ObservationModule(api, profile, main, events, extensions, log, _state, true));
        var runs = new ObservationModule(api, profile, main, events, extensions, log, _state, false);
        RegisterModule(runs);
        RegisterModule(new ExactResultOriginModule(api, main, log, profile, _state, dobbyPath));
        RegisterModule(new RunModificationModule(_modifications));
        _settings = new SettingsModule(api, main, log);
        RegisterModule(_settings);
        RegisterModule(new SettingsOverrideModule(_settings));
        _playback = new NativePlaybackStockRateHost(api, main, log, _state, profile, dobbyPath);
        _gameplay = new GameplayModule(api, main, _state.LifecycleSnapshot, _modifications.Record,
            _state.MatchesCurrentGameplayRun, GameplayModule.SelectStockPlayback(_playback, Environment.GetCommandLineArgs()),
            pumpAfterObservation: true,
            controlBoundary: _state.GameplayObservationBoundary,
            observedController: runs.AcquireObservedGameplayController, performance: events.Performance, log: log,
            playbackRequested: () => _modules.HasPlannedCapability(GameplayCapabilityIds.Controls),
            gameAssemblyFingerprint: profile.GameAssemblySha256,
            localAttempt: (controller, information) => _state.ObservedLocalRun?.ReadAttempt(controller, information));
        RegisterModule(_gameplay);

        RegisterModule(new DataModule(api, main, log, manager, runs.ReadCurrentResult, _settings.CaptureDataSettings, () =>
        {
            var stamp = _settings.Service?.DataStamp ?? default;
            return (_state.SceneGeneration, stamp.Session, stamp.Revision);
        }));
        RegisterModule(new UiModule(api, main, log));
        var semanticTargets = new SemanticTargetsModule(main, log);
        RegisterModule(semanticTargets);
        RegisterModule(new MenuResourceModule(api, main, log, manager, semanticTargets));
        RegisterModule(new GameAppearanceModule(api, main, log, semanticTargets, profile.GameAssemblySha256,
            () => _state.LifecycleSnapshot(), _state.MatchesCurrentGameplayRun));
        RegisterModule(new GameCameraModule(api, main, log, semanticTargets, profile.GameAssemblySha256,
            () => _state.LifecycleSnapshot(), _state.MatchesCurrentGameplayRun));
        RegisterModule(new GamePostProcessingModule(api, main, log, semanticTargets, profile.GameAssemblySha256));
        packageDirectoryByPluginId ??= static _ => null;
        dataDirectoryByPluginId ??= static _ => null;
        var visualBudget = VisualResourceBudget.ProcessShared;
        var visualRetirement = new VisualResourceRetirement(main, log);
        foreach (var kind in new[] { VisualTargetKind.Sprite, VisualTargetKind.Font, VisualTargetKind.Material })
        {
            RegisterModule(new VisualModule(api, main, log, kind, packageDirectoryByPluginId,
                dataDirectoryByPluginId, visualBudget, visualRetirement));
        }

        var uiInput = new UiInputModule(api, main, log, events, developerDiagnostics, profile,
            () => _audioContent!.LocalContent, runs.AcquireObservedGameplayController)
        {
            LocalRunOwnsUi = () => _audioContent!.RetainsResultUi,
            CurrentResult = () => runs.ReadCurrentResult().Result,
            HudRun = runs.CurrentHudRun,
            HudSnapshot = runs.ReadHudSnapshot
        };
        RegisterModule(uiInput);

        _audioContent = AudioContentModules.Create(api, main, log, packageDirectoryByPluginId,
            dataDirectoryByPluginId, profile, dobbyPath, _state,
            new RunEffectRecorder(_modifications.Record, _modifications.BeginEffect, _modifications.BeginObservedRunEffect), uiInput.GetHostUi);
        foreach (var module in _audioContent.Modules) RegisterModule(module);
        RegisterModule(new ExactGameplayHookModule(api, main, log, profile, _hooks, dobbyPath));
        var judgements = new JudgementModule(api, main, log, profile, _state, events, dobbyPath,
            Path.Combine(Path.GetDirectoryName(typeof(RizlineAdapter).Assembly.Location)!, "RizToolbox.JudgeContext.dll"));
        RegisterModule(judgements);
        _runCancellation = new ExactRunCancellationModule(api, main, log, profile, _state, dobbyPath);
        RegisterModule(_runCancellation);
        _backCancellation = new ExactBackCancellationModule(api, main, log, profile, _state, dobbyPath);
        RegisterModule(_backCancellation);
        _skipTermination = new ExactSkipTerminationModule(api, main, log, profile, _state, dobbyPath);
        RegisterModule(_skipTermination);

        _modules.Tick(0);
        RunModulePhase("playback-startup", _gameplay, static module => module.MaintainPlayback(), hostTickSequence: 0);
        log.TryLog(LogLevel.Info, $"Game adapter initialized: {profile.Id}.");
    }

    /// <summary>Adapter extensions register here; Loader never contains per-feature lifecycle branches.</summary>
    internal void RegisterModule(IAdapterModule module) => _modules.Add(module, IsDemandManaged(module));
    // The scene header belongs to the host. No gameplay object discovery
    // or result-screen scans are needed while no mod consumes those sources.
    internal static bool IsDemandManaged(IAdapterModule module) =>
        module is not ObservationModule || module.Manifest.Id != "rizline.scenes";

    // Companion services enrich a request but are not admission requirements.
    // A missing native callback must never disable observed/sampled state, and
    // browsing a catalog must still work on builds without LOCAL play support.
    internal static IReadOnlyCollection<string>? ExpandDemand(IReadOnlyCollection<string>? requested, bool localPlay)
    {
        if (requested is null || requested.Count == 0) return requested;
        var result = new HashSet<string>(requested, StringComparer.Ordinal);
        if (result.Contains(DataCapabilityIds.Read)) result.Add(GameSettingsCapabilityIds.Read);
        if (result.Contains(GameplayCapabilityIds.Clock) || result.Contains(CapabilityIds.Extensions))
            result.Add(AdapterOperationCapabilityIds.RunRead);
        if (localPlay && result.Contains(AudioContentCapabilityIds.LocalCatalogSelection))
            result.Add(LocalRunProtectionModule.Capability);
        if (result.Contains(GameLifecycleCapabilityIds.Lifecycle) || result.Contains(GameCapabilityIds.Runs)
            || result.Contains(GameplayCapabilityIds.Controls) || result.Contains(DataCapabilityIds.Read)
            || result.Contains(AdapterOperationCapabilityIds.RunObserve))
        {
            result.Add(GameLifecycleCapabilityIds.ResultOrigin);
            result.Add(GameLifecycleCapabilityIds.RetryCancellation);
            result.Add(GameLifecycleCapabilityIds.BackCancellation);
            result.Add(GameLifecycleCapabilityIds.SkipTermination);
        }
        return result;
    }

    SceneStatus ISceneStatusSource.CaptureSceneStatus(bool developer) => _disposed ? default : _state.CaptureSceneStatus(developer);

    internal Result<IReadOnlyList<DeveloperVolumeInfo>> ReadDeveloperVolumes()
    {
        if (_disposed || !_capabilities.GetCapability(GameSettingsCapabilityIds.Read).Available ||
            _settings.Service is not { } service)
            return Result<IReadOnlyList<DeveloperVolumeInfo>>.Fail(new(ErrorCode.NotReady,
                "The settings reader is not active.", Retryable: true));
        return service.ReadVolumes();
    }

    public IReadOnlyList<AdapterModuleStatus> GetModules() => _modules.GetModules();
    public void SetCapabilityDemand(IReadOnlyCollection<string>? capabilityIds) => _modules.SetCapabilityDemand(
        ExpandDemand(capabilityIds, LocalContentBuild.CanProbeProtection(Build.Fingerprint)));

    public void Tick(long hostTickSequence)
    {
        if (_disposed) return;
        RunTickPhase(hostTickSequence, "visual-retirement", Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency,
            static now => VisualResourceRetirement.TickPending(now));
        RunTickPhase(hostTickSequence, "local-run-maintenance", this, static _ => LocalRunProtectionHost.TickProcessOwners());
        var now = _clock.Elapsed.TotalSeconds;
        // ModuleManager measures activation at the owning module.
        var updated = AdapterTickPhase.Run(_log, "modules", (Adapter: this, Now: now, Sequence: hostTickSequence),
            static phase => phase.Adapter.TickModules(phase.Now, phase.Sequence));
        RunTickPhase(hostTickSequence, "audio-maintenance", (Adapter: this, Now: now),
            static phase => phase.Adapter._audioContent.Maintain(phase.Now, phase.Adapter._modules));
        RunTickPhase(hostTickSequence, "playback-retirement", this, static _ => NativePlaybackStockRateHost.PumpRetired());
        // Gameplay reads the committed module and playback state. Retirement
        // above continues even when either of these phases fails.
        if (!updated)
        {
            RunTickPhase(hostTickSequence, "playback-installation-and-drain", _playback, static owner => owner.PumpInstallationAndRetirement());
            return;
        }
        if (!RunModulePhase("playback-maintenance", _gameplay, static module => module.MaintainPlayback(), hostTickSequence)) return;
        RunTickPhase(hostTickSequence, "gameplay-observation", (Adapter: this, Sequence: hostTickSequence),
            static phase => phase.Adapter.ObserveGameplay(phase.Sequence),
            static (phase, error) => phase.Adapter._modules.ReportFault(phase.Adapter._gameplay, error));
    }

    private void RunTickPhase<T>(long hostTickSequence, string phase, T state, Action<T> work, Action<T, Exception>? onFault = null)
        => AdapterTickPhase.Run(_log, phase, state, work, onFault, _slowDiagnostics, hostTickSequence);

    private void TickModules(double now, long hostTickSequence)
    {
        var scene = _state.Snapshot().Scene;
        var observedScene = _capabilities.GetCapability(GameCapabilityIds.Scenes).Available ? scene : null;
        var localRun = _audioContent.RetainsResultUi;
        _modules.SetRetainedCapability(GameCapabilityIds.Runs, localRun);
        _modules.SetRetainedCapability(UiInputCapabilityIds.Windows, localRun);
        _modules.SetRetainedCapability(LocalRunProtectionModule.Capability, localRun);
        _modules.Tick(now, observedScene, hostTickSequence);
        if (_state.Snapshot().Scene != scene) _modules.NotifySceneChanged();
    }

    private void ObserveGameplay(long hostTickSequence) => _gameplay.ObserveControls(hostTickSequence, _clock.Elapsed.TotalSeconds,
        _modules.HasPlannedCapability(GameplayCapabilityIds.Controls));

    private bool RunModulePhase<T>(string phase, T module, Action<T> work, long? hostTickSequence = null) where T : IAdapterModule
        => AdapterTickPhase.Run(_log, phase, (Manager: _modules, Module: module, Work: work),
            static state => state.Work(state.Module), static (state, error) => state.Manager.ReportFault(state.Module, error),
            hostTickSequence.HasValue ? _slowDiagnostics : null, hostTickSequence.GetValueOrDefault());

    public void FlushBoundaryObservations()
    {
        if (_disposed) return;
        RunModulePhase("retry-boundary", _runCancellation, static module => module.FlushAccepted());
        RunModulePhase("back-boundary", _backCancellation, static module => module.FlushAccepted());
        RunModulePhase("skip-boundary", _skipTermination, static module => module.FlushAccepted());
    }

    public void PumpCommands()
    {
        if (!_disposed) RunModulePhase("gameplay-command", _gameplay, static module => module.PumpControlCommand());
    }

    internal string? UnconfirmedCleanup => _modules.UnconfirmedCleanup;

    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        try { _modules.Dispose(); }
        finally
        {
            try { _playback.Dispose(); }
            finally { try { _modifications.Dispose(); } finally { _hooks.Dispose(); } }
        }
    }
}
