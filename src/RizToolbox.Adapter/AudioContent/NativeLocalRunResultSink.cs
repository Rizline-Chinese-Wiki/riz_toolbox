using System.Globalization;
using System.Text.Json;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.AudioContent;

internal enum LocalRunHostResultAction { Retry, Return }

/// <summary>The active result surface belongs to the exact captured LOCAL
/// session. Its controls can disappear only after their callbacks drain.</summary>
internal sealed class NativeLocalRunResultSink : ILocalRunTerminationResultSink, IDisposable
{
    private readonly IMainThreadDispatcher _main;
    private readonly LocalRunSessionRegistry _registry;
    private readonly Func<IOwnedUiService> _ui;
    private readonly Func<LocalRunSessionRegistry.SessionHandle, LocalRunHostResultAction, Result> _execute;
    private readonly ILogger? _log;
    internal Func<LocalRunSessionRegistry.SessionHandle, LocalRunCapturedResult, LocalStockResultPage>? CreatePage { get; init; }
    internal bool AcceptsNativeCommand(LocalRunSessionRegistry.SessionHandle session, long receiver, LocalBoundaryKind command)
        => _presentations.TryGetValue(session, out var item) && item.Accepts(receiver, command);
    private readonly Dictionary<LocalRunSessionRegistry.SessionHandle, Presentation> _presentations = new(32);
    private bool _busy, _disposed;

    internal NativeLocalRunResultSink(IMainThreadDispatcher main, LocalRunSessionRegistry registry,
        IOwnedUiService ui, Func<LocalRunSessionRegistry.SessionHandle, LocalRunHostResultAction, Result> execute, ILogger? log = null)
        : this(main, registry, () => ui, execute, log) => ArgumentNullException.ThrowIfNull(ui);

    private NativeLocalRunResultSink(IMainThreadDispatcher main, LocalRunSessionRegistry registry,
        Func<IOwnedUiService> ui, Func<LocalRunSessionRegistry.SessionHandle, LocalRunHostResultAction, Result> execute, ILogger? log)
    {
        ArgumentNullException.ThrowIfNull(main); main.VerifyAccess();
        ArgumentNullException.ThrowIfNull(registry); ArgumentNullException.ThrowIfNull(ui); ArgumentNullException.ThrowIfNull(execute);
        (_main, _registry, _ui, _execute, _log) = (main, registry, ui, execute, log);
    }
    internal NativeLocalRunResultSink(IMainThreadDispatcher main, LocalRunSessionRegistry registry,
        Func<IOwnedUiService> ui, NativeLocalRunResultCommands commands, ILogger? log = null)
        : this(main, registry, ui, (session, action) => commands.Execute(session,
            registry.Read(session).Result ?? throw new InvalidOperationException("The exact result cache is absent."), action), log)
        => ArgumentNullException.ThrowIfNull(commands);
    internal bool HasPendingPresentations
    { get { _main.VerifyAccess(); return _presentations.Values.Any(item => !item.ConsumersEnded); } }
    internal bool HasUnknownCleanup
    { get { _main.VerifyAccess(); return _presentations.Values.Any(item => item.Unknown); } }
    internal OperationError? ReadFailure(LocalRunSessionRegistry.SessionHandle session)
    { _main.VerifyAccess(); return _presentations.TryGetValue(session, out var value) ? value.Failure : null; }

    public void Present(LocalRunSessionRegistry.SessionHandle session, LocalRunCapturedResult result,
        Action<ILocalRunTerminationResultPresentation> publish)
    {
        _main.VerifyAccess(); ArgumentNullException.ThrowIfNull(session); ArgumentNullException.ThrowIfNull(result); ArgumentNullException.ThrowIfNull(publish);
        if (_disposed || _busy) throw new InvalidOperationException("The host result sink is unavailable or reentrant.");
        RequireExactResult(session, result);
        if (_presentations.ContainsKey(session)) throw new InvalidOperationException("This exact result presentation has already been attempted.");
        if (_presentations.Count >= LocalRunSessionRegistry.MaximumProcessSessions)
            throw new InvalidOperationException("The host result presentation capacity is exhausted.");
        var owner = new Presentation(this, session, result);
        _presentations.Add(session, owner); _busy = true;
        try
        {
            // The termination queue adopts this owner before a window, control or
            // callback can be created, including a partial-create failure.
            publish(owner);
            owner.Create();
        }
        catch (Exception error)
        {
            owner.MarkUnknown(new(ErrorCode.InternalError, "Result presentation did not complete: " + error.Message));
            if (CreatePage is not null) _log?.TryLog(LogLevel.Error, "LOCAL result page could not be verified.", error);
            throw;
        }
        finally { _busy = false; }
    }
    // The SDK and both native UI callbacks share one action gate and one command owner.
    internal Result RequestAction(LocalRunSessionRegistry.SessionHandle session, LocalRunResultObservation observation,
        LocalRunHostResultAction action)
    {
        _main.VerifyAccess();
        if (!Enum.IsDefined(typeof(LocalRunHostResultAction), action))
            return Result.Fail(new(ErrorCode.InvalidArgument, "Unknown LOCAL result action."));
        if (!_presentations.TryGetValue(session, out var owner))
            return Result.Fail(new(ErrorCode.NotReady, "Waiting for the LOCAL result window.", Retryable: true));
        var current = _registry.Read(session);
        if (current.Result is not { } result || !observation.Owns(result) || current.ReturnRequested
            || current.Phase != LocalRunSessionPhase.ResultReady || current.CleanupAttempted
            || current.ProtectionRetired || current.Failure is not null)
            return Result.Fail(new(ErrorCode.TargetExpired, "This observation has no matching active LOCAL result."));
        return owner.Invoke(action);
    }
    internal Result Close(LocalRunSessionRegistry.SessionHandle session)
    {
        _main.VerifyAccess(); ArgumentNullException.ThrowIfNull(session);
        if (_busy) return Result.Fail(new(ErrorCode.NotReady, "The result presentation is being created."));
        if (!_presentations.TryGetValue(session, out var owner))
            return Result.Fail(new(ErrorCode.TargetMissing, "This exact run has no owned result presentation."));
        try
        {
            owner.Dispose();
            if (owner.Unknown) return Result.Fail(owner.Failure!);
            // Close reports disposal of the surface. The caller separately drains
            // callbacks through ConsumersEnded before transferring the scene.
            return owner.SurfaceClosed ? Result.Ok() :
                Result.Fail(new(ErrorCode.NotReady, "The LOCAL result page is unloading.", Retryable: true));
        }
        catch (Exception error) { return Result.Fail(owner.Failure ?? new(ErrorCode.InternalError, error.Message)); }
    }
    internal void Tick()
    {
        _main.VerifyAccess(); if (_busy) return;
        foreach (var owner in _presentations.Values.ToArray())
        {
            owner.ObserveWindow();
            if (owner.ConsumersEnded && _registry.Read(owner.Session).Phase == LocalRunSessionPhase.Closed)
                _presentations.Remove(owner.Session);
        }
    }
    private void RequireExactResult(LocalRunSessionRegistry.SessionHandle session, LocalRunCapturedResult result)
    {
        var current = _registry.Read(session);
        if (current.Phase != LocalRunSessionPhase.ResultReady || current.ReturnRequested || current.ProtectionRetired
            || current.ControllerIdentity == 0 || current.Identity != result.Session || !ReferenceEquals(current.Result, result))
            throw new InvalidOperationException("The result view requires this registry's exact live cached native result.");
    }
    public void Dispose()
    {
        _main.VerifyAccess(); if (_busy) throw new InvalidOperationException("Result presentation creation cannot be disposed reentrantly.");
        _disposed = true;
        var failures = new List<Exception>();
        foreach (var owner in _presentations.Values)
            try { owner.Dispose(); } catch (Exception error) { failures.Add(error); }
        if (failures.Count != 0) throw new AggregateException("Host result UI cleanup remains unknown; responsibility is retained.", failures);
    }
    private sealed class Presentation : ILocalRunTerminationResultPresentation
    {
        private readonly NativeLocalRunResultSink _owner;
        internal readonly LocalRunSessionRegistry.SessionHandle Session;
        private readonly LocalRunCapturedResult _result;
        private IUiChoiceHandle? _window;
        private LocalStockResultPage? _page;
        private string _summary = "";
        internal bool Accepts(long receiver, LocalBoundaryKind command) => _ready && !_accepted && !_disposeAttempted && !Unknown
            && _page?.Accepts(receiver, command) == true;
        private UiInput.UiInputService.ResultTextReport? _textReport;
        private long _popupGeneration;
        private bool _ready, _accepted, _disposeAttempted, _disposed;
        private int _actions;
        internal bool Unknown { get; private set; }
        internal OperationError? Failure { get; private set; }
        internal Presentation(NativeLocalRunResultSink owner, LocalRunSessionRegistry.SessionHandle session, LocalRunCapturedResult result)
            => (_owner, Session, _result) = (owner, session, result);
        internal bool SurfaceClosed => _disposed && !Unknown;
        public bool ConsumersEnded
        { get { _owner._main.VerifyAccess(); return SurfaceClosed && _actions == 0; } }
        internal void Create()
        {
            if (_owner.CreatePage is { } create)
            {
                _page = create(Session, _result);
                _summary = (_owner._ui() as UiInput.UiInputService.View)?.PrepareLocalSummary(_result.Copy, out _textReport) ?? "";
                _page.Open();
                return;
            }
            Show();
            _ready = true;
        }

        private void Show(string? warning = null)
        {
            var copy = _result.Copy;
            var song = Session.Display;
            var progress = copy.RawCompletion is >= 0 and <= 1
                ? FormattableString.Invariant($"　进度 {copy.RawCompletion * 100:0.##}%") : "";
            var ui = _owner._ui();
            UiInput.UiInputService.ResultTextReport? report = null;
            var summary = (ui as UiInput.UiInputService.View)?.PrepareLocalSummary(copy, out report) ?? "";
            var lines = new[]
            {
                Caption(song?.Title, "本地曲目", 14) + " / " + Caption(song?.ChartName, "本地谱", 7),
                warning ?? Caption(song?.Artist, "", 20),
                FormattableString.Invariant($"得分 {copy.Score}{progress}"),
                FormattableString.Invariant($"Perfect {copy.Perfect}　MaxPerfect {copy.MaxPerfect}"),
                FormattableString.Invariant($"Bad {copy.Bad}　Miss {copy.Miss}"),
                summary,
                "确认重试　取消返回选曲"
            };
            var prompt = new UiChoicePrompt("local-result-" + _result.Session.RunGeneration.ToString(CultureInfo.InvariantCulture),
                "本地谱 · " + Outcome(copy), string.Join("\n", lines.Where(line => line.Length != 0)));
            var generation = ++_popupGeneration;
            ClearTextReport();
            _window?.Dispose();
            _window = null;
            var shown = ui.ShowChoice(prompt, answer =>
            {
                if (generation != _popupGeneration || !_ready || _disposeAttempted) return;
                if (answer == UiChoiceAnswer.Confirm) Invoke(LocalRunHostResultAction.Retry);
                else if (answer == UiChoiceAnswer.Cancel) Invoke(LocalRunHostResultAction.Return);
            });
            _window = shown.Success && shown.Value is not null ? shown.Value :
                throw new InvalidOperationException(shown.Error?.Message ?? "The stock result prompt is unavailable.");
            var log = warning is null ? _owner._log : null;
            if (report is null && log is null) return;
            var confirmed = ReportDisplayedResult(log, prompt);
            if (report is not null && generation == _popupGeneration && !_disposeAttempted && _window is not null)
            {
                _textReport = report;
                report.Publish(local: true, confirmed ? null : ErrorCode.ObservationUnavailable);
            }
        }

        private void ClearTextReport()
        {
            _textReport?.Dispose();
            _textReport = null;
        }

        private static string Caption(string? value, string fallback, int limit)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            var line = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (line.Length <= limit) return line;
            if (char.IsHighSurrogate(line[limit - 1])) --limit;
            return line[..limit] + "…";
        }

        private static string Outcome(RunFinished result) => result.EndReason switch
        {
            RunEndReason.Completed => "已完成",
            RunEndReason.Failed => "挑战失败",
            RunEndReason.Skipped => "已跳过",
            RunEndReason.Aborted => "已退出",
            _ => result.Skipped ? "已跳过" : result.Crashed ? "挑战失败" : "已结束"
        };

        // Confirm both strings on the actual popup. Diagnostics cannot disable
        // its original buttons or claim success for a partial presentation.
        private bool ReportDisplayedResult(ILogger? log, UiChoicePrompt expected)
        {
            try
            {
                var read = _window!.ReadPrompt();
                if (!read.Success || read.Value != expected || !_window.IsAlive)
                    throw new InvalidOperationException("The native result title or message could not be confirmed.");
                _owner.RequireExactResult(Session, _result);
            }
            catch (Exception error)
            {
                log?.TryLog(LogLevel.Warning, "LOCAL result label readback unavailable.", error);
                return false;
            }
            return ReportDisplay(log, _window!.Id, "WindowCanvasControl.PopupWindow");
        }
        private bool ReportDisplay(ILogger? log, string windowId, string surface)
        {
            if (log is null) return true;
            try
            {
                var run = _result.Session;
                var copy = _result.Copy;
                log.Log(LogLevel.Info, "LocalResultDisplayed " + JsonSerializer.Serialize(new {
                    windowId, surface, localSessionId = run.SessionId, run.Song, run.SongRevision, run.ChartId, run.RunGeneration,
                    copy.Score, copy.RawCompletion, copy.Perfect, copy.MaxPerfect, copy.Bad, copy.Miss, copy.Crashed, copy.Skipped,
                    endReason = copy.EndReason.ToString()
                }));
            }
            catch (Exception error) { log.TryLog(LogLevel.Warning, "LOCAL result logging failed.", error); }
            return true;
        }
        internal Result Invoke(LocalRunHostResultAction action)
        {
            _owner._main.VerifyAccess();
            if (Unknown || _disposeAttempted || _owner._disposed)
                return Result.Fail(new(ErrorCode.TargetExpired, "The LOCAL result window is closing or unavailable."));
            if (_accepted || _actions != 0)
                return Result.Fail(new(ErrorCode.Conflict, "The LOCAL result window already has a pending command."));
            if (!_ready || _owner._busy)
                return Result.Fail(new(ErrorCode.NotReady, "The LOCAL result window is being created.", Retryable: true));
            ++_actions;
            try
            {
                if (_page is not null)
                {
                    if (!_page.Ready) throw new InvalidOperationException("The LOCAL result page is unavailable.");
                    _owner.RequireExactResult(Session, _result);
                    var request = _page.Press(action);
                    if (request.Success) _accepted = true;
                    return request;
                }
                if (_window?.IsAlive != true) throw new InvalidOperationException("The host result window is no longer live.");
                _owner.RequireExactResult(Session, _result);
                // A player answer has already popped its WindowControl. For
                // CLI / SDK requests ask that same owner to dismiss the popup
                // first. Never send a command through a foreign modal.
                var dismissed = _window.Dismiss();
                if (!dismissed.Success) return dismissed;
                ClearTextReport();
                var result = _owner._execute(Session, action) ?? throw new InvalidOperationException("The host command returned no result.");
                if (result.Success) _accepted = true;
                else
                {
                    Failure = result.Error!;
                    if (!_disposeAttempted)
                        Show(action == LocalRunHostResultAction.Retry ? "暂时无法重试，可取消返回选曲" : "未能返回选曲，请稍后重试");
                }
                return result;
            }
            catch (Exception error)
            {
                var failure = new OperationError(ErrorCode.InternalError, "The result action outcome is unknown: " + error.Message);
                MarkUnknown(failure);
                if (_page is not null) _owner._log?.TryLog(LogLevel.Error, "LOCAL result button failed.", error);
                if (!_disposeAttempted && _page is null)
                {
                    try { Show("操作未完成，请重新启动游戏"); }
                    catch (Exception notice) { _owner._log?.TryLog(LogLevel.Warning, "Could not reopen the stock result prompt.", notice); }
                }
                return Result.Fail(failure);
            }
            finally { --_actions; }
        }
        internal void MarkUnknown(OperationError failure)
        {
            ClearTextReport();
            Unknown = true; _ready = false; Failure ??= failure;
        }
        internal void ObserveWindow()
        {
            if (_disposeAttempted) return;
            if (_page is not null)
            {
                if (Unknown) return;
                if (_ready)
                {
                    if (!_accepted && _actions == 0) _page.ObserveMusic(Environment.TickCount64);
                    return;
                }
                try
                {
                    if (!_page.TryShow(_summary)) return;
                    _owner.RequireExactResult(Session, _result);
                    _ready = true;
                    ReportDisplay(_owner._log, FormattableString.Invariant($"LevelOver/{_result.Session.RunGeneration}/{_page.Scene}"),
                        "LevelOverControl.SetDetails");
                    _textReport?.Publish(local: true, null);
                }
                catch (Exception error)
                {
                    MarkUnknown(new(ErrorCode.InternalError, "LOCAL result page could not be verified: " + error.Message));
                    _owner._log?.TryLog(LogLevel.Warning, "LOCAL result page could not be verified.", error);
                }
                return;
            }
            if (_window is null) return;
            try
            {
                if (_window.IsAlive) return;
                // The public UI contract does not expose prior native cleanup
                // errors from an external scene/scope retirement. It cannot be
                // used to certify this presentation's disposal after the fact.
                MarkUnknown(new(ErrorCode.TargetExpired, "The result window expired outside its checked host cleanup."));
                Dispose();
            }
            catch (Exception error) { MarkUnknown(new(ErrorCode.InternalError, "Result window cleanup is unknown: " + error.Message)); }
        }
        public void Dispose()
        {
            _owner._main.VerifyAccess();
            // Publication deliberately precedes the first UI allocation. A
            // synchronous publish/backend callback must not end this owner
            // before Create has adopted all handles returned by that callback.
            if (_owner._busy) throw new InvalidOperationException("A result presentation cannot be disposed while its UI construction is in progress.");
            if (_page is not null)
            {
                if (Unknown) throw new InvalidOperationException("The LOCAL result page remains owned after failed cleanup.");
                if (_disposed) return;
                _disposeAttempted = true; _ready = false;
                try
                {
                    ClearTextReport();
                    _disposed = _page.TryClose();
                    if (_disposed && _owner._log is { } log)
                    {
                        var id = _result.Session;
                        log.TryLog(LogLevel.Info, "LocalResultPageRetired " + JsonSerializer.Serialize(new {
                            localSessionId = id.SessionId, id.RunGeneration, scene = _page.Scene
                        }));
                    }
                }
                catch (Exception error)
                {
                    MarkUnknown(new(ErrorCode.InternalError, "LOCAL result page cleanup failed: " + error.Message));
                    _owner._log?.TryLog(LogLevel.Warning, "LOCAL result page cleanup failed.", error);
                    throw;
                }
                return;
            }
            if (_disposeAttempted)
            {
                if (!_disposed || Unknown) throw new InvalidOperationException("Previous result UI cleanup is unknown and will not be retried.");
                return;
            }
            _disposeAttempted = true; _ready = false;
            ++_popupGeneration;
            ClearTextReport();
            try { _window?.Dispose(); _window = null; }
            catch (Exception error)
            {
                MarkUnknown(new(ErrorCode.InternalError, "Result UI cleanup failed: " + error.Message));
                throw new AggregateException("Result UI cleanup is unknown and remains owned without retry.", error);
            }
            _disposed = true;
            if (Unknown) throw new InvalidOperationException("Result presentation responsibility remains unknown after UI cleanup.");
        }
    }
}
