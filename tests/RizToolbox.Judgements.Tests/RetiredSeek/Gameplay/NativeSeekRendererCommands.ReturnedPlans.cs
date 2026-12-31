namespace RizToolbox.Adapter.Gameplay;

internal interface INativeSeekRendererReturnedPlanAccess : INativeSeekRendererTweenObservation
{
    void ClearReturnedPlan(SeekRendererPlanState expected, Action beforeStore);
}

internal sealed partial class NativeSeekRendererCommands
{
    private sealed record ReturnedPlan(SeekRendererOwnershipConflict Conflict, SeekRendererTweenQueueEvidence Evidence);

    private readonly List<ReturnedPlan> _returnedPlans = new();
    private bool _returnedPlanWriteUnverified;

    private SeekRendererGraphSnapshot PrepareReturnedPlans(SeekRendererGraphSnapshot original)
    {
        var state = original;
        while (true)
        {
            try
            {
                SeekRendererState.Validate(state, _references);
                return state;
            }
            catch (InvalidDataException error) when (error.Data[nameof(SeekRendererOwnershipConflict)] is
                SeekRendererOwnershipConflict { Child: { }, Membership: { ListKind: "available" } } conflict
                && _access is INativeSeekRendererTweenObservation observer)
            {
                SeekRendererTweenQueueEvidence? evidence = null;
                if (_access is INativeSeekRendererReturnedPlanAccess && StockRendererCallbackInventory.IsRequested()
                    && original.Plans.Count(plan => plan.Active && plan.Child == conflict.Plan.Child) == 1)
                {
                    try { evidence = observer.ObserveTweenQueues(conflict); }
                    catch (Exception observation)
                    {
                        throw SeekRendererTweenQueues.AddEvidence(error, conflict, observer, capturedFailure: observation);
                    }
                }
                if (evidence is null || !CanClearReturnedPlan(conflict, evidence))
                    throw SeekRendererTweenQueues.AddEvidence(error, conflict, observer, evidence);

                _returnedPlans.Add(new(conflict, evidence));
                state = WithoutActivePlan(state, conflict.Plan.Reference);
            }
        }
    }

    internal static bool CanClearReturnedPlan(SeekRendererOwnershipConflict conflict, SeekRendererTweenQueueEvidence evidence)
    {
        var plan = conflict.Plan;
        if (!plan.Active || plan.Reference == 0 || plan.Child == 0 || evidence.Child != plan.Child
            || conflict.OtherActivePlan is not null
            || conflict.Membership is not { ListKind: "available" } member || member.Pool != plan.Pool
            || conflict.Child is not { Dirty: false, TargetComponent: 0, TargetComponentClass: 0 } child
            || child.Reference != plan.Child || child.ParentPool != member.Pool
            || conflict.PooledChild is not { MatchesPooledTransform: true }
            || evidence.Occurrences.Count != 0
            || evidence.SubsequentChildReturn is not { ObservedBeforeSeek: true, PlanBorrow: { } borrow,
                ExecuteReturn: { } execute, InlineStartEvents: { ChildOffsetCoverage: { } offset } inline } returned
            || borrow.Plan != plan.Reference || borrow.Parent != plan.TargetParent
            || borrow.Ordinal <= 0 || returned.CompletedCalls <= 0
            || returned.ReturnedBorrowOrdinal != borrow.Ordinal || returned.CompletionReturnBorrowOrdinal != borrow.Ordinal
            || execute.PlanBorrow != borrow || inline.PlanBorrow != borrow || offset.PlanBorrow != borrow
            || offset.Child != plan.Child || offset.RunEpoch <= 0 || offset.StartCallsAtRead < offset.StartCallsAtAttachment
            || evidence.ExecuteManagerQueues is not { CurrentlyRegistered: true, SiblingsMarkedOver: true } queues
            || queues.Execution != execute || queues.Occurrences.Count != 0
            || evidence.CallbackInventoryReason != StockRendererCallbackInventoryReason.Verified
            || evidence.CurrentCallbackInventory is not { } inventory || inventory.Execution != execute)
            return false;

        return inventory.Prefab.Count > 0 && inventory.Prefab.Count == inventory.Instance.Count;
    }

    private void RequireReturnedPlansDisappear()
    {
        if (_returnedPlans.Count == 0) return;
        var commands = _commands.ToDictionary(command => command.Reference, command => command.Kind);
        foreach (var step in _returnedPlans)
        {
            var borrow = step.Evidence.SubsequentChildReturn!.PlanBorrow!;
            var note = _baseline!.Notes.FirstOrDefault(value => value.Reference == borrow.Note);
            if (note is null || note.Array != borrow.RendererArray || (uint)borrow.Slot >= note.Plans.Count
                || note.Plans[borrow.Slot] != borrow.Plan
                || _baseline!.Notes.Any(value => value.Plans.Contains(borrow.Plan)
                    && commands[value.Reference] != SeekRendererCommandKind.Disappear))
                throw new InvalidOperationException("A returned renderer plan may only be cleared for its exact Disappear owners.");
        }
    }

    private void ClearReturnedPlans()
    {
        if (_returnedPlans.Count == 0) return;
        if (!_restorePrepared || _access is not INativeSeekRendererReturnedPlanAccess returned)
            throw new InvalidOperationException("Clearing returned renderer plans requires the prepared original inverse.");
        foreach (var step in _returnedPlans)
        {
            var plan = step.Conflict.Plan;
            var observed = returned.ObserveTweenQueues(step.Conflict);
            if (!CanClearReturnedPlan(step.Conflict, observed)
                || observed.SubsequentChildReturn != step.Evidence.SubsequentChildReturn
                || !step.Evidence.CurrentCallbackInventory!.Same(observed.CurrentCallbackInventory!))
                throw new InvalidOperationException("The completed renderer borrow or its callback ownership changed before cleanup.");

            var expected = WithoutActivePlan(_current!, plan.Reference);
            returned.ClearReturnedPlan(plan, () =>
            {
                Local();
                if (_returnedPlanWriteUnverified)
                    throw new InvalidOperationException("The returned renderer plan store entered twice.");
                _returnedPlanWriteUnverified = true;
            });
            if (!_returnedPlanWriteUnverified || !SeekRendererState.Same(Read(), expected))
                throw new InvalidOperationException("The returned renderer plan flag did not read back with its original pool storage.");
            _current = expected;
            _returnedPlanWriteUnverified = false;
        }
    }

    private static SeekRendererGraphSnapshot WithoutActivePlan(SeekRendererGraphSnapshot state, long reference)
        => state with { Plans = state.Plans.Select(plan => plan.Reference == reference ? plan with { Active = false } : plan).ToArray() };
}
