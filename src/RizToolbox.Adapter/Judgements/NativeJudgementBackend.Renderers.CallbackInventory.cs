using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;

namespace RizToolbox.Adapter.Judgements;

internal sealed partial class NativeJudgementBackend
{
    private sealed partial class NativeSeekRendererAccess
    {
        private StockRendererEventInventory ReadStockRendererEventInventory(long owner, string field,
            NativeRuntime.RootHandle eventRoot, IReadOnlyList<StockRendererPersistentCall> expected,
            NativeTweenSourceMetadata metadata, IntPtr module, StockRendererEventScope scope)
        {
            var eventClass = ClassOf(eventRoot);
            if (eventClass != metadata.OnComplete.FieldClass && (eventClass != metadata.OnTween.FieldClass || expected.Count != 0))
                throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.StockGraphMismatch);
            var graph = Native(() => _owner._api.ReadRootedUnityEventGraph(eventRoot, eventClass, Adopt));
            if (StockRendererEventInventory.CacheMismatch(graph, expected.Count) is { } condition)
                throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.EventCacheMismatch,
                    new(scope, field, condition, expected.Count, graph.PersistentGroupCalls.Count, graph.PersistentCalls.Count,
                        graph.RuntimeCalls.Count, graph.ExecutingCalls.Count, graph.CallsDirty, graph.NeedsUpdate));
            var cached = new StockRendererCachedListener[graph.PersistentCalls.Count];
            if (cached.Length > 0)
            {
                var invokable = Native(() => _owner._api.Class("UnityEngine.CoreModule.dll", "UnityEngine.Events", "InvokableCall"));
                var action = Native(() => _owner._api.Class("UnityEngine.CoreModule.dll", "UnityEngine.Events", "UnityAction"));
                for (var index = 0; index < cached.Length; ++index)
                {
                    var invokableRoot = Root(graph.PersistentCalls.Items[index]);
                    if (ClassOf(invokableRoot) != invokable)
                        throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.ListenerDelegateMismatch);
                    var delegateAddress = ReferenceToken(invokableRoot, invokable, "Delegate", "UnityEngine.Events.UnityAction", 0x10);
                    var role = expected[index];
                    var rva = role.Method switch
                    {
                        "StartEvents" => 0x38a460, "SetDirty" => 0x3f7d10,
                        "Play" => 0x3956f0, "ReturnToPool" => 0x3f7ce0,
                        _ => throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.ListenerDelegateMismatch)
                    };
                    var receiverClass = ClassOf(Root(role.Target));
                    var method = Native(() => _owner._api.InspectDeclaredMethod(receiverClass,
                        role.Method, Array.Empty<string>(), "System.Void", module));
                    if (method.Entry?.Rva != rva || !IsDirectStockRendererDelegate(delegateAddress, action, role.Target, method, module))
                        throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.ListenerDelegateMismatch);
                    cached[index] = new(invokableRoot.Target.ToInt64(), delegateAddress, role.Target, method.MethodInfo.ToInt64());
                }
            }
            return new(owner, field, graph, Array.AsReadOnly(cached));
        }

        private bool IsDirectStockRendererDelegate(long address, IntPtr delegateClass, long receiver, NativeMetadataMethod expected, IntPtr module)
        {
            if (address == 0 || receiver == 0 || expected.Entry is not { } entry || expected.GenericMethod
                || expected.InflatedMethod || (expected.Flags & (0x10 | 0x40 | 0x400)) != 0) return false;
            var action = Root(address);
            var leaf = Native(() => _owner._api.InspectRootedDelegateMethod(action, delegateClass, module));
            // Stock closed-instance delegate constructors use the actual
            // method pointer both for method_ptr and invoke_impl, and put
            // the real object receiver in method_code (the supplied RCX).
            return !leaf.Virtual && !leaf.Multicast && leaf.Target.ToInt64() == receiver
                && leaf.Method.MethodInfo == expected.MethodInfo && leaf.MethodPointer == entry.Address
                && leaf.InvokeImplementation == entry.Address && leaf.MethodCode.ToInt64() == receiver;
        }
    }
}
