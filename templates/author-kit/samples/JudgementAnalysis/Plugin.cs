using RizToolbox.Sdk;

namespace JudgementAnalysis;

public sealed class Plugin : IRizPlugin
{
    public PluginManifest Manifest => new("sample.judgement-analysis", new(0, 1, 0), new(1, 8, 0), new(2, 0, 0),
        RequiredCapabilities: new[] { "riz.gameplay.judgements" })
    { OptionalCapabilities = new[] { GameCapabilityIds.Runs, UiInputCapabilityIds.Windows, ModManagementCapabilityIds.Installed } };
    private string? _run;
    private int _count, _measured, _unknownUnit;
    private readonly int[] _magnitudes = new int[4];
    private GameplayJudgementCounters? _totals;

    public void Enable(IPluginContext context)
    {
        // Show the original final counters where supported. The detailed diagnostic
        // report below still works on hosts that do not offer this result area.
        var ctx = new ModContext(context);
        var show = ctx.Settings.AddToggle("showTiming", "结算显示 Fast / Late", true).Value;
        var detail = ctx.Settings.AddToggle("logDistribution", "记录偏差分布到日志", true).Value;
        ctx.Results.AddSection("timing", result => show?.Value == false ? null : result.Timing is { } t
            ? $"Fast {t.Fast}    Late {t.Late}" : "本局未采集到判定数据");
        var source = context.GetService<IGameplayJudgementService>(JudgementCapabilityIds.Observe).Service!;
        var sub = source.Subscribe(item =>
        {
            if (detail?.Value == false || !item.OriginalReturned || item.RuntimeNote is not { } note) return;
            if (note.ObservedRunId != _run) { Reset(); _run = note.ObservedRunId; }
            _count++;
            if (item.CountersAfter is { } after) _totals = after;
            if (item.DeltaKind != JudgementDeltaKind.MeasuredTimeDifference || !float.IsFinite(item.RawDelta)) return;
            // Never treat a sentinel, an association failure, or an unknown unit as 0 ms.
            if (item.DeltaUnit != GameplayClockUnit.Seconds) { _unknownUnit++; return; }
            // Compare in the original float unit. Widening 0.030f to double
            // before scaling to ms moves a boundary reading below 30.
            float seconds = MathF.Abs(item.RawDelta);
            _magnitudes[seconds < .030f ? 0 : seconds < .060f ? 1 : seconds < .090f ? 2 : 3]++;
            _measured++;
        });
        if (!sub.Success || sub.Value is null) throw new InvalidOperationException(sub.Error?.Message);
        context.Own(sub.Value);
        void Report()
        {
            if (_run is null) return;
            if (detail?.Value == false) { Reset(); return; }
            context.Log.Log(LogLevel.Info, $"Judgement analysis {_run}: {_count} associated returns, " +
                $"early {_totals?.Early}, late {_totals?.Late}, {_measured} timed, {_unknownUnit} uncalibrated. " +
                $"Absolute ms [0,30) / [30,60) / [60,90) / [90,+inf): {string.Join(" / ", _magnitudes)}");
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
