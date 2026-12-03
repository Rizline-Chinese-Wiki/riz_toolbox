using RizToolbox.Sdk;

namespace LiveN2;

// Optional test intent for the first actual RunStarted after probe activation.
// It never supplies a future run ID or assumes that a supported Pause is ready.
internal sealed class FirstReadyPause
{
    internal const string Argument = "--riztoolbox-pause-first-ready=";
    private readonly string _chart;
    private readonly Action<string, object?> _log;
    private RunStarted? _run;
    private DateTimeOffset _deadline;
    private bool _finished;

    private FirstReadyPause(string chart, Action<string, object?> log) => (_chart, _log) = (chart, log);

    internal static FirstReadyPause? FromArguments(IEnumerable<string> args, Action<string, object?> log)
    {
        var matches = args.Where(arg => arg.StartsWith(Argument, StringComparison.Ordinal)).ToArray();
        if (matches.Length == 0) return null;
        var chart = matches[0].Substring(Argument.Length);
        if (matches.Length != 1 || chart.Length is < 10 or > 200 || !chart.StartsWith("chart.", StringComparison.Ordinal)
            || !chart.EndsWith(".EZ", StringComparison.Ordinal) || chart.Any(c => !(c is >= 'A' and <= 'Z'
                or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-' or '.')))
        {
            log("FIRST PAUSE REFUSED", "Expected one exact official EASY chart ID.");
            return null;
        }
        return new(chart, log);
    }

    internal void OnStart(RunStarted start, DateTimeOffset now)
    {
        if (_finished) { _run = null; return; }
        if (_run is not null || start.ChartId != _chart || string.IsNullOrWhiteSpace(start.RunId)
            || string.IsNullOrWhiteSpace(start.SessionId) || start.SceneGeneration <= 0)
        {
            Stop("The first observed run did not match the armed chart and scene.");
            return;
        }
        _run = start;
        _deadline = now.AddSeconds(60);
        _log("FIRST PAUSE ARMED", new { start.ChartId, start.RunId, start.SessionId, start.SceneGeneration });
    }

    internal void Stop(string reason)
    {
        if (_finished) { _run = null; return; }
        _finished = true;
        _log("FIRST PAUSE CLOSED", new { chartId = _chart, runId = _run?.RunId, reason });
        _run = null;
    }

    internal void Observe(GameplayControlObservationSnapshot sample, IGameplayControlService controls,
        CancellationToken lifetime, Func<DateTimeOffset> now)
    {
        if (_finished || _run is not { } run) return;
        if (lifetime.IsCancellationRequested || now() >= _deadline)
        {
            Stop("The first-pause window expired.");
            return;
        }
        if (sample.Error is not null || sample.ProbeError is not null || sample.State is not { } state || state.ObservedRunId != run.RunId
            || !state.ControllerAvailable || state.ControllerGeneration <= 0) return;
        if (state.Paused || state.Crashed || state.LevelOver)
        {
            Stop("The run paused or ended before dispatch.");
            return;
        }
        if (!state.LoadOver || !state.TimeReady || !state.Playing || !state.Operations.Any(op =>
                op.Action == GameplayControlAction.Pause && op.Supported && op.Error is null && op.StateReadiness?.Success == true))
            return;

        // Close the intent before acquiring. Both Acquire and Execute may synchronously publish events.
        _finished = true;
        var stage = "acquire";
        object? result;
        try { result = Dispatch(); }
        catch (Exception error) { stage = "exception"; result = error.Message; }
        _run = null;
        _log("FIRST PAUSE RESULT", new
        {
            run.RunId, run.ChartId, run.SessionId, run.SceneGeneration, state.ControllerGeneration, sample.HostTickSequence,
            sample.Revision, stage, result
        });

        object? Dispatch()
        {
            var acquired = controls.Acquire(allowExperimental: true, cancellationToken: lifetime);
            using var lease = acquired.Value;
            if (!acquired.Success || lease is null) return acquired.Error;
            stage = "validate";
            if (_run != run || lifetime.IsCancellationRequested || now() >= _deadline
                || lease.ObservedRunId != run.RunId || lease.ControllerGeneration != state.ControllerGeneration)
                return "The observed run, lease generation or deadline changed during acquisition.";
            stage = "execute";
            return lease.Execute(new GameplayControlRequest(GameplayControlAction.Pause, lease.ControllerGeneration, run.RunId), lifetime);
        }
    }
}
