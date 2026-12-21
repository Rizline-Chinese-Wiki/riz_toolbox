using RizToolbox.Sdk;

namespace RizToolbox.Loader;

internal sealed class BackgroundPlayService
{
    private readonly IEventBus _events;
    private readonly HashSet<IPluginContext> _scopes = new(ReferenceEqualityComparer.Instance);
    private GameWindowActivation? _window;
    private IDisposable? _subscription;
    private string? _session;
    private long _revision;

    internal BackgroundPlayService(IEventBus events) => _events = events;
    internal IBackgroundPlayService ForPlugin(IPluginContext context) => new Request(this, context);

    // The host owns the one listener and the one window callback. Keeping the
    // listener in the first plugin's scope would disarm the remaining plugins
    // when that plugin is disabled or reloaded.
    private Result Join(IPluginContext context)
    {
        var lifecycle = context.GetService<IGameLifecycleService>(GameLifecycleCapabilityIds.Lifecycle);
        if (lifecycle.Service is null) return Result.Fail(lifecycle.Error!);
        var snapshot = lifecycle.Service.GetSnapshot();
        if (!snapshot.Success) return Result.Fail(snapshot.Error!);
        var current = snapshot.Value!;
        if (_scopes.Count != 0 && current.SessionId != _session)
            return Fail(ErrorCode.TargetExpired, "The game session changed during background playback.");

        try
        {
            if (_window is not { Attached: true }) _window = GameWindowActivation.Attach();
            _subscription ??= _events.Subscribe<GameLifecycleChange>(OnLifecycle);
            _session = current.SessionId;
            _revision = current.Revision;
            _window.SetScene(current.Scene);
            _scopes.Add(context);
            return Result.Ok();
        }
        catch
        {
            if (_scopes.Count == 0) Release();
            throw;
        }
    }

    private void OnLifecycle(GameLifecycleChange change)
    {
        if (change?.Snapshot is not { } state || state.SessionId != _session || state.Revision <= _revision) return;
        _revision = state.Revision;
        _window?.SetScene(state.Scene);
    }

    private void Release()
    {
        var subscription = _subscription;
        var window = _window;
        _subscription = null;
        _window = null;
        _session = null;
        try { subscription?.Dispose(); }
        finally { window?.Dispose(); }
    }

    private static Result Fail(ErrorCode code, string message) => Result.Fail(new OperationError(code, message, BackgroundPlayCapability.Id));

    private sealed class Request : IBackgroundPlayService, IDisposable
    {
        private readonly BackgroundPlayService _owner;
        private readonly IPluginContext _context;
        private bool _joined;

        internal Request(BackgroundPlayService owner, IPluginContext context)
        { _owner = owner; _context = context; }

        public Result EnableForScope()
        {
            if (!_context.MainThread.IsMainThread) return Fail(ErrorCode.WrongThread, "Enable on the Unity host thread.");
            if (_context is not IScopedPluginContext scoped || scoped.Lifetime.IsCancellationRequested)
                return Fail(ErrorCode.ScopeExpired, "The plugin scope has ended.");
            var existing = _owner._scopes.Contains(_context);
            if (existing && _owner._window is { Attached: true }) return Result.Ok();
            try
            {
                var joined = _owner.Join(_context);
                if (!joined.Success || existing) return joined;
                _joined = true;
                _context.Own(this);
                return Result.Ok();
            }
            catch (Exception error)
            {
                if (!existing) Dispose();
                return Fail(ErrorCode.CapabilityUnavailable, error.Message);
            }
        }

        public void Dispose()
        {
            if (!_joined) return;
            _joined = false;
            if (_owner._scopes.Remove(_context) && _owner._scopes.Count == 0) _owner.Release();
        }
    }
}
