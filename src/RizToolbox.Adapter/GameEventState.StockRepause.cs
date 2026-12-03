using RizToolbox.Sdk;

namespace RizToolbox.Adapter;

internal sealed partial class GameEventState
{
    private long _stockResumeRevision;
    private (long Revision, long Progress, StockRepauseTrigger? Trigger)? _stockRepauseCall;

    internal bool ObservesStockRepause => _scene == "Level" && _scenesAvailable && _runsAvailable && _pauseAvailable
        && _openRun && !_over && _paused == false && Phase == RunLifecyclePhase.Playing
        && _stockResumeRevision != 0 && _stockResumeRevision == Revision;

    internal void RecordStockRepauseCall(long progress, StockRepauseTrigger? trigger)
    {
        Verify();
        if (!ObservesStockRepause || progress == 0) return;
        // A second source call before the matching UI sample makes this edge
        // ambiguous. Keep the exact revision marker but withhold attribution.
        _stockRepauseCall = (Revision, progress, _stockRepauseCall?.Revision == Revision ? null : trigger);
    }

    private string? ReadStockRepauseTrigger(bool? paused, long progress)
    {
        var call = _stockRepauseCall;
        _stockRepauseCall = null;
        if (paused != true || !ObservesStockRepause || progress == 0
            || call is not { } actual || actual.Revision != Revision || actual.Progress != progress) return null;
        return actual.Trigger switch
        {
            StockRepauseTrigger.ApplicationUnfocused => "NormalModeInLevelController.Update's Application.isFocused=false branch (RVA 0x3c2422)",
            StockRepauseTrigger.PauseActionReleased => "PauseUIControl.Update's released Pause action (RVA 0x3c4302)",
            StockRepauseTrigger.TouchSlide => "PauseUIControl.Update's touch slide (RVA 0x3c46cf)",
            _ => null
        };
    }
}

internal enum StockRepauseTrigger { ApplicationUnfocused, PauseActionReleased, TouchSlide }
