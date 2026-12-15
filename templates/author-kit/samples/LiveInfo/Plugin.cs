using RizToolbox.Sdk;

namespace LiveInfo;

public sealed class Plugin : IRizPlugin
{
    public PluginManifest Manifest => new("sample.live-info", new(0, 1, 0), new(1, 8, 0), new(2, 0, 0),
        RequiredCapabilities: new[] { "riz.runs.read", "riz.ui.windows", "riz.gameplay.clock" });
    private IUiWindowHandle? _window;
    private IUiControlHandle? _text;
    private string? _previous;
    private double _next;
    private string? _lastRun;

    public void Enable(IPluginContext context)
    {
        var runs = context.GetService<IGameStateService>(AdapterOperationCapabilityIds.RunRead).Service!;
        var ui = context.GetService<IOwnedUiService>(UiInputCapabilityIds.Windows).Service!;
        var clock = context.GetService<IGameplayClockService>(GameplayCapabilityIds.Clock).Service!;
        context.Events.Subscribe<RunFinished>(end =>
        {
            // An older or unassociated result can arrive while a retry is live.
            if (!end.AssociatedWithObservedStart || _lastRun is null || end.RunId != _lastRun) return;
            context.Log.Log(LogLevel.Info, $"Final score {end.Score}, raw completion {end.RawCompletion}, run {end.RunId}.");
            _lastRun = null;
            Close();
        });
        context.Events.Subscribe<GameSceneChanged>(_ => Close());
        context.Events.Subscribe<FrameUpdate>(frame =>
        {
            if (frame.ElapsedSeconds < _next) return;
            _next = frame.ElapsedSeconds + 0.25;
            var state = runs.GetSnapshot();
            if (!state.Success || state.Value?.Live is not { } stats || state.Value.RunId is not { } run)
            { Close(); return; }
            if (run != _lastRun)
            {
                _lastRun = run;
                context.Log.Log(LogLevel.Info, $"Live statistics ready for {state.Value.ChartId}. Combo {stats.Combo}, max {stats.MaxScore}.");
            }
            if (_window?.IsAlive != true)
            {
                Close();
                var created = ui.CreateWindow(new("live", UiMountIds.Overlay, "Live statistics",
                    new(new(16, 24, 365, 198)), Theme: new(FontSize: 17)));
                if (!created.Success || created.Value is null) { _next += 2; return; }
                _window = created.Value;
                var label = _window.AddLabel(new("counters", "", new(10, 33, 345, 152)));
                if (!label.Success || label.Value is null) { Close(); _next += 2; return; }
                _text = label.Value;
            }
            var read = clock.Read();
            var seconds = read.Success && read.Value?.ObservedRunId == run &&
                read.Value.Mapping?.ProgressTimeInSeconds is { Available: true, Unit: GameplayClockUnit.Seconds, Value: double t }
                && double.IsFinite(t) ? $"{t:0.0} s" : $"Chart {stats.ChartTime:0.00}";
            // Keep the game's label formatting. Never derive an accuracy or score formula.
            var labels = string.Join("   ", new[] { stats.LeftDisplay?.Text, stats.RightDisplay?.Text }
                .Where(s => !string.IsNullOrEmpty(s)));
            var text = $"{seconds}  {(state.Value.Paused == true ? "Paused" : stats.InChallengeTime ? "Challenge" : "")}\n" +
                $"Combo {stats.Combo}   Best {stats.MaxCombo}\nPerfect {stats.Perfect}   Max {stats.MaxPerfect}\n" +
                $"Bad {stats.Bad}   Miss {stats.Miss}\n{labels}";
            if (text == _previous) return;
            if (_text!.SetText(text).Success) _previous = text;
            else Close();
        });
    }

    private void Close()
    {
        _text?.Dispose(); _text = null;
        _window?.Dispose(); _window = null; _previous = null;
    }

    public void Disable() { Close(); _next = 0; _lastRun = null; }
}
