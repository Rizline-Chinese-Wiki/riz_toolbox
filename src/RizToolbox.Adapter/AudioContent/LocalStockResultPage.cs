using RizToolbox.Sdk;

namespace RizToolbox.Adapter.AudioContent;

internal interface ILocalStockResultBackend
{
    int CurrentLevel();
    int ResultScene();
    int ControllerScene(long receiver);
    bool IsUnrelatedScene(int scene);
    IDisposable RetainController(long receiver);
    void Load();
    bool Loaded { get; }
    void Show(long receiver, LocalRunCapturedResult result, LocalRunSessionSnapshot run, LocalRunDisplay display, string summary);
    long? MusicWaitStarted { get; }
    void CheckMusic(LocalRunSessionSnapshot run);
    void CancelMusicWait(string reason);
    bool TryPress(LocalRunHostResultAction action);
    void BeginExit(int scene, LocalRunSessionIdentity run, LocalRunHostResultAction? action);
    bool ExitComplete { get; }
    void Unload(int scene);
    bool Unloaded { get; }
    void Release();
}

/// <summary>Loads the game's LevelOver UI above an ended LOCAL Level. The exact
/// Start receiver must be identified and adopted before any persistence logic.
/// Leave the original Level active until the result scene and its controls leave.</summary>
internal sealed class LocalStockResultPage
{
    private enum Phase { Initial, Loading, Binding, Bound, Drawing, Visible, StartingExit, Exiting, Unloading, Closed, Unknown }
    private readonly IMainThreadDispatcher _main;
    private readonly LocalRunProtectionHost _host;
    private readonly LocalRunSessionRegistry.SessionHandle _session;
    private readonly LocalRunCapturedResult _result;
    private readonly ILocalStockResultBackend _backend;
    private IDisposable? _unpublishedRoot;
    private Phase _phase;
    private int _level;
    private long _deadline, _nextMusicCheck;
    internal const int MusicWaitLimitMs = 20_000;
    private const int MusicCheckIntervalMs = 250;
    private LocalRunHostResultAction? _pressing;
    private bool _sent;
    internal Func<LocalRunHostResultAction?>? AcceptedAction { get; init; }
    internal bool Ready => _phase == Phase.Visible;
    internal bool IsFadingFor(LocalRunSessionRegistry.SessionHandle run)
        => ReferenceEquals(run, _session) && _phase == Phase.Exiting;
    internal long Receiver { get; private set; }
    internal int Scene { get; private set; }

    internal LocalStockResultPage(IMainThreadDispatcher main, LocalRunProtectionHost host,
        LocalRunSessionRegistry.SessionHandle session, LocalRunCapturedResult result, ILocalStockResultBackend backend)
        => (_main, _host, _session, _result, _backend) = (main, host, session, result, backend);

    private LocalRunSessionSnapshot Current(bool returning = false)
    {
        var run = _host.Sessions.Read(_session);
        if (run.Phase != (returning ? LocalRunSessionPhase.Returning : LocalRunSessionPhase.ResultReady)
            || !ReferenceEquals(run.Result, _result) || run.Identity != _result.Session || run.MetadataIdentity == 0
            || run.ControllerIdentity == 0 || run.ReturnRequested != returning || run.CleanupAttempted
            || run.ProtectionRetired || run.Failure is not null || run.ResultSceneIdentity != Receiver
            || run.ResultSceneGeneration != (Receiver == 0 ? 0 : _result.Session.RunGeneration))
            throw new InvalidOperationException("The LOCAL page requires its own retained result and scene.");
        return run;
    }

    internal void Open()
    {
        _main.VerifyAccess();
        if (_phase != Phase.Initial) throw new InvalidOperationException("The LOCAL results load is one-shot.");
        Current();
        _level = _backend.CurrentLevel();
        if (_level == 0 || _backend.ResultScene() != 0 || _session.Display is null)
            throw new InvalidOperationException("Expected Level with no existing LevelOver scene.");
        _host.AwaitResultPage(this);
        _phase = Phase.Loading;
        _deadline = Environment.TickCount64 + 60_000;
        try { _backend.Load(); }
        catch { _phase = Phase.Unknown; throw; }
    }

    // Called by the pre-original LevelOverControl.Start policy. A mismatched
    // scene, lost owner or failed retention is a fault, never permission to save.
    internal bool TryBindStart(long receiver)
    {
        _main.VerifyAccess();
        if (_phase is Phase.Unknown or Phase.Binding)
            throw new InvalidOperationException("Unexpected LOCAL result scene Start.");
        try
        {
            var scene = _backend.ResultScene();
            var ownerScene = _backend.ControllerScene(receiver);
            if (scene != 0 && scene != _level && ownerScene != 0 && ownerScene != _level && scene != ownerScene
                && _level == _backend.CurrentLevel() && _backend.IsUnrelatedScene(ownerScene)) return false;
            if (_phase != Phase.Loading || receiver == 0 || scene == 0 || scene == _level
                || _level != _backend.CurrentLevel() || scene != ownerScene)
                throw new InvalidOperationException("The result controller does not belong to the new LevelOver scene.");
            _phase = Phase.Binding;
            Current();
            _unpublishedRoot = _backend.RetainController(receiver);
            if (scene != _backend.ResultScene() || scene != _backend.ControllerScene(receiver)
                || _level != _backend.CurrentLevel())
                throw new InvalidOperationException("The LOCAL result scene changed during controller retention.");
            var run = Current();
            _host.Sessions.BindResultScene(_session, receiver, run.Identity.RunGeneration, _unpublishedRoot);
            _unpublishedRoot = null;
            Receiver = receiver; Scene = scene;
            _phase = Phase.Bound;
            return true;
        }
        catch { _phase = Phase.Unknown; throw; }
    }

    private void RequireScene()
    {
        if (Scene == 0 || Scene != _backend.ResultScene() || _level != _backend.CurrentLevel()
            || _backend.ControllerScene(Receiver) != Scene)
            throw new InvalidOperationException("The original Level or LOCAL result page was replaced.");
    }

    internal bool TryShow(string summary)
    {
        _main.VerifyAccess();
        if (Ready) return true;
        try
        {
            if (Environment.TickCount64 > _deadline)
                throw new TimeoutException("The LOCAL result page did not enter its protected Start.");
            if (_phase == Phase.Loading) return false;
            if (_phase != Phase.Bound) throw new InvalidOperationException("The LOCAL result page was not bound.");
            if (!_backend.Loaded) return false;
            var run = Current();
            RequireScene();
            _phase = Phase.Drawing;
            _backend.Show(Receiver, _result, run, _session.Display!, summary);
            RequireScene(); Current();
            _phase = Phase.Visible;
            return true;
        }
        catch { _phase = Phase.Unknown; throw; }
    }

    // A failed chart may still be audible. Nothing in this optional handoff
    // should block the first draw, ordinary buttons or scene retirement.
    internal void ObserveMusic(long now)
    {
        if (!Ready || _backend.MusicWaitStarted is not long since) return;
        _main.VerifyAccess();
        try
        {
            if (_host.StopRequested || _sent || _pressing is not null || AcceptedAction?.Invoke() is not null)
            {
                _backend.CancelMusicWait("result action or shutdown requested");
                return;
            }
            if (now - since >= MusicWaitLimitMs)
            {
                _backend.CancelMusicWait("level audio did not become idle in time");
                return;
            }
            if (now - since < MusicCheckIntervalMs || now < _nextMusicCheck) return;
            _nextMusicCheck = now + MusicCheckIntervalMs;
            RequireScene();
            _backend.CheckMusic(Current());
        }
        catch (Exception error)
        {
            _backend.CancelMusicWait(error.Message);
        }
    }

    // A player can press either button. An SDK request must come back through
    // that same button, on this page, before the next run can take ownership.
    internal bool Accepts(long receiver, LocalBoundaryKind command)
    {
        if (!Ready || receiver != Receiver || _sent) return false;
        return command switch {
            LocalBoundaryKind.ResultRetry => _pressing is null or LocalRunHostResultAction.Retry,
            LocalBoundaryKind.ResultBack => _pressing is null or LocalRunHostResultAction.Return,
            _ => false
        };
    }

    internal Result Press(LocalRunHostResultAction action)
    {
        _main.VerifyAccess();
        if (!Ready || _sent || _pressing is not null || !Enum.IsDefined(typeof(LocalRunHostResultAction), action))
            return Result.Fail(new(ErrorCode.Conflict, "The LOCAL result button is unavailable for dispatch."));
        _pressing = action;
        try
        {
            Current();
            RequireScene();
            if (!_backend.TryPress(action))
                return Result.Fail(new(ErrorCode.NotReady, "The original result button is not interactive yet.", Retryable: true));
            _sent = true;
            return Result.Ok();
        }
        catch { _phase = Phase.Unknown; throw; }
        finally { _pressing = null; }
    }

    internal bool TryClose()
    {
        _main.VerifyAccess();
        if (_phase == Phase.Closed) return true;
        if (_pressing is not null || _phase == Phase.StartingExit) return false;
        if (_phase is not (Phase.Visible or Phase.Exiting or Phase.Unloading))
            throw new InvalidOperationException("The LOCAL result page is unavailable for retirement.");
        try
        {
            Current(returning: true);
            if (_phase == Phase.Visible)
            {
                RequireScene();
                _phase = Phase.StartingExit;
                _backend.CancelMusicWait("result page exiting");
                _backend.BeginExit(Scene, _result.Session, AcceptedAction?.Invoke());
                _phase = Phase.Exiting;
            }
            if (_phase == Phase.Exiting)
            {
                RequireScene();
                if (!_backend.ExitComplete) return false;
                _phase = Phase.Unloading;
                _deadline = Environment.TickCount64 + 60_000;
                _backend.Unload(Scene);
            }
            if (Environment.TickCount64 > _deadline)
                throw new TimeoutException("The LOCAL result page still owns its scene or persistent buttons.");
            if (!_backend.Unloaded) return false;
            if (_backend.ResultScene() != 0 || _level != _backend.CurrentLevel())
                throw new InvalidOperationException("LevelOver unload did not preserve the original Level.");
            _backend.Release();
            _host.ReleaseResultPage(this);
            _phase = Phase.Closed;
            return true;
        }
        catch { _phase = Phase.Unknown; throw; }
    }
}
