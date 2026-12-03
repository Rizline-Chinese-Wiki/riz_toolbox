using RizToolbox.Diagnostics;
using RizToolbox.Sdk;

internal static class OfficialPlayCliRegression
{
    private const string Chart = "chart.PastelLines.RekuMochizuki.0.EZ";
    private const string Another = "chart.Gleam.Composer.0.EZ";
    internal static readonly (string Name, Action Run)[] Cases =
    {
        ("Official Play command waits through stock menu and chart changes for matching RunStarted", Normal),
        ("Official Play rejects stale session request and never replays a consumed nonce", StaleRequest),
        ("Official Play refuses replaced card, unknown stock focus and foreign actual run", ForeignRoute),
        ("Official Play waits for durable request acknowledgement before mutating the game", DurableAcknowledgement),
        ("Official Play publishes observed scene and chart and refuses an unknown scene", ActualStatus),
        ("Official Play waits for a ready stock title and the actual new MainMenu before selecting", StockTitle),
        ("Official Play refuses manual title windows and unrelated scene transitions", TitleManualGate),
        ("Official Play leaves a finished result once and waits for the next actual chart run", FinishedResult),
        ("Official Play preserves unassociated results and refuses an unrelated successor", ForeignResult),
        ("Official Play waits for the stock preview and never replays an unaccepted original return", StockPlayPreview)
    };

    private static void Normal()
    {
        var f = new Fixture();
        f.EnterCommand();
        f.Tick(); f.Tick();
        f.ExpectActions("game.main-menu.open-official-level-list");
        f.SetScene("LevelList", 2); f.Tick(); f.Tick();
        f.ExpectActions("game.main-menu.open-official-level-list", "game.level-list.select-official-easy/" + Chart);
        f.Chart = "chart.PastelLines.RekuMochizuki.1.HD"; f.Tick();
        f.Chart = Chart; f.Tick(); f.Tick();
        f.ExpectActions("game.main-menu.open-official-level-list", "game.level-list.select-official-easy/" + Chart,
            "game.level-list.select-official-easy/" + Chart, "game.level-list.play-official-easy/" + Chart);
        Check(f.Status.Stage == "play-returned" && f.Status.RunId is null, "The native submission was mistaken for game startup.");
        f.Start(Chart); f.Tick(); f.Tick();
        Check(f.Status.Stage == "started" && f.Status.RunId == "actual-new-run", "The exact actual run was never reported.");
    }

    private static void StaleRequest()
    {
        var f = new Fixture();
        f.EnterCommand();
        f.Configuration.Input = f.Configuration.Input! with { Activation = "different" };
        f.Tick();
        f.Configuration.Input = f.Configuration.Input! with { Activation = f.Status.Activation, Session = "old-session" };
        f.Tick();
        Check(f.Actions.Count == 0, "A foreign activation or host session navigated.");
        f.Configuration.Input = f.Configuration.Input! with { Session = f.State.SessionId };
        f.SetScene("LevelList", 1); f.Chart = Chart;
        f.Tick(); f.Start(Chart); f.Tick(); f.Tick();
        f.SetScene("LevelList", 7); f.Tick(2);
        f.ExpectActions("game.level-list.play-official-easy/" + Chart);
    }

    private static void ForeignRoute()
    {
        var f = new Fixture();
        f.SetScene("LevelList", 1); f.EnterCommand(); f.Tick();
        ++f.Card; f.Chart = Chart; f.Tick(); f.Tick();
        f.ExpectActions("game.level-list.select-official-easy/" + Chart);
        Check(f.Status.Stage == "refused", "A replaced official card was admitted.");

        f = new Fixture();
        f.SetScene("LevelList", 1); f.Chart = Chart; f.EnterCommand();
        f.Navigation = _ => Result.Fail(new(ErrorCode.NavigationUnavailable, "Unrelated focus", Retryable: true));
        f.Tick(); f.Tick(61); f.Tick();
        Check(f.Status.Stage == "refused" && f.Actions.Count == 1, "The unavailable native route did not expire safely.");

        f = new Fixture();
        f.SetScene("LevelList", 1); f.Chart = Chart; f.EnterCommand(); f.Tick();
        f.Start(Another); f.Tick(); f.Tick();
        Check(f.Status.Stage == "refused" && f.Status.RunId is null, "A foreign original RunStarted was credited.");
    }

    private static void DurableAcknowledgement()
    {
        var f = new Fixture();
        f.EnterCommand();
        f.Configuration.BlockSave = true;
        f.Tick(); f.Tick();
        Check(f.Actions.Count == 0, "The probe accepted unknown command persistence and dispatched anyway.");
        f.Configuration.BlockSave = false;
        f.Tick(); f.Tick();
        f.ExpectActions("game.main-menu.open-official-level-list");
    }

    private static void ActualStatus()
    {
        var f = new Fixture();
        f.SetScene("AccountConsent", 2); f.Tick();
        Check(f.Status.Scene == "AccountConsent" && f.Status.CurrentChartId is null, "Consent was not reported without a selected chart.");
        f.EnterCommand(); f.Tick(); f.Tick();
        Check(f.Status.Stage == "refused" && f.Actions.Count == 0, "A foreign scene allowed stock navigation.");
        f.SetScene("LevelList", 3); f.Tick();
        Check(f.Status.CurrentChartId == Another && f.Status.ChartId == Chart,
            "The requested chart replaced the actual selected chart in status.");
        f.Chart = Chart; f.Tick(2);
        Check(f.Status.CurrentChartId == Chart, "Idle chart observations did not update.");
    }

    private static void StockTitle()
    {
        var f = new Fixture();
        f.SetScene("GameStart", 2); f.Tick(); f.EnterCommand(seconds: 240);
        f.Navigation = _ => Result.Fail(new(ErrorCode.NavigationUnavailable, "The actual button is not yet active.", Retryable: true));
        f.Tick(); f.Tick();
        Check(f.Status.Stage == "waiting-title-button" && f.Status.Scene == "GameStart"
            && f.Status.Error == "The actual button is not yet active.", "Title readiness and its origin were not reported.");
        f.Tick(100);
        f.Navigation = _ => Result.Ok();
        f.Tick(); f.Tick(); f.Tick();
        f.ExpectActions("game.title.continue", "game.title.continue", "game.title.continue", "game.title.continue");
        Check(f.Status.Stage == "opening-main-menu", "Title return was mistaken for the actual main menu.");
        f.SetScene("MainMenu", 3); f.Tick(); f.Tick();
        f.SetScene("LevelList", 4); f.Chart = Chart; f.Tick(); f.Start(Chart); f.Tick(); f.Tick();
        f.ExpectActions("game.title.continue", "game.title.continue", "game.title.continue", "game.title.continue", "game.main-menu.open-official-level-list",
            "game.level-list.play-official-easy/" + Chart);
        Check(f.Status.Stage == "started" && f.Status.RunId == "actual-new-run", "The real title route never reached its observed run.");
    }

    private static void TitleManualGate()
    {
        var f = new Fixture();
        f.SetScene("GameStart", 2); f.Tick(); f.EnterCommand();
        f.Navigation = _ => Result.Fail(new(ErrorCode.InvalidGameState, "A window requires manual interaction."));
        f.Tick(); f.Tick(); f.Tick();
        f.ExpectActions("game.title.continue");
        Check(f.Status.Stage == "refused" && f.Status.Error!.Contains("manual"), "The manual title gate was retried or bypassed.");

        f = new Fixture();
        f.SetScene("GameStart", 2); f.Tick(); f.EnterCommand(); f.Tick();
        f.SetScene("FakeMainMenu", 3); f.Tick(); f.Tick();
        f.ExpectActions("game.title.continue");
        Check(f.Status.Stage == "refused", "The title accepted a different successor scene.");

        f = new Fixture();
        f.SetScene("GameStart", 2); f.Tick(); f.EnterCommand();
        f.Navigation = _ => Result.Fail(new(ErrorCode.NavigationUnavailable, "The actual button is not yet active.", Retryable: true));
        f.Tick(); f.Tick(61); f.Tick();
        Check(f.Status.Stage == "refused" && f.Status.Error!.Contains("The actual button is not yet active."),
            "Title timeout dropped the observed wait reason.");
    }

    private static void FinishedResult()
    {
        var f = new Fixture();
        f.SetScene("LevelOver", 7);
        f.State = f.State with { Phase = RunLifecyclePhase.Finished, RunId = "previous-run", ChartId = Another };
        f.EnterCommand(); f.Tick(); f.Tick(); f.Tick();
        f.ExpectActions("game.level-over.return-official-level-list");
        Check(f.Status.Stage == "leaving-result" && f.Status.RunId is null, "Returning credited a new run.");
        f.SetScene("LevelList", 8); f.Chart = Chart; f.Tick(); f.Start(Chart); f.Tick(); f.Tick();
        f.ExpectActions("game.level-over.return-official-level-list", "game.level-list.play-official-easy/" + Chart);
        Check(f.Status.Stage == "started" && f.Status.RunId == "actual-new-run", "The next actual chart was not observed.");
    }

    private static void ForeignResult()
    {
        var f = new Fixture();
        f.SetScene("LevelOver", 7); f.EnterCommand(); f.Tick(); f.Tick();
        f.ExpectActions();
        Check(f.Status.Stage == "refused", "Unassociated result navigated.");
        f.State = f.State with { Phase = RunLifecyclePhase.Finished, RunId = "last", ChartId = Another };
        f.EnterCommand(); f.Tick(); f.SetScene("MainMenu", 8); f.Tick(); f.Tick();
        f.ExpectActions("game.level-over.return-official-level-list");
        Check(f.Status.Stage == "refused", "Unrelated successor was accepted.");
    }

    private static void StockPlayPreview()
    {
        var f = new Fixture();
        f.SetScene("LevelList", 2); f.Chart = Chart; f.Tick(); f.EnterCommand();
        var actualSubmits = 0;
        f.Navigation = _ => Result.Fail(new(ErrorCode.NavigationUnavailable, "The stock preview is still switching.", Retryable: true));
        f.Tick(); f.Tick();
        Check(f.Status.Stage == "waiting-stock-play" && f.Status.Error!.Contains("preview") && actualSubmits == 0,
            "The chart arrived before the preview, but the pending reason was lost.");
        f.Navigation = _ =>
        {
            ++actualSubmits;
            return Result.Fail(new(ErrorCode.InvalidGameState, "The original Play submit returned without starting the current card's launch."));
        };
        f.Tick(); f.Tick(); f.Tick();
        Check(f.Status.Stage == "refused" && actualSubmits == 1 && f.Status.RunId is null,
            "A declined original Play was repeated or reported as a run.");

        f = new Fixture();
        f.SetScene("LevelList", 2); f.Chart = Chart; f.Tick(); f.EnterCommand(); f.Tick(); f.Tick(61); f.Tick();
        f.ExpectActions("game.level-list.play-official-easy/" + Chart);
        Check(f.Status.Stage == "refused" && f.Status.Error!.Contains("accepted Play"),
            "A native acceptance without RunStarted was not distinguished from a pre-dispatch wait.");
    }

    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }

    private sealed class Fixture : IGameLifecycleService, IGameNavigationService, IOfficialChartSelectionService
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        private readonly OfficialPlayRun _probe;
        internal Config Configuration { get; } = new();
        internal GameLifecycleSnapshot State = new("host-session", 1, 1, "MainMenu", null, null,
            RunLifecyclePhase.Unknown, null, true, true, true, Array.Empty<OperationError>());
        internal string Chart = Another;
        internal int Card = 20;
        internal List<string> Actions { get; } = new();
        internal Func<string, Result> Navigation = _ => Result.Ok();
        internal OfficialPlayRun.Status Status => Configuration.Output!;
        internal Fixture()
        {
            _probe = new(Configuration, this, this, this, () => _now);
            _probe.Tick();
        }
        internal void EnterCommand(int seconds = 60) => Configuration.Input = new(1, Status.Activation, State.SessionId, Guid.NewGuid().ToString("N"), ChartId: OfficialPlayCliRegression.Chart,
            Deadline: _now.AddSeconds(seconds));
        internal void Tick(double seconds = .25) { _now = _now.AddSeconds(seconds); _probe.Tick(); }
        internal void SetScene(string name, long id) => State = State with { Scene = name, SceneGeneration = id, Revision = State.Revision + 1 };
        internal void Start(string chart)
        {
            SetScene("Level", State.SceneGeneration + 1);
            State = State with { Phase = RunLifecyclePhase.Playing, RunId = "actual-new-run", ChartId = chart };
            _probe.Observe(new(GameLifecycleChangeKind.RunStarted, RunLifecyclePhase.Loading, State,
                new(_now, LifecycleObservationSource.SampledGameState, 250, "Controlled actual lifecycle publication.")));
        }
        internal void ExpectActions(params string[] expected) =>
            Check(Actions.SequenceEqual(expected), "Native command sequence changed: " + string.Join(",", Actions));
        public Result<GameLifecycleSnapshot> GetSnapshot() => Result<GameLifecycleSnapshot>.Ok(State);
        public Result<IGameLifecycleSubscription> Subscribe(Action<GameLifecycleChange> handler) => throw new NotSupportedException();
        public IReadOnlyList<GameNavigationTarget> GetTargets() => Array.Empty<GameNavigationTarget>();
        public Result Navigate(string targetId) { Actions.Add(targetId); return Navigation(targetId); }
        public Result<OfficialChartSelectionSnapshot> ReadCurrent() => Result<OfficialChartSelectionSnapshot>.Ok(new(Chart, 101, 10, Card, null));
    }

    internal sealed class Config : IPluginConfiguration
    {
        internal OfficialPlayRun.Request? Input;
        internal OfficialPlayRun.Status? Output;
        internal bool BlockSave;
        public OperationResult<T> Load<T>(string name, Func<T> defaults)
            => OperationResult<T>.Ok(Input is T value ? value : defaults());
        public OperationResult Save<T>(string name, T value)
        {
            if (BlockSave) return OperationResult.Fail(ErrorCode.ResourceLoadFailed, "Simulated sharing violation.");
            Output = value as OfficialPlayRun.Status;
            return OperationResult.Ok();
        }
    }
}
