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
    internal StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason reason,
        StockRendererEventCacheMismatch? eventCache = null, StockRendererListenerFailure? listener = null, Exception? inner = null)
        : base(null, inner)
    {
        Reason = reason;
        EventCache = eventCache;
        Listener = listener;
    }
    internal StockRendererCallbackInventoryReason Reason { get; }
    internal StockRendererEventCacheMismatch? EventCache { get; }
    internal StockRendererListenerFailure? Listener { get; }
}

internal enum StockRendererEventScope { Prefab, Instance }
internal enum StockRendererListenerStage { InvokableClass, DeclaredMethod, DelegateField, DelegateProjection, DelegateReadback }
internal sealed record StockRendererListenerFailure(StockRendererEventScope Scope, string Field, int Slot, StockRendererListenerStage Stage);

internal enum StockRendererEventCacheCondition
{
    LogicalCountMismatch,
    SerializedCountMismatch,
    RuntimeListenersPresent,
    DirtyPersistentCacheNotEmpty,
    MaterializedPersistentCountMismatch,
    CleanExecutingCountMismatch,
    CleanExecutingOrderMismatch,
    PendingExecutingCountExceedsPersistent,
    PendingExecutingNotPersistentPrefix
}

internal sealed record StockRendererEventCacheMismatch(StockRendererEventScope Scope, string Field,
    StockRendererEventCacheCondition Condition, int Expected, int SerializedCount, int PersistentCount,
    int RuntimeCount, int ExecutingCount, bool CallsDirty, bool NeedsUpdate);

internal sealed record StockRendererCachedListener(long Invokable, long Delegate, long Receiver, long Method);

internal sealed record StockRendererEventInventory(long Owner, string Field, NativeSingleEventGraph Graph,
    IReadOnlyList<StockRendererCachedListener> CachedListeners)
{
    internal static StockRendererEventCacheCondition? CacheMismatch(NativeSingleEventGraph graph, int expected)
    {
        var serialized = graph.PersistentGroupCalls;
        var persistent = graph.PersistentCalls;
        var runtime = graph.RuntimeCalls;
        var executing = graph.ExecutingCalls;
        // Items is the entire rooted backing array. Unity dispatches only the first Count entries.
        static bool ExceedsStorage(NativeSingleExecutingList list) => list.Count < 0 || list.Count > list.Items.Count;
        if (ExceedsStorage(serialized) || ExceedsStorage(persistent) || ExceedsStorage(runtime) || ExceedsStorage(executing))
            return StockRendererEventCacheCondition.LogicalCountMismatch;
        if (serialized.Count != expected) return StockRendererEventCacheCondition.SerializedCountMismatch;
        if (runtime.Count != 0) return StockRendererEventCacheCondition.RuntimeListenersPresent;
        if (graph.CallsDirty ? persistent.Count != 0 : persistent.Count != expected)
            return graph.CallsDirty ? StockRendererEventCacheCondition.DirtyPersistentCacheNotEmpty
                : StockRendererEventCacheCondition.MaterializedPersistentCountMismatch;
        if (!graph.NeedsUpdate && executing.Count != persistent.Count)
            return StockRendererEventCacheCondition.CleanExecutingCountMismatch;
        if (executing.Count > persistent.Count) return StockRendererEventCacheCondition.PendingExecutingCountExceedsPersistent;
        for (var i = 0; i < executing.Count; ++i)
            if (executing.Items[i] != persistent.Items[i])
                return graph.NeedsUpdate ? StockRendererEventCacheCondition.PendingExecutingNotPersistentPrefix
                    : StockRendererEventCacheCondition.CleanExecutingOrderMismatch;
        return null;
    }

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
