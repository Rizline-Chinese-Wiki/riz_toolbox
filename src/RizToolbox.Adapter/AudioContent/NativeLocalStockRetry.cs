using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.AudioContent;

/// <summary>Reuse NormalModeInLevelController.Retry and the existing Start observer.
/// The scene owner adopts the original unload. Unity must never run LoadLevel
/// for a local metadata record, which has no stock Addressables asset.</summary>
internal static class NativeLocalStockRetry
{
    internal static void Run(NativeRuntime api, ExactHookBroker broker, IntPtr module,
        LocalRunLaunchCommitState launch, IntPtr controller, IntPtr manager, Action<IntPtr> retainUnload)
    {
        var target = ExactHookBroker.LocalRetryTarget.Resolve(api, module, LocalContentBuild.Fingerprint);
        var outer = target.Iterator;
        var gameManager = api.Class("Assembly-CSharp.dll", "", "GameManager");
        if (manager == IntPtr.Zero || api.ObjectClass(manager) != gameManager
            || api.ReadStatic<IntPtr>(gameManager, "Instance") != manager)
            throw new InvalidOperationException("Stock pause Retry lost its original GameManager.");
        var metadataClass = api.Class("Assembly-CSharp.dll", "", "LevelMetadata");
        var operationClass = api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "AsyncOperation");
        api.RequireInstanceFieldLayout(outer, "<>1__state", "System.Int32", 0x10);
        api.RequireInstanceFieldLayout(outer, "<>2__current", "System.Object", 0x18);
        api.RequireInstanceFieldLayout(outer, "<>4__this", "NormalModeInLevelController", 0x20);
        api.RequireInstanceFieldLayout(outer, "unloadScene", "UnityEngine.AsyncOperation", 0x30);
        var graph = launch.Read();
        var session = launch.Registry.Read(launch.Session);
        if (controller == IntPtr.Zero || graph.Controller != controller.ToInt64()
            || api.ObjectClass(controller) != target.Command.DeclaringClass
            || session.Identity != graph.Identity || session.ControllerIdentity != graph.Controller
            || session.Phase != LocalRunSessionPhase.Returning || session.MetadataIdentity != launch.MetadataIdentity
            || !session.ReturnRequested || !session.ProviderWithdrawn || session.ProtectionRetired || session.CleanupAttempted
            || session.ResultCallClaimed || session.Result is not null || graph.EarlyTerminal
            || !ReferenceEquals(launch.Registry.FindProtectedSession(LocalBoundaryKind.ControllerRetry, graph.Controller), launch.Session))
            throw new InvalidOperationException("Stock pause Retry requires this exact protected, returning LOCAL controller.");

        IntPtr Field(IntPtr owner, string name) => api.ReadWithPublication<IntPtr>(owner, name);
        var parameters = Field(controller, "LevelParams");
        var metadata = parameters == IntPtr.Zero ? IntPtr.Zero : Field(parameters, "metadata");
        var pause = Field(controller, "pauseUIControl");
        if (metadata == IntPtr.Zero || api.ObjectClass(metadata) != metadataClass || metadata.ToInt64() != launch.MetadataIdentity
            || pause == IntPtr.Zero || Field(pause, "normalModeInLevelController") != controller
            || !api.ReadWithPublication<bool>(pause, "_pausing") || api.ReadWithPublication<bool>(pause, "_over"))
            throw new InvalidOperationException("Stock Retry lost the exact paused LOCAL parameters.");
        void Handoff(IntPtr iterator)
        {
            AdoptUnload(api, iterator, outer, controller, operationClass, retainUnload);
            if (Field(controller, "LevelParams") != parameters || Field(parameters, "metadata") != metadata)
                throw new InvalidOperationException("The LOCAL parameters changed during the original unload.");
        }
        broker.RunLocalPauseRetry(target, controller, manager,
            () => api.InvokeVoidWithPublication(target.Command.MethodInfo, controller), Handoff);
    }

    internal static void AdoptUnload(NativeRuntime api, IntPtr iterator, IntPtr outer,
        IntPtr controller, IntPtr operationClass, Action<IntPtr> retainUnload)
    {
        IntPtr Field(string name) => api.ReadWithPublication<IntPtr>(iterator, name);
        if (controller == IntPtr.Zero || iterator == IntPtr.Zero)
            throw new InvalidOperationException("Stock Retry requires a live controller and iterator.");
        using var root = api.Root(iterator);
        if (root.Target != iterator || api.ObjectClass(iterator) != outer || Field("<>4__this") != controller
            || api.ReadWithPublication<int>(iterator, "<>1__state") != 0 || Field("<>2__current") != IntPtr.Zero)
            throw new InvalidOperationException("Stock Retry must submit a fresh iterator for the exact paused controller.");

        // This private, not-yet-started instance belongs solely to Retry.
        // MoveNext on 27110683 returns false for -1. The original Start
        // still executes, without running the stock Addressables/quit tail.
        api.WriteExact(root, outer, "<>1__state", "System.Int32", NativeRuntime.Arg.Value(-1));
        if (api.ReadWithPublication<int>(iterator, "<>1__state") != -1
            || Field("<>2__current") != IntPtr.Zero || Field("<>4__this") != controller)
            throw new InvalidOperationException("Stock Retry iterator did not confirm its terminal state.");
        var operation = Field("unloadScene");
        if (operation == IntPtr.Zero || api.ObjectClass(operation) != operationClass)
            throw new InvalidOperationException("Stock Retry did not publish the Level unload.");
        retainUnload(operation);
    }
}
