using RizToolbox.Sdk;

namespace HookMonitor;

public sealed class Plugin : RizMod
{
    private string? _run;
    private long _before, _after, _paired, _lastInvocation;
    private readonly HashSet<long> _pending = new();

    public override void OnEnable(ModContext context)
    {
        var hooks = context.Hooks;
        // Late activation does not replay RunStarted. Seed the owner from the
        // current run without manufacturing a start or claiming earlier calls.
        var runs = context.LiveRun;
        var initial = runs.GetSnapshot();
        _run = initial.Success ? initial.Value?.RunId : null;
        Observe(GameHookPoints.Judge, HookPhase.Before, x =>
        {
            if (_run is null) return;
            _before++;
            // Bound incomplete calls if a native callback does not return.
            if (_pending.Count < 256) _pending.Add(x.Invocation);
        });
        Observe(GameHookPoints.Judge, HookPhase.After, x =>
        {
            if (_run is null) return;
            _after++;
            var id = x.Invocation;
            if (_pending.Remove(id))
            {
                _paired++;
                if (_lastInvocation == 0) context.Log.Log(LogLevel.Info, $"First paired GetJudge return {id}.");
                _lastInvocation = id;
            }
        });
        // These methods are independent. A missing method on a new build
        // must not turn off tracing of the remaining controls or judgements.
        WatchReturn(GameHookPoints.Pause, "Pause");
        WatchReturn(GameHookPoints.Resume, "Resume");
        WatchReturn(GameHookPoints.Retry, "Retry");
        WatchReturn(GameHookPoints.Back, "PauseUIControl.Back");
        WatchReturn(GameHookPoints.Skip, "Skip");
        void WatchReturn(HookPoint<ControllerHookObservation> point, string method)
            => Observe(point, HookPhase.After, x =>
                context.Log.Log(LogLevel.Info, $"Original {method} returned, call {x.Invocation}."));
        context.Events.Subscribe<RunStarted>(start =>
        {
            if (start.RunId == _run) return;
            ResetCounts();
            _run = start.RunId;
        });
        context.Events.Subscribe<RunFinished>(end =>
        {
            if (!end.AssociatedWithObservedStart || _run is null || end.RunId != _run) return;
            context.Log.Log(LogLevel.Info, $"GetJudge {end.RunId}: {_before} before, {_after} after, {_paired} paired. Last invocation {_lastInvocation}.");
            ResetCounts();
        });

        void Observe<T>(HookPoint<T> point, HookPhase phase, Action<T> callback)
        {
            var result = hooks.Subscribe(point, phase, callback);
            // Subscriptions are automatically owned by this mod's activation.
            if (!result.Success)
                context.Log.Log(LogLevel.Warning, $"Cannot observe {point.Id} ({phase}): {result.Error?.Message}");
        }
    }
    public override void OnDisable() => ResetCounts();
    private void ResetCounts() { _run = null; _pending.Clear(); _before = _after = _paired = _lastInvocation = 0; }
}
