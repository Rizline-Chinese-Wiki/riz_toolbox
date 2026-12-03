using RizToolbox.Runtime;

namespace RizToolbox.Adapter.Gameplay;

internal enum StockRendererCallbackInventoryReason
{
    ExecuteProbeUnavailable,
    ExactExecuteReturnMissing,
    ManagerQueuesUnavailable,
    ManagerNotRegistered,
    SiblingStillActive,
    SiblingStillQueued,
    ManagerDelegateMismatch,
    StockGraphMismatch,
    EventCacheMismatch,
    ListenerDelegateMismatch,
    ManagerReadNotAllowed,
    PrefabReadNotAllowed,
    InstanceReadNotAllowed,
    RendererReadNotAllowed,
    ChangedDuringRead,
    Verified
}

internal sealed class StockRendererCallbackInventoryMismatch : Exception
{
    internal StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason reason) => Reason = reason;
    internal StockRendererCallbackInventoryReason Reason { get; }
}

internal sealed record StockRendererCachedListener(long Invokable, long Delegate, long Receiver, long Method);

internal sealed record StockRendererEventInventory(long Owner, string Field, NativeSingleEventGraph Graph,
    IReadOnlyList<StockRendererCachedListener> CachedListeners)
{
    internal static bool HasStockCacheShape(NativeSingleEventGraph graph, int expected)
        => graph.PersistentGroupCalls.Count == expected && graph.RuntimeCalls.Count == 0 && graph.RuntimeCalls.Items.Count == 0
            && graph.PersistentGroupCalls.Items.Count == expected && graph.PersistentCalls.Items.Count == graph.PersistentCalls.Count
            && graph.ExecutingCalls.Items.Count == graph.ExecutingCalls.Count
            && graph.ExecutingCalls.Items.SequenceEqual(graph.PersistentCalls.Items)
            && (graph.PersistentCalls.Count == expected || graph.CallsDirty && graph.PersistentCalls.Count == 0);

    internal bool Same(StockRendererEventInventory other)
        => Owner == other.Owner && Field == other.Field
            && Graph.Event == other.Graph.Event && Graph.Calls == other.Graph.Calls
            && Graph.PersistentGroup == other.Graph.PersistentGroup && Graph.CallsDirty == other.Graph.CallsDirty
            && Graph.NeedsUpdate == other.Graph.NeedsUpdate && SameList(Graph.PersistentGroupCalls, other.Graph.PersistentGroupCalls)
            && SameList(Graph.PersistentCalls, other.Graph.PersistentCalls) && SameList(Graph.RuntimeCalls, other.Graph.RuntimeCalls)
            && SameList(Graph.ExecutingCalls, other.Graph.ExecutingCalls) && CachedListeners.SequenceEqual(other.CachedListeners);

    private static bool SameList(NativeSingleExecutingList a, NativeSingleExecutingList b)
        => a.List == b.List && a.Array == b.Array && a.Count == b.Count && a.Version == b.Version
            && a.Items.SequenceEqual(b.Items);
}

// Current inputs only. Historical Play, enqueue, delayed work and original
// callback retirement remain separate evidence, even if this inventory is stable.
internal sealed record StockRendererCallbackInventory(SeekRendererExecuteReturnEvidence Execution, long AddTweenDelegate,
    IReadOnlyList<StockRendererEventInventory> Prefab, IReadOnlyList<StockRendererEventInventory> Instance)
{
    internal static bool IsRequested(IReadOnlyList<string>? processArguments = null)
        => NativeSeekRendererBorrowWindow.IsExecuteProbeRequested(processArguments)
            && NativeSeekRendererBorrowWindow.IsAppearProbeRequested(processArguments);

    internal static StockRendererCallbackInventoryReason? MissingPrerequisite(SeekRendererExecuteManagerQueueEvidence? manager)
        => manager switch
        {
            null => StockRendererCallbackInventoryReason.ManagerQueuesUnavailable,
            { CurrentlyRegistered: false } => StockRendererCallbackInventoryReason.ManagerNotRegistered,
            { SiblingsMarkedOver: false } => StockRendererCallbackInventoryReason.SiblingStillActive,
            { Occurrences.Count: > 0 } => StockRendererCallbackInventoryReason.SiblingStillQueued,
            _ => null
        };

    internal bool Same(StockRendererCallbackInventory other)
        => Execution == other.Execution && AddTweenDelegate == other.AddTweenDelegate
            && SameEvents(Prefab, other.Prefab) && SameEvents(Instance, other.Instance);

    private static bool SameEvents(IReadOnlyList<StockRendererEventInventory> a, IReadOnlyList<StockRendererEventInventory> b)
        => a.Count == b.Count && a.Zip(b).All(pair => pair.First.Same(pair.Second));
}
