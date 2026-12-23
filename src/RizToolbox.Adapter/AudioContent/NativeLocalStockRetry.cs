using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.AudioContent;

/// <summary>Reuse NormalModeInLevelController.Retry through its first stock yield.
/// The scene owner adopts the original unload. Unity must never run LoadLevel
/// for a local metadata record, which has no stock Addressables asset.</summary>
internal static class NativeLocalStockRetry
{
    internal static void Run(NativeRuntime api, ExactHookBroker broker, IntPtr module,
        LocalRunLaunchCommitState launch, IntPtr controller, Action<IntPtr> retainUnload)
    {
        var target = ExactHookBroker.LocalRetryTarget.Resolve(api, module, LocalContentBuild.Fingerprint);
        var outer = target.Move.DeclaringClass;
        var loader = api.NestedClass(target.Command.DeclaringClass, "<LoadLevel>d__119");
        var metadataClass = api.Class("Assembly-CSharp.dll", "", "LevelMetadata");
        var operationClass = api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "AsyncOperation");
        foreach (var type in new[] { outer, loader })
        {
            api.RequireInstanceFieldLayout(type, "<>1__state", "System.Int32", 0x10);
            api.RequireInstanceFieldLayout(type, "<>2__current", "System.Object", 0x18);
        }
        api.RequireInstanceFieldLayout(outer, "<>4__this", "NormalModeInLevelController", 0x20);
        api.RequireInstanceFieldLayout(outer, "unloadScene", "UnityEngine.AsyncOperation", 0x30);
        api.RequireInstanceFieldLayout(loader, "metadata", "LevelMetadata", 0x20);
        api.RequireInstanceFieldLayout(loader, "<>4__this", "NormalModeInLevelController", 0x30);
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
        var operation = IntPtr.Zero;
        bool Owns(IntPtr iterator) => iterator != IntPtr.Zero && api.ObjectClass(iterator) == outer
            && Field(iterator, "<>4__this") == controller;
        void CaptureUnload(IntPtr iterator)
        {
            if (api.ReadWithPublication<int>(iterator, "<>1__state") != 0 || Field(iterator, "<>2__current") != IntPtr.Zero
                || Field(controller, "LevelParams") != parameters || Field(parameters, "metadata") != metadata)
                throw new InvalidOperationException("Stock Retry must start at state zero with unchanged LOCAL parameters.");
            operation = Field(iterator, "unloadScene");
            if (operation == IntPtr.Zero || api.ObjectClass(operation) != operationClass)
                throw new InvalidOperationException("Stock Retry did not publish the Level unload.");
            retainUnload(operation);
        }
        void VerifyYield(IntPtr iterator)
        {
            var child = Field(iterator, "<>2__current");
            if (!Owns(iterator) || Field(iterator, "unloadScene") != operation
                || api.ReadWithPublication<int>(iterator, "<>1__state") != 1
                || child == IntPtr.Zero || api.ObjectClass(child) != loader
                || Field(child, "<>4__this") != controller || Field(child, "metadata") != metadata
                || api.ReadWithPublication<int>(child, "<>1__state") != 0 || Field(child, "<>2__current") != IntPtr.Zero)
                throw new InvalidOperationException("Stock Retry did not yield its unopened loader for the exact LOCAL metadata.");
        }
        broker.RunLocalPauseRetry(target, controller,
            () => api.InvokeVoidWithPublication(target.Command.MethodInfo, controller), Owns, CaptureUnload, VerifyYield);
    }
}
