using RizToolbox.Sdk;

namespace HookMonitor;

public sealed class Plugin : IRizPlugin
{
    public PluginManifest Manifest => new("sample.hook-monitor", new(0, 1, 0), new(1, 8, 0), new(2, 0, 0),
        RequiredCapabilities: new[] { "riz.hooks.observe", "riz.runs.read" });
    private string? _run;
    private long _before, _after, _paired, _lastInvocation;
    private readonly HashSet<long> _pending = new();

    public void Enable(IPluginContext context)
    {
        var hooks = context.GetService<IHookService>(HookCapabilityIds.Observe).Service!;
        // Late activation does not replay RunStarted. Seed the owner from the
        // current run without manufacturing a start or claiming earlier calls.
        var runs = context.GetService<IGameStateService>(AdapterOperationCapabilityIds.RunRead).Service!;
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
        Observe(GameHookPoints.Pause, HookPhase.After, x =>
            context.Log.Log(LogLevel.Info, $"Original Pause returned, call {x.Invocation}."));
        Observe(GameHookPoints.Resume, HookPhase.After, x =>
            context.Log.Log(LogLevel.Info, $"Original Resume returned, call {x.Invocation}."));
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
            if (!result.Success || result.Value is null) throw new InvalidOperationException(result.Error?.Message);
            context.Own(result.Value);
        }
    }
    public void Disable() => ResetCounts();
    private void ResetCounts() { _run = null; _pending.Clear(); _before = _after = _paired = _lastInvocation = 0; }
}
