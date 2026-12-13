using RizToolbox.Core;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Runtime;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter;

internal sealed partial class GameEventObserver
{
    // Invalidate on each observer poll, even when the lifecycle revision did not change.
    // A scene-only consumer never traverses the controller or reads a UI object.
    private RunStatistics? _statistics;
    private string? _statisticsRun;
    private long _statisticsRevision;
    private bool _sampling;

    public OperationResult<GameStateSnapshot> GetSnapshot()
    {
        _main.VerifyAccess();
        if (_disposed) return OperationResult<GameStateSnapshot>.Fail(
            new(ErrorCode.TargetExpired, "Run observer was withdrawn."));
        var state = _state.Snapshot();
        if (!RunsAvailable || state.RunId is null || !_state.GameplayObservationBoundary().CurrentRun || _sampling)
            return OperationResult<GameStateSnapshot>.Ok(state);
        if (state.RunId != _statisticsRun || _statisticsRevision != state.Revision)
        {
            _sampling = true;
            try
            {
                _statisticsRun = state.RunId;
                _statisticsRevision = state.Revision;
                _statistics = null;
                using var controller = AcquireObservedGameplayController();
                if (controller is not null && _informationRoot is not null)
                    _statistics = ReadStatistics(_api, controller, _informationRoot);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A stripped field or a disappearing UI cannot withdraw lifecycle events.
                _statistics = null;
                if (!_reportedStatisticsError)
                {
                    _reportedStatisticsError = true;
                    _log.TryLog(LogLevel.Warning, "Live run counters unavailable.", ex);
                }
            }
            finally { _sampling = false; }
        }
        if (_disposed || _state.Revision != state.Revision || _state.RunId != state.RunId)
            return OperationResult<GameStateSnapshot>.Fail(new(ErrorCode.TargetExpired, "Observed run changed during sample."));
        return OperationResult<GameStateSnapshot>.Ok(state with { Live = _statistics });
    }
    private bool _reportedStatisticsError;

    internal static RunStatistics? ReadStatistics(NativeRuntime api, NativeRuntime.RootHandle owner, NativeRuntime.RootHandle info)
    {
        var controller = owner.Target;
        bool Current() => controller != IntPtr.Zero && controller == owner.Target && info.Target != IntPtr.Zero &&
            api.Read<IntPtr>(controller, "LevelInformation") == info.Target &&
            !api.Read<bool>(info.Target, "levelOver") &&
            api.Unbox<bool>(api.Call(controller, "get_isActiveAndEnabled"));
        if (!Current()) return null;
        int Counter(string field)
        {
            int n = api.Read<int>(controller, field);
            return n >= 0 ? n : throw new InvalidDataException("Negative run counter: " + field);
        }
        var sample = new RunStatistics(Counter("_nowCombo"), Counter("_maxCombo"), Counter("_perfect"),
            Counter("_maxPerfect"), Counter("_bad"), Counter("_miss"), Counter("_comboScore"),
            Counter("_maxScore"), api.Read<float>(controller, "_nowPercent"), api.Read<float>(controller, "_life"),
            api.Read<float>(info.Target, "nowTime"), api.Read<bool>(info.Target, "inChallengeTime"))
        {
            LeftDisplay = Display(false), RightDisplay = Display(true)
        };
        return float.IsFinite(sample.RawPercent) && float.IsFinite(sample.RawLife) && float.IsFinite(sample.ChartTime)
            && Current() ? sample : null;

        RunScoreDisplay? Display(bool right)
        {
            try
            {
                var mode = api.ReadScoreDisplayMode(owner, right);
                var label = api.Read<IntPtr>(controller, right ? "textValueRight" : "textValueLeft");
                if (label == IntPtr.Zero) return null;
                using var text = api.Root(label);
                if (!api.Unbox<bool>(api.Call(text.Target, "get_isActiveAndEnabled"))) return null;
                string content = api.Text(api.Call(text.Target, "get_text"));
                return content.Length is > 0 and <= 512 ? new(mode, content) : null;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
        }
    }
}
