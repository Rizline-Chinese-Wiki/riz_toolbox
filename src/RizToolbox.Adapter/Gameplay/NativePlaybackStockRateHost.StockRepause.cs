using System.Buffers.Binary;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

internal sealed partial class NativePlaybackStockRateHost
{
    private void ObserveStockRepauseCall(NativePlaybackSourceCompletion completion)
    {
        var observation = completion.Observation;
        if (observation.Role != NativePlaybackSourceRole.ProgressPlay || observation.ArgBits != 0
            || !completion.Returned || completion.Abnormal || completion.Unknown || !_state.ObservesStockRepause
            || _group is not { IsActive: true, OwnedFixture: false } group || _stock is null) return;

        var callerRva = observation.Caller.ToInt64() - group.Module.ToInt64();
        var trigger = ClassifyStockRepauseCaller(callerRva);
        if (trigger is not null)
        {
            var call = IntPtr.Add(observation.Caller, -5);
            try
            {
                HookTargetValidation.VerifyExecutable(call, group.Module);
                HookTargetValidation.VerifyReadable(call, 5);
                var bytes = NativePlaybackExecutableSeal.RangeSeal.Read(call, 5);
                var progressPlayRva = _stock.ProgressPlay.Address.ToInt64() - group.Module.ToInt64();
                if (!IsStockRepauseCall(_stock.ImageSha256, callerRva, progressPlayRva, bytes)) trigger = null;
            }
            catch (UnsupportedSignatureException) { trigger = null; }
        }
        // Diagnostics only. The sampler must independently see the real UI
        // pause edge on this same progress object and lifecycle revision.
        _state.RecordStockRepauseCall(observation.Self.ToInt64(), trigger);
    }

    internal static StockRepauseTrigger? ClassifyStockRepauseCaller(long returnRva) => returnRva switch
    {
        0x3c2422 => StockRepauseTrigger.ApplicationUnfocused,
        0x3c4302 => StockRepauseTrigger.PauseActionReleased,
        0x3c46cf => StockRepauseTrigger.TouchSlide,
        _ => null
    };

    internal static bool IsStockRepauseCall(string fingerprint, long returnRva, long progressPlayRva, ReadOnlySpan<byte> bytes)
    {
        var expectedRva = PlaybackStockOccurrenceSites.ProgressPlayRvaForImage(fingerprint);
        return expectedRva != 0 && progressPlayRva == expectedRva && ClassifyStockRepauseCaller(returnRva) is not null
            && bytes.Length == 5 && bytes[0] == 0xe8
            && returnRva + BinaryPrimitives.ReadInt32LittleEndian(bytes[1..]) == progressPlayRva;
    }
}
