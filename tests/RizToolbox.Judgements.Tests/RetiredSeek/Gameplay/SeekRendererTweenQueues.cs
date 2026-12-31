namespace RizToolbox.Adapter.Gameplay;

internal interface INativeSeekRendererTweenObservation
{
    SeekRendererTweenQueueEvidence ObserveTweenQueues(SeekRendererOwnershipConflict conflict);
}

internal enum SeekRendererTweenQueueKind { Playing, Scheduled, Ready }

internal sealed record SeekRendererTweenQueue(long Manager, SeekRendererTweenQueueKind Kind,
    long Collection, long Backing, int Count, int Version, IReadOnlyList<long> Slots, int? TrackSize = null)
{
    internal bool Same(SeekRendererTweenQueue other)
        => Manager == other.Manager && Kind == other.Kind && Collection == other.Collection
            && Backing == other.Backing && Count == other.Count && Version == other.Version && TrackSize == other.TrackSize
            && Slots.SequenceEqual(other.Slots);
}
internal sealed record SeekRendererTweenQueueOccurrence(long Manager, SeekRendererTweenQueueKind Kind,
    long Tween, int Slot, bool WithinLogicalCount);

internal sealed record SeekRendererExecuteManagerQueueEvidence(SeekRendererExecuteReturnEvidence Execution,
    bool CurrentlyRegistered, bool SiblingsMarkedOver, IReadOnlyList<SeekRendererTweenQueueOccurrence> Occurrences);

internal sealed record SeekRendererTweenQueueEvidence(long Child, long GameObject, IReadOnlyList<long> Siblings,
    IReadOnlyList<long> RegisteredManagers, IReadOnlyList<SeekRendererTweenQueueOccurrence> Occurrences)
{
    internal SeekRendererReturnOccurrence? SubsequentChildReturn { get; init; }
    internal string? ChildReturnObservationFailure { get; init; }
    internal string? TweenCompletionObservationFailure { get; init; }
    internal string? AppearObservationFailure { get; init; }
    internal string? ExecuteObservationFailure { get; init; }
    internal string? StartEventsObservationFailure { get; init; }
    internal bool ChildOffsetObservationUnavailable { get; init; }
    internal SeekRendererExecuteManagerQueueEvidence? ExecuteManagerQueues { get; init; }
    internal StockRendererCallbackInventory? CurrentCallbackInventory { get; init; }
    internal StockRendererCallbackInventoryReason? CallbackInventoryReason { get; init; }
    internal StockRendererEventCacheMismatch? CallbackInventoryCacheMismatch { get; init; }
    internal StockRendererListenerFailure? CallbackInventoryListenerFailure { get; init; }
}

internal static class SeekRendererTweenQueues
{
    internal static StockRendererCallbackInventoryReason? MissingPrerequisite(SeekRendererExecuteManagerQueueEvidence? manager)
        => manager switch
        {
            null => StockRendererCallbackInventoryReason.ManagerQueuesUnavailable,
            { CurrentlyRegistered: false } => StockRendererCallbackInventoryReason.ManagerNotRegistered,
            { SiblingsMarkedOver: false } => StockRendererCallbackInventoryReason.SiblingStillActive,
            { Occurrences.Count: > 0 } => StockRendererCallbackInventoryReason.SiblingStillQueued,
            _ => null
        };

    internal static SeekRendererTweenQueueEvidence Match(long child, long gameObject, IReadOnlyList<long> siblings,
        IReadOnlyList<long> registeredManagers, IReadOnlyList<SeekRendererTweenQueue> queues)
    {
        var siblingIds = siblings.ToHashSet();
        if (siblingIds.Contains(0) || siblingIds.Count != siblings.Count)
            throw new InvalidDataException("The actual sibling TweenInfo collection has a missing or repeated component.");

        var occurrences = new List<SeekRendererTweenQueueOccurrence>();
        foreach (var queue in queues)
        {
            if (queue.Count < 0 || queue.Count > queue.Slots.Count)
                throw new InvalidDataException("The actual TweenManager count exceeds the retained collection storage.");
            // Playing writes can precede publication of the working count.
            // Preserve those matches separately from the logical queue prefix.
            var limit = queue.Kind == SeekRendererTweenQueueKind.Playing ? queue.Slots.Count : queue.Count;
            for (var slot = 0; slot < limit; ++slot)
                if (siblingIds.Contains(queue.Slots[slot]))
                    occurrences.Add(new(queue.Manager, queue.Kind, queue.Slots[slot], slot, slot < queue.Count));
        }
        return new(child, gameObject, siblings, registeredManagers, Array.AsReadOnly(occurrences.ToArray()));
    }

    internal static InvalidDataException AddEvidence(InvalidDataException original, SeekRendererOwnershipConflict conflict,
        INativeSeekRendererTweenObservation observer, SeekRendererTweenQueueEvidence? captured = null,
        Exception? capturedFailure = null)
    {
        SeekRendererTweenQueueEvidence? evidence = null;
        Exception? observationFailure = null;
        string detail;
        try
        {
            if (capturedFailure is not null) throw capturedFailure;
            evidence = captured ?? observer.ObserveTweenQueues(conflict);
            detail = $"childGameObject=0x{evidence.GameObject:x}, siblingTweens={evidence.Siblings.Count}, registeredTweenManagers={evidence.RegisteredManagers.Count}, "
                + $"playingMatches={evidence.Occurrences.Count(row => row.Kind == SeekRendererTweenQueueKind.Playing)}, "
                + $"scheduledMatches={evidence.Occurrences.Count(row => row.Kind == SeekRendererTweenQueueKind.Scheduled)}, "
                + $"readyMatches={evidence.Occurrences.Count(row => row.Kind == SeekRendererTweenQueueKind.Ready)}";
            if (evidence.Occurrences.FirstOrDefault() is { } first)
                detail += $", firstTween=0x{first.Tween:x}, firstTweenManager=0x{first.Manager:x}, firstTweenQueue={first.Kind}, firstTweenSlot={first.Slot}"
                    + $", firstTweenWithinLogicalCount={first.WithinLogicalCount}";
            if (evidence.SubsequentChildReturn is { } observedReturn)
            {
                detail += $", subsequentChildReturnCalls={observedReturn.CompletedCalls}";
                if (observedReturn.ObservedBeforeSeek)
                    detail += ", rendererBorrowObservation=planned-run";
                if (observedReturn.ReturnedBorrowOrdinal is { } ordinal)
                    detail += $", returnedBorrowOrdinal={ordinal}";
                if (observedReturn.CompletionReturnBorrowOrdinal is { } completedOrdinal)
                    detail += $", tweenCompletionReturnBorrowOrdinal={completedOrdinal}";
                if (observedReturn.PlanBorrow is { } borrowed)
                    detail += $", rendererPlanBorrowOrdinal={borrowed.Ordinal}, rendererBorrowNote=0x{borrowed.Note:x}, rendererBorrowPlanSlot={borrowed.Slot}";
                if (observedReturn.ExecuteReturn is { } execute)
                    detail += $", tweenExecuteReturnedBorrowOrdinal={execute.PlanBorrow.Ordinal}, " +
                        $"tweenExecuteSequence={execute.OperationSequence}, tweenExecuteManager=0x{execute.Manager:x}, " +
                        $"tweenExecuteCompletionCaller=0x{execute.ExecuteCompletionCaller:x}";
                if (observedReturn.InlineStartEvents is { } startEvents)
                    detail += $", rendererStartEventsInlineBorrowOrdinal={startEvents.PlanBorrow.Ordinal}";
                if (observedReturn.InlineStartEvents?.ChildOffsetCoverage is { } offset)
                    detail += $", rendererStartTriggerNoOffsetBorrowOrdinal={offset.PlanBorrow.Ordinal}";
            }
            if (evidence.ChildReturnObservationFailure is { } returnFailure)
                detail += ", childReturnObservationUnavailable=" + returnFailure;
            if (evidence.TweenCompletionObservationFailure is { } completionFailure)
                detail += ", tweenCompletionObservationUnavailable=" + completionFailure;
            if (evidence.AppearObservationFailure is { } appearFailure)
                detail += ", rendererAppearObservationUnavailable=" + appearFailure;
            if (evidence.ExecuteManagerQueues is { } executionQueues)
                detail += $", tweenExecuteManagerRegistered={executionQueues.CurrentlyRegistered}, " +
                    $"tweenExecuteManagerQueueMatches={executionQueues.Occurrences.Count}, tweenSiblingsMarkedOver={executionQueues.SiblingsMarkedOver}";
            if (evidence.ExecuteObservationFailure is { } executeFailure)
                detail += ", rendererExecuteObservationUnavailable=" + executeFailure;
            if (evidence.StartEventsObservationFailure is not null)
                detail += ", rendererStartEventsObservationUnavailable=AttachFailed";
            if (evidence.ChildOffsetObservationUnavailable)
                detail += ", rendererStartTriggerOffsetObservationUnavailable=ChannelUnavailable";
            if (evidence.CallbackInventoryReason is { } inventoryReason)
            {
                var status = inventoryReason switch
                {
                    StockRendererCallbackInventoryReason.Verified => "VerifiedPaired",
                    StockRendererCallbackInventoryReason.ExecuteProbeUnavailable or StockRendererCallbackInventoryReason.ExactExecuteReturnMissing
                        or StockRendererCallbackInventoryReason.ManagerQueuesUnavailable or StockRendererCallbackInventoryReason.ManagerNotRegistered
                        or StockRendererCallbackInventoryReason.SiblingStillActive or StockRendererCallbackInventoryReason.SiblingStillQueued
                        => "MissingPrerequisite",
                    StockRendererCallbackInventoryReason.ManagerReadNotAllowed or StockRendererCallbackInventoryReason.PrefabReadNotAllowed
                        or StockRendererCallbackInventoryReason.InstanceReadNotAllowed or StockRendererCallbackInventoryReason.RendererReadNotAllowed
                        => "ReadUnavailable",
                    _ => "Mismatch"
                };
                detail += $", callbackInventory={status}, callbackInventoryReason={inventoryReason}";
                if (evidence.CallbackInventoryCacheMismatch is { } cache)
                    detail += $", callbackCacheScope={cache.Scope}, callbackCacheField={cache.Field}, callbackCacheCondition={cache.Condition}, "
                        + $"callbackCacheExpected={cache.Expected}, callbackCacheSerialized={cache.SerializedCount}, "
                        + $"callbackCachePersistent={cache.PersistentCount}, callbackCacheRuntime={cache.RuntimeCount}, "
                        + $"callbackCacheExecuting={cache.ExecutingCount}, callbackCacheCallsDirty={cache.CallsDirty}, "
                        + $"callbackCacheNeedsUpdate={cache.NeedsUpdate}";
                if (evidence.CallbackInventoryListenerFailure is { } listener)
                    detail += $", callbackListenerScope={listener.Scope}, callbackListenerField={listener.Field}, "
                        + $"callbackListenerSlot={listener.Slot}, callbackListenerStage={listener.Stage}";
                if (evidence.CurrentCallbackInventory is { } inventory)
                    detail += $", callbackInventoryPrefabEvents={inventory.Prefab.Count}, callbackInventoryInstanceEvents={inventory.Instance.Count}";
            }
        }
        catch (Exception error)
        {
            observationFailure = error;
            detail = $"tweenQueueObservationUnavailable={error.Message}";
            if (StockRendererCallbackInventory.IsRequested())
                detail += ", callbackInventory=ReadUnavailable, callbackInventoryReason=RendererReadNotAllowed";
        }

        var refusal = new InvalidDataException($"{original.Message} {detail}, callbackQuiescence=Unknown", original);
        refusal.Data[nameof(SeekRendererOwnershipConflict)] = conflict;
        if (evidence is not null) refusal.Data[nameof(SeekRendererTweenQueueEvidence)] = evidence;
        if (observationFailure is not null) refusal.Data["SeekRendererTweenQueueObservationFailure"] = observationFailure;
        return refusal;
    }
}
