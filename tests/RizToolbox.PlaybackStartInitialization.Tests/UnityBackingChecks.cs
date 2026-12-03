using System.Runtime.InteropServices;
using System.Text.Json;
using RizToolbox.Adapter;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

internal static partial class StartChecks
{
    private static RunModificationJournalSnapshot CheckUnityBackingSpeedJournal(ConstructorSdk sdk,
        IRunModificationService view, RunModificationJournalSnapshot before, IGameplayControlLease lease)
    {
        var after = Need(view.Read());
        Check(after.Counters == sdk.Journal.Counters && after.Counters.Recorded == before.Counters.Recorded + 1
            && !after.Truncated && after.Records.Count == before.Records.Count + 1
            && after.Records.Take(before.Records.Count).SequenceEqual(before.Records)
            && after.Records[^1] is { Outcome: RunModificationOutcome.Applied,
                Category: RunModificationCategory.GameplayControl, Source: "riz.gameplay.controls", Operation: "SetSpeed" }
            && after.Records[^1].Owner == Private<IPluginContext>(lease, "Context").PluginId
            && after.Records[^1].TargetId == "gameplay.controller/" + lease.ControllerGeneration,
            "A confirmed Unity-backed SDK speed did not append exactly one actual Applied journal record for its plugin/controller.");
        return after;
    }

    private static void CheckUnityBackingJournalUnchanged(ConstructorSdk sdk, IRunModificationService view,
        RunModificationJournalSnapshot before)
    {
        var after = Need(view.Read());
        Check(after.Counters == sdk.Journal.Counters && after.Counters == before.Counters
            && !after.Truncated && after.Records.SequenceEqual(before.Records),
            "A pre-commit refused Unity-backed write changed actual journal counters or appended an Applied/other record.");
    }

    // Public clock reads expose independent game/DSP/host observations. They
    // do not grant a native rate descriptor or revive a predecessor lease.
    private static void CheckUnityBackingWithdrawalViews(ConstructorContext native, ConstructorSdk sdk)
    {
        var providerSupported = sdk.Provider.Probe().Supported;
        var first = Need(sdk.ClockView.Read());
        var second = Need(sdk.OtherClock.Read());
        var identity = Private<GameplaySourceIdentity?>(sdk.Service, "_sourceIdentity");
        sdk.SampleControls();
        var state = Need(sdk.Controls.GetState());
        var speedSupported = state.Operations.Single(operation => operation.Action == GameplayControlAction.SetSpeed).Supported;
        var oldLease = sdk.Lease.Execute(sdk.Request(3));
        Console.WriteLine(JsonSerializer.Serialize(new { diagnostic = "withdrawn-native-authority-independent-clock-views",
            firstGeneration = first.ControllerGeneration, secondGeneration = second.ControllerGeneration,
            predecessorGeneration = sdk.Lease.ControllerGeneration,
            nativeDescriptor = identity?.NativeDescriptor is not null, providerSupported, speedSupported,
            oldLeaseSucceeded = oldLease.Success, oldLeaseError = oldLease.Error?.Code.ToString(),
            actualNativePolicyActive = native.Group.GetTimeLease.ReadCurrent().Active }));
        // Losing only optional native availability expires control ownership;
        // the shared independent graph may keep its controller generation.
        Check(first.ControllerGeneration == second.ControllerGeneration
            && first.ControllerGeneration >= sdk.Lease.ControllerGeneration
            && first.AudioDspTime.Available && second.AudioDspTime.Available
            && first.HostMonotonicTime.Available && second.HostMonotonicTime.Available
            && identity is { NativeDescriptor: null } && !providerSupported && !speedSupported
            && !oldLease.Success && oldLease.Error?.Code == ErrorCode.TargetExpired
            && !native.Group.GetTimeLease.ReadCurrent().Active,
            "An independent public clock view revived the retired native descriptor, rate operation, policy or predecessor lease.");
    }

    private static int RunUnityBacking(string[] arguments, string mode)
    {
        try
        {
            Check(arguments.Length == 5 && Hash(arguments[1]) == PlaybackSourceGroupTargets.UnityBackingFixtureSha256
                && mode is "unity-backing-sdk-stable" or "unity-backing-source-recover" or "unity-backing-clip-recover"
                    or "unity-backing-source-id-recover" or "unity-backing-clip-id-recover"
                    or "unity-backing-successor-negative-dispatch"
                    or "unity-backing-destination-start-watch" or "unity-backing-destination-start-unavailable"
                    or "unity-backing-destination-initializer-unavailable" or "unity-backing-destination-initializer-dirty"
                    or "unity-backing-destination-initializer-complete" or "unity-backing-late-destination-initializer-unavailable"
                    or "unity-backing-late-destination-initializer-complete"
                    or "unity-backing-exhausted-destination" or "unity-backing-exhausted-destination-next-run",
                "Unity backing validation requires its separately frozen twenty-member owned image and exact mode.");
            using var native = new ConstructorContext(arguments);
            Check(native.Targets.HasUnityBacking && native.Targets.HasProgressResource && native.PhysicalMemberCount == 20,
                "The Unity-backed profile did not require the source/clip watch and complete physical source group.");
            if (mode is "unity-backing-exhausted-destination" or "unity-backing-exhausted-destination-next-run")
            {
                CheckExhaustedDestinationDoesNotRecapture(native, mode.EndsWith("next-run", StringComparison.Ordinal));
                Console.WriteLine(JsonSerializer.Serialize(new { mode, passed = true, checks = _checks, gameExecuted = false }));
                return 0;
            }
            if (mode == "unity-backing-late-destination-initializer-complete")
            {
                CheckLateDestinationInitializerComplete(native);
                Console.WriteLine(JsonSerializer.Serialize(new { mode, passed = true, checks = _checks, gameExecuted = false,
                    fixtureBuild = true, productionAdmission = false }));
                return 0;
            }
            if (mode == "unity-backing-late-destination-initializer-unavailable")
            {
                CheckLateDestinationInitializerUnavailable(native);
                Console.WriteLine(JsonSerializer.Serialize(new { mode, passed = true, checks = _checks, gameExecuted = false }));
                return 0;
            }
            if (mode == "unity-backing-destination-initializer-complete")
            {
                CheckDestinationInitializerComplete(native);
                Console.WriteLine(JsonSerializer.Serialize(new { mode, passed = true, checks = _checks, gameExecuted = false }));
                return 0;
            }
            if (mode is "unity-backing-destination-initializer-unavailable" or "unity-backing-destination-initializer-dirty")
            {
                CheckDestinationInitializerRefusal(native, unavailable: mode.EndsWith("unavailable", StringComparison.Ordinal));
                Console.WriteLine(JsonSerializer.Serialize(new { mode, passed = true, checks = _checks, gameExecuted = false }));
                return 0;
            }
            if (mode == "unity-backing-successor-negative-dispatch")
            {
                CheckUnmatchedSuccessorWithBlockedBacking(native);
                Console.WriteLine(JsonSerializer.Serialize(new { mode, passed = true, checks = _checks,
                    gameExecuted = false, productionAdmission = false }));
                return 0;
            }
            if (mode is "unity-backing-destination-start-watch" or "unity-backing-destination-start-unavailable")
            {
                CheckDestinationStartWatch(native, unavailable: mode.EndsWith("unavailable", StringComparison.Ordinal));
                Console.WriteLine(JsonSerializer.Serialize(new { mode, passed = true, checks = _checks, gameExecuted = false }));
                return 0;
            }
            long journalRecorded = 0; var journalApplied = 0;
            using (var sdk = new ConstructorSdk(native))
            {
                var journalView = Private<IPluginContext>(sdk.Lease, "Context")
                    .GetService<IRunModificationService>(RunModificationCapabilityIds.Read).Service;
                Check(journalView is not null, "The actual Unity-backed SDK plugin did not receive its formal read-only journal service.");
                var journal = Need(journalView!.Read());
                Check(journal.Counters == sdk.Journal.Counters && journal.Counters.Recorded == 0
                    && !journal.Truncated && journal.Records.Count == 0,
                    "The Unity-backed SDK journal did not start with its actual empty record baseline.");
                sdk.Speed(1.5);
                journal = CheckUnityBackingSpeedJournal(sdk, journalView, journal, sdk.Lease);
                Check(!sdk.Lease.Execute(sdk.Request(0)).Success,
                    "The formal Unity-backed SDK admitted an invalid zero playback-rate write.");
                CheckUnityBackingJournalUnchanged(sdk, journalView, journal);
                var oldRooted = Private<NativePlaybackStockRootedSource>(native.Router, "_source");
                var physical = (native.Group.Epoch, native.Group.GetTimeLease.EntryAddress,
                    native.Group.GetTimeLease.OriginalAddress, native.Group.SetPitchLease.EntryAddress);
                if (mode != "unity-backing-sdk-stable")
                {
                    var oldClock = native.Clock;
                    var oldPlayer = native.Api.GameplayPlayer;
                    var sourceBefore = native.Group.ReadSourceHealth();
                    using (var capture = sdk.Provider.Capture(native.Origin))
                    using (var prepared = DirectSdkPrepare(native, sdk))
                    {
                        // The prepared transaction owns the source's sole
                        // actual writer. Inspect that same reservation rather
                        // than creating a conflicting second prepared writer.
                        var writer = Private<NativePlaybackStockRootedSource.PitchWrite>(oldRooted, "_pitchWriter");
                        var nativeReads = native.ClockReads;
                        var originalCalls = native.Api.UnityGetTimeOriginalCalls;
                        var expectedOriginal = (float)BitConverter.Int64BitsToDouble(
                            Marshal.ReadInt64(native.Api.GameplaySource, native.SourceField(24)));
                        var clip = mode is "unity-backing-clip-recover" or "unity-backing-clip-id-recover";
                        var idOnly = mode is "unity-backing-source-id-recover" or "unity-backing-clip-id-recover";
                        var wrapper = clip ? native.Api.GameplayClip : native.Api.GameplaySource;
                        var backingBefore = Marshal.ReadIntPtr(wrapper, 16);
                        var idBefore = Marshal.ReadInt32(backingBefore, 8); // Exact owned fixture's initialized ID offset.
                        Check(clip ? native.Api.MutateUnityClip(idOnly ? 4u : 2u, -442)
                            : native.Api.MutateUnitySource(idOnly ? 4u : 2u, 441),
                            "The owned fixture did not change its actual independent native backing identity.");
                        var backingAfter = Marshal.ReadIntPtr(wrapper, 16);
                        Check(backingAfter != IntPtr.Zero && (idOnly ? backingAfter == backingBefore : backingAfter != backingBefore)
                            && Marshal.ReadInt32(backingAfter, 8) == (clip ? -442 : 441)
                            && Marshal.ReadInt32(backingAfter, 8) != idBefore,
                            "The owned mutation did not preserve/change the actual pointer and native ID as required by this mode.");
                        // Deliberately no Pump, readback, provider probe or source
                        // observation occurs between mutation and real detoured GetTime.
                        var result = native.Time(oldPlayer, native.Targets.GetTime.MethodInfo);
                        Check(result == expectedOriginal && native.Api.UnityGetTimeOriginalCalls == originalCalls + 1
                            && native.Api.UnityLastGetTimeMethod == native.Targets.GetTime.MethodInfo
                            && native.ClockReads == nativeReads && !native.Group.GetTimeLease.ReadCurrent().Active,
                            "GetTime used the retired Clock or lost its exact once-only original before the owner pump.");
                        var changed = native.Group.ReadSourceHealth();
                        Check(changed is { Known: true, Unknown: false, InFlight: 0 }
                            && changed.SourceSequence == sourceBefore.SourceSequence + 1
                            && changed.WriterSequence == sourceBefore.WriterSequence
                            && native.Group.PollOperationNativeFaults() is null,
                            "A normal Unity lifetime boundary poisoned its physical owner or failed to advance source continuity once.");
                        Refuse(capture.VerifyAuthority, "An old provider capture survived a changed Unity backing.");
                        Refuse(writer.VerifyCurrent, "An old pitch reservation survived a changed Unity backing.");
                        Refuse(prepared.Commit, "An old prepared SDK transaction wrote into the replacement Unity object.");
                        CheckUnityBackingWithdrawalViews(native, sdk);
                        CheckUnityBackingJournalUnchanged(sdk, journalView, journal);
                    }

                    var start = native.Targets.ProgressStartMoveNext;
                    var enumerator = Export<CreateStart>(native.Module, "StockFixtureCreateStart")(
                        native.Api.GameplayProgress, native.Api.GameplayClip);
                    native.Api.RegisterUnityEnumerator(enumerator);
                    var invoke = Export<InvokeStart>(native.Module, "StockFixtureInvokeStart");
                    uint Start()
                    {
                        Check(invoke(start.Address, enumerator, start.MethodInfo, out var raw, out var code) == 1 && code == 0,
                            "Actual Start failed while recovering a recognized backing boundary: " + native.Router.LastFailure);
                        return raw;
                    }
                    Check(Start() == 1 && native.Router.InitializationPending
                        && native.Group.ReadInitialization() is { Phase: 2, Blocked: 1 },
                        "The real initializer did not retain its yield and fresh-source block.");
                    Check(!native.Router.TryCompleteInitialization(), "A yielding initializer reopened a retired backing identity.");
                    Check(Start() == 0 && native.Group.ReadInitialization() is { Phase: 4, Blocked: 1 },
                        "The actual final Start did not produce its complete initialization occurrence.");
                    native.Api.AdoptUnityInitializedPlayer();
                    Check(native.Api.GameplayPlayer != oldPlayer && native.Router.TryCompleteInitialization()
                        && native.Group.ReadInitialization() is { Phase: 7, Blocked: 0 }
                        && !native.Group.GetTimeLease.ReadCurrent().Active,
                        "A fresh initialized source could not replace its retired backing watch in a dormant state: " + native.Router.LastFailure);
                    Refuse(() => native.Router.PreparePausedClock(), "Source-open was incorrectly treated as an actual stock Pause.");
                    native.Arm();
                    Check(!ReferenceEquals(native.Clock, oldClock) && native.Clock.Capture().Binding.RunId == oldClock.Capture().Binding.RunId
                        && native.Clock.Capture().Binding.SourceGeneration > oldClock.Capture().Binding.SourceGeneration
                        && sdk.Provider.Probe().Supported && sdk.Module.Tick().Ready,
                        "The later actual Pause did not establish the unique successor Clock for the existing formal provider.");
                    using var lease = Need(sdk.Controls.Acquire(true));
                    var request = new GameplayControlRequest(GameplayControlAction.SetSpeed, lease.ControllerGeneration,
                        lease.ObservedRunId, 2, GameplayControlValueUnit.PlaybackRateMultiplier);
                    Check(lease.ControllerGeneration > sdk.Lease.ControllerGeneration && !sdk.Lease.Execute(sdk.Request(3)).Success
                        && !sdk.Other.Acquire(true).Success,
                        "The old plugin control lease survived source recapture or exclusive ownership was lost.");
                    CheckUnityBackingJournalUnchanged(sdk, journalView, journal);
                    var callsBefore = Marshal.ReadInt32(native.Api.GameplaySource, native.SourceField(20));
                    var speed = Need(lease.Execute(request));
                    Check(speed.Modification.TransactionState == GameplayControlTransactionState.Confirmed
                        && speed.Modification.ConfirmedValue == 2 && native.Clock.Capture().Rate == 2
                        && BitConverter.Int32BitsToSingle(Marshal.ReadInt32(native.Api.GameplaySource, native.SourceField(16))) == 2
                        && Marshal.ReadInt32(native.Api.GameplaySource, native.SourceField(20)) == callsBefore + 1
                        && sdk.ClockView.Read().Success && sdk.OtherClock.Read().Success,
                        "The original dual-plugin SDK did not resume an actual once-only pitch write and successor Clock after recapture.");
                    journal = CheckUnityBackingSpeedJournal(sdk, journalView, journal, lease);
                }
                Check(physical == (native.Group.Epoch, native.Group.GetTimeLease.EntryAddress,
                        native.Group.GetTimeLease.OriginalAddress, native.Group.SetPitchLease.EntryAddress)
                    && native.Broker.ReadActualPlaybackDobbyCallCounts() == (20, 20)
                    && native.Group.ReadActivity() is { Known: true, InFlight: 0 } && native.CallbackFailure is null,
                    "Unity backing recapture replaced physical hooks, retained a borrow, or lost known responsibility.");
                CheckUnityBackingJournalUnchanged(sdk, journalView, journal);
                journalRecorded = sdk.Journal.Counters.Recorded;
                journalApplied = journal.Records.Count(record => record.Outcome == RunModificationOutcome.Applied);
            }
            native.Router.PumpCompleted(); native.Group.PumpCompleted();
            Check(native.Router.RootsReleased && native.Api.ActiveRoots == 0 && native.Observations.All(value => value.IsReleased),
                "Known Unity backing lifecycle did not release its actual roots and physical observation duties.");
            Console.WriteLine(JsonSerializer.Serialize(new { mode, passed = true, checks = _checks,
                actualPrepare = 20, actualCommit = 20, actualDetouredGetTime = true, actualNativeBackingRead = true,
                ownerPumpBeforeRevocation = false, sdkExecuted = true, recoveredAfterActualStart = mode != "unity-backing-sdk-stable",
                samePointerIdChanged = mode is "unity-backing-source-id-recover" or "unity-backing-clip-id-recover",
                journalRecorded, journalApplied,
                retainedRoots = native.Api.ActiveRoots, gameExecuted = false, installed = false,
                productionAdmission = false, fullGenerationCompleted = false }));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Console.WriteLine(JsonSerializer.Serialize(new { mode, passed = false, checks = _checks, failure = error.ToString() }));
            return 1;
        }
    }

    private static void CheckUnmatchedSuccessorWithBlockedBacking(ConstructorContext native)
    {
        native.Arm();
        native.State.Scene("Menu");
        native.State.Scene("Level");
        native.State.SetAvailability(scenes: true, runs: true, pause: true);
        // Reissue the observed run while the fixture keeps the same physical
        // Progress watch, so an actual late Start can target that Progress.
        native.State.Controller(native.Binding.Information, false, false, null, native.Api.GameplayPause.ToInt64());
        native.State.Controller(native.Binding.Information, true, false, "negative-successor",
            native.Binding.Controller);
        native.Session.Withdraw("The fixture predecessor ended.");
        var successor = native.State.CaptureCurrentPlaybackRun();
        Check(native.Session.IsWithdrawn && native.Session.SupportsObservedSuccessors
            && successor.RunId != native.Binding.RunId
            && Private<GameEventState.PlaybackRunAssociation>(native.Router, "_run").WithdrawalReason is not null,
            "The fixture did not retain its armed, withdrawn predecessor.");
        Check(!native.Router.CannotDispatchUnmatchedObservedSuccessor(successor),
            "An open ordinary gate incorrectly took the negative path.");

        Check(native.Api.MutateUnitySource(2, 441), "The source backing did not change.");
        Check(native.Group.HasKnownFreshBlockForDispatch(), "The changed backing did not close the exact native Fresh gate.");
        var before = native.Group.ReadOperationDiagnostics();
        var roots = native.Api.ActiveRoots;
        Check(native.Router.CannotDispatchUnmatchedObservedSuccessor(successor)
            && native.Router.CannotDispatchUnmatchedObservedSuccessor(successor),
            "An unmatched Start and a known backing block did not defer the successor.");
        var after = native.Group.ReadOperationDiagnostics();
        Check(after.FullAudits == before.FullAudits && after.FullImageAudits == before.FullImageAudits
            && native.Api.ActiveRoots == roots && !native.Router.InitializationPending,
            "Negative dispatch audited or retained a candidate or roots.");

        var start = native.Targets.ProgressStartMoveNext;
        var enumerator = Export<CreateStart>(native.Module, "StockFixtureCreateStart")(
            native.Api.GameplayProgress, native.Api.GameplayClip);
        native.Api.RegisterUnityEnumerator(enumerator);
        var invoke = Export<InvokeStart>(native.Module, "StockFixtureInvokeStart");
        Check(invoke(start.Address, enumerator, start.MethodInfo, out var raw, out var code) == 1
            && code == 0 && raw == 1 && native.Group.ReadInitialization() is { Phase: 2, Blocked: 1 },
            "The real matching Start did not yield.");
        Check(!native.Router.CannotDispatchUnmatchedObservedSuccessor(successor),
            "A matching Start failed to wake the original full path.");
    }

    private static void CheckDestinationStartWatch(ConstructorContext native, bool unavailable)
    {
        var api = native.Api.GameplayApi;
        var baseRoots = native.Api.ActiveRoots;
        var enumerator = Export<CreateStart>(native.Module, "StockFixtureCreateStart")(
            native.Api.GameplayProgress, native.Api.GameplayClip);
        native.Api.RegisterUnityEnumerator(enumerator);
        using var progress = api.Root(native.Api.GameplayProgress);
        using var pinned = api.Root(enumerator);
        if (!unavailable)
        {
            Check(native.Group.TryArmDestinationStartWatch(api, progress, null, out var unpinned, out _)
                && unpinned?.Read() is { Count: 0, EnumeratorPinned: 0, Enumerator: 0 }
                && native.Api.ActiveRoots == baseRoots + 3 && unpinned.TryDisarm()
                && native.Api.ActiveRoots == baseRoots + 2, "Address-only arming retained an enumerator or leaked its Progress root.");
        }
        var armed = native.Group.TryArmDestinationStartWatch(api, progress, pinned, out var watch, out var reason);
        if (unavailable)
        {
            Check(!armed && watch is null && !string.IsNullOrWhiteSpace(reason)
                && !native.Group.HasRetainedDestinationStartWatch && native.Api.ActiveRoots == baseRoots + 2,
                "The older helper changed playback or retained roots for an unavailable passive watch.");
            native.Arm();
            return;
        }
        Check(armed && watch is not null && reason is null && native.Api.ActiveRoots == baseRoots + 4,
            "The passive watch did not retain its two independently rooted receivers: " + reason);
        Check(!native.Group.TryArmDestinationStartWatch(api, progress, pinned, out _, out _)
            && native.Api.ActiveRoots == baseRoots + 4, "A second watch occupied the bounded slot.");
        progress.Dispose();
        pinned.Dispose();
        Check(watch!.Read() is { Count: 0, EnumeratorPinned: 1 } && native.Api.ActiveRoots == baseRoots + 2,
            "Releasing the caller handles released the passive native watch's independent roots.");

        native.State.ControllerUnavailable(); // Leave physical Start running without a managed initializer candidate.
        var start = native.Targets.ProgressStartMoveNext;
        var invoke = Export<InvokeStart>(native.Module, "StockFixtureInvokeStart");
        Check(invoke(start.Address, enumerator, start.MethodInfo, out var raw, out var code) == 1 && code == 0 && raw == 1
            && watch.Read() is { Count: 1, First.State: 0, First.RawAl: 1 },
            "The passive watch did not publish the actual state-0 yield.");
        bool refusedInFlight = false;
        var boundaryFailure = false;
        Boundary boundary = (_, at) =>
        {
            if (at != 1) return;
            try
            {
                var pending = watch.Read();
                refusedInFlight = pending is { Count: 2, Second.Outcome: NativePlaybackStockSourceHub.DestinationStartOutcome.Pending }
                    && !watch.TryDisarm();
                native.Group.PumpCompleted();
                boundaryFailure = !native.Group.HasRetainedDestinationStartWatch;
            }
            catch (Exception) { boundaryFailure = true; }
        };
        var setBoundary = Export<SetBoundary>(native.Module, "StockFixtureSetStartBoundary");
        setBoundary(boundary);
        try
        {
            Check(invoke(start.Address, enumerator, start.MethodInfo, out raw, out code) == 1 && code == 0 && raw == 0
                && refusedInFlight && !boundaryFailure, "Disarm released the native borrow before the physical exit.");
        }
        finally { setBoundary(null!); GC.KeepAlive(boundary); }

        // The callback may pump the same owner immediately after physical
        // exit. Either way, no extra caller-side disarm should be required.
        native.Group.PumpCompleted();
        Check(!native.Group.HasRetainedDestinationStartWatch && watch.TryDisarm()
            && native.Api.ActiveRoots == baseRoots, "The owner pump did not retry the disarm and release both watch roots.");
    }

    private static void CheckDestinationInitializerComplete(ConstructorContext native)
    {
        native.Arm();
        var api = native.Api.GameplayApi;
        var progressAddress = native.Api.CreateUnityDestinationProgress();
        var roots = native.Api.ActiveRoots;
        using var progress = api.Root(progressAddress);
        using var resource = api.Root(native.Api.ProgressResourceB);
        using var clip = api.Root(native.Api.ProgressResourceClipB);
        Check(native.Group.TryBindDestinationInitializer(api, progress, resource, clip, out var registration, out var reason)
            && registration is not null && reason is null && native.Group.HasRetainedDestinationInitializer
            && native.Api.ActiveRoots == roots + 7, "The exact independent destination was refused: " + reason);
        var destination = registration!;
        var enumerator = Export<CreateStart>(native.Module, "StockFixtureCreateStart")(progressAddress, clip.Target);
        native.Api.RegisterUnityEnumerator(enumerator, progressAddress);
        progress.Dispose(); resource.Dispose(); clip.Dispose();
        Check(destination.Read() is { Phase: 0, Reason: 0 } && native.Api.ActiveRoots == roots + 4,
            "The native destination did not own four independent roots before Start.");
        var starts = 0;
        var clips = 0;
        var bound = false;
        native.TryHandleBefore = observation =>
        {
            try
            {
                if (!destination.OwnsInitializerBefore(observation)) return false;
                if (observation.Role == NativePlaybackSourceRole.ProgressStartMoveNext && ++starts == 1)
                    bound = destination.TryBindResourceBefore(observation);
                if (observation.Role == NativePlaybackSourceRole.SetClip) ++clips;
                observation.Dispose();
                return true;
            }
            catch (Exception error) { native.CallbackFailure = error.ToString(); return false; }
        };
        var invoke = Export<InvokeStart>(native.Module, "StockFixtureInvokeStart");
        var start = native.Targets.ProgressStartMoveNext;
        Check(invoke(start.Address, enumerator, start.MethodInfo, out var raw, out var code) == 1 && code == 0 && raw == 1
            && bound && starts == 1 && destination.Read() is { Phase: 2, Reason: 0 },
            "The native destination did not bind and yield its exact state-0 original: " + native.CallbackFailure);
        Check(invoke(start.Address, enumerator, start.MethodInfo, out raw, out code) == 1 && code == 0 && raw == 0
            && starts == 2 && clips == 1 && destination.Read() is { Phase: 4, Reason: 0, ChildSequence: > 0 },
            "The native destination did not complete the exact state-1 and SetClip originals: " + native.CallbackFailure);
        native.Api.TrackUnityDestinationPlayer(progressAddress);
        destination.VerifyCurrent();
        Check(destination.TryRetire() && !native.Group.HasRetainedDestinationInitializer
            && native.Api.ActiveRoots == roots, "The exact retired destination failed to release its independent roots.");
    }

    private static void CheckDestinationInitializerRefusal(ConstructorContext native, bool unavailable)
    {
        var api = native.Api.GameplayApi;
        native.Arm();
        using var progress = api.Root(native.Api.GameplayProgress);
        using var resource = api.Root(native.Api.ProgressResourceA);
        using var wrongResource = api.Root(native.Api.ProgressResourceB);
        using var clip = api.Root(native.Api.GameplayClip);
        var roots = native.Api.ActiveRoots;
        Check(!native.Group.TryBindDestinationInitializer(api, progress, resource, clip, out var registration, out var reason)
            && registration is null && reason is not null && !native.Group.HasRetainedDestinationInitializer
            && native.Api.ActiveRoots == roots,
            "A refused destination initializer retained roots or occupied its bounded slot.");
        Check(reason!.Contains(unavailable ? "no usable" : "refused initializer registration", StringComparison.Ordinal),
            "Destination initialization returned the wrong refusal for the installed helper.");
        if (!unavailable)
            Check(!native.Group.TryBindDestinationInitializer(api, progress, wrongResource, clip, out _, out _)
                && !native.Group.HasRetainedDestinationInitializer && native.Api.ActiveRoots == roots,
                "A mismatched resource or dirty owner retained destination roots.");
        Check(native.Group.GetTimeLease.ReadCurrent().Active && native.Session.Clock.Capture().Phase == NativePlaybackPhase.Paused,
            "A refused destination initializer changed the current Clock.");
    }

    private static void CheckLateDestinationInitializerUnavailable(ConstructorContext native)
    {
        var api = native.Api.GameplayApi;
        native.Arm();
        using var progress = api.Root(native.Api.GameplayProgress);
        using var resource = api.Root(native.Api.ProgressResourceA);
        using var standIn = api.Root(native.Api.ProgressResourceB);
        var roots = native.Api.ActiveRoots;
        Check(!native.Group.TryBindDestinationInitializer(api, progress, resource, null, out var registration,
                out var reason, rootedExpectedAsset: standIn)
            && registration is null && reason?.Contains("no usable late destination", StringComparison.Ordinal) == true
            && !native.Group.HasRetainedDestinationInitializer && native.Api.ActiveRoots == roots,
            "An early-compatible helper without the late ABI must refuse before touching the proposed loading asset.");
        Check(native.Group.GetTimeLease.ReadCurrent().Active && native.Session.Clock.Capture().Phase == NativePlaybackPhase.Paused,
            "Missing late exports changed the armed predecessor Clock.");
    }
}
