using RizToolbox.Sdk;
using Change = RizToolbox.Sdk.OperationResult<RizToolbox.Sdk.ModActivationReceipt>;

namespace RizToolbox.Core;

/// <summary>Serializes player consent separately from UI dispatch. No mod receives the
/// confirmation handle or a way to send an answer. A pending request belongs to one activation.</summary>
public sealed partial class InstalledModManager
{
    private readonly PluginHost _host;
    private readonly Func<OperationError?> _saveFailure;
    private Pending? _pending;

    public InstalledModManager(PluginHost host, Func<OperationError?>? saveFailure = null)
        => (_host, _saveFailure) = (host, saveFailure ?? (() => null));

    public IInstalledModService ForPlugin(IPluginContext context) => new View(this, context);

    private sealed partial class View : IInstalledModService, IDisposable
    {
        private readonly InstalledModManager _owner;
        internal readonly IPluginContext Context;
        internal bool Expired => _disposed || Context is IScopedPluginContext scope && scope.Lifetime.IsCancellationRequested;
        private bool _disposed;

        internal View(InstalledModManager owner, IPluginContext context) => (_owner, Context) = (owner, context);

        public OperationResult<IReadOnlyList<InstalledMod>> Read()
        {
            Context.MainThread.VerifyAccess();
            return Expired ? OperationResult<IReadOnlyList<InstalledMod>>.Fail(ErrorCode.ScopeExpired, "Mod disabled.") :
                OperationResult<IReadOnlyList<InstalledMod>>.Ok(_owner._host.ReadInstalled());
        }

        public Task<Change> RequestActivationAsync(InstalledMod expected, bool enable)
        {
            Context.MainThread.VerifyAccess();
            return _owner.Request(this, expected, enable);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var option in _owner._toggles.Values.Where(x => ReferenceEquals(x.Owner, this)).ToArray())
                option.Withdraw();
            if (_owner._pending is { } p && ReferenceEquals(p.Author, this))
                _owner.Cancel(p, new(ErrorCode.ScopeExpired, "Requesting mod disabled."));
        }
    }

    private sealed record Pending(View Author, GameStateSnapshot Scene, IReadOnlyList<InstalledMod> Before,
        Action Commit, Action<OperationError> Reject, Toggle? Option)
    {
        public IUiChoiceHandle? Dialog;
        public UiChoiceAnswer? Answer;
    }

    private static GameStateSnapshot? Scene(View author)
    {
        var game = author.Context.GetService<IGameStateService>(GameCapabilityIds.Scenes);
        return game.Available && game.Service?.GetSnapshot().Value is
            { Scene: "LevelList", IsPlaying: false, RunId: null } snapshot ? snapshot : null;
    }

    private static bool Same(InstalledMod a, InstalledMod b) =>
        a.InstanceId == b.InstanceId && a.Id == b.Id && a.Version == b.Version && a.State == b.State &&
        a.DesiredEnabled == b.DesiredEnabled && a.ExplicitlyDisabled == b.ExplicitlyDisabled && a.Failure == b.Failure;

    private Task<Change> Request(View view, InstalledMod expected, bool enable)
    {
        static Task<Change> Fail(ErrorCode code, string message) => Task.FromResult(Change.Fail(code, message));
        if (view.Expired) return Fail(ErrorCode.ScopeExpired, "Requesting mod disabled.");
        if (expected is null) return Fail(ErrorCode.InvalidArgument, "Read an installed mod first.");
        if (_pending is not null) return Fail(ErrorCode.Conflict, "A player confirmation is already pending.");
        if (expected.Id == view.Context.PluginId)
            return Fail(ErrorCode.OperationUnsupported, "Use another manager or the Player to change this manager.");
        var before = _host.ReadInstalled();
        var target = before.FirstOrDefault(x => Same(x, expected));
        if (target is null) return Fail(ErrorCode.TargetExpired, "The selected package changed.");
        if (target.State is InstalledModState.Enabling or InstalledModState.Disabling ||
            (enable ? target is { DesiredEnabled:true, State:InstalledModState.Enabled } : target.ExplicitlyDisabled))
            return Fail(ErrorCode.Conflict, "No such transition is pending.");
        var count = before.Count(x => x.State == InstalledModState.Enabled && x.Requires.Contains(target.Id));
        string impact = enable ? "所需依赖会一并检查。" : count == 0 ? "保留模组配置。" :
            $"有 {count} 个运行中的模组直接依赖它，停用会影响这些模组及其依赖方。";
        var prompt = new UiChoicePrompt("activation-confirm", enable ? "确认启用模组" : "确认停用模组",
            $"{target.Id}  v{target.Version}\n{impact}\n请求来自 {view.Context.PluginId}");
        return Confirm(view, before, prompt, () => Activate(target, enable));
    }

    private Change Activate(InstalledMod expected, bool enable)
    {
        var saved = _saveFailure();
        var failure = _host.LatestLifecycleFailure;
        var changed = _host.SetDesiredEnabled(expected.Id, enable);
        var state = _host.ReadInstalled().Single(x => x.Id == expected.Id);
        var saveError = _saveFailure();
        if (saveError is not null && !ReferenceEquals(saved, saveError)) return Change.Fail(saveError);
        if (_host.LatestLifecycleFailure is { } error && !ReferenceEquals(failure, error)) return Change.Fail(error);
        if (!changed.Success && !(enable && changed.Error?.Retryable == true &&
            state is { State: InstalledModState.Waiting, DesiredEnabled:true })) return Change.Fail(changed.Error!);
        return Change.Ok(new(state, enable));
    }

    private Task<OperationResult<T>> Confirm<T>(View view, IReadOnlyList<InstalledMod> before,
        UiChoicePrompt prompt, Func<OperationResult<T>> commit, Toggle? option = null)
    {
        static Task<OperationResult<T>> Fail(ErrorCode code, string message)
            => Task.FromResult(OperationResult<T>.Fail(code, message));
        if (_pending is not null) return Fail(ErrorCode.Conflict, "A player confirmation is already pending.");
        if (Scene(view) is not { } scene) return Fail(ErrorCode.InvalidGameState, "Open song selection first.");
        var ui = view.Context.GetService<IOwnedUiService>(UiInputCapabilityIds.Windows);
        if (!ui.Available || ui.Service is null) return Fail(ErrorCode.CapabilityUnavailable, "Stock confirmation unavailable.");
        var source = new TaskCompletionSource<OperationResult<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var p = new Pending(view, scene, before, () => source.TrySetResult(commit()),
            error => source.TrySetResult(OperationResult<T>.Fail(error)), option);
        var opened = ui.Service.ShowChoice(prompt, answer =>
        {
            if (ReferenceEquals(_pending, p) && p.Answer is null) p.Answer = answer;
        });
        if (!opened.Success) return Task.FromResult(OperationResult<T>.Fail(opened.Error!));
        p.Dialog = opened.Value;
        _pending = p;
        return source.Task;
    }

    // Called before capability demand is recalculated, never from Button.Press or WindowControl.Submit.
    public void Pump()
    {
        if (_pending is not { } p) return;
        try
        {
            if (p.Author.Expired) { Cancel(p, new(ErrorCode.ScopeExpired, "Requesting mod disabled.")); return; }
            if (p.Answer is null && p.Dialog?.IsAlive == true) return;
            if (p.Answer != UiChoiceAnswer.Confirm)
            {
                Cancel(p, new(ErrorCode.Cancelled, "Player cancelled or left the window."));
                return;
            }
            var scene = Scene(p.Author);
            var current = _host.ReadInstalled();
            if (scene is null || scene.SessionId != p.Scene.SessionId || scene.SceneGeneration != p.Scene.SceneGeneration ||
                current.Count != p.Before.Count || !current.Zip(p.Before, Same).All(equal => equal))
            {
                Cancel(p, new(ErrorCode.TargetExpired, "The scene or installed mod state changed."));
                return;
            }
            p.Dialog?.Dispose();
            p.Dialog = null;
            if (!ReferenceEquals(_pending, p)) return;
            p.Commit();
            if (ReferenceEquals(_pending, p)) _pending = null;
        }
        catch (Exception ex) { Cancel(p, new(ErrorCode.InternalError, ex.Message)); }
    }

    private void Cancel(Pending p, OperationError error)
    {
        if (!ReferenceEquals(_pending, p)) return;
        _pending = null;
        try { p.Dialog?.Dispose(); }
        catch (Exception ex) { error = new(ErrorCode.InternalError, ex.Message); }
        p.Reject(error);
    }
}
