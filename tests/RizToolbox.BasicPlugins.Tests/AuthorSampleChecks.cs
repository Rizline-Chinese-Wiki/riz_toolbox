using RizToolbox.Core.Hooks;
using RizToolbox.Sdk;

namespace RizToolbox.BasicPlugins.Tests;

// The samples run on the existing host with controlled game inputs.
internal static class AuthorSampleChecks
{
    internal static void Results()
    {
        using var f = new HostFixture();
        using var hooks = new HookDispatcher(f.Main, f.Log);
        Check.Ok(hooks.Declare(GameHookPoints.Judge, "judge", "fixture", "test"), "judge");
        Check.Ok(hooks.Declare(GameHookPoints.Pause, "pause", "fixture", "test"), "pause");
        Check.Ok(hooks.Declare(GameHookPoints.Resume, "resume", "fixture", "test"), "resume");
        Check.Ok(hooks.Declare(GameHookPoints.Retry, "retry", "fixture", "test"), "retry");
        Check.Ok(hooks.Declare(GameHookPoints.Skip, "skip", "fixture", "test"), "skip");
        // Back is deliberately absent. The other hooks must remain usable.
        f.Capabilities.RegisterScoped<IHookService>(HookCapabilityIds.Observe, context => hooks.ForPlugin(context));
        f.Capabilities.Register<IGameStateService>(AdapterOperationCapabilityIds.RunRead, f.Scenes);
        f.Capabilities.Register<IGameplayClockService>(GameplayCapabilityIds.Clock, new UnavailableClock());
        f.Scenes.Snapshot = new("Level", "live", "song", true)
        {
            Live = new(8, 9, 7, 6, 1, 0, 1000, 1000000, .3f, 1, 3, false)
                { LeftDisplay = new(0, "123,456"), RightDisplay = new(1, "98.23%") }
        };
        // Late activation must not depend on replaying a start event.
        f.Start(new CreatorSourceFixture(new LiveInfo.Plugin()));
        f.Start(new CreatorSourceFixture(new HookMonitor.Plugin()));
        hooks.Publish(GameHookPoints.Retry, HookPhase.After, new(7));
        hooks.Publish(GameHookPoints.Skip, HookPhase.After, new(8));
        Check.True(f.Log.Has("Cannot observe game.pause.back") && f.Log.Has("Original Retry returned, call 7.") &&
            f.Log.Has("Original Skip returned, call 8."), "The missing Back hook must not disable the sample.");
        var text = f.Ui.Hud!(f.Scenes.Snapshot)!;
        Check.True(f.Ui.Windows.Count == 0 && text.Split('\n').Length == 3, "The sample uses only the original HUD.");
        Check.Contains(text, "123,456", "Original score display");
        Check.Contains(text, "98.23%", "Original percentage display");
        Check.Contains(text, "Combo 8", "Original combo");
        var changed = f.Scenes.Snapshot with { Live = f.Scenes.Snapshot.Live! with {
            ChartTime = float.NaN, LeftDisplay = new(0, "<color=red>23</color>"), RightDisplay = new(1, "8.00%") } };
        var plain = f.Ui.Hud!(changed)!;
        Check.True(!plain.Contains("NaN") && !plain.Contains('<') && plain.Contains("8.00%"),
            "A malformed display must not suppress the remaining native statistics.");
        void Finish(string? run, bool associated, int score) => f.Events.Publish(
            new RunFinished(run, "song", score, 1, 9, 6, 1, 0, false, false)
                { AssociatedWithObservedStart = associated, EndReason = RunEndReason.Completed });
        hooks.Publish(GameHookPoints.Judge, HookPhase.Before, new JudgeHookObservation(123, 0, .01f));
        Finish("previous", true, 20);
        Finish(null, false, 30);
        Finish("live", false, 40);
        Check.True(f.Ui.Hud is not null && !f.Log.Has("Final score") && !f.Log.Has("GetJudge live:"),
            "A stale or unassociated result closed the panel or consumed counters.");
        hooks.Publish(GameHookPoints.Judge, HookPhase.After, new JudgeHookObservation(123, 0, .01f));
        Finish("live", true, 123456);
        Finish("live", true, 123456);
        Check.True(f.Ui.Hud is not null && f.Log.Has("Final score 123456") && f.Log.Has("GetJudge live: 1 before, 1 after, 1 paired."),
            "Matching finish must preserve the reusable registration and the paired call.");
        Check.Equal(1, f.Log.Entries.Count(row => row.Message.Contains("Final score ")), "Final score duplicated");
        Check.Equal(1, f.Log.Entries.Count(row => row.Message.Contains("GetJudge live:")), "Judge count duplicated");
        f.Events.Publish(new RunStarted("retry", "song"));
        hooks.Publish(GameHookPoints.Judge, HookPhase.Before, new JudgeHookObservation(124, 0, 0));
        f.Events.Publish(new RunStarted("next", "song"));
        hooks.Publish(GameHookPoints.Judge, HookPhase.After, new JudgeHookObservation(124, 0, 0));
        Finish("retry", true, 999);
        Finish("next", true, 333);
        Check.True(!f.Log.Has("GetJudge retry:") && f.Log.Has("GetJudge next: 0 before, 1 after, 0 paired."),
            "A pending pair or a delayed result crossed the retry boundary.");
        f.Disable("sample.hook-monitor");
        Check.True(hooks.GetDiagnostics().All(x => x.Subscribers == 0), "Release owned subscriptions.");
        Check.True(!f.Log.Has("Final score 999") && f.Log.Has("Final score 333"), "Retry before the next HUD sample.");
        f.Disable("sample.live-info");
        Check.True(f.Ui.Hud is null, "Disable must release the HUD callback.");
    }

    internal static void Timing()
    {
        using var f = new HostFixture();
        var source = new Judgements();
        f.Capabilities.Register<IGameplayJudgementService>(JudgementCapabilityIds.Observe, source);
        f.Start(new CreatorSourceFixture(new JudgementAnalysis.Plugin()));
        int index = 0;
        void Submit(float delta, JudgementDeltaKind kind = JudgementDeltaKind.MeasuredTimeDifference,
            GameplayClockUnit unit = GameplayClockUnit.Seconds, bool returned = true, bool associated = true)
        {
            source.Callback!(new(++index, 0, delta, null, "fixture", unit, "fixture")
            {
                DeltaKind = kind, OriginalReturned = returned,
                RuntimeNote = associated ? new("session", "run", index) : null,
                CountersAfter = new(1, 1, 9, 3, 4, 8, 0)
            });
        }
        Submit(0);
        Submit(MathF.BitDecrement(.030f));
        Submit(-.030f);
        Submit(MathF.BitDecrement(.060f));
        Submit(.060f);
        Submit(MathF.BitDecrement(.090f));
        Submit(-.090f);
        Submit(.120f);
        Submit(0, JudgementDeltaKind.Sentinel);
        Submit(float.NaN);
        Submit(.01f, unit: GameplayClockUnit.Unknown);
        Submit(.01f, returned: false);
        Submit(.01f, associated: false);
        f.ChangeScene("LevelList", 2);
        f.ChangeScene("MainMenu", 3);
        var report = f.Log.Entries.Single(x => x.Message.Contains("Judgement analysis run:")).Message;
        Check.Contains(report, "11 associated returns, early 3, late 4, 8 timed, 1 uncalibrated", "Units and association");
        Check.Contains(report, "2 / 2 / 2 / 2", "Half-open time ranges");
        f.Disable("sample.judgement-analysis");
        Check.True(source.Callback is null, "Subscription survived plugin shutdown.");
    }

    private sealed class Judgements : IGameplayJudgementService, IDisposable
    {
        internal Action<GameplayJudgementObservation>? Callback;
        public Result<JudgementObserverStatus> GetStatus() => throw new NotSupportedException();
        public Result<IDisposable> Subscribe(Action<GameplayJudgementObservation> observer, int priority = 0)
        {
            Callback = observer;
            return Result<IDisposable>.Ok(this);
        }
        public void Dispose() => Callback = null;
    }

    private sealed class UnavailableClock : IGameplayClockService
    {
        public Result<GameplayClockSnapshot> Read(CancellationToken cancellationToken = default,
            GameplayClockObservationPolicy? observationPolicy = null) =>
            Result<GameplayClockSnapshot>.Fail(new(ErrorCode.NotReady, "No verified seconds in this snapshot."));
        public Result<GameplayTimeConversion> Convert(GameplayTimeConversionRequest request,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Result<GameplayObservedClockConversion> ConvertObserved(GameplayObservedClockConversionRequest request,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
