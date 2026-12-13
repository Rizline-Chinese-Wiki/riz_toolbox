using System.Reflection;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using RizToolbox.Adapter;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Adapter.Modules;
using RizToolbox.Core;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;
using static RizToolbox.Adapter.Gameplay.NativePlaybackStockClockRouter.DestinationInitialization;

internal static class NativePlaybackStockHostChecks
{
    internal static IEnumerable<(string Name, Action Run)> All => new (string, Action)[]
    {
        ("formal playback capture waits for committed shared run observation", CommittedRun),
        ("formal playback probe never creates native authority before installation", DormantHost),
        ("formal playback worker and copied cleanup cannot close the actual host", OwnerCleanup),
        ("retirement-only playback maintenance never starts an unrequested physical bind", DormantMaintenance),
        ("original controls leave advanced playback dormant without explicit rate opt-in", OriginalControls),
        ("an active clock-only module does not prepare advanced playback", ClockOnlyMaintenance),
        ("later control demand re-enters the unchanged physical preparation checks", LaterControlDemand),
        ("unrequested playback maintenance still consumes native faults and retires ownership", DormantFaultDrain),
        ("lost playback demand or shutdown cancels staged first-Pause publication before the next pump", CancelFirstPausePublication),
        ("stock control availability preserves waiting transition and withdrawal reasons", PublishedRefusals),
        ("same-run refusal logs the first playback withdrawal without changing availability", FirstWithdrawalReason),
        ("LevelControl.Start diagnostic matches one rooted destination graph after normal return", LevelStartEvidence),
        ("LevelControl.Start retries an unloaded destination only once in the same open graph before Progress.Start", LevelStartDestinationRetry),
        ("Passive destination SetClip evidence matches only its exact state-one timing registration", DestinationClipObservation),
        ("Destination completion requires the expected clip and the same actual initializer and SetClip child", DestinationCompletion)
    };

    internal static IEnumerable<(string Name, Action Run)> FilePreparationChecks => OperatingSystem.IsWindows()
        ? new (string, Action)[]
        {
            ("playback file preparation can be consumed once and demand withdrawal retires a completed request", FilePreparationHandoff),
            ("playback rejects file identity replacement at the same path between preparation and consumption", FilePreparationPathReplacement)
        }
        : Array.Empty<(string Name, Action Run)>();
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
    private static void Refused(Action action, ErrorCode code)
    {
        try { action(); }
        catch (GameplayStateException error) when (error.Code == code) { return; }
        throw new InvalidOperationException("Expected refusal: " + code);
    }

    private static void CommittedRun()
    {
        var state = new GameEventState();
        state.SetAvailability(scenes: true, runs: true, pause: true); state.Scene("Game");
        var rejectedDuringPublish = false;
        using var subscription = state.Subscribe(change =>
        {
            if (change.Kind != GameLifecycleChangeKind.RunStarted) return;
            Refused(() => state.CaptureCurrentPlaybackRun(), ErrorCode.NotReady);
            rejectedDuringPublish = true;
        }).Value!;
        state.Controller(11, true, false, "observed-chart", 13);
        var actual = state.CaptureCurrentPlaybackRun();
        Check(rejectedDuringPublish && ReferenceEquals(actual, state.CapturePlaybackRun(11, 13)),
            "The post-Poll accessor replaced the observer's private run association.");
        state.ControllerUnavailable();
        Refused(actual.VerifyHostCurrent, ErrorCode.TargetExpired);
        Refused(() => state.CaptureCurrentPlaybackRun(), ErrorCode.NotReady);
        state.Controller(21, true, false, "retry-chart", 13);
        var sameController = state.CaptureCurrentPlaybackRun();
        Check(!ReferenceEquals(actual, sameController) && sameController.RunId != actual.RunId
            && sameController.Controller == actual.Controller && sameController.Information == 21,
            "A committed retry reused the old association or invented a different controller.");
        state.ControllerUnavailable();
        state.Controller(31, true, false, "next-chart", 33);
        var nextController = state.CaptureCurrentPlaybackRun();
        Check(!ReferenceEquals(sameController, nextController) && nextController.RunId != sameController.RunId
            && nextController.Controller == 33 && nextController.Information == 31,
            "A new observed song did not retain its own committed controller/information association.");
        Refused(sameController.VerifyHostCurrent, ErrorCode.TargetExpired);
    }

    private static void DormantHost()
    {
        using var main = new MainThreadDispatcher();
        // Probe/read requests must not touch native APIs or initiate installation.
        using var host = new NativePlaybackStockRateHost(null!, main, new Logger(), new GameEventState(), null!, "unused");
        var probe = host.Probe();
        Check(!probe.Supported && probe.Error?.KnownCode == ErrorCode.NotReady && !host.FrameworkReady
            && host.PlaybackPreparation == GameplayPlaybackPreparationStage.Pending
            && !host.ProductionAdmission && host.Stage == NativePlaybackStockHostStage.WaitingForInstallation,
            "A dormant formal host claimed a source, clock or engine permission.");
        Refused(() => host.CaptureGetTimeHook(), ErrorCode.NotReady);
        Refused(() => host.CaptureSourceDescriptor(), ErrorCode.NotReady);
        Check(host.Stage == NativePlaybackStockHostStage.WaitingForInstallation,
            "An ordinary capability read started or withdrew installation.");
    }

    private static void OwnerCleanup()
    {
        using var main = new MainThreadDispatcher();
        using var host = new NativePlaybackStockRateHost(null!, main, new Logger(), new GameEventState(), null!, "unused");
        var workerRejected = Task.Run(() =>
        {
            try { host.Dispose(); return false; }
            catch (InvalidOperationException) { return true; }
        }).GetAwaiter().GetResult();
        var clone = (NativePlaybackStockRateHost)typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(host, null)!;
        Refused(clone.Dispose, ErrorCode.TargetExpired);
        Check(workerRejected && host.Stage == NativePlaybackStockHostStage.WaitingForInstallation
            && host.Probe().Error?.KnownCode == ErrorCode.NotReady, "Rejected cleanup mutated the actual host.");
        host.Dispose(); NativePlaybackStockRateHost.PumpRetired();
        Check(host.Stage == NativePlaybackStockHostStage.Withdrawn && !host.FrameworkReady
            && host.PlaybackPreparation == GameplayPlaybackPreparationStage.Unavailable
            && host.Probe().Error?.KnownCode == ErrorCode.TargetExpired, "Owner cleanup failed to withdraw the dormant host.");
    }

    private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static void DormantMaintenance()
    {
        using var main = new MainThreadDispatcher();
        // Null native state makes an accidental PreparePhysical observable:
        // the old startup path would catch that failure and withdraw the host.
        using var host = new NativePlaybackStockRateHost(null!, main, new Logger(), new GameEventState(), null!, "unused");
        for (var i = 0; i < 8; ++i) host.PumpInstallationAndRetirement();
        Check(host.Stage == NativePlaybackStockHostStage.WaitingForInstallation && !host.FrameworkReady
            && !Field<bool>(host, "_installAttempted") && Field<long>(host, "_nextInstallProbe") == 0,
            "Dormant maintenance started preparation, consumed its retry window or withdrew an untouched host.");
    }

    private static void OriginalControls()
    {
        using var fixture = new Fixture();
        using var host = new NativePlaybackStockRateHost(null!, fixture.Main, new Logger(), new GameEventState(), null!, "unused");
        const string flag = "--riztoolbox-playback-rate";
        var provider = GameplayModule.SelectStockPlayback(host, new[] { flag, flag + "=false", "--riztoolbox-probe-continuous-clock" });
        Check(provider is null && ReferenceEquals(host, GameplayModule.SelectStockPlayback(host, new[] { "Rizline.exe", flag })),
            "Rate opt-in must match an exact argument after the executable name.");
        var module = new GameplayModule(null!, fixture.Main, () => null, null, (_, _, _, _) => false,
            provider, pumpAfterObservation: true, playbackRequested: () => true);
        typeof(GameplayModule).GetField("_service", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(module, fixture.Service);
        try { module.MaintainPlayback(); }
        finally { module.Release(); }
        Check(Field<long>(host, "_nextInstallProbe") == 0
            && NativePlaybackRateProviderAdoption.Availability(provider).Error?.Message.Contains(flag, StringComparison.Ordinal) == true,
            "Ordinary controller demand prepared playback or omitted the enable instruction.");
    }

    private static void ClockOnlyMaintenance()
    {
        using var fixture = new Fixture();
        using var host = new NativePlaybackStockRateHost(null!, fixture.Main, new Logger(), new GameEventState(), null!, "unused");
        var demandReads = 0;
        var module = new GameplayModule(null!, fixture.Main, () => null, null, (_, _, _, _) => false,
            host, pumpAfterObservation: true, playbackRequested: () => { ++demandReads; return false; });
        // Exercise the actual active-service branch without loading IL2CPP.
        typeof(GameplayModule).GetField("_service", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(module, fixture.Service);
        try { for (var i = 0; i < 4; ++i) module.MaintainPlayback(); }
        finally { module.Release(); }
        Check(demandReads == 4 && host.Stage == NativePlaybackStockHostStage.WaitingForInstallation
            && Field<long>(host, "_nextInstallProbe") == 0,
            "Clock service publication was mistaken for playback-control demand.");
    }

    private static void LaterControlDemand()
    {
        using var fixture = new Fixture();
        var logger = new PreparationLogger();
        var profile = new AdapterBuildProfile("offline-demand", new string('0', 64), "offline", "unsupported", "manager", "Update",
            new Dictionary<string, TypeBinding>());
        using var host = new NativePlaybackStockRateHost(null!, fixture.Main, logger, new GameEventState(), profile, "unused");
        var requested = false;
        var module = new GameplayModule(null!, fixture.Main, () => null, null, (_, _, _, _) => false,
            host, pumpAfterObservation: true, playbackRequested: () => requested);
        typeof(GameplayModule).GetField("_service", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(module, fixture.Service);
        try
        {
            module.MaintainPlayback();
            Check(host.Stage == NativePlaybackStockHostStage.WaitingForInstallation && logger.Error is null,
                "No-demand maintenance entered native preparation.");
            requested = true; module.MaintainPlayback();
            Check(host.Stage == NativePlaybackStockHostStage.Withdrawn && logger.Error is UnsupportedSignatureException
                && logger.Error.Message.Contains("pinned game build", StringComparison.Ordinal)
                && Field<long>(host, "_nextInstallProbe") > 0 && !Field<bool>(host, "_installAttempted"),
                "Later demand was permanently disabled or bypassed the existing pre-bind profile verification.");
        }
        finally { module.Release(); }
    }

    private static void DormantFaultDrain()
    {
        using var main = new MainThreadDispatcher();
        using var host = new NativePlaybackStockRateHost(null!, main, new Logger(), new GameEventState(), null!, "unused");
        var faults = Field<ConcurrentQueue<object>>(host, "_faults");
        faults.Enqueue(new NativePlaybackSingleReturnFault("retained-native-fault"));
        host.PumpInstallationAndRetirement();
        Check(faults.IsEmpty && host.Stage == NativePlaybackStockHostStage.Withdrawn
            && Field<string>(host, "_failure") == "retained-native-fault" && Field<long>(host, "_nextInstallProbe") == 0,
            "No-demand dispatch skipped retained fault/retirement responsibility or started a new bind.");
        NativePlaybackStockRateHost.PumpRetired();
    }

    private static void CancelFirstPausePublication()
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        using var main = new MainThreadDispatcher();
        var state = new GameEventState();
        state.SetAvailability(scenes: true, runs: true, pause: true);
        state.Scene("Level");
        state.Controller(11, true, false, "paused-chart", 13);
        var run = state.CaptureCurrentPlaybackRun();
        var binding = new NativePlaybackBinding(run.RunId, run.SceneGeneration, run.Epoch, 5, 13, 11, 17, 19, 23, 29, 31);
        var origin = new NativePlaybackRateOrigin(run.RunId, run.Epoch, 13, 11, 17, 37);
        using var router = new NativePlaybackStockClockRouter(null!, binding, origin, run);
        using var host = new NativePlaybackStockRateHost(null!, main, new Logger(), state, null!, "unused");
        var clock = new NativePlaybackClock(binding, 10, 2, .75, 90);
        var session = (NativePlaybackStockClockRouter.Session)typeof(NativePlaybackStockClockRouter.Session)
            .GetConstructors(fields).Single().Invoke(new object?[] { router, null, clock.Capture() });
        var pending = typeof(NativePlaybackStockRateHost).GetField("_firstPausedClock", fields)!;
        pending.SetValue(host, new NativePlaybackStockRateHost.FirstPausedClockPreparation(router, session, run, null!));
        host.PumpInstallationAndRetirement();
        Check(pending.GetValue(host) is null && !host.FrameworkReady && host.PublishedObservationSource is null,
            "Demand withdrawal left a scheduled publication or exposed its Clock.");
        pending.SetValue(host, new NativePlaybackStockRateHost.FirstPausedClockPreparation(router, session, run, null!));
        var pumping = typeof(NativePlaybackStockRateHost).GetField("_pumping", fields)!;
        pumping.SetValue(host, true);
        try { host.PumpInstallationAndRetirement(); }
        finally { pumping.SetValue(host, false); }
        Check(pending.GetValue(host) is null, "Reentrant demand withdrawal left a publication armed for a later pump.");
        pending.SetValue(host, new NativePlaybackStockRateHost.FirstPausedClockPreparation(router, session, run, null!));
        host.Dispose();
        Check(pending.GetValue(host) is null && host.Probe().Error?.KnownCode == ErrorCode.TargetExpired,
            "Shutdown left a scheduled publication or exposed its Clock.");
    }

    private static void PublishedRefusals()
    {
        using var main = new MainThreadDispatcher();
        var state = new GameEventState();
        var log = new PreparationLogger();
        using var host = new NativePlaybackStockRateHost(null!, main, log, state, null!, "unused");
        Expect(ErrorCode.NotReady, host.Detail);

        state.SetAvailability(scenes: true, runs: true, pause: true);
        state.Scene("Level");
        state.Controller(11, true, false, "first-chart", 13);
        var first = state.CaptureCurrentPlaybackRun();
        var binding = new NativePlaybackBinding(first.RunId, first.SceneGeneration, first.Epoch, 5, 13, 11, 17, 19, 23, 29, 31);
        var origin = new NativePlaybackRateOrigin(first.RunId, first.Epoch, 13, 11, 17, 37);
        using var router = new NativePlaybackStockClockRouter(null!, binding, origin, first);
        typeof(NativePlaybackStockRateHost).GetField("_route", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, router);
        state.Controller(41, true, false, "second-chart", 43);
        var successor = state.CaptureCurrentPlaybackRun();

        const string transition = "This transition has no unconsumed armed predecessor for an observed initializer.";
        const string dispatch = "ordinary-admission-closed";
        var refuseTransition = typeof(NativePlaybackStockRateHost).GetMethod("SetUnavailableTransition", BindingFlags.Instance | BindingFlags.NonPublic)!;
        refuseTransition.Invoke(host, new object[] { successor, dispatch, transition });
        Expect(ErrorCode.OperationUnsupported, transition);
        refuseTransition.Invoke(host, new object[] { successor, dispatch, transition });
        Expect(ErrorCode.OperationUnsupported, transition);
        var warning = log.Warnings.Single();
        Check(warning.Contains(successor.RunId) && warning.Contains($"dispatch={dispatch}")
            && warning.Contains($"priorRun={first.RunId}, priorClock=absent")
            && warning.Contains("destinationProgressRead=False") && warning.Contains("initializerRead=False"),
            "A missing diagnostic read suppressed the original refusal or turned unavailable evidence into a native fact.");

        const string fault = "The retained source reported a native fault.";
        Field<ConcurrentQueue<object>>(host, "_faults").Enqueue(new NativePlaybackSingleReturnFault(fault));
        Expect(ErrorCode.TargetExpired, "The retained playback host has a pending native fault.");
        host.PumpInstallationAndRetirement();
        Expect(ErrorCode.TargetExpired, fault);

        void Expect(ErrorCode code, string message)
        {
            var actual = host.Probe();
            var rate = NativePlaybackRateProviderAdoption.Availability(host, observationOnly: true);
            Check(!actual.Supported && actual.Error?.KnownCode == code && actual.Error.Message == message,
                $"The stock host resolved {actual.Error}, expected {code}: {message}");
            Check(!rate.Supported && rate.Error?.KnownCode == code && rate.Error.Message == message, $"Expected SetSpeed to report {code}: {message}. Got {rate.Error}");
        }
    }

    private static void FirstWithdrawalReason()
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        const string firstReason = "The current Clock lost its original playback authority.";
        const string laterReason = "Later cleanup also observed withdrawal.";
        const string refusal = "The ended source needs a different host-issued run or a completed actual Start before it can be replaced.";
        foreach (var alreadyWithdrawn in new[] { false, true })
        {
            using var main = new MainThreadDispatcher();
            var state = new GameEventState();
            state.SetAvailability(scenes: true, runs: true, pause: true);
            state.Scene("Level");
            state.Controller(11, true, false, "playing-chart", 13);
            var run = state.CaptureCurrentPlaybackRun();
            var binding = new NativePlaybackBinding(run.RunId, run.SceneGeneration, run.Epoch, 5, 13, 11, 17, 19, 23, 29, 31);
            var origin = new NativePlaybackRateOrigin(run.RunId, run.Epoch, 13, 11, 17, 37);
            using var router = new NativePlaybackStockClockRouter(null!, binding, origin, run);
            var log = new PreparationLogger();
            using var host = new NativePlaybackStockRateHost(null!, main, log, state, null!, "unused");
            typeof(NativePlaybackStockRateHost).GetField("_route", fields)!.SetValue(host, router);

            // Exercise managed registration and refusal reporting with no native publication.
            var clock = new NativePlaybackClock(binding, 10, 2, .75, 90);
            var sessionType = typeof(NativePlaybackStockClockRouter.Session);
            var session = (NativePlaybackStockClockRouter.Session)sessionType.GetConstructors(fields).Single()
                .Invoke(new object?[] { router, null, clock.Capture() });
            sessionType.GetField("_finalClock", fields)!.SetValue(session, clock);
            typeof(NativePlaybackStockClockRouter).GetField("_session", fields)!.SetValue(router, session);
            if (alreadyWithdrawn) clock.Withdraw(firstReason);
            session.Withdraw(alreadyWithdrawn ? laterReason : firstReason);
            session.Withdraw(laterReason);
            Check(session.IsWithdrawn && session.WithdrawalReason == firstReason && clock.Capture().WithdrawalReason == firstReason,
                "A later cleanup overwrote the first reason, including an earlier Clock callback withdrawal.");

            var report = typeof(NativePlaybackStockRateHost).GetMethod("SetUnavailableTransition", fields)!;
            report.Invoke(host, new object[] { run, "current-run", refusal });
            report.Invoke(host, new object[] { run, "current-run", refusal });
            var warning = log.Warnings.Single();
            Check(warning.Contains($"priorClockWithdrawalReason={firstReason}") && !warning.Contains(laterReason),
                "The same-run diagnostic duplicated or dropped the original withdrawal.");
            var rate = host.ObserveRateAvailability();
            Check(rate.Error is { KnownCode: ErrorCode.OperationUnsupported } speedError && speedError.Message == refusal, "Logging the first cause changed the published SetSpeed refusal.");
        }
    }

    private static void LevelStartEvidence()
    {
        using var native = new FakeNative();
        native.ConfigureGameplay();
        var (receiver, level, information, progress) = native.CreateLevelStartEvidenceGraph();
        var state = new GameEventState();
        state.SetAvailability(scenes: true, runs: true, pause: true);
        state.Scene("Level");
        state.Controller(11, true, false, "prior-chart", 13);
        var prior = state.CaptureCurrentPlaybackRun();
        var baselineRoots = native.ActiveRoots;
        var capture = NativePlaybackStockRateHost.LevelStartEvidence.Capture(native.GameplayApi, receiver, level, information, progress, prior);
        try
        {
            Check(native.ActiveRoots == baselineRoots + 3 && !capture.Matches(prior), "The early root graph matched its prior run.");
            state.Scene("Menu"); state.Scene("Level");
            state.Controller(native.GameplayInformation.ToInt64(), true, false, "destination-chart", native.GameplayController.ToInt64());
            var destination = state.CaptureCurrentPlaybackRun();
            Check(!capture.Matches(destination) && capture.TryRetainForObservation() && !capture.TryRetainForObservation(),
                "A before-only, repeated, or unverified Start became a valid diagnostic.");
            capture.Dispose(); // Existing callback cleanup does not release the one retained candidate.
            Check(capture.BeforeTicks <= capture.ReturnedTicks && capture.Matches(destination)
                && !Task.Run(() => capture.Matches(destination)).GetAwaiter().GetResult(),
                "The exact destination did not correlate on the callback's thread.");
            native.SetGameplayField("progress.info", new IntPtr(17));
            Check(!capture.Matches(destination), "A different Progress back-reference matched the retained destination.");
            try
            {
                using var invalid = NativePlaybackStockRateHost.LevelStartEvidence.Capture(native.GameplayApi, receiver, level, information, progress, prior);
                throw new Exception("An inconsistent graph was retained.");
            }
            catch (InvalidOperationException) { }
            Check(native.ActiveRoots == baselineRoots + 3, "Rejected capture leaked temporary roots.");
        }
        finally { capture.Release(); }
        Check(native.ActiveRoots == baselineRoots, "The correlated destination did not release its three roots.");
    }

    private static void LevelStartDestinationRetry()
    {
        using var native = new FakeNative();
        native.ConfigureGameplay();
        var (receiver, level, information, progress) = native.CreateLevelStartEvidenceGraph();
        var state = new GameEventState();
        state.SetAvailability(scenes: true, runs: true, pause: true);
        state.Scene("Level");
        state.Controller(11, true, false, "prior-chart", 13);
        var prior = state.CaptureCurrentPlaybackRun();
        var ready = new NativePlaybackStockSourceHub.DestinationStartInformation
        { Status = NativePlaybackStockSourceHub.DestinationStartStatus.Watching };
        var late = ready;
        late.Count = 1; // A pending state0 entry is already too late.
        late.Enumerator = 1;
        var invalid = ready;
        invalid.Status = NativePlaybackStockSourceHub.DestinationStartStatus.Invalid;
        invalid.Reason = NativePlaybackStockSourceHub.DestinationStartReason.Identity;
        Func<NativePlaybackStockSourceHub.DestinationStartInformation?> noRead
            = () => throw new InvalidOperationException("A rejected retry read the passive watch.");

        WithCarrier(carrier =>
        {
            carrier.RememberUnloadedDestination(NativePlaybackDestinationClip.MissingReference.AudioClipObject);
            Check(!carrier.TryTakeDestinationRetry(() => true, noRead, out _, out _), "Entry alone allowed a retry.");
            Check(carrier.TryRetainForObservation(), "The exact returned carrier was not retained.");
            Check(carrier.TryTakeDestinationRetry(() => true, () => ready, out var missing, out _)
                && missing == NativePlaybackDestinationClip.MissingReference.AudioClipObject,
                "The normal return did not admit its one unloaded destination retry.");
            Check(carrier.DestinationRetryWindowOpen(ready) && !carrier.DestinationRetryWindowOpen(late),
                "Progress.Start after the first watch read did not close the final registration check.");
            carrier.RememberUnloadedDestination(NativePlaybackDestinationClip.MissingReference.AudioClipObject);
            Check(!carrier.TryTakeDestinationRetry(() => true, noRead, out _, out _), "The same carrier admitted a second retry.");
        });
        WithCarrier(carrier =>
        {
            Check(carrier.TryRetainForObservation()
                && !carrier.TryTakeDestinationRetry(() => true, noRead, out _, out _), "A non-null failure admitted a retry.");
        });
        Refuse("superseded invocation or retired route", () => false, noRead);
        Refuse("watch has already entered state0", () => true, () => late);
        Refuse("watch invalid with zero entries", () => true, () => invalid);
        Refuse("watch missing", () => true, () => null);
        Refuse("expired graph", () => true, noRead, () => native.SetGameplayField("info.over", true));
        native.SetGameplayField("info.over", false);
        Refuse("crashed graph", () => true, noRead, () => native.SetGameplayField("info.crashed", true));
        native.SetGameplayField("info.crashed", false);
        Refuse("different graph", () => true, noRead, () => native.SetGameplayField("progress.info", new IntPtr(17)));
        native.SetGameplayField("progress.info", native.GameplayInformation);
        WithCarrier(carrier =>
        {
            MarkReturned(carrier);
            Check(!Task.Run(() => carrier.TryTakeDestinationRetry(() => true, noRead, out _, out _)).GetAwaiter().GetResult(),
                "A foreign thread admitted a retry.");
            carrier.Release();
            Check(!carrier.TryTakeDestinationRetry(() => true, noRead, out _, out _), "A disposed carrier admitted a retry.");
        });

        void Refuse(string mode, Func<bool> current, Func<NativePlaybackStockSourceHub.DestinationStartInformation?> read, Action? afterReturn = null)
            => WithCarrier(carrier =>
            {
                MarkReturned(carrier);
                afterReturn?.Invoke();
                Check(!carrier.TryTakeDestinationRetry(current, read, out _, out _), $"Unexpected retry with {mode}.");
                Check(!carrier.TryTakeDestinationRetry(() => true, noRead, out _, out _), $"Repeated retry with {mode}.");
            });
        void WithCarrier(Action<NativePlaybackStockRateHost.LevelStartEvidence> check)
        {
            var carrier = NativePlaybackStockRateHost.LevelStartEvidence.Capture(native.GameplayApi, receiver, level, information, progress, prior);
            try { check(carrier); }
            finally { carrier.Release(); }
        }
        static void MarkReturned(NativePlaybackStockRateHost.LevelStartEvidence carrier)
        {
            carrier.RememberUnloadedDestination(NativePlaybackDestinationClip.MissingReference.ProgressClip);
            Check(carrier.TryRetainForObservation(), "The exact returned carrier was not retained.");
        }
    }

    private static void DestinationClipObservation()
    {
        var timing = new NativePlaybackStockSourceHub.DestinationStartInformation
        {
            OwnerEpoch = 1, Registration = 7, Count = 2,
            First = new() { State = 0, Outcome = NativePlaybackStockSourceHub.DestinationStartOutcome.Returned, RawAl = 1, ExitTick = 10 },
            Second = new() { State = 1, Outcome = NativePlaybackStockSourceHub.DestinationStartOutcome.Returned, BeforeTick = 12, ExitTick = 20 }
        };
        var observed = new NativePlaybackStockSourceHub.DestinationClipObservation
        {
            Version = 1, Size = 56, OwnerEpoch = 1, Registration = 7,
            Resource = NativePlaybackStockSourceHub.DestinationClipResource.Present, ChildCount = 1,
            ChildFlags = NativePlaybackStockSourceHub.DestinationClipChildFlags.SourceMatches
                | NativePlaybackStockSourceHub.DestinationClipChildFlags.MethodMatches
                | NativePlaybackStockSourceHub.DestinationClipChildFlags.ClipClassMatches,
            ChildOutcome = NativePlaybackStockSourceHub.DestinationStartOutcome.Returned,
            ChildBeforeTick = 15, ChildExitTick = 16
        };
        Check(observed.Matches(timing), "The valid passive child was rejected.");
        var invalid = observed;
        invalid.Registration++;
        Check(!invalid.Matches(timing), "Another watch's observations were accepted.");
        invalid = observed;
        invalid.ChildBeforeTick = 11;
        Check(!invalid.Matches(timing), "A SetClip before the real state-one entry was accepted.");
        invalid = observed;
        invalid.ChildExitTick = 21;
        Check(!invalid.Matches(timing), "A SetClip ending after state-one return was accepted.");
        invalid = observed;
        invalid.ChildCount = 0;
        Check(!invalid.Matches(timing), "A report with no child retained a child receipt.");
        timing.First.RawAl = 0;
        Check(!observed.Matches(timing), "A state zero that did not yield was accepted.");
    }

    private static void DestinationCompletion()
    {
        var actual = new NativePlaybackStockSourceHub.DestinationInitializerInformation
        {
            Phase = 4, OwnerEpoch = 1, Ordinal = 7, Progress = 8, Enumerator = 9,
            Source = 10, Clip = 11, ChildSequence = 12
        };
        var completed = new NativePlaybackStockSourceHub.InitializationInformation
        {
            Phase = 4, OwnerEpoch = 1, Ordinal = 7, Progress = 8, Enumerator = 9, Source = 10, Clip = 11,
            ChildSequence = 12, Receipt = 15, YieldSequence = 16, FinalSequence = 17, ChildToken = 18
        };
        Check(MatchesCompletion(true, new(8), new(11), actual, completed), "The same completed initializer was declined.");
        Check(!MatchesCompletion(false, new(8), new(11), actual, completed)
            && !MatchesCompletion(true, new(6), new(11), actual, completed)
            && !MatchesCompletion(true, new(8), new(13), actual, completed),
            "A missing state-zero resource receipt, wrong Progress or a different independently expected clip was admitted.");
        foreach (var changed in new[]
        {
            completed with { OwnerEpoch = 2 }, completed with { Ordinal = 77 }, completed with { Enumerator = 0 },
            completed with { Source = 12 }, completed with { Clip = 6 }, completed with { ChildSequence = 0 },
            completed with { ChildToken = 0 }, completed with { Phase = 5 }, completed with { Receipt = 0 }
        })
            Check(!MatchesCompletion(true, new(8), new(11), actual, changed), "A different, incomplete or cancelled initializer was admitted.");
        Check(!MatchesCompletion(true, new(8), new(11), actual with { Reason = 5 }, completed),
            "An invalidated destination native registration was admitted.");
    }

    private static void FilePreparationHandoff()
    {
        using var fixture = new PreparationFiles();
        using (var request = fixture.Prepare(fixture.StockPath))
        {
            WaitForWorker(request);
            Check(request.TryTake(out var files), "The completed preparation did not yield its files.");
            using (files!)
            {
                files!.VerifyStockImage(fixture.StockPath, fixture.StockHash);
                files.VerifyHelpers();
                Check(files.GetTimeSha256 == PreparationFiles.Hash(fixture.GetTimePath)
                    && files.SourceSha256 == PreparationFiles.Hash(fixture.SourcePath),
                    "The completed file set did not retain both exact helper digests.");
                FilePreparationRefused<ObjectDisposedException>(() => request.TryTake(out _));
            }
        }

        using var main = new MainThreadDispatcher();
        using var host = new NativePlaybackStockRateHost(null!, main, new Logger(), new GameEventState(), null!, "unused");
        using var withdrawn = fixture.Prepare(fixture.StockPath);
        WaitForWorker(withdrawn);
        var pending = typeof(NativePlaybackStockRateHost).GetField("_filePreparation", BindingFlags.Instance | BindingFlags.NonPublic)!;
        pending.SetValue(host, withdrawn);
        Check(host.PlaybackPreparation == GameplayPlaybackPreparationStage.CheckingFiles
            && ReferenceEquals(pending.GetValue(host), withdrawn),
            "Reading loading progress consumed the file preparation before the host could use it.");
        host.PumpInstallationAndRetirement();

        Check(host.PlaybackPreparation == GameplayPlaybackPreparationStage.Pending
            && pending.GetValue(host) is null && !Field<bool>(host, "_installAttempted")
            && host.Stage == NativePlaybackStockHostStage.WaitingForInstallation,
            "Demand withdrawal retained prepared files or began a physical installation.");
        FilePreparationRefused<ObjectDisposedException>(() => withdrawn.TryTake(out _));
        Check(SpinWait.SpinUntil(fixture.CanWriteAll, TimeSpan.FromSeconds(10)),
            "Withdrawal did not close the worker's held files.");
    }

    private static void FilePreparationPathReplacement()
    {
        using var fixture = new PreparationFiles();
        string stockPath;
        try { stockPath = fixture.CreateLinkedStockPath(); }
        catch (Exception error) when (error is UnauthorizedAccessException
            || error is IOException && (error.HResult & 0xffff) == 1314)
        {
            Console.WriteLine("SKIP unavailable Windows symbolic-link privilege: " + error.Message);
            return;
        }

        using var request = fixture.Prepare(stockPath);
        WaitForWorker(request);
        // The first frame leaves a successful request pending. The next frame
        // reopens the same spelling after it resolves to another exact file.
        fixture.SwitchLinkedStockPath();
        Check(PreparationFiles.Hash(stockPath) == fixture.StockHash, "The replacement must have the same digest.");
        Check(request.TryTake(out var files), "The original held preparation did not reach the consumer.");
        using (files!)
            FilePreparationRefused<UnsupportedSignatureException>(() => files!.VerifyStockImage(stockPath, fixture.StockHash));
    }

    private static void WaitForWorker(NativePlaybackFilePreparation request)
    {
        var worker = Field<Task>(request, "_worker");
        Check(SpinWait.SpinUntil(() => worker.IsCompleted, TimeSpan.FromSeconds(10))
            && worker.IsCompletedSuccessfully, "The owned file-preparation worker did not complete successfully.");
    }

    private static void FilePreparationRefused<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected file preparation refusal: " + typeof(T).Name);
    }

    private sealed class PreparationFiles : IDisposable
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("riztoolbox-playback-preparation-").FullName;
        private string First => Path.Combine(_directory, "first");
        private string Second => Path.Combine(_directory, "second");
        private string LiveLink => Path.Combine(_directory, "live");
        private string NextLink => Path.Combine(_directory, "next");
        private string RetiredLink => Path.Combine(_directory, "retired");
        internal string StockPath => Path.Combine(First, "stock.bin");
        internal string GetTimePath => Path.Combine(_directory, "get-time.bin");
        internal string SourcePath => Path.Combine(_directory, "source.bin");
        internal string StockHash { get; }

        internal PreparationFiles()
        {
            Directory.CreateDirectory(First);
            File.WriteAllBytes(StockPath, new byte[] { 12, 23, 34, 45 });
            File.WriteAllBytes(GetTimePath, new byte[] { 7, 8, 9 });
            File.WriteAllBytes(SourcePath, new byte[] { 14, 15, 16 });
            StockHash = Hash(StockPath);
        }

        internal NativePlaybackFilePreparation Prepare(string stockPath) =>
            new(stockPath, StockHash, GetTimePath, SourcePath);

        internal string CreateLinkedStockPath()
        {
            Directory.CreateDirectory(Second);
            File.Copy(StockPath, Path.Combine(Second, "stock.bin"));
            Directory.CreateSymbolicLink(LiveLink, First);
            Directory.CreateSymbolicLink(NextLink, Second);
            return Path.Combine(LiveLink, "stock.bin");
        }

        internal void SwitchLinkedStockPath()
        {
            Directory.Move(LiveLink, RetiredLink);
            Directory.Move(NextLink, LiveLink);
        }

        internal bool CanWriteAll()
        {
            try
            {
                foreach (var path in new[] { StockPath, GetTimePath, SourcePath })
                    using (File.Open(path, FileMode.Open, FileAccess.Write, FileShare.None)) { }
                return true;
            }
            catch (IOException) { return false; }
        }

        internal static string Hash(string path) =>
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

        public void Dispose()
        {
            foreach (var link in new[] { LiveLink, NextLink, RetiredLink })
                if (Directory.Exists(link)) Directory.Delete(link);
            foreach (var file in new[] { StockPath, GetTimePath, SourcePath }) File.Delete(file);
            if (Directory.Exists(Second))
            {
                File.Delete(Path.Combine(Second, "stock.bin"));
                Directory.Delete(Second);
            }
            Directory.Delete(First);
            Directory.Delete(_directory);
        }
    }

    private sealed class PreparationLogger : ILogger
    {
        internal Exception? Error;
        internal List<string> Warnings { get; } = new();
        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (exception is not null) Error = exception;
            if (level == LogLevel.Warning) Warnings.Add(message);
        }
    }
}

sealed partial class FakeNative
{
    internal (IntPtr Receiver, IntPtr LevelClass, IntPtr InformationClass, IntPtr ProgressClass) CreateLevelStartEvidenceGraph()
    {
        var level = AddType("InLevel.LevelControl", 18, false, 8);
        var information = _boxedTypes[GameplayInformation];
        var receiver = Box(level, new byte[16]);
        GameplayField("start.info", level, "levelInformation", information, receiver, GameplayInformation);
        foreach (var target in new[] { receiver, GameplayInformation, GameplayProgress, GameplayController })
            System.Runtime.InteropServices.Marshal.WriteIntPtr(target, GameplayApi.ObjectClass(target));
        return (receiver, GameplayApi.ObjectClass(receiver), GameplayApi.ObjectClass(GameplayInformation), GameplayApi.ObjectClass(GameplayProgress));
    }
}
