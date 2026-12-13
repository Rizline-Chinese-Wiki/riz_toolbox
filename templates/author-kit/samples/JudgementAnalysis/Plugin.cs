using RizToolbox.Sdk;

namespace JudgementAnalysis;

public sealed class Plugin : IRizPlugin
{
    public PluginManifest Manifest => new("sample.judgement-analysis", new(0, 1, 0), new(1, 8, 0), new(2, 0, 0),
        RequiredCapabilities: new[] { "riz.gameplay.judgements" });
    private string? _run;
    private int _count, _measured, _unknownUnit;
    private readonly int[] _magnitudes = new int[4];
    private GameplayJudgementCounters? _totals;

    public void Enable(IPluginContext context)
    {
        var source = context.GetService<IGameplayJudgementService>(JudgementCapabilityIds.Observe).Service!;
        var sub = source.Subscribe(item =>
        {
            if (!item.OriginalReturned || item.RuntimeNote is not { } note) return;
            if (note.ObservedRunId != _run) { Reset(); _run = note.ObservedRunId; }
            _count++;
            if (item.CountersAfter is { } after) _totals = after;
            if (item.DeltaKind != JudgementDeltaKind.MeasuredTimeDifference || !float.IsFinite(item.RawDelta)) return;
            // Never treat a sentinel, an association failure, or an unknown unit as 0 ms.
            if (item.DeltaUnit != GameplayClockUnit.Seconds) { _unknownUnit++; return; }
            double ms = Math.Abs((double)item.RawDelta * 1000);
            _magnitudes[ms < 30 ? 0 : ms < 60 ? 1 : ms < 90 ? 2 : 3]++;
            _measured++;
        });
        if (!sub.Success || sub.Value is null) throw new InvalidOperationException(sub.Error?.Message);
        context.Own(sub.Value);
        void Report()
        {
            if (_run is null) return;
            context.Log.Log(LogLevel.Info, $"Judgement analysis {_run}: {_count} associated returns, " +
                $"early {_totals?.Early}, late {_totals?.Late}, {_measured} timed, {_unknownUnit} uncalibrated. " +
                $"Absolute ms <30 / <60 / <90 / >=90: {string.Join(" / ", _magnitudes)}");
            Reset();
        }
        context.Events.Subscribe<GameLifecycleChange>(change =>
        {
            if (change.Kind == GameLifecycleChangeKind.RunEnded && change.RelatedRunId == _run) Report();
        });
        context.Events.Subscribe<GameSceneChanged>(_ => Report());
    }

    private void Reset()
    {
        _run = null; _totals = null; _count = _measured = _unknownUnit = 0;
        Array.Clear(_magnitudes, 0, _magnitudes.Length);
    }
    public void Disable() => Reset();
}
