using RizToolbox.Sdk;

namespace LiveInfo;

public sealed class Plugin : RizMod
{
    private string? _lastRun;

    public override void OnEnable(ModContext context)
    {
        var clock = context.Optional<IGameplayClockService>(GameplayCapabilityIds.Clock).Service;
        // A retry can start before the next HUD sample. Retire its predecessor
        // immediately, but keep the current ID through the transition to results.
        context.Events.Subscribe<RunStarted>(start => _lastRun = start.RunId);
        context.Events.Subscribe<RunFinished>(end =>
        {
            if (!end.AssociatedWithObservedStart || _lastRun is null || end.RunId != _lastRun) return;
            context.Log.Log(LogLevel.Info, $"Final score {end.Score}, raw completion {end.RawCompletion}, run {end.RunId}.");
            _lastRun = null;
        });

        var live = context.UI.AddHudSection("live", Format);
        var pause = context.UI.AddPauseSection("summary", Format);
        if (!live.Success) context.Log.Log(LogLevel.Warning, $"Gameplay HUD unavailable. {live.Error?.Message}");
        if (!pause.Success) context.Log.Log(LogLevel.Warning, $"Pause menu unavailable. {pause.Error?.Message}");

        string? Format(GameStateSnapshot state)
        {
            if (state.Live is not { } stats || state.RunId is not { } run) return null;
            _lastRun = run; // This mod may have been enabled in the middle of the song.
            var time = float.IsFinite(stats.ChartTime) ? $"Chart {stats.ChartTime:0.00}" : "";
            if (state.Paused != true && clock is not null)
            {
                var read = clock.Read();
                if (read.Success && read.Value?.ObservedRunId == run &&
                    read.Value.Mapping?.ProgressTimeInSeconds is { Available: true, Unit: GameplayClockUnit.Seconds, Value: double t }
                    && double.IsFinite(t)) time = $"{t:0.0} s";
            }
            var challenge = stats.InChallengeTime ? "  Challenge" : "";
            var first = $"{time}{challenge}  Combo {stats.Combo}  Best {stats.MaxCombo}";
            if (first.Length > 44) first = $"Combo {stats.Combo}  Best {stats.MaxCombo}";
            var counts = $"Perfect {stats.Perfect}  Max {stats.MaxPerfect}  Bad {stats.Bad}  Miss {stats.Miss}";
            if (counts.Length > 44) counts = $"Bad {stats.Bad}  Miss {stats.Miss}";
            // Only copy complete, plain labels. Neither ComboScore nor RawPercent
            // is a substitute for the game's selected score or accuracy display.
            var labels = string.Join("   ", new[] { stats.LeftDisplay?.Text, stats.RightDisplay?.Text }
                .Where(s => !string.IsNullOrWhiteSpace(s) && s.Length <= 20 &&
                    !s.Any(c => c is '<' or '>' || char.IsControl(c))));
            return $"{first}\n{counts}\n{labels}";
        }
    }

    public override void OnDisable() => _lastRun = null;
}
