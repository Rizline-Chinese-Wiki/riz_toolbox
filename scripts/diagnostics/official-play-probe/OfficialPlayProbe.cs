using RizToolbox.Sdk;

namespace RizToolbox.Diagnostics;

public sealed class OfficialPlayProbe : IRizPlugin
{
    internal const string Id = "probe.stock-official-play";
    private OfficialPlayRun? _run;
    public PluginManifest Manifest => new(Id, new(1, 0, 0), new(1, 7, 0), new(2, 0, 0), RequiredCapabilities: new[]
    {
        GameLifecycleCapabilityIds.Lifecycle, UiInputCapabilityIds.Navigation, UiInputCapabilityIds.OfficialChartSelection
    });

    public void Enable(IPluginContext context)
    {
        context.MainThread.VerifyAccess();
        var lifecycle = context.GetService<IGameLifecycleService>(GameLifecycleCapabilityIds.Lifecycle).Service
            ?? throw new InvalidOperationException("The official play probe requires the actual lifecycle observer.");
        var navigation = context.GetService<IGameNavigationService>(UiInputCapabilityIds.Navigation).Service
            ?? throw new InvalidOperationException("The official play probe requires stock navigation.");
        var selection = context.GetService<IOfficialChartSelectionService>(UiInputCapabilityIds.OfficialChartSelection).Service
            ?? throw new InvalidOperationException("The official play probe requires the actual official card reader.");
        _run = new OfficialPlayRun(context.Configuration, lifecycle, navigation, selection, () => DateTimeOffset.UtcNow);
        if (!lifecycle.Subscribe(_run.Observe).Success) throw new InvalidOperationException("Could not subscribe to run identity.");
        var run = _run;
        context.Own(context.Events.Subscribe<FrameUpdate>(_ => run.Tick()));
    }
    public void Disable() { _run?.Stop(); _run = null; }
}

internal sealed class OfficialPlayRun
{
    private const string Continue = "game.title.continue";
    private const string Back = "game.level-over.return-official-level-list";
    private const string Open = "game.main-menu.open-official-level-list";
    private const string Select = "game.level-list.select-official-easy/";
    private const string Play = "game.level-list.play-official-easy/";
    internal sealed record Request(int Schema, string Activation, string Session, string Nonce, string ChartId, DateTimeOffset Deadline);
    internal sealed record Status(int Schema, string Activation, string Session, string Scene, long SceneGeneration,
        string? Nonce, string Stage, string? ChartId, string? CurrentChartId, string? RunId, string? Error, DateTimeOffset UpdatedAt);
    private readonly IPluginConfiguration _config;
    private readonly IGameLifecycleService _lifecycle;
    private readonly IGameNavigationService _navigation;
    private readonly IOfficialChartSelectionService _selection;
    private readonly Func<DateTimeOffset> _now;
    private readonly string _activation = Guid.NewGuid().ToString("N");
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private DateTimeOffset _nextTick;
    private Request? _request;
    private Status? _last, _pending;
    private GameLifecycleSnapshot? _initial, _observedStart;
    private long _menuScene, _selectionScene;
    private long _currentChartScene;
    private string? _currentChart;
    private string? _retryReason;
    private int _selectionList, _selectionCard;
    private OfficialChartSelectionSnapshot? _waitingCard;
    private int _selectionWrites;
    private bool _returned, _continued, _opened, _submitted, _busy, _stopped;

    internal OfficialPlayRun(IPluginConfiguration config, IGameLifecycleService lifecycle, IGameNavigationService navigation,
        IOfficialChartSelectionService selection, Func<DateTimeOffset> now)
        => (_config, _lifecycle, _navigation, _selection, _now) = (config, lifecycle, navigation, selection, now);

    internal void Observe(GameLifecycleChange change)
    {
        if (!_stopped && _request is not null && _submitted && change.Kind == GameLifecycleChangeKind.RunStarted
            && change.Snapshot.SessionId == _request.Session && change.Snapshot.Revision > _initial!.Revision)
            _observedStart ??= change.Snapshot;
    }

    internal void Tick()
    {
        var now = _now();
        if (_stopped || _busy || now < _nextTick) return;
        _nextTick = now.AddMilliseconds(200);
        _busy = true;
        try
        {
            if (!Flush() || _lifecycle.GetSnapshot().Value is not { ScenesAvailable: true, RunsAvailable: true } state) return;
            if (_request is null)
            {
                // The idle heartbeat lets the CLI reject a receipt left by a dead host.
                if (NeedsHeartbeat(state, now))
                {
                    RefreshCurrentChart(state);
                    var previous = _last;
                    Publish(state, previous?.Stage ?? "idle", previous?.Error, previous?.RunId, command: false);
                    if (!Flush()) return;
                }
                var input = _config.Load<Request?>("request", () => null);
                if (!input.Success || input.Value is not { } request || request.Schema != 1 || request.Activation != _activation
                    || request.Session != state.SessionId || !Guid.TryParseExact(request.Nonce, "N", out _) || _used.Contains(request.Nonce)) return;
                if (_used.Count >= 128) return;
                _used.Add(request.Nonce);
                (_request, _initial, _observedStart, _waitingCard) = (request, state, null, null);
                _retryReason = null;
                _returned = false;
                (_continued, _opened, _submitted, _selectionWrites, _menuScene, _selectionScene, _selectionList, _selectionCard) = (false, false, false, 0, 0, 0, 0, 0);
                if (request.Deadline <= now || request.Deadline > now.AddMinutes(5) || !ValidChart(request.ChartId)
                    || state.Scene is not ("GameStart" or "MainMenu" or "FakeMainMenu" or "LevelList" or "LevelOver")
                    || state.Scene == "LevelOver" && !HasFinishedRun(state)
                    || state.Phase is RunLifecyclePhase.Loading or RunLifecyclePhase.Playing or RunLifecyclePhase.Paused or RunLifecyclePhase.AwaitingResult)
                {
                    Fail(state, "The request does not name an exact EASY chart, a current deadline, and an available stock menu or finished result.");
                    return;
                }
                Publish(state, "accepted");
                if (!Flush()) return;
            }
            Advance(state, now);
            if (_pending is null && NeedsHeartbeat(state, now))
            {
                if (_submitted) RefreshCurrentChart(state);
                Publish(state, _last?.Stage ?? "accepted", _retryReason);
            }
        }
        finally { _busy = false; }
    }

    private void Advance(GameLifecycleSnapshot state, DateTimeOffset now)
    {
        var request = _request!;
        if (state.SessionId != request.Session || now >= request.Deadline)
        {
            Fail(state, _submitted ? "The stock card accepted Play, but no matching RunStarted was observed before the deadline."
                : _retryReason is not null ? "The request expired. Last stock wait reason was " + _retryReason
                : "The request expired before the stock run started.");
            return;
        }
        if (_submitted)
        {
            if (_observedStart is not { } started) return;
            if (started.Scene != "Level" || started.SceneGeneration <= _selectionScene || started.RunId is null
                || started.RunId == _initial!.RunId || started.ChartId != request.ChartId)
                Fail(state, "The actual new RunStarted does not match the requested chart and stock scene transition.");
            else
            {
                Publish(state, "started", run: started.RunId);
                _request = null;
            }
            return;
        }
        if (state.Scene == "LevelOver" && _initial!.Scene == "LevelOver" && state.SceneGeneration == _initial.SceneGeneration)
        {
            if (_returned) return;
            if (!HasFinishedRun(state) || state.RunId != _initial.RunId || state.ChartId != _initial.ChartId)
            {
                Fail(state, "The observed result no longer belongs to the finished run.");
                return;
            }
            var back = _navigation.Navigate(Back);
            if (back.Success) { _returned = true; Progress(state, "leaving-result"); }
            else RetryOrFail(state, "waiting-result-back", back.Error);
            return;
        }
        if (state.Scene == "GameStart" && _initial!.Scene == "GameStart" && state.SceneGeneration == _initial.SceneGeneration)
        {
            if (_continued) return;
            var continued = _navigation.Navigate(Continue);
            if (continued.Success) { _continued = true; Progress(state, "opening-main-menu"); }
            else RetryOrFail(state, "waiting-title-button", continued.Error);
            return;
        }
        if (state.Scene is "MainMenu" or "FakeMainMenu" && _selectionScene == 0)
        {
            if (_menuScene == 0 && (_continued && state.Scene == "MainMenu" && state.SceneGeneration > _initial!.SceneGeneration
                || _initial!.Scene == state.Scene && _initial.SceneGeneration == state.SceneGeneration)) _menuScene = state.SceneGeneration;
            if (_menuScene == 0 || _menuScene != state.SceneGeneration)
            {
                Fail(state, "The actual stock MainMenu transition did not match the title command.");
                return;
            }
            if (_opened) return;
            var opened = _navigation.Navigate(Open);
            if (opened.Success) { _opened = true; Progress(state, "opening-level-list"); }
            else RetryOrFail(state, "waiting-main-menu", opened.Error);
            return;
        }
        if (state.Scene != "LevelList" || (_selectionScene != 0 && _selectionScene != state.SceneGeneration)
            || _opened && state.SceneGeneration <= _menuScene
            || _returned && state.SceneGeneration <= _initial!.SceneGeneration
            || !_opened && !_returned && (_initial!.Scene != "LevelList" || state.SceneGeneration != _initial.SceneGeneration))
        {
            Fail(state, "The active scene changed outside this official navigation command.");
            return;
        }
        _selectionScene = state.SceneGeneration;
        var observed = _selection.ReadCurrent();
        SetCurrentChart(state, observed.Value?.ChartId);
        if (!observed.Success || observed.Value is not { } current)
        {
            RetryOrFail(state, "waiting-official-card", observed.Error);
            return;
        }
        if (_selectionList == 0) (_selectionList, _selectionCard) = (current.LevelListInstanceId, current.LevelCardInstanceId);
        if (_selectionList != current.LevelListInstanceId || _selectionCard != current.LevelCardInstanceId)
        {
            Fail(state, "The native official list or card was replaced after the command began.");
            return;
        }
        if (current.ChartId != request.ChartId)
        {
            if (_waitingCard?.ChartId == current.ChartId) return;
            if (_selectionWrites >= 2) { Fail(state, "Stock selection did not reach the requested chart in two native steps."); return; }
            var selected = _navigation.Navigate(Select + request.ChartId);
            if (selected.Success) { ++_selectionWrites; _waitingCard = current; Progress(state, "selecting-chart"); }
            else RetryOrFail(state, "waiting-chart-selection", selected.Error);
            return;
        }
        // A native callback can reenter lifecycle delivery during OnSubmit.
        _submitted = true;
        var play = _navigation.Navigate(Play + request.ChartId);
        if (play.Success) { Progress(state, "play-returned"); return; }
        _submitted = false;
        if (_observedStart is not null) Fail(state, play.Error?.Message ?? "The stock Play dispatch failed.");
        else RetryOrFail(state, "waiting-stock-play", play.Error);
    }

    private static bool HasFinishedRun(GameLifecycleSnapshot state)
        => state.Phase == RunLifecyclePhase.Finished && !string.IsNullOrEmpty(state.RunId) && !string.IsNullOrEmpty(state.ChartId);

    private static bool ValidChart(string? chart) => chart is { Length: > 9 and <= 160 }
        && chart.StartsWith("chart.", StringComparison.Ordinal) && chart.EndsWith(".EZ", StringComparison.Ordinal)
        && chart.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '.' or '-');
    private void RetryOrFail(GameLifecycleSnapshot state, string stage, OperationError? error)
    {
        var reason = error?.Message ?? "The stock navigation command was refused.";
        if (error is not { Retryable: true }) { Fail(state, reason); return; }
        if (_retryReason != reason || _last?.Stage != stage) Publish(state, stage, reason);
        _retryReason = reason;
    }
    private void Progress(GameLifecycleSnapshot state, string stage)
    {
        _retryReason = null;
        Publish(state, stage);
    }
    private bool NeedsHeartbeat(GameLifecycleSnapshot state, DateTimeOffset now) => _last is null
        || _last.Scene != state.Scene || _last.SceneGeneration != state.SceneGeneration || now - _last.UpdatedAt > TimeSpan.FromSeconds(1);
    private void RefreshCurrentChart(GameLifecycleSnapshot state)
        => SetCurrentChart(state, state.Scene == "LevelList" ? _selection.ReadCurrent().Value?.ChartId : null);
    private void SetCurrentChart(GameLifecycleSnapshot state, string? chart)
        => (_currentChartScene, _currentChart) = (state.SceneGeneration, chart);
    private void Fail(GameLifecycleSnapshot state, string error) { Publish(state, "refused", error); _request = null; }
    private void Publish(GameLifecycleSnapshot state, string stage, string? error = null, string? run = null, bool command = true)
        => _pending = new(1, _activation, state.SessionId, state.Scene, state.SceneGeneration,
            command ? _request?.Nonce : _last?.Nonce, stage, command ? _request?.ChartId : _last?.ChartId,
            state.Scene == "Level" ? state.ChartId : state.Scene == "LevelList" && state.SceneGeneration == _currentChartScene ? _currentChart : null,
            run, error, _now());
    private bool Flush()
    {
        if (_pending is not { } next) return true;
        if (!_config.Save("status", next).Success) return false;
        _last = next;
        _pending = null;
        return true;
    }
    internal void Stop() => _stopped = true;
}
