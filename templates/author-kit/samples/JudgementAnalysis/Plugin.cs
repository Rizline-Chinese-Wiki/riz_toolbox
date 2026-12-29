using RizToolbox.Sdk;

namespace JudgementAnalysis;

public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext context)
    {
        var show = context.Settings.AddToggle("showTiming", "结算显示 Fast / Late", true).Value;
        var log = context.Settings.AddToggle("logDistribution", "记录偏差分布到日志", true).Value;
        context.Results.AddSection("timing", result => show?.Value == false ? null : result.Timing is { } t
            ? $"Fast {t.Fast}    Late {t.Late}" : "暂无原版 Fast / Late 计数");

        // Keep one bounded summary for this activation. A retry may not change scenes.
        Analysis? current = null;
        var button = context.Menu.AddSettingsButton("analysis", "上局判定", () =>
        {
            var prompt = new UiChoicePrompt("report", "上局判定",
                current?.Summary() ?? "暂无判定记录。请启用判定分析后游玩一局。");
            IUiChoiceHandle? popup = null;
            var opened = context.UI.ShowChoice(prompt, _ => popup?.Dispose());
            popup = opened.Value;
            if (!opened.Success) context.Log.Log(LogLevel.Warning, opened.Error!.Message);
        });
        if (!button.Success && button.Error!.Code != ErrorCode.CapabilityUnavailable)
            context.Log.Log(LogLevel.Warning, button.Error.Message);

        context.Events.Subscribe<RunStarted>(start =>
        {
            if (current is null || !current.Matches(start.SessionId, start.RunId))
                current = new(start.SessionId, start.RunId);
        });
        var sub = context.Judgements.Subscribe(item =>
        {
            if (!item.OriginalReturned || item.RuntimeNote is not { } note) return;
            // A mod enabled during play may have missed RunStarted. Never let a late
            // callback for the previous run overwrite an explicitly observed start.
            current ??= new(note.SessionId, note.ObservedRunId);
            if (current.Matches(note.SessionId, note.ObservedRunId)) current.Observe(item);
        });
        if (!sub.Success || sub.Value is null) throw new InvalidOperationException(sub.Error?.Message);
        context.Own(sub.Value);

        void Finish(RunFinished? result)
        {
            if (current is null) return;
            if (result is { AssociatedWithObservedStart: true } && current.Matches(result.SessionId, result.RunId))
                current.Final ??= result;
            if (current.Closed) return;
            current.Closed = true;
            if (log?.Value != false && current.Count > 0) context.Log.Log(LogLevel.Info, current.Report());
        }
        context.Events.Subscribe<GameLifecycleChange>(change =>
        {
            if (change.Kind == GameLifecycleChangeKind.RunEnded &&
                current?.Matches(change.Snapshot.SessionId, change.RelatedRunId) == true) Finish(change.Result);
        });
        context.Events.Subscribe<GameSceneChanged>(_ => Finish(null));
    }

    private sealed class Analysis
    {
        private readonly string? _session;
        private readonly string _run;
        private int _measured, _unknownUnit, _nonTiming, _invalid;
        private readonly int[] _magnitudes = new int[4];
        private GameplayJudgementCounters? _sample;
        public int Count => _measured + _unknownUnit + _nonTiming + _invalid;
        public bool Closed { get; set; }
        public RunFinished? Final { get; set; }

        public Analysis(string? session, string run) => (_session, _run) = (session, run);
        public bool Matches(string? session, string? run) => run == _run && session == _session;

        public void Observe(GameplayJudgementObservation item)
        {
            if (Closed) return;
            // A non-timing callback may still carry valid game counters.
            if (item.CountersAfter is { Early: >= 0, Late: >= 0 } after) _sample = after;
            if (item.DeltaKind == JudgementDeltaKind.Sentinel) { _nonTiming++; return; }
            if (item.DeltaKind != JudgementDeltaKind.MeasuredTimeDifference || !float.IsFinite(item.RawDelta))
            { _invalid++; return; }
            if (item.DeltaUnit != GameplayClockUnit.Seconds) { _unknownUnit++; return; }
            // Compare as float seconds. Converting to double first moves .030f below 30 ms.
            float seconds = MathF.Abs(item.RawDelta);
            _magnitudes[seconds < .030f ? 0 : seconds < .060f ? 1 : seconds < .090f ? 2 : 3]++;
            _measured++;
        }

        public string Summary()
        {
            if (Final is null && Count == 0) return "这一局没有采集到判定数据。";
            string counters = Final?.Timing is { } t ? $"原版结算    Fast {t.Fast}    Late {t.Late}" :
                _sample is { } last ? $"末次采样    Fast {last.Early}    Late {last.Late}" : "暂无 Fast / Late 数据";
            if (Final is { } final)
            {
                counters += final.Timing is null ? "\n原版结算    " : "\n";
                counters += $"Perfect {final.Perfect}    MaxPerfect {final.MaxPerfect}    Bad {final.Bad}    Miss {final.Miss}";
            }
            string excluded = _unknownUnit > 0 ? $"\n{_unknownUnit} 次偏差单位未确认，未计入分布。" : "";
            if (_nonTiming != 0 || _invalid != 0) excluded += $"\n非计时 {_nonTiming} 次    无效 {_invalid} 次";
            if (_measured == 0) return counters + "\n暂无可换算为毫秒的偏差。" + excluded;
            return counters + $"\n绝对偏差 (ms)    共 {_measured} 次" +
                $"\n[0,30)  {_magnitudes[0]}     [30,60)  {_magnitudes[1]}" +
                $"\n[60,90)  {_magnitudes[2]}     90 及以上  {_magnitudes[3]}" + excluded;
        }

        public string Report()
        {
            var sample = _sample is { } last ? $"sampled early {last.Early}, late {last.Late}" : "sampled early/late unavailable";
            var final = Final?.Timing is { } t ? $"Final Fast {t.Fast}, Late {t.Late}." : "Final Fast/Late unavailable.";
            var distribution = _measured == 0 ? "Absolute ms unavailable." :
                $"Absolute ms [0,30) / [30,60) / [60,90) / [90,+inf): {string.Join(" / ", _magnitudes)}";
            return $"Judgement analysis {_run}: {Count} associated returns, {sample}, " +
                $"{_measured} timed, {_unknownUnit} uncalibrated. {final} {_nonTiming} non-timing, {_invalid} invalid. {distribution}";
        }
    }
}
