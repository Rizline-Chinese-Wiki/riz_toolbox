using RizToolbox.Sdk;

namespace HookMonitor;

public sealed class Plugin : IRizPlugin
{
    public PluginManifest Manifest => new("sample.hook-monitor", new(0, 1, 0), new(1, 8, 0), new(2, 0, 0),
        RequiredCapabilities: new[] { "riz.hooks.observe" });
    private long _before, _after, _lastInvocation;
    private readonly Stack<long> _pending = new();

    public void Enable(IPluginContext context)
    {
        var hooks = context.GetService<IHookService>(HookCapabilityIds.Observe).Service!;
        Observe(GameHookPoints.Judge, HookPhase.Before, x => _pending.Push(x.Invocation));
        Observe(GameHookPoints.Judge, HookPhase.After, x =>
        {
            if (_pending.TryPop(out var id) && x.Invocation == id)
            {
                if (_lastInvocation == 0) context.Log.Log(LogLevel.Info, $"First paired GetJudge return {id}.");
                _lastInvocation = id;
            }
        });
        Observe(GameHookPoints.Pause, HookPhase.After, x =>
            context.Log.Log(LogLevel.Info, $"Original Pause returned, call {x.Invocation}."));
        Observe(GameHookPoints.Resume, HookPhase.After, x =>
            context.Log.Log(LogLevel.Info, $"Original Resume returned, call {x.Invocation}."));
        context.Events.Subscribe<RunFinished>(_ =>
            context.Log.Log(LogLevel.Info, $"Hook deliveries: {_before} before, {_after} after, last paired GetJudge {_lastInvocation}."));

        void Observe<T>(HookPoint<T> point, HookPhase phase, Action<T> callback)
        {
            var result = hooks.Subscribe(point, phase, item =>
            {
                if (phase == HookPhase.Before) _before++; else _after++;
                callback(item);
            });
            if (!result.Success || result.Value is null) throw new InvalidOperationException(result.Error?.Message);
            context.Own(result.Value);
        }
    }
    public void Disable() { _pending.Clear(); _before = _after = _lastInvocation = 0; }
}
