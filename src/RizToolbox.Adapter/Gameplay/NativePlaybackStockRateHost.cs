using System.Collections.Concurrent;
using System.Diagnostics;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;
using RizToolbox.Adapter.Judgements;

namespace RizToolbox.Adapter.Gameplay;

internal enum NativePlaybackStockHostStage
{
    WaitingForInstallation, WaitingForRun, CapturingSource, WaitingForPause,
    WaitingForSuccessorRun, TransferringSource, TransitionUnavailable,
    PreparingClock, ReadyExperimental, Draining, Withdrawn
}

/// <summary>One process-owned physical installation, its first fresh source and
/// actual typed successors. Progress follows the shared observer's Poll; event
/// callbacks never create a run token, capture roots or arm a Clock.</summary>
internal sealed partial class NativePlaybackStockRateHost : INativePlaybackRateProvider,
    INativePlaybackRateProviderLifetime, INativePlaybackGetTimeHookProvider,
    INativePlaybackRateSourceDescriptorProvider, INativePlaybackRateSourceDescriptorObservation, INativePlaybackAvailabilityObservation,
    INativePlaybackClockReadProvider, INativePlaybackSeekProvider
{
    private static readonly List<NativePlaybackStockRateHost> PendingDrain = new();
    private readonly NativePlaybackStockRateHost _registered;
    private readonly NativeRuntime _api;
    private readonly IMainThreadDispatcher _main;
    private readonly ILogger _log;
    private readonly GameEventState _state;
    private readonly AdapterBuildProfile _profile;
    private readonly string _dobby;
    private readonly ConcurrentQueue<object> _faults = new();
    private NativePlaybackFilePreparation? _filePreparation;
    private NativePlaybackFilePreparation.PreparedFiles? _installationFiles;
    private ExactHookBroker.PlaybackSourceInstallGroup.Preparation? _nativePreparation;
    private sealed record PendingGroupBind(ExactHookBroker Broker, PlaybackSourceGroupTargets Targets,
        NativeFirstInstall.PlaybackMembership Foundation, NativePlaybackFilePreparation.PreparedFiles Files);
    private PendingGroupBind? _pendingBind;
    private bool _advancingPreparation;
    private PlaybackSourceGroupLease? _group;
    private bool _profilesAttached;
    private NativeRuntime.NativePlaybackStockTargets? _stock;
    private GameplayClockNativeProfile? _clockProfile;
    private NativePlaybackStockCodeProfile? _sourceProfile;
    private NativePlaybackGetTimeCallProfile? _callProfile;
    private GameEventState.PlaybackRunAssociation? _run;
    private NativePlaybackFreshSourceCapture? _capture;
    private NativePlaybackStockClockRouter? _route;
    private NativePlaybackStockClockRouter.Session? _session;
    private NativePlaybackStockClockRouter.RateProviderHost? _logicalHost;
    private FirstPausedClockPreparation? _firstPausedClock;
    private bool _missingPlaybackComponents;
    private bool _installAttempted, _captureAttempted, _stopped, _disposed, _pumping, _groupReleased;
    private long _nextInstallProbe;
    private long _nextProgressPump;
    private string? _failure;
    private OperationError? _transitionError;
    private GameEventState.PlaybackRunAssociation? _transitionIdleRun;
    private NativePlaybackStockClockRouter.TransitionIdleHint? _transitionIdleHint;
    private OperationError? _transitionIdleError;
    private ulong _finalInitializerReturns, _transitionIdleFinalInitializerReturns;
    private (long RunEpoch, ulong FinalInitializerReturns, string Dispatch, string Reason)? _lastTransitionDiagnostic;
    private JudgementModule? _judgements;
    internal NativePlaybackStockHostStage Stage { get; private set; } = NativePlaybackStockHostStage.WaitingForInstallation;
    internal string Detail { get; private set; } = "Playback support is waiting for its runtime components.";
    // Queried by loading UIs on the owner thread. Attaching the profiles is the
    // last installation step; a published song clock requires additional real events.
    internal GameplayPlaybackPreparationStage PlaybackPreparation
    {
        get
        {
            VerifyOwner();
            if (_stopped || _disposed || _missingPlaybackComponents) return GameplayPlaybackPreparationStage.Unavailable;
            if (_profilesAttached) return GameplayPlaybackPreparationStage.Ready;
            if (_group is not null || _pendingBind is not null || _nativePreparation is not null || _advancingPreparation)
                return GameplayPlaybackPreparationStage.PreparingRuntime;
            return _filePreparation is null ? GameplayPlaybackPreparationStage.Pending : GameplayPlaybackPreparationStage.CheckingFiles;
        }
    }
    internal bool FrameworkReady => _logicalHost is not null && !_stopped && Stage == NativePlaybackStockHostStage.ReadyExperimental;
    // Managed identity for observation invalidation only. The rate facade may
    // survive several sessions, so the facade itself is not a source stamp.
    internal object? PublishedObservationSource => FrameworkReady && _route is { } route
        && _session is { } session && session.ReadyForRateHost(route) ? session : null;
    internal bool ProductionAdmission => false;
    internal bool SupportsSuccessorSources => !_stopped && _route?.SupportsObservedSuccessors == true;

    internal NativePlaybackStockRateHost(NativeRuntime api, IMainThreadDispatcher main, ILogger log,
        GameEventState state, AdapterBuildProfile profile, string dobby)
        => (_registered, _api, _main, _log, _state, _profile, _dobby) = (this, api, main, log, state, profile, dobby);

    internal void AttachJudgementModule(JudgementModule module)
    {
        VerifyOwner(); ArgumentNullException.ThrowIfNull(module);
        if (_judgements is not null) throw new InvalidOperationException("The playback host's judgement module is once-attached.");
        _judgements = module;
    }

    internal void MaintainRendererBorrowWindow(bool requested)
    {
        VerifyOwner();
        _judgements?.MaintainRendererBorrowWindow(requested && !_disposed && !_stopped && _profilesAttached ? _clockProfile : null);
    }

    private void VerifyOwner()
    {
        _main.VerifyAccess();
        if (!ReferenceEquals(_registered, this))
            throw new GameplayStateException(ErrorCode.TargetExpired, "A copied playback host owns no installation or source.");
    }

    private void SetStage(NativePlaybackStockHostStage stage, string detail)
    {
        if (Stage == stage && Detail == detail) return;
        Stage = stage; Detail = detail;
        _log.TryLog(LogLevel.Debug, "Playback host: " + stage + ". " + detail);
    }

    // This is deliberately separate from Probe/Capture. Those can be called by
    // synchronous event subscribers while GameEventState is still mutating.
    public void PumpCompleted() => Pump(prepareSource: true);

    // Dormant maintenance services existing native responsibility only. It
    // must not create a physical group before a control consumer requests it.
    internal void PumpInstallationAndRetirement() => Pump(prepareSource: false);

    private void Pump(bool prepareSource)
    {
        VerifyOwner();
        if (!prepareSource) _firstPausedClock = null;
        if (_pumping) return;
        _pumping = true;
        try
        {
            // Relevant native workers suppress managed source observers.
            // Physical fault maintenance cannot wait for async delivery or
            // the slower source-preparation/observation progress interval.
            PumpFaults();
            if (_stopped) { Drain(); return; }
            RetireCancelledLevelStartEvidence();
            if (_group is null)
            {
                if (!prepareSource) { CancelFilePreparation(); return; }
                PreparePhysical();
                return;
            }
            if (prepareSource && !_profilesAttached)
            {
                // Arm has already published the physical group. Run the full
                // joint profile audit on a later maintenance call before capture.
                AttachPhysicalProfiles();
                return;
            }
            var now = Stopwatch.GetTimestamp();
            if (_faults.IsEmpty && now < _nextProgressPump) return;
            _nextProgressPump = now + Math.Max(1, Stopwatch.Frequency / 4);
            if (!prepareSource)
            {
                // Early coverage remains armed. Previously issued ownership
                // continues draining, but a dormant provider may not initiate
                // a new capture, handoff, or Clock publication from this pump.
                if (_route is { } existing) existing.PumpCompleted();
                else _group.PumpCompleted();
                return;
            }
            if (_firstPausedClock is { } firstPause)
            {
                AdvanceFirstPausedClock(firstPause);
                return;
            }
            if (_route is null && _run is null)
            {
                // A committed observed run supplies identity, never native
                // playback authority. In the menu there is no source/Clock to
                // admit: retain native fault and completion maintenance without
                // repeatedly preparing all gameplay evidence for an absent run.
                try { _run = _state.CaptureCurrentPlaybackRun(); }
                catch (GameplayStateException error) when (error.Code == ErrorCode.NotReady)
                {
                    _group.PumpCompleted();
                    SetStage(NativePlaybackStockHostStage.WaitingForRun, "Playback support is waiting for a song to start.");
                    return;
                }
            }
            if (_route is not null && Stage == NativePlaybackStockHostStage.WaitingForPause)
            {
                // Empty initial waiting is dispatch, never source admission.
                // Keep actual native faults and completion/drain duties moving;
                // a candidate, changed run or pending transition takes the full
                // original validation path below before any Clock or control.
                _route.PumpCompleted();
                PumpFaults();
                if (_stopped) { Drain(); return; }
                GameEventState.PlaybackRunAssociation? currentRun;
                try { currentRun = _state.CaptureCurrentPlaybackRun(); }
                catch (GameplayStateException error) when (error.Code == ErrorCode.NotReady) { currentRun = null; }
                if (currentRun is not null && _route.WaitsForFirstReadback(currentRun))
                    return;
            }
            if (_route is { } idleRoute
                && (Stage == NativePlaybackStockHostStage.WaitingForSuccessorRun
                    || Stage == NativePlaybackStockHostStage.TransitionUnavailable))
            {
                // Between songs there is no observed run to admit. Drain the
                // native router even when the previous run had no idle hint.
                // A new association still takes the complete admission path.
                idleRoute.PumpCompleted();
                PumpFaults();
                if (_stopped) { Drain(); return; }
                GameEventState.PlaybackRunAssociation? idleObserved;
                try { idleObserved = _state.CaptureCurrentPlaybackRun(); }
                catch (GameplayStateException error) when (error.Code == ErrorCode.NotReady)
                { idleObserved = null; }
                if (idleObserved is null)
                {
                    if (Stage == NativePlaybackStockHostStage.WaitingForSuccessorRun) return;
                    _transitionError = new(ErrorCode.NotReady, "Playback support is waiting for the next song to start.");
                    SetStage(NativePlaybackStockHostStage.WaitingForSuccessorRun, _transitionError.Message);
                    return;
                }
                if (idleRoute.ExhaustedDestinationStartReason(idleObserved) is { } exhaustedReason)
                {
                    if (Stage != NativePlaybackStockHostStage.TransitionUnavailable || _transitionError?.Message != exhaustedReason)
                    {
                        _transitionError = new(ErrorCode.OperationUnsupported, exhaustedReason);
                        SetStage(NativePlaybackStockHostStage.TransitionUnavailable, exhaustedReason);
                    }
                    return;
                }
                if (ReferenceEquals(idleObserved, _transitionIdleRun) && _transitionIdleHint is { } idleHint
                    && idleHint.StillCurrent(idleRoute)
                    && _finalInitializerReturns == _transitionIdleFinalInitializerReturns)
                {
                    if (Stage == NativePlaybackStockHostStage.WaitingForSuccessorRun && _transitionIdleError is { } unavailable)
                    {
                        _transitionError = unavailable;
                        SetStage(NativePlaybackStockHostStage.TransitionUnavailable, unavailable.Message);
                    }
                    return;
                }
                _transitionIdleRun = null; _transitionIdleHint = null; _transitionIdleError = null;
                if (idleRoute.CannotDispatchUnmatchedObservedSuccessor(idleObserved))
                {
                    ReportLevelStartEvidence(idleObserved);
                    SetUnavailableTransition(idleObserved, "ordinary-admission-closed",
                        NativePlaybackStockClockRouter.MissingObservedStartReason);
                    return;
                }
            }
            if (Stage == NativePlaybackStockHostStage.ReadyExperimental && _route is { } readyRoute
                && _session is { } readySession && _logicalHost is not null)
            {
                // Ready maintenance does not re-create a provider or consume
                // a value. Keep faults/drain current and compare the actual
                // observed association; real transitions take the full path.
                readyRoute.PumpCompleted();
                PumpFaults();
                if (_stopped) { Drain(); return; }
                GameEventState.PlaybackRunAssociation? readyObserved;
                try { readyObserved = _state.CaptureCurrentPlaybackRun(); }
                catch (GameplayStateException error) when (error.Code == ErrorCode.NotReady) { readyObserved = null; }
                if (readyObserved is not null && ReferenceEquals(readyObserved, _run)
                    && readyRoute.MaintainsReadySession(readySession, readyObserved)) return;
            }
            var started = Stopwatch.GetTimestamp();
            var firstPauseAudits = NativePlaybackExecutableSeal.ReadThreadFullImageAudits();
            var preparingFreshSource = _route is null;
            if (preparingFreshSource)
            {
                var timing = new FreshSourceStartupTiming();
                _sourceProfile!.VerifyAttachedGroup(_group);
                var sourceChecked = Stopwatch.GetTimestamp();
                timing.Complete("attachedProfile");
                // Fresh source capture checks its own code, roots and native ticket.
                // It needs the live GetTime channel but consumes no Clock session yet.
                _clockProfile!.VerifyOperation();
                var clockChecked = Stopwatch.GetTimestamp();
                timing.Complete("clockOperation");
                _group.PumpCompleted();
                _run!.VerifyHostCurrent();
                var drained = Stopwatch.GetTimestamp();
                timing.Complete("drainAndRun");
                if (_capture is null)
                {
                    if (_captureAttempted) throw new GameplayStateException(ErrorCode.TargetExpired, "The first playback source capture already ended.");
                    _captureAttempted = true;
                    SetStage(NativePlaybackStockHostStage.CapturingSource, "Preparing the current song's playback source.");
                    _capture = NativePlaybackFreshSourceCapture.Capture(_api, _run, _stock!, _group, timing);
                    ReportSourceTiming("capture", started, sourceChecked, clockChecked, drained, Stopwatch.GetTimestamp(), timing);
                    return;
                }
                var issued = _capture.TryIssue(timing);
                var issueFinished = Stopwatch.GetTimestamp();
                if (issued)
                    _route = NativePlaybackStockClockRouter.AdoptFresh(_api, _capture, _run, _group, timing, _log);
                ReportSourceTiming(issued ? "adopt" : "waiting", started, sourceChecked, clockChecked, drained, issueFinished, timing);
                if (!issued) return;
            }
            else _clockProfile!.VerifyWithSourceGroup(_group, _sourceProfile!);
            _route!.PumpCompleted();
            GameEventState.PlaybackRunAssociation observed;
            try { observed = _state.CaptureCurrentPlaybackRun(); }
            catch (GameplayStateException error) when (error.Code == ErrorCode.NotReady)
            {
                _session = null;
                _transitionError = new(ErrorCode.NotReady, "Playback support is waiting for the next song to start.");
                SetStage(NativePlaybackStockHostStage.WaitingForSuccessorRun, _transitionError.Message);
                return;
            }
            ReportLevelStartEvidence(observed);
            var dispatch = "before-route";
            try
            {
                // Only the Router can consume a typed predecessor and capture
                // the successor graph. An observed run supplies no source epoch.
                // A newly adopted source may still be waiting for the game's
                // first Pause. Defer Clock admission until there is a readback.
                if (_session is null && _logicalHost is null && ReferenceEquals(observed, _run)
                    && _route.WaitsForFirstReadback(observed))
                {
                    _transitionError = new(ErrorCode.NotReady, "Waiting for the first completed playback clock baseline.");
                    SetStage(NativePlaybackStockHostStage.WaitingForPause, _transitionError.Message);
                    return;
                }
                // A first readback may already exist in the adoption tick. Audit
                // the consumer bodies before allowing that same-tick admission.
                if (preparingFreshSource) _clockProfile!.VerifyCurrent();
                _session = _route.GetOrPrepareObservedSession(observed, _callProfile, out dispatch);
                if (_stopped || _disposed) return;
                _run = observed;
                if (_session is null)
                {
                    var waiting = _route.WaitsForFirstReadback(observed);
                    _transitionError = new(ErrorCode.NotReady, waiting
                        ? "Waiting for the first completed playback clock baseline." : "Preparing the next song's playback source.");
                    SetStage(waiting ? NativePlaybackStockHostStage.WaitingForPause : NativePlaybackStockHostStage.TransferringSource,
                        _transitionError.Message);
                    return;
                }
                if (_logicalHost is null || !_session.ReadyForRateHost(_route))
                {
                    // Session preparation already verified the exact completed Pause.
                    // The next maintenance call owns the independent native arm.
                    _firstPausedClock = new(_route, _session, observed, _group);
                    _nextProgressPump = 0;
                    SetStage(NativePlaybackStockHostStage.PreparingClock, "Preparing the paused song's playback clock.");
                    _transitionError = new(ErrorCode.NotReady, Detail);
                    ReportFirstPauseTiming("prepare", started, firstPauseAudits);
                    return;
                }
                PublishFormalRateHost(_route, _session);
            }
            catch (GameplayStateException error) when (error.Code == ErrorCode.NotReady)
            {
                _transitionError = new(error.Code, error.Message);
                SetStage(NativePlaybackStockHostStage.WaitingForPause, _transitionError.Message);
            }
            catch (GameplayStateException error) when (error.Code == ErrorCode.OperationUnsupported)
            {
                // A branch without an actual initializer/transfer is unavailable
                // for this transition. Keep the physical owner and its drain
                // responsibilities for later real observations; never reinstall.
                SetUnavailableTransition(observed, dispatch, error.Message);
            }
        }
        catch (Exception error)
        {
            Stop(error.Message);
            _log.Log(LogLevel.Warning, "Optional playback support stopped; ordinary gameplay observation remains available.", error);
        }
        finally { _pumping = false; }
    }

    internal sealed record FirstPausedClockPreparation(NativePlaybackStockClockRouter Route,
        NativePlaybackStockClockRouter.Session Session, GameEventState.PlaybackRunAssociation Run, PlaybackSourceGroupLease Group)
    {
        internal bool Matches(NativePlaybackStockClockRouter? route, NativePlaybackStockClockRouter.Session? session,
            GameEventState.PlaybackRunAssociation? run, PlaybackSourceGroupLease? group)
            => ReferenceEquals(Route, route) && ReferenceEquals(Session, session) && ReferenceEquals(Run, run) && ReferenceEquals(Group, group);

        // A successful arm can never spend the same maintenance slice on publication.
        internal bool Advance(Func<bool> stillCurrent, Action arm, Action publish)
        {
            if (!stillCurrent()) return false;
            if (Session.ReadyForRateHost(Route)) { publish(); return false; }
            arm();
            return stillCurrent();
        }
    }

    private void AdvanceFirstPausedClock(FirstPausedClockPreparation preparation)
    {
        preparation.Route.PumpCompleted();
        PumpFaults();
        if (_stopped) { Drain(); return; }
        try
        {
            if (!preparation.Advance(StillCurrent,
                () => RunStep("arm", () =>
                {
                    if (preparation.Session.TryArm()) _nextProgressPump = 0;
                }),
                () => RunStep("publish", () => PublishFormalRateHost(preparation.Route, preparation.Session, StillCurrent))))
                _firstPausedClock = null;
        }
        catch (GameplayStateException error) when (error.Code is ErrorCode.TargetExpired or ErrorCode.NotReady or ErrorCode.OperationUnsupported)
        {
            var current = StillCurrent();
            _firstPausedClock = null;
            if (!current) return;
            if (error.Code == ErrorCode.TargetExpired) throw;
            if (error.Code == ErrorCode.OperationUnsupported)
            {
                SetUnavailableTransition(preparation.Run, "first-pause-publication", error.Message);
                return;
            }
            _transitionError = new(error.Code, error.Message);
            SetStage(NativePlaybackStockHostStage.WaitingForPause, _transitionError.Message);
        }

        bool StillCurrentRun()
        {
            try { return ReferenceEquals(_state.CaptureCurrentPlaybackRun(), preparation.Run); }
            catch (GameplayStateException error) when (error.Code == ErrorCode.NotReady) { return false; }
        }
        bool StillCurrent() => !_stopped && !_disposed && _failure is null && _faults.IsEmpty
            && ReferenceEquals(_firstPausedClock, preparation) && preparation.Matches(_route, _session, _run, _group) && StillCurrentRun()
            && preparation.Route.CanAdvanceFirstPausedClock(preparation.Session, preparation.Run, preparation.Group);

        void RunStep(string phase, Action work)
        {
            var started = Stopwatch.GetTimestamp();
            var audits = NativePlaybackExecutableSeal.ReadThreadFullImageAudits();
            try { work(); }
            finally { ReportFirstPauseTiming(phase, started, audits); }
        }
    }

    private void PublishFormalRateHost(NativePlaybackStockClockRouter route, NativePlaybackStockClockRouter.Session session,
        Func<bool>? stillCurrent = null)
    {
        // The facade stays private until the descriptor and formal authority
        // are verified. Later sessions reuse the same facade.
        var host = _logicalHost ?? route.GetOrAdoptFormalRateHost();
        _ = host.ObserveSourceDescriptor()
            ?? throw new GameplayStateException(ErrorCode.NotReady, "The prepared session has no current observed source identity.");
        session.VerifyFormalRateAuthority();
        if (stillCurrent is not null && !stillCurrent()) return;
        _logicalHost = host;
        _transitionError = null;
        _lastTransitionDiagnostic = null;
        SetStage(NativePlaybackStockHostStage.ReadyExperimental,
            "The playback clock and experimental paused playback-rate control are ready.");
    }

    private void SetUnavailableTransition(GameEventState.PlaybackRunAssociation observed, string dispatch, string reason)
    {
        _session = null;
        _transitionIdleHint = _route!.CaptureUnavailableTransitionIdleHint(observed);
        _transitionIdleRun = _transitionIdleHint is null ? null : observed;
        _transitionIdleFinalInitializerReturns = _finalInitializerReturns;
        _transitionError = new(ErrorCode.OperationUnsupported, reason);
        _transitionIdleError = _transitionIdleHint is null ? null : _transitionError;
        SetStage(NativePlaybackStockHostStage.TransitionUnavailable, reason);

        var diagnostic = (observed.Epoch, _finalInitializerReturns, dispatch, reason);
        if (_lastTransitionDiagnostic == diagnostic) return;
        _lastTransitionDiagnostic = diagnostic;
        try { _log.TryLog(LogLevel.Warning, _route.DescribeTransitionFailure(observed, dispatch, reason)); }
        catch (Exception error) { _log.TryLog(LogLevel.Debug, "Playback transition diagnostics could not be read.", error); }
    }

    private void ReportSourceTiming(string phase, long start, long sourceChecked, long clockChecked, long drained, long sourceFinished,
        FreshSourceStartupTiming timing)
    {
        var end = Stopwatch.GetTimestamp();
        if (end - start < Stopwatch.Frequency / 10) return;
        static double Ms(long from, long to) => (to - from) * 1000d / Stopwatch.Frequency;
        var publication = timing.DescribePublication();
        _log.TryLog(LogLevel.Warning, FormattableString.Invariant(
            $"Playback startup {phase}: sourceProfileMs={Ms(start, sourceChecked):F1} clockProfileMs={Ms(sourceChecked, clockChecked):F1} drainAndRunMs={Ms(clockChecked, drained):F1} captureOrIssueMs={Ms(drained, sourceFinished):F1} adoptMs={Ms(sourceFinished, end):F1}."));
        _log.TryLog(LogLevel.Info, $"Playback startup detail {phase} (elapsed ms/full image audits): {timing.Describe()}.");
        _log.TryLog(LogLevel.Info, $"Playback startup V5 {phase}: {publication}.");
    }

    private void ReportFirstPauseTiming(string phase, long started, long startedAudits)
    {
        var elapsed = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
        if (elapsed < 100) return;
        var audits = NativePlaybackExecutableSeal.ReadThreadFullImageAudits() - startedAudits;
        _log.TryLog(LogLevel.Warning, FormattableString.Invariant(
            $"Playback first Pause {phase}: elapsedMs={elapsed:F1} fullImageAudits={audits}."));
    }

    private void PreparePhysical()
    {
        if (_nativePreparation is { } preparation)
        {
            AdvancePhysicalPreparation(preparation);
            return;
        }
        if (_pendingBind is { } bind)
        {
            _pendingBind = null;
            try { BindPhysicalGroup(bind); }
            finally { if (!ReferenceEquals(_installationFiles, bind.Files)) bind.Files.Dispose(); }
            return;
        }
        if (_installAttempted) throw new GameplayStateException(ErrorCode.TargetExpired, "The retained physical playback installation cannot be replaced.");
        if (_filePreparation is { } pending)
        {
            if (!pending.TryTake(out var files)) return;
            _filePreparation = null;
            pending.Dispose();
            try { BeginPhysicalPreparation(files); }
            finally { if (!ReferenceEquals(_pendingBind?.Files, files)) files.Dispose(); }
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (now < _nextInstallProbe) return;
        _nextInstallProbe = now + Stopwatch.Frequency;
        var fingerprint = _profile.GameAssemblySha256;
        if (fingerprint is not (NativeFirstInstallImageProfile.Steam25977441 or NativeFirstInstallImageProfile.Steam27110683)
            || _profile.UnityVersion != "2022.3.62f2")
            throw new UnsupportedSignatureException("Playback support requires the pinned game build and Unity version.");
        var directory = Path.GetDirectoryName(typeof(NativePlaybackStockRateHost).Assembly.Location)!;
        var getTime = Path.Combine(directory, "RizToolbox.SingleReturn.Prototype.dll");
        var source = Path.Combine(directory, "RizToolbox.PlaybackSourcePrototype.dll");
        _missingPlaybackComponents = !File.Exists(getTime) || !File.Exists(source);
        if (_missingPlaybackComponents)
        {
            SetStage(NativePlaybackStockHostStage.WaitingForInstallation, "Playback support is waiting for its runtime components.");
            return;
        }
        var module = GameplayClockNativeProfile.RequireMappedModule();
        _filePreparation = new(NativePlaybackExecutableSeal.ModulePath(module), fingerprint, getTime, source);
    }

    private void BeginPhysicalPreparation(NativePlaybackFilePreparation.PreparedFiles files)
    {
        _log.Log(LogLevel.Debug, "Playback installation: foundation capture entering.");
        var foundation = NativeFirstInstall.RequireReady().RequirePlaybackGroupAdoptionEvidence();
        if (foundation.ImageSha256 != files.StockSha256 || files.StockSha256 != _profile.GameAssemblySha256)
            throw new UnsupportedSignatureException("The playback foundation, prepared file and selected game build disagree.");
        _log.Log(LogLevel.Debug, "Playback installation: stock target capture entering.");
        var broker = new ExactHookBroker(_dobby, _main, _log);
        var retained = broker.ReadDormantPlaybackTargets(foundation.Module);
        _stock = retained?.StockIssuer ?? _api.ResolvePlaybackStockTargets(foundation.Module);
        _clockProfile = new GameplayClockNativeProfile(_api, _api.Class("Assembly-CSharp.dll", "InLevel", "LevelInformation"),
            preparedFiles: files);
        _callProfile = new NativePlaybackGetTimeCallProfile(_clockProfile);
        _sourceProfile = new NativePlaybackStockCodeProfile(foundation.Module, preparedFiles: files);
        _log.Log(LogLevel.Debug, "Playback installation: fixed source profiles entering.");
        var targets = retained ?? PlaybackSourceGroupTargets.FromStock(_stock);
        _log.Log(LogLevel.Debug, "Playback installation: fixed source profiles complete.");
        if (_stopped) return;
        // Binding captures both native images. Let the frame that resolved the
        // profiles finish first. The broker verifies the targets again at bind.
        _pendingBind = new(broker, targets, foundation, files);
    }

    private void BindPhysicalGroup(PendingGroupBind bind)
    {
        var (broker, targets, foundation, files) = bind;
        files.VerifyHelpers();
        // Bind can retain process addresses even when installation fails. Once
        // entered it must never be retried with another owner or callback set.
        _installAttempted = true;
        var preparation = broker.BeginPlaybackSourceGroupPreparation(targets, files.GetTimePath, files.GetTimeSha256,
            files.SourcePath, files.SourceSha256, ReadClock, fault => _faults.Enqueue(fault), fault => _faults.Enqueue(fault),
            ObserveBefore, ObserveReturned, foundation: foundation);
        if (_stopped) { preparation.Dispose(); return; }
        _installationFiles = files;
        _nativePreparation = preparation;
        AttachLevelStartEvidence(broker, foundation.Module);
    }

    private void AdvancePhysicalPreparation(ExactHookBroker.PlaybackSourceInstallGroup.Preparation preparation)
    {
        _advancingPreparation = true;
        try
        {
            _installationFiles!.VerifyHelpers();
            if (!preparation.IsPrepared)
            {
                preparation.PrepareNext();
                return;
            }

            var group = preparation.CommitNext();
            if (group is null)
            {
                if (preparation.WaitingForDormantPlay)
                    SetStage(NativePlaybackStockHostStage.WaitingForInstallation,
                        "Playback support is waiting for the current Play call to return.");
                return;
            }
            _group = group;
            ReleasePhysicalPreparation();
        }
        finally
        {
            _advancingPreparation = false;
            if (_stopped)
            {
                try { ReleasePhysicalPreparation(); }
                finally { Drain(); }
            }
        }
    }

    private void AttachPhysicalProfiles()
    {
        _log.Log(LogLevel.Debug, "Playback installation: physical group complete; attaching source profiles.");
        if (_stopped) return;
        _clockProfile!.AttachStockSourceGroup(_group!, _sourceProfile!, _stock!);
        if (_stopped) return;
        _profilesAttached = true;
        SetStage(NativePlaybackStockHostStage.WaitingForRun, "Playback support is waiting for a song to start.");
    }

    private void ReleasePhysicalPreparation()
    {
        var preparation = _nativePreparation;
        var files = _installationFiles;
        _nativePreparation = null;
        _installationFiles = null;
        try { preparation?.Dispose(); }
        finally { files?.Dispose(); }
    }

    private void CancelFilePreparation()
    {
        var pending = _filePreparation;
        _filePreparation = null;
        var bind = _pendingBind;
        _pendingBind = null;
        try { pending?.Dispose(); }
        finally { bind?.Files.Dispose(); }
    }
    private NativePlaybackSingleReturnSample ReadClock()
        => (_route ?? throw new GameplayStateException(ErrorCode.NotReady, "The playback clock has not been created.")).ReadClock();
    private void ObserveBefore(NativePlaybackSourceObservation observation)
    {
        if (_route is { } route) route.ObserveBefore(observation);
        else observation.DisposeOperation(); // Dormant physical ownership grants no logical source responsibility.
    }
    private void ObserveReturned(NativePlaybackSourceCompletion completion)
    {
        ObserveStockRepauseCall(completion);
        // A true/yield MoveNext can be called routinely. Only its actual
        // final false return can introduce a completed Start receipt. This
        // signal schedules full validation; it grants no receipt or source.
        if (completion.Observation.Role == NativePlaybackSourceRole.ProgressStartMoveNext
            && completion.Returned && completion.HasRawReturnByte && completion.RawReturnByte == 0)
        { unchecked { ++_finalInitializerReturns; } }
        _route?.ObserveReturned(completion);
    }
    private void PumpFaults()
    {
        if (!_stopped) _failure ??= _group?.PollOperationNativeFaults();
        while (_faults.TryDequeue(out var fault))
        {
            if (fault is NativePlaybackSingleReturnFault getTime)
            { _route?.OnGetTimeFault(getTime); _failure ??= getTime.Reason; }
            else if (fault is NativePlaybackSourceFault source)
            { _route?.OnSourceFault(source); _failure ??= source.Reason; }
        }
        // Still consume the exact delayed notifications after synchronous
        // withdrawal. They cannot restart preparation or the old session.
        if (_failure is not null && !_stopped) Stop(_failure);
    }

    private OperationError? AvailabilityError()
    {
        if (_disposed || _stopped || _failure is not null || !_faults.IsEmpty)
            return new(ErrorCode.TargetExpired, _failure ?? "The retained playback host has a pending native fault.");
        if (_transitionError is not null) return _transitionError;
        if (_logicalHost is null || _route is null || _session is null || _run is null
            || Stage != NativePlaybackStockHostStage.ReadyExperimental)
            return new(ErrorCode.NotReady, Detail);
        if (_groupReleased || _group is not { IsActive: true })
            return new(ErrorCode.TargetExpired, "The host's registered playback group is unavailable.");
        return null;
    }

    private NativePlaybackStockClockRouter.RateProviderHost Resolve()
    {
        VerifyOwner();
        if (AvailabilityError() is { } error)
            throw new GameplayStateException(error.KnownCode, error.Message);
        var host = _logicalHost!;
        var group = _group!;
        var route = _route!;
        var session = _session!;
        var run = _run!;
        // Select the exact current host/run/session. Its following operation
        // reads actual channels; fault draining and installation audits remain
        // in maintenance and preparation, without hiding a queued fault here.
        run.VerifyHostCurrent();
        route.VerifyRateHostOperation(host, session, run);
        if (_disposed || _stopped || !_faults.IsEmpty || _failure is not null || _transitionError is not null
            || Stage != NativePlaybackStockHostStage.ReadyExperimental || !ReferenceEquals(_logicalHost, host)
            || !ReferenceEquals(_group, group) || !ReferenceEquals(_route, route)
            || !ReferenceEquals(_session, session) || !ReferenceEquals(_run, run))
            throw new GameplayStateException(ErrorCode.TargetExpired, "The playback host changed during operation resolution.");
        return host;
    }
    public NativePlaybackRateProviderProbe Probe()
    {
        try { return Resolve().Probe(); }
        catch (Exception error)
        { return new(false, Detail, new(error is GameplayStateException state ? state.Code : ErrorCode.CapabilityUnavailable, error.Message)); }
    }
    public INativePlaybackRateSource Capture(NativePlaybackRateOrigin origin) => Resolve().Capture(origin);
    public GameEventState GameState { get { VerifyOwner(); return _state; } }
    public INativePlaybackSeekSource CaptureSeek(NativePlaybackRateOrigin origin) => Resolve().CaptureSeek(origin);
    public JudgementModule.SeekBackendAccess CaptureSeekJudgementBackend(GameEventState.PlaybackRunAssociation run)
    {
        VerifyOwner();
        if (_disposed || _stopped) throw new GameplayStateException(ErrorCode.TargetExpired, "Playback support ended.");
        return (_judgements ?? throw new GameplayStateException(ErrorCode.NotReady, "The judgement observer has not been attached.")).CaptureSeekBackend(run);
    }
    public NativePlaybackRateProviderProbe ProbeSeek()
    {
        try
        {
            var host = Resolve();
            var descriptor = host.CaptureSourceDescriptor() ?? throw new GameplayStateException(ErrorCode.NotReady, "The current song has no prepared playback source.");
            var binding = descriptor.Binding;
            using var source = host.CaptureSeek(new(binding.RunId, binding.ControllerGeneration,
                binding.Controller, binding.Information, binding.Progress, descriptor.Pause));
            if (!ReferenceEquals(_state.CaptureCurrentPlaybackRun(), source.Run))
                throw new GameplayStateException(ErrorCode.TargetExpired, "The Seek source belongs to an earlier observed song.");
            source.VerifyAuthority();
            var judgement = CaptureSeekJudgementBackend(source.Run);
            judgement.VerifyCurrent();
            using var writer = source.PrepareTimeWrite();
            writer.VerifyCurrent();
            _clockProfile!.VerifyCurrent();
            NativeSeekGameStatePreparation.VerifyDependencies(_api, _clockProfile, judgement);
            source.VerifyAuthority();
            return new(true, "Experimental paused Seek request entry for the fixed game build. Each requested target must separately prepare the complete audio, progress, note, judgement, hold and visual state transaction; unavailable target-specific work is refused before mutation. Actual game behavior remains unverified.");
        }
        catch (Exception error)
        {
            return new(false, "The current song cannot prepare an experimental Seek request.",
                new(error is GameplayStateException state ? state.Code : ErrorCode.OperationUnsupported, error.Message));
        }
    }
    public NativePlaybackRateSourceDescriptor? CaptureSourceDescriptor() => Resolve().CaptureSourceDescriptor();
    public NativePlaybackRateSourceDescriptor? ObserveSourceDescriptor()
    {
        VerifyOwner();
        if (_disposed || _stopped || Stage != NativePlaybackStockHostStage.ReadyExperimental) return null;
        return _logicalHost?.ObserveSourceDescriptor();
    }
    public NativePlaybackRateProviderProbe ObserveRateAvailability()
    {
        VerifyOwner();
        if (AvailabilityError() is { } error) return new(false, Detail, error);
        return _logicalHost!.ObserveRateAvailability();
    }
    public NativePlaybackRateProviderProbe ObserveSeekAvailability()
    {
        var rate = ObserveRateAvailability();
        if (!rate.Supported || rate.Error is not null) return rate;
        if (_judgements is null || _clockProfile is null || _group is not { HasLowerTime: true, HasProgressResource: true })
            return new(false, "The current host has no registered complete Seek request entry.",
                new(ErrorCode.NotReady, "Seek metadata and judgement observation must be attached before a request."));
        return new(true, "Experimental Seek request entry is registered for the observed song. Each target separately verifies its complete audio, progress, note, judgement, hold and visual transaction during preparation; this availability observation creates no participant.");
    }
    public NativePlaybackClockReadout ReadPlaybackClock(NativePlaybackRateOrigin origin) => Resolve().ReadPlaybackClock(origin);
    public void VerifyPlaybackClock(NativePlaybackClockReadout readout) => Resolve().VerifyPlaybackClock(readout);
    public void VerifyPlaybackClockState(NativePlaybackClockReadout readout)
        => Resolve().VerifyPlaybackClockState(readout);
    internal GameplayClockNativeProfile CaptureReadClockProfile(NativeRuntime api, IntPtr information)
    {
        VerifyOwner();
        if (_disposed || _stopped) throw new GameplayStateException(ErrorCode.TargetExpired, _failure ?? "Playback support ended.");
        if (!_profilesAttached || _group is not { } group || _clockProfile is not { } profile
            || _sourceProfile is not { } source || _stock is not { } targets)
            throw new GameplayStateException(ErrorCode.NotReady, Detail);
        if (!ReferenceEquals(_api, api) || profile.InformationClass != information)
            throw new UnsupportedSignatureException("The retained clock profile belongs to another runtime or LevelInformation class.");
        if (_logicalHost is not null)
        {
            // Once a logical Clock exists, retain the exact session and
            // source receipt checks already used by this provider.
            profile.VerifyOperation(Resolve().CaptureGetTimeHook());
        }
        else
        {
            PumpFaults();
            if (_stopped || _groupReleased || !group.IsActive)
                throw new GameplayStateException(ErrorCode.TargetExpired, _failure ?? "The retained physical playback hook is unavailable.");
            // The installed owner already holds the verified originals. This
            // read brackets current reader bytes with its exact live channel.
            var hook = group.GetTimeLease;
            profile.VerifyOperation(hook);
            source.VerifyReadOnlyBodies(group, targets);
            profile.VerifyReadOnlyBodies();
            profile.VerifyOperation(hook);
        }
        if (_disposed || _stopped || _groupReleased || _failure is not null || !_faults.IsEmpty
            || !ReferenceEquals(_group, group) || !ReferenceEquals(_clockProfile, profile))
            throw new GameplayStateException(ErrorCode.TargetExpired, _failure ?? "The retained clock profile changed during reading.");
        return profile;
    }

    public NativePlaybackGetTimeHookLease CaptureGetTimeHook()
    {
        VerifyOwner();
        if (_disposed || _stopped) throw new GameplayStateException(ErrorCode.TargetExpired, _failure ?? "Playback support ended.");
        if (_logicalHost is not null) return Resolve().CaptureGetTimeHook();
        // Before the first logical Clock exists this is physical installation
        // evidence, so retain its complete preparation audit.
        PumpFaults();
        if (_stopped) throw new GameplayStateException(ErrorCode.TargetExpired, _failure!);
        if (!_profilesAttached || _group is not { } group)
            throw new GameplayStateException(ErrorCode.NotReady, Detail);
        group.VerifyCurrent(_stock!); _sourceProfile!.VerifyCurrent(); _clockProfile!.VerifyCurrent();
        var hook = group.GetTimeLease;
        if (!hook.IsActive || !hook.ReadHealth().Known)
            throw new GameplayStateException(ErrorCode.TargetExpired, "The retained physical playback hook is unavailable.");
        group.VerifyCurrent();
        return hook; // Physical identity works before a run or logical Clock exists.
    }

    internal NativePlaybackGetTimeHookLease? CaptureReadClockHook()
    {
        VerifyOwner();
        return _group is null ? null : CaptureGetTimeHook();
    }

    private void Stop(string reason)
    {
        VerifyOwner(); _stopped = true; _failure ??= reason;
        _firstPausedClock = null;
        ReleaseLevelStartEvidence();
        CancelFilePreparation();
        if (!PendingDrain.Contains(this)) PendingDrain.Add(this);
        SetStage(NativePlaybackStockHostStage.Draining, "Playback support ended; pending calls are being released.");
        // Disposal can reenter through a diagnostic callback. A native step
        // finishes on this thread before the pending owner and files close.
        if (_advancingPreparation) return;
        try { ReleasePhysicalPreparation(); }
        finally { Drain(); }
    }
    private void Drain()
    {
        if (_advancingPreparation) return;
        try
        {
            _route?.Dispose();
            if (_route is null) _capture?.Dispose();
            _route?.PumpCompleted(); _group?.PumpCompleted();
            if (_route is { RootsReleased: false } || _capture is { RootsReleased: false }) return;
            if (_group is { } group && !_groupReleased)
            {
                var source = group.ReadActivity(); var getTime = group.GetTimeLease.ReadActivity();
                if (!source.Known || source.InFlight != 0 || !getTime.Known || getTime.InFlight != 0) return;
                group.Dispose(); _groupReleased = true;
            }
            if (_group is { HasRetainedDestinationStartWatch: true }) return;
            PendingDrain.Remove(this);
            SetStage(NativePlaybackStockHostStage.Withdrawn, "Playback support is unavailable for this session.");
        }
        catch (Exception error)
        {
            // Unknown retirement keeps this exact owner in the pending list.
            _failure ??= error.Message;
        }
    }
    internal static void PumpRetired()
    {
        foreach (var host in PendingDrain.ToArray())
        {
            if (!host._main.IsMainThread) continue;
            AdapterTickPhase.Run(host._log, "playback-owner-retirement", host, static owner =>
            {
                owner.VerifyOwner();
                owner.Drain();
            });
        }
    }
    public void Dispose()
    {
        VerifyOwner(); _disposed = true;
        Stop("The adapter released playback support.");
    }
}
