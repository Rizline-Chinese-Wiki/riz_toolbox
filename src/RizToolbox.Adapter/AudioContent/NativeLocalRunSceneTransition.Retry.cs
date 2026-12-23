using RizToolbox.Runtime;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.AudioContent;

internal delegate void NativeLocalPauseRetry(Action<IntPtr> retainUnload);

internal interface ILocalRetrySceneBackend
{
    NativeLocalRunScene? StockTemporaryScene => null;
    NativeLocalRunScene BeginRetryUnload(NativeLocalRunScene level, Action? stopPaused);
}

internal sealed partial class NativeLocalRunSceneTransitionBackend
{
    private readonly NativeLocalPauseRetry? _stockRetry;
    public NativeLocalRunScene? StockTemporaryScene { get; private set; }

    // The pause path calls the game's Retry. The separate result-card
    // transition has no paused controller and cannot borrow this authority.
    public NativeLocalRunScene BeginRetryUnload(NativeLocalRunScene level, Action? stopPaused)
    {
        Check();
        if (_requested || _targetScene != NativeLocalRunReturnTransition.RetryScene || level.Name != "Level")
            throw new InvalidOperationException("Retry requires the exact original Level and a fresh transition.");
        _requested = true;
        return Observe(() =>
        {
            var before = ReadState();
            if (before.ActiveScene != level || before.Locked || before.AsyncOperation != 0 || !before.CurrentManager)
                throw new InvalidOperationException("The active Level changed before retry.");
            if (_stockRetry is not null)
            {
                if (stopPaused is not null) throw new InvalidOperationException("Stock Retry owns the paused stop.");
                _stockRetry(value => Root(2, value));
                var after = ReadState();
                var temporaryScene = after.ActiveScene;
                if (_roots[2] is null || _api.ObjectClass(_roots[2]!.Target) != _asyncClass
                    || !temporaryScene.Valid || !temporaryScene.Loaded || temporaryScene.Handle == level.Handle
                    || after != (before with { ActiveScene = temporaryScene }) || ReadScene(temporaryScene.Handle) != temporaryScene)
                    throw new InvalidOperationException("Stock Retry lost its original unload or newly activated scene.");
                StockTemporaryScene = temporaryScene;
                return temporaryScene;
            }
            const string scene = "UnityEngine.SceneManagement.Scene";
            var manager = _api.Class("UnityEngine.CoreModule.dll", "UnityEngine.SceneManagement", "SceneManager");
            var create = Method(manager, "CreateScene", new[] { "System.String" }, scene, true, 0x1559740);
            var activate = Method(manager, "SetActiveScene", new[] { scene }, "System.Boolean", true, 0x155A300);
            var unload = Method(manager, "UnloadSceneAsync", new[] { scene }, "UnityEngine.AsyncOperation", true, 0x155A420);
            var temporary = Value<NativeSceneHandle>(create, IntPtr.Zero, A.Ref(_roots[4]!.Target));
            var next = ReadScene(temporary.Handle);
            if (!next.Loaded || !next.Valid || next.Handle == level.Handle || next.Name != _targetScene
                || !Value<bool>(activate, IntPtr.Zero, A.Value(temporary)))
                throw new InvalidOperationException("Unity did not activate the fresh LOCAL retry scene.");
            var expected = before with { ActiveScene = next };
            if (ReadState() != expected || ReadScene(level.Handle) != level)
                throw new InvalidOperationException("Retry lost the original Level or the temporary scene.");
            stopPaused?.Invoke();
            if (ReadState() != expected || ReadScene(level.Handle) != level)
                throw new InvalidOperationException("The original Level was changed by another owner before unload.");
            var args = new[] { A.Value(new NativeSceneHandle(level.Handle)) };
            _arguments.Begin(args);
            try
            {
                _api.InvokeReferenceWithPublication(unload, IntPtr.Zero, value => Root(2, value), args);
                _arguments.Complete();
            }
            catch { if (_arguments.Count != 0) _arguments.Fail(); throw; }
            if (_api.ObjectClass(_roots[2]!.Target) != _asyncClass)
                throw new UnsupportedSignatureException("The retry unload did not publish Unity's AsyncOperation.");
            return next;
        });
    }
}
