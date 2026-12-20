using RizToolbox.Sdk;
using Reload = RizToolbox.Sdk.OperationResult<RizToolbox.Sdk.ModReloadReceipt>;

namespace RizToolbox.Core;

public sealed partial class InstalledModManager
{
    // Only the Loader supplies the implementation. A mod can request an installed ID,
    // never provide a path, executable bytes, a delegate, or an answer to the prompt.
    internal sealed record StagedReload(string Id, string Sha256, Func<OperationResult> Apply);
    internal Func<string, Task<OperationResult<StagedReload>>>? PrepareReplacement { get; init; }

    private sealed partial class View
    {
        public Task<Reload> RequestReloadAsync(InstalledMod expected)
        {
            Context.MainThread.VerifyAccess();
            return _owner.RequestReload(this, expected);
        }
    }

    private Task<Reload> RequestReload(View view, InstalledMod expected)
    {
        static Task<Reload> Fail(ErrorCode code, string message) => Task.FromResult(Reload.Fail(code, message));
        if (view.Expired) return Fail(ErrorCode.ScopeExpired, "Requesting mod disabled.");
        if (expected is null) return Fail(ErrorCode.InvalidArgument, "Read an installed mod first.");
        if (PrepareReplacement is null ||
            !view.Context.GetService<IDeveloperDiagnosticsService>(DeveloperCapabilityIds.Inspect).Available)
            return Fail(ErrorCode.OperationUnsupported, "Reload requires a Developer session with diagnostics.");
        if (_pending is not null) return Fail(ErrorCode.Conflict, "A player confirmation is already pending.");
        if (expected.Id == view.Context.PluginId)
            return Fail(ErrorCode.OperationUnsupported, "A mod cannot replace itself.");
        if (Scene(view) is not { } scene) return Fail(ErrorCode.InvalidGameState, "Open the main menu or song selection first.");
        var before = _host.ReadInstalled();
        var target = before.FirstOrDefault(x => Same(x, expected));
        if (target is null) return Fail(ErrorCode.TargetExpired, "The selected package changed.");
        if (target is not { ExplicitlyDisabled:true, DesiredEnabled:false, State:InstalledModState.Disabled })
            return Fail(ErrorCode.Conflict, "Explicitly disable the mod before reloading.");

        var source = new TaskCompletionSource<Reload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var staging = PrepareReplacement(target.Id);
        // Only Pump can run this closure, after observing a completed task and a
        // separate confirmation. It uses the same immutable image that supplied the hash.
        void Commit()
        {
            var prepared = staging.GetAwaiter().GetResult().Value!;
            var applied = prepared.Apply();
            source.TrySetResult(applied.Success
                ? Reload.Ok(new(_host.ReadInstalled().Single(x => x.Id == target.Id), prepared.Sha256))
                : Reload.Fail(applied.Error!));
        }
        _pending = new Pending(view, scene, before, Commit, e => source.TrySetResult(Reload.Fail(e)), null)
            { Preparing = staging };
        return source.Task;
    }

    private void FinishStaging(Pending p)
    {
        var task = p.Preparing!;
        if (!task.IsCompleted) return;
        p.Preparing = null;
        var staged = task.GetAwaiter().GetResult();
        if (!staged.Success) { Cancel(p, staged.Error!); return; }
        if (!Unchanged(p))
        {
            Cancel(p, new(ErrorCode.TargetExpired, "The scene or installed mod state changed."));
            return;
        }
        var image = staged.Value!;
        OpenConfirmation(p, new("reload-confirm", "确认加载新 DLL",
            $"{image.Id}\nSHA-256  {image.Sha256[..16]}…\n将执行新代码。重载后仍停用。\n请求来自 {p.Author.Context.PluginId}"));
    }
}
