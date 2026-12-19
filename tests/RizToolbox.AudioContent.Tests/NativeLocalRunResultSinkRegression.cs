using System.Globalization;
using System.Text.Json;
using RizToolbox.Adapter.AudioContent;
using RizToolbox.Core;
using RizToolbox.Sdk;
using static Assert;

/// <summary>Real registry/cached-result identity with a controlled SDK UI. No
/// native capture, game scene, command backend or consumer-end proof is supplied.</summary>
internal static partial class NativeLocalRunResultSinkRegression
{
    internal static readonly (string Name, Action Test)[] Cases = {
        ("Host result sink publishes before UI work and displays only the exact cached counters", PublishAndIdentity),
        ("LOCAL result log confirms both original popup strings against its exact capture", DisplayReadback),
        ("A changed result label or failed reader cannot attest values or disable Return", UnconfirmedDisplay),
        ("Published result owners cannot be retired synchronously during publication or native UI construction", ConstructionReentry),
        ("Host result buttons carry exact session and typed actions with visible structured failures", TypedActions),
        ("Result UI checked close keeps current callback live until exit and disables saved late callbacks", CallbackDrain),
        ("Partial result UI creation retains its published owner and refuses a second presentation", PartialCreation),
        ("Stock choice disposal is attempted once and retains unknown window responsibility", CleanupFailure),
        ("Unexpected external result window retirement cannot certify checked UI consumer end", ExternalRetirement),
        ("A returning session cannot execute an old result callback or fabricate another result", StaleResult),
        ("Result action exceptions use the stock prompt without reissuing a command", ActionFailure),
        ("LOCAL window and SDK share a single result action gate with exact capture ownership", SharedAction),
        ("Host result sink rejects worker UI operations before creating windows or invoking commands", WrongThread)
    };
    private static void PublishAndIdentity()
    {
        using var f = new Fixture();
        Throws<InvalidOperationException>(() => f.Sink.Present(f.Session, f.Result with { }, _ => { })); Equal(0, f.Ui.Creates);
        f.Ui.OnCreate = () => Check(f.Presentation is not null && !f.Presentation.ConsumersEnded);
        f.Present();
        Equal(1, f.Ui.Creates); Check(f.Sink.HasPendingPresentations && !f.Sink.HasUnknownCleanup);
        var text = f.Ui.Status;
        Check(f.Ui.Window!.Prompt.Title == "本地谱 · 挑战失败" && f.Ui.Window.Prompt.Message.Split('\n').Length == 6);
        Check(text.Contains("海港信号") && text.Contains("Artist") && text.Contains("Easy") && text.Contains("挑战失败"));
        Check(!text.Contains("result.sink.test") && !text.Contains("LocalContentId") && f.Ui.Status.Contains("本地"));
        Check(text.Contains("123456789") && text.Contains("12.35%"));
        Check(text.Contains("Perfect 12") && text.Contains("MaxPerfect 34") && text.Contains("Bad 5") && text.Contains("Miss 6"));
        Check(!text.Contains("Crashed") && !text.Contains("Skipped") && !text.Contains("Raw completion"));
        Check(text.Contains("确认重试") && text.Contains("取消返回选曲"));
        Check(f.Result.Copy.RunId is null && f.Result.Copy.ChartId is null && !f.Result.Copy.AssociatedWithObservedStart);
        Check(ReferenceEquals(f.Result, f.Registry.Read(f.Session).Result));
        Throws<InvalidOperationException>(() => f.Present()); Equal(1, f.Ui.Creates);
    }
    private static void DisplayReadback()
    {
        using var f = new Fixture();
        f.Present(); f.Sink.Tick(); f.Sink.Tick();
        var row = f.Log.Rows.Single();
        const string prefix = "LocalResultDisplayed ";
        Check(row.Level == LogLevel.Info && row.Message.StartsWith(prefix, StringComparison.Ordinal));
        using var body = JsonDocument.Parse(row.Message[prefix.Length..]);
        var data = body.RootElement;
        var session = f.Result.Session;
        var copy = f.Result.Copy;
        Equal(f.Ui.Window!.Id, data.GetProperty("windowId").GetString());
        Equal("WindowCanvasControl.PopupWindow", data.GetProperty("surface").GetString());
        Equal(session.SessionId, data.GetProperty("localSessionId").GetString());
        Equal(session.RunGeneration, data.GetProperty("RunGeneration").GetInt64());
        Equal(session.Song, data.GetProperty("Song").Deserialize<LocalContentId>());
        Equal(session.SongRevision, data.GetProperty("SongRevision").GetInt64());
        Equal(session.ChartId, data.GetProperty("ChartId").GetString());
        Equal(copy.Score, data.GetProperty("Score").GetInt64());
        Equal(copy.RawCompletion, data.GetProperty("RawCompletion").GetDouble());
        Equal(copy.Perfect, data.GetProperty("Perfect").GetInt32());
        Equal(copy.MaxPerfect, data.GetProperty("MaxPerfect").GetInt32());
        Equal(copy.Bad, data.GetProperty("Bad").GetInt32());
        Equal(copy.Miss, data.GetProperty("Miss").GetInt32());
        Equal(copy.Crashed, data.GetProperty("Crashed").GetBoolean());
        Equal(copy.Skipped, data.GetProperty("Skipped").GetBoolean());
        Equal(copy.EndReason.ToString(), data.GetProperty("endReason").GetString());
    }
    private static void UnconfirmedDisplay()
    {
        foreach (var field in new[] { "title", "message", "exception", "id" })
        {
            using var f = new Fixture();
            f.Ui.OnFocus = () => {
                var window = f.Ui.Window!;
                if (field == "exception") window.ThrowRead = true;
                if (field == "title") window.Prompt = window.Prompt with { Title = "Other song" };
                if (field == "message") window.Prompt = window.Prompt with { Message = "Wrong score" };
                if (field == "id") window.Prompt = window.Prompt with { Id = "other-window" };
            };
            f.Present();
            Check(f.Log.Rows.Single().Level == LogLevel.Warning && !f.Sink.HasUnknownCleanup);
            var calls = 0;
            f.Execute = (_, action) => { Equal(LocalRunHostResultAction.Return, action); calls++; return Result.Ok(); };
            f.Ui.Click("return");
            Equal(1, calls);
        }
    }
    private static void ConstructionReentry()
    {
        using (var f = new Fixture())
        {
            // A publish callback can observe the owner before any native UI
            // allocation, but it cannot certify its end while Create is pending.
            Throws<InvalidOperationException>(() => f.Sink.Present(f.Session, f.Result, value => {
                f.Presentation = value; value.Dispose();
            }));
            Equal(0, f.Ui.Creates); Check(f.Sink.HasUnknownCleanup);
            Check(f.Presentation is not null && !f.Presentation.ConsumersEnded);
            Check(!f.Sink.Close(f.Session).Success);
        }
        using (var f = new Fixture())
        {
            // A backend can synchronously call managed code before returning
            // its newly created window. Reject retirement without changing its
            // state so that the subsequently returned handle is still adopted.
            f.Ui.OnCreate = () => {
                Throws<InvalidOperationException>(() => f.Presentation!.Dispose());
                Check(!f.Presentation!.ConsumersEnded);
            };
            f.Present(); Equal(1, f.Ui.Creates);
            Check(!f.Sink.HasUnknownCleanup && !f.Presentation!.ConsumersEnded);
            Check(f.Sink.Close(f.Session).Success && f.Presentation.ConsumersEnded);
            Equal(1, f.Ui.Window!.DisposeCalls);

        }
    }
    private static void TypedActions()
    {
        using var f = new Fixture(); var calls = new List<LocalRunHostResultAction>();
        f.Execute = (session, action) => {
            Check(ReferenceEquals(session, f.Session)); calls.Add(action);
            return action == LocalRunHostResultAction.Retry ? Result.Fail(new(ErrorCode.OperationUnsupported, "Retry backend is not ready.")) : Result.Ok();
        };
        f.Present();
        var first = f.Ui.Window!;
        f.Ui.Click("retry");
        Equal(2, f.Ui.Creates);
        Check(first.DisposeCalls == 1 && !ReferenceEquals(first, f.Ui.Window));
        first.LateRetry(); // An old answer may not act on a reopened confirmation.
        Equal(1, calls.Count); Check(f.Ui.Status.Contains("暂时无法重试") && !f.Ui.Status.Contains("OperationUnsupported"));
        Equal(ErrorCode.OperationUnsupported, f.Sink.ReadFailure(f.Session)!.Code);
        Check(!f.Sink.HasUnknownCleanup && !f.Presentation!.ConsumersEnded);
        f.Ui.Click("return"); f.Ui.Click("return"); f.Ui.Click("retry");
        Equal("Retry,Return", string.Join(",", calls)); Check(f.Ui.Window!.Dismissed && f.Ui.Creates == 2);
        Equal(LocalRunSessionPhase.ResultReady, f.Registry.Read(f.Session).Phase);
    }
    private static void CallbackDrain()
    {
        using var f = new Fixture(); var calls = 0;
        f.Execute = (session, _) => {
            calls++; Check(!f.Presentation!.ConsumersEnded);
            Check(f.Sink.Close(session).Success); Check(!f.Presentation.ConsumersEnded);
            return Result.Ok();
        };
        f.Present(); var late = f.Ui.Window!.LateRetry;
        f.Ui.Click("retry"); Check(f.Presentation!.ConsumersEnded); Check(!f.Sink.HasPendingPresentations);
        late(); late(); Equal(1, calls); Equal(1, f.Ui.Window.DisposeCalls);

        // UI end does not close the registry or issue native consumer evidence.
        Equal(LocalRunSessionPhase.ResultReady, f.Registry.Read(f.Session).Phase);
        Check(!f.Registry.Read(f.Session).ProtectionRetired);
    }
    private static void PartialCreation()
    {
        using var f = new Fixture();
        f.Ui.FailCreate = true;
        Throws<InvalidOperationException>(() => f.Present());
        Check(f.Presentation is not null && !f.Presentation.ConsumersEnded && f.Sink.HasUnknownCleanup);
        Check(f.Ui.Window is null);
        Throws<InvalidOperationException>(() => f.Present());
        Equal(1, f.Ui.Creates);
        Check(!f.Sink.Close(f.Session).Success && !f.Presentation!.ConsumersEnded);
        Check(!f.Sink.Close(f.Session).Success && f.Ui.Window is null);
    }
    private static void CleanupFailure()
    {
        using var f = new Fixture(); f.Present();
        var failed = f.Ui.Window!;
        failed.ThrowDispose = true;
        Check(!f.Sink.Close(f.Session).Success && f.Sink.HasUnknownCleanup && !f.Presentation!.ConsumersEnded);
        Equal(1, failed.DisposeCalls);
        failed.ThrowDispose = false;
        Check(!f.Sink.Close(f.Session).Success);
        Equal(1, failed.DisposeCalls);
    }
    private static void ExternalRetirement()
    {
        using var f = new Fixture(); var calls = 0; f.Execute = (_, _) => { calls++; return Result.Ok(); };
        f.Present(); var late = f.Ui.Window!.LateRetry;
        f.Ui.Window.Alive = false; f.Sink.Tick(); late();
        Check(f.Sink.HasUnknownCleanup && !f.Presentation!.ConsumersEnded); Equal(0, calls);
        Equal(1, f.Ui.Window.DisposeCalls); Check(!f.Sink.Close(f.Session).Success);
    }
    private static void StaleResult()
    {
        using var f = new Fixture(); var calls = 0; f.Execute = (_, _) => { calls++; return Result.Ok(); };
        f.Present(); f.Registry.BeginReturn(f.Session); f.Ui.Click("return");
        Equal(0, calls); Check(f.Sink.HasUnknownCleanup && f.Ui.Status.Contains("操作未完成") && f.Sink.ReadFailure(f.Session)!.Message.Contains("outcome is unknown"));
        Check(ReferenceEquals(f.Result, f.Registry.Read(f.Session).Result));
    }
    private static void ActionFailure()
    {
        using var f = new Fixture(); var calls = 0;
        f.Execute = (_, _) => { calls++; throw new IOException("Controlled command outcome unknown."); };
        f.Present(); f.Ui.Click("retry"); f.Ui.Click("return");
        Equal(1, calls); Check(f.Sink.HasUnknownCleanup && f.Ui.Window!.Alive);
        Check(f.Ui.Status.Contains("操作未完成") && !f.Ui.Status.Contains("Controlled"));
        Check(f.Sink.ReadFailure(f.Session)!.Message.Contains("Controlled command outcome unknown."));
        Check(!f.Presentation!.ConsumersEnded); Equal(ErrorCode.InternalError, f.Sink.ReadFailure(f.Session)!.Code);
    }
    private static void WrongThread()
    {
        using var f = new Fixture(); Task.Run(() => {
            Throws<InvalidOperationException>(() => f.Present());
            Throws<InvalidOperationException>(() => f.Sink.Close(f.Session));
            Throws<InvalidOperationException>(() => f.Sink.Tick());
            Throws<InvalidOperationException>(() => f.Sink.Dispose());
        }).GetAwaiter().GetResult();
        Equal(0, f.Ui.Creates); f.Present();
    }
    private static void SharedAction()
    {
        using var f = new Fixture();
        var identity = f.Result.Session;
        var chart = new LocalSongChartSnapshot(identity.ChartId, "Chart", null!);
        var song = new LocalSongSnapshot(identity.Song, "Song", "Artist", identity.SongRevision, null!, null!, new[] { chart }, true);
        var selected = new LocalSongSelectionSnapshot(song, chart, 1);
        var valid = new LocalRunResultObservation(selected);
        Check(valid.TryBind(identity)); valid.Complete(f.Result.Copy);
        var copied = new LocalRunResultObservation(selected);
        Check(copied.TryBind(identity with { })); copied.Complete(f.Result.Copy with { });
        Result Invoke(LocalRunResultObservation observation) =>
            f.Sink.RequestAction(f.Session, observation, LocalRunHostResultAction.Return);
        Equal(ErrorCode.NotReady, Invoke(valid).Error!.Code);
        f.Present();
        Equal(ErrorCode.TargetExpired, Invoke(copied).Error!.Code);
        f.Ui.Window!.Opening = true;
        Check(Invoke(valid).Error is { Code: ErrorCode.NotReady, Retryable: true });
        Check(!f.Sink.HasUnknownCleanup && !f.Ui.Window.Dismissed);
        f.Ui.Window.Opening = false;
        var commands = 0;
        f.Execute = (_, action) => {
            commands++;
            Equal(LocalRunHostResultAction.Return, action);
            f.Ui.Click("retry");
            Equal(ErrorCode.Conflict, Invoke(valid).Error!.Code);
            return Result.Ok();
        };
        Check(Invoke(valid).Success);
        f.Ui.Click("return");
        Equal(ErrorCode.Conflict, Invoke(valid).Error!.Code);
        Equal(1, commands);
        Check(!f.Sink.HasUnknownCleanup);
    }
    private sealed class Fixture : IDisposable
    {
        private static long Next;
        internal readonly MainThreadDispatcher Main = new();
        internal readonly LocalRunSessionRegistry Registry;
        internal readonly LocalRunSessionRegistry.SessionHandle Session;
        internal readonly LocalRunCapturedResult Result;
        internal readonly FakeUi Ui = new();
        internal readonly ResultLog Log = new();
        internal readonly NativeLocalRunResultSink Sink;
        internal ILocalRunTerminationResultPresentation? Presentation;
        internal Func<LocalRunSessionRegistry.SessionHandle, LocalRunHostResultAction, Result> Execute = (_, _) => RizToolbox.Sdk.Result.Ok();
        internal Fixture()
        {
            Registry = new(Main); var id = Interlocked.Add(ref Next, 10) + 500_000_000;
            Session = Registry.RegisterPrepared(new(new("result.sink.test", "song"), 4, "chart")
                { Display = new("海港信号", "Artist", "Easy") }, id + 1, new Lease());
            var commit = Registry.BeginCommit(Session); Registry.BindPendingController(commit, id + 2, new Lease()); Registry.Commit(commit);
            var claim = Registry.TryClaimResult(Session).Claim!;
            Result = Registry.CompleteResult(claim, id + 3, id + 1,
                new(null, null, 123456789, .12345678901234567, 12, 34, 5, 6, true, false) { EndReason = RunEndReason.Failed }, new Lease());
            Sink = new(Main, Registry, Ui, (session, action) => Execute(session, action), Log);
        }
        internal void Present() => Sink.Present(Session, Result, value => Presentation = value);
        public void Dispose()
        {
            try
            {
                try { Sink.Dispose(); } catch { /* Unknown fake UI deliberately cannot certify end. */ }
                if (Registry.Read(Session).Phase != LocalRunSessionPhase.Closed)
                {
                    Registry.BeginReturn(Session); var token = Registry.VerifyConsumersEnded(Session, new Verifier())!;
                    Check(Registry.Close(Session, token));
                }
            }
            finally { Main.Dispose(); }
        }
    }
    private sealed class Lease : IDisposable { public void Dispose() { } }
    private sealed class ResultLog : ILogger
    {
        internal readonly List<(LogLevel Level, string Message)> Rows = new();
        public void Log(LogLevel level, string message, Exception? exception = null) => Rows.Add((level, message));
    }
    private sealed class Verifier : ILocalRunConsumersEndedVerifier
    { public bool Verify(LocalRunRetirementRequest request, out string evidence) { evidence = "Controlled SDK UI fixture with no native consumers; not a production retirement proof."; return true; } }
    private sealed class FakeUi : IOwnedUiService
    {
        internal int Creates;
        internal bool FailCreate;
        internal Action? OnCreate, OnFocus;
        internal FakeWindow? Window;
        internal string Status => Window!.Prompt.Title + "\n" + Window.Prompt.Message;
        public IReadOnlyList<UiMountInfo> GetMounts() => Array.Empty<UiMountInfo>();
        public Result<IUiWindowHandle> CreateWindow(UiWindowDefinition definition)
            => throw new InvalidOperationException("Local results may not draw a custom overlay.");
        public Result<IUiChoiceHandle> ShowChoice(UiChoicePrompt prompt, Action<UiChoiceAnswer> answered)
        {
            OnCreate?.Invoke();
            Creates++;
            if (FailCreate) return Result<IUiChoiceHandle>.Fail(new(ErrorCode.ResourceLoadFailed, "No choice template."));
            Check(Window is null || Window.DisposeCalls == 1);
            Window = new(prompt, answered);
            OnFocus?.Invoke();
            return Result<IUiChoiceHandle>.Ok(Window);
        }
        internal void Click(string id) => Window!.Submit(id switch
        {
            "return" => UiChoiceAnswer.Cancel,
            "retry" => UiChoiceAnswer.Confirm,
            _ => throw new ArgumentException("Unknown choice.")
        });
    }
    private sealed class FakeWindow : IUiChoiceHandle
    {
        private readonly Action<UiChoiceAnswer> _answered;
        internal UiChoicePrompt Prompt;
        internal Action LateRetry => () => _answered(UiChoiceAnswer.Confirm);
        internal bool Alive = true, ThrowDispose, ThrowRead, Dismissed, Opening;
        internal int DisposeCalls;
        internal FakeWindow(UiChoicePrompt prompt, Action<UiChoiceAnswer> answered) => (Prompt, _answered) = (prompt, answered);
        public string Id => Prompt.Id;
        public bool IsAlive => Alive;
        public Result<UiChoicePrompt> ReadPrompt() => ThrowRead ? throw new IOException("Controlled read failure.")
            : Result<UiChoicePrompt>.Ok(Prompt);
        public Result Dismiss()
        {
            if (Opening) return Result.Fail(new(ErrorCode.NotReady, "Native animation in progress.", Retryable: true));
            Dismissed = true;
            return Result.Ok();
        }
        internal void Submit(UiChoiceAnswer answer)
        {
            if (!Alive || Opening || Dismissed) return;
            Dismissed = true;
            _answered(answer);
        }
        public void Dispose()
        {
            DisposeCalls++;
            Alive = false;
            if (ThrowDispose) throw new IOException("Controlled native popup cleanup failure.");
        }
    }
}
