using System.Runtime.InteropServices;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime.Hooks;

internal static partial class StartChecks
{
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
