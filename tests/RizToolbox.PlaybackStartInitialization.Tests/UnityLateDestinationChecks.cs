using System.Runtime.InteropServices;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

internal static partial class StartChecks
{
    private static void CheckExhaustedDestinationDoesNotRecapture(ConstructorContext native, bool nextRun)
    {
        native.Arm();
        var api = native.Api.GameplayApi;
        var (progress, _, asset) = native.Api.CreateUnityLateDestination(dynamicOriginalClip: false);
        var information = native.Api.PointUnityRunAtDestination(progress);
        using var root = api.Root(progress);
        var call = Export<InvokeStart>(native.Module, "StockFixtureInvokeStart");
        var create = Export<CreateStart>(native.Module, "StockFixtureCreateStart");
        var target = native.Targets.ProgressStartMoveNext;
        var clip = native.Api.ProgressResourceClipB;

        NativePlaybackStockClockRouter.DestinationInitialization Register()
        {
            var expected = NativePlaybackDestinationClip.Capture(api, root);
            var destination = native.Router.RegisterDestinationInitialization(native.Run, root, information.ToInt64(),
                expected, out var reason, () => true, _ => { });
            if (destination is null)
            {
                expected.Dispose();
                throw new InvalidOperationException("Destination registration was refused: " + reason);
            }
            return destination;
        }
        void Start(IntPtr enumerator, uint expectedReturn)
            => Check(call(target.Address, enumerator, target.MethodInfo, out var actualReturn, out var code) == 1
                && code == 0 && actualReturn == expectedReturn, "The real destination Start did not return its expected value.");

        FakeNative.PublishUnityLateClip(asset, clip);
        var destination = Register();
        var enumerator = create(progress, clip);
        native.Api.RegisterUnityEnumerator(enumerator, progress);
        Start(enumerator, 1);
        Start(enumerator, 0);
        native.Api.TrackUnityDestinationPlayer(progress);
        var complete = native.Group.ReadInitialization();
        Check(complete is { Phase: 4, Receipt: not 0 }, "The genuine destination did not reach phase four.");

        native.State.ControllerUnavailable();
        native.State.Controller(information.ToInt64(), true, false, "destination", native.Api.GameplayController.ToInt64());
        var observed = native.State.CaptureCurrentPlaybackRun();
        Check(destination.TryAssociate(observed), "The real destination could not associate with the observed run.");
        var pitch = native.Targets.PitchInstance;
        Check(native.Invoke(2, pitch.Address, native.Api.GameplaySource, BitConverter.SingleToUInt32Bits(1.25f),
            pitch.MethodInfo, out var writerError) == 1 && writerError == 0, "The actual writer did not return normally.");
        Check(native.Group.ReadInitialization() is { Phase: 4, Receipt: 0 }, "The actual writer did not invalidate the completed receipt.");
        static GameplayStateException ReadRefusal(Action attempt)
        {
            try { attempt(); }
            catch (GameplayStateException error) when (error.Code == ErrorCode.OperationUnsupported) { return error; }
            throw new InvalidOperationException("The exhausted destination unexpectedly admitted playback.");
        }
        var original = ReadRefusal(() => native.Router.GetOrPrepareObservedSession(observed, null, out _));
        Check(original.Message.Contains("(writer-fence)", StringComparison.Ordinal),
            "The first native refusal was not the actual writer fence: " + original.Message);
        var before = native.Group.ReadOperationDiagnostics();
        var afterRetirement = before;
        using (var host = new NativePlaybackStockRateHost(api, native.Main, native.Log, native.State, null!, "owned"))
        {
            // Borrow the real fixture's route for host maintenance only.
            SetDeferredHostField(host, "_group", native.Group);
            SetDeferredHostField(host, "_route", native.Router);
            SetDeferredHostField(host, "_profilesAttached", true);
            SetDeferredHostField(host, "<Stage>k__BackingField", NativePlaybackStockHostStage.TransitionUnavailable);
            try
            {
                for (var retry = 0; retry < 3; ++retry)
                {
                    SetDeferredHostField(host, "_nextProgressPump", 0L);
                    host.PumpCompleted();
                    Check(host.Stage == NativePlaybackStockHostStage.TransitionUnavailable && host.Detail == original.Message,
                        "The maintenance pump replaced the first refusal or stopped optional support.");
                    var beforeDispatch = native.Group.ReadOperationDiagnostics();
                    var repeat = ReadRefusal(() => native.Router.GetOrPrepareObservedSession(observed, null, out _));
                    var afterDispatch = native.Group.ReadOperationDiagnostics();
                    Check(repeat.Message == original.Message && afterDispatch == beforeDispatch,
                        "A direct route retry repeated an audit or replaced the first refusal.");
                    if (retry == 0) afterRetirement = afterDispatch;
                }
            }
            finally
            {
                SetDeferredHostField<PlaybackSourceGroupLease?>(host, "_group", null);
                SetDeferredHostField<NativePlaybackStockClockRouter?>(host, "_route", null);
            }
        }
        var after = native.Group.ReadOperationDiagnostics();
        Check(after.FullAudits == before.FullAudits && native.Group.IsActive && native.Group.ReadActivity().Known,
            $"The same exhausted Start repeated capture or stopped the physical group. "
            + $"Group audits={after.FullAudits - before.FullAudits}, image audits after retirement={after.FullImageAudits - afterRetirement.FullImageAudits}.");
        Console.WriteLine($"Exhausted destination maintenance: group audits={after.FullAudits - before.FullAudits}, "
            + $"image audits after retirement={after.FullImageAudits - afterRetirement.FullImageAudits}.");
        Check(!native.Group.HasRetainedDestinationInitializer && native.Group.ReadInitialization() is { Phase: 5 },
            "Maintenance did not retire the refused destination's exact watch and resource.");
        if (nextRun)
        {
            native.State.Scene("Menu");
            native.State.Scene("Level");
            native.State.SetAvailability(scenes: true, runs: true, pause: true);
            var nextProgress = native.Api.CreateUnityDestinationProgress();
            var nextInformation = native.Api.PointUnityRunAtDestination(nextProgress);
            native.State.Controller(nextInformation.ToInt64(), true, false, "next", native.Api.GameplayController.ToInt64());
            var next = native.State.CaptureCurrentPlaybackRun();
            Check(next.RunId != observed.RunId && native.Router.ExhaustedDestinationStartReason(next) is null,
                "A new observed run inherited the exhausted Start refusal.");
            var dispatch = string.Empty;
            var newRefusal = ReadRefusal(() => native.Router.GetOrPrepareObservedSession(next, null, out dispatch));
            Check(dispatch == "ordinary-admission-closed" && newRefusal.Message == NativePlaybackStockClockRouter.MissingObservedStartReason,
                "The next real run did not take the normal dispatch path for its own absent Start.");
            return;
        }

        var secondDestination = Register();
        Check(secondDestination.TryAssociate(observed), "A newly registered destination could not associate with the same run.");
        var secondEnumerator = create(progress, clip);
        native.Api.RegisterUnityEnumerator(secondEnumerator, progress);
        Check(native.Router.ExhaustedDestinationStartReason(observed) == original.Message,
            "Registering a watch alone cleared the previously exhausted Start.");
        Start(secondEnumerator, 1);
        var newer = native.Group.ReadInitialization();
        Check(newer.Phase == 2 && newer.Ordinal > complete.Ordinal
            && native.Router.ExhaustedDestinationStartReason(observed) is null,
            "A genuinely new native Start failed to wake the same observed run.");
        Check(native.Router.GetOrPrepareObservedSession(observed, null, out _) is null,
            "The new observed Start must dispatch but remain pending before its final return.");
        Start(secondEnumerator, 0);
        native.Api.TrackUnityDestinationPlayer(progress);
        Check(native.Group.ReadInitialization() is { Phase: 4, Receipt: not 0 },
            "The newly dispatched actual Start did not independently complete.");
    }

    private static void CheckLateDestinationInitializerComplete(ConstructorContext native)
    {
        native.Arm();
        var api = native.Api.GameplayApi;
        var roots = native.Api.ActiveRoots;
        var (progressAddress, wrapper, asset) = native.Api.CreateUnityLateDestination();
        var source = Marshal.ReadIntPtr(progressAddress, 0x28);
        using var progress = api.Root(progressAddress);
        using var expected = NativePlaybackDestinationClip.Capture(api, progress, allowLoadingObject: true);
        Check(expected.IsAwaitingClip && expected.Resource.Target == wrapper && expected.Asset.Target == asset,
            "The pending destination must own the actual wrapper and asset before a clip is published.");
        Check(native.Group.TryBindDestinationInitializer(api, progress, expected.Resource, null, out var registration,
                out var reason, rootedExpectedAsset: expected.Asset)
            && registration is { IsLate: true } && native.Api.ActiveRoots == roots + 8, "Late destination registration failed: " + reason);
        var destination = registration!;
        try
        {
            var clip = native.Api.ProgressResourceClipB;
            var enumerator = Export<CreateStart>(native.Module, "StockFixtureCreateStart")(progressAddress, IntPtr.Zero);
            native.Api.RegisterUnityEnumerator(enumerator, progressAddress);
            var invoke = Export<InvokeStart>(native.Module, "StockFixtureInvokeStart");
            var start = native.Targets.ProgressStartMoveNext;
            var starts = 0;
            var captures = 0;
            var children = 0;
            var ticketBound = false;
            var clipBound = false;
            native.TryHandleBefore = observation =>
            {
                try
                {
                    if (!destination.OwnsInitializerBefore(observation)) return false;
                    if (observation.Role == NativePlaybackSourceRole.ProgressStartMoveNext)
                    {
                        ++starts;
                        if (starts == 1)
                        {
                            expected.VerifyResourceCurrent();
                            ticketBound = destination.TryBindResourceBefore(observation);
                        }
                        else if (destination.NeedsLateClipBefore(observation))
                        {
                            clipBound = destination.TryBindLateClipBefore(observation, () =>
                            {
                                ++captures;
                                expected.CapturePublishedClip();
                                Check(expected.Clip.Target == clip && Marshal.ReadIntPtr(source, 0x30) == IntPtr.Zero,
                                    "Expected clip capture must precede the original SetClip on this source.");
                                return expected.Clip;
                            });
                        }
                    }
                    else if (observation.Role == NativePlaybackSourceRole.SetClip)
                    {
                        Check(clipBound && observation.ReferenceArgument == clip,
                            "The actual Setter child must consume the independently loaded expected clip.");
                        ++children;
                    }
                    observation.DisposeOperation();
                    return true;
                }
                catch (Exception error) { native.CallbackFailure = error.ToString(); return false; }
            };

            Check(invoke(start.Address, enumerator, start.MethodInfo, out var raw, out var code) == 1 && code == 0 && raw == 1
                && ticketBound && expected.IsAwaitingClip && captures == 0 && children == 0
                && destination.Read() is { Phase: 2, Reason: 0, Clip: 0 },
                "State zero must yield after binding its live resource ticket with no clip authority. " + native.CallbackFailure);
            FakeNative.PublishUnityLateClip(asset, clip);
            Check(invoke(start.Address, enumerator, start.MethodInfo, out raw, out code) == 1 && code == 0 && raw == 0
                && starts == 2 && captures == 1 && clipBound && children == 1 && Marshal.ReadIntPtr(source, 0x30) == clip,
                "State one must run the real SetClip and return normally. " + native.CallbackFailure + " " + destination.BindingFailure);
            native.Api.TrackUnityDestinationPlayer(progressAddress);
            var completed = native.Group.CaptureCompletedInitializer(api, progress).Read();
            Check(NativePlaybackStockClockRouter.DestinationInitialization.MatchesCompletion(ticketBound, progressAddress,
                clip, destination.Read(), completed), "The native completed receipt must carry the exact live child, destination, source, and clip.");
            expected.Dispose();
            progress.Dispose();
            Check(native.Api.HasRootFor(progressAddress) && native.Api.HasRootFor(source) && native.Api.HasRootFor(enumerator)
                && native.Api.HasRootFor(asset) && native.Api.HasRootFor(clip) && native.Api.HasRootFor(wrapper)
                && native.Api.AllGameplayReceiversRooted, "The native registration must independently hold and read every live owner.");
            destination.VerifyCurrent();
        }
        finally
        {
            Check(destination.TryRetire() && !native.Group.HasRetainedDestinationInitializer,
                "The exact late destination watch did not retire after both physical returns.");
        }
        Check(native.Api.ActiveRoots == roots, "Destination retirement must release all independently owned references.");
    }
}
