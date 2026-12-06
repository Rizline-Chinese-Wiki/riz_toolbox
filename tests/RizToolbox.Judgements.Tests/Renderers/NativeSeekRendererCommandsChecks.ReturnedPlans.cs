using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;

namespace RizToolbox.Judgements.Tests.NoteFlags;

internal static partial class NativeSeekRendererCommandsChecks
{
    private static void RetireReturnedPlan()
    {
        var appearKey = NativeSeekRendererBorrowWindow.AppearProbeVariable;
        var executeKey = NativeSeekRendererBorrowWindow.ExecuteProbeVariable;
        var previousAppear = Environment.GetEnvironmentVariable(appearKey);
        var previousExecute = Environment.GetEnvironmentVariable(executeKey);
        try
        {
            Environment.SetEnvironmentVariable(appearKey, "1");
            Environment.SetEnvironmentVariable(executeKey, "1");
            var access = new ReturnedPlanFixture();
            var baseline = access.State;
            using (var commands = Prepare(access))
            {
                Check(SeekRendererState.Same(baseline, access.State) && access.Stores == 0,
                    "Preparation cleared the returned plan before the transaction.");
                commands.Execute();
                Check(access.Stores == 1 && access.Commands == 1 && !access.State.Plans.Single().Active
                    && access.State.Plans.Single().Child == baseline.Plans.Single().Child
                    && SeekRendererState.Same(baseline.Pools.Single(), access.State.Pools.Single()),
                    "A returned plan changed its child or pool storage during Disappear.");
                commands.Restore();
                Check(commands.VerifyRestoredValues() && SeekRendererState.Same(baseline, access.State),
                    "The inverse did not restore the original active flag and pool storage.");
            }

            access = new ReturnedPlanFixture();
            using (var commands = Prepare(access))
            {
                access.Evidence = access.Evidence with { CurrentCallbackInventory = null };
                Expect<InvalidOperationException>(() => commands.Execute());
                Check(access.Stores == 0 && access.Commands == 0, "A disappeared callback proof reached native dispatch.");
                commands.Restore();
                Check(commands.VerifyRestoredValues(), "Refused returned-plan cleanup changed the original state.");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(appearKey, previousAppear);
            Environment.SetEnvironmentVariable(executeKey, previousExecute);
        }

        static NativeSeekRendererCommands Prepare(ReturnedPlanFixture access)
        {
            var commands = NativeSeekRendererCommands.Prepare(access, new[] { new SeekRendererCommand(1, SeekRendererCommandKind.Disappear) });
            commands.RequireRestorable();
            return commands;
        }
    }

    private sealed class ReturnedPlanFixture : INativeSeekRendererAccess, INativeSeekRendererRestoreAccess,
        INativeSeekRendererReturnedPlanAccess
    {
        internal SeekRendererGraphSnapshot State { get; private set; }
        internal SeekRendererTweenQueueEvidence Evidence { get; set; }
        internal int Stores, Commands;
        private SeekRendererGraphSnapshot? _baseline;
        private Action? _guard;

        internal ReturnedPlanFixture()
        {
            var chart = new SeekChartIdentity(new("session", "run", 1, 1, 30, 31), 32, 33, 34);
            var note = new SeekRendererNoteState(1, 2, 20, 0, true, false, false, new long[] { 3 });
            var plan = new SeekRendererPlanState(3, 0, 4, 5, 7, true);
            var pool = new SeekRendererPoolState(4, 6, 1, 1, 7, new(10, 11, 12, 13, 1, 13, new long[] { 5 }),
                new(14, 11, 15, 13, 0, 0, Array.Empty<long>()));
            State = new(new(chart, 35, 36, 37), new[] { note }, new[] { plan }, new[] { pool },
                new SeekRendererChildState[] { new(5, 4, false, 0, 0, 8), new(6, 4, false, 0, 0, 9) },
                new SeekRendererTransformState[] { new(7, 0, default, new(0, 0, 0, 1), default),
                    new(8, 7, default, new(0, 0, 0, 1), default), new(9, 7, default, new(0, 0, 0, 1), default) });
            var borrow = new SeekRendererPlanBorrow(1, 1, 2, 0, 3, 7);
            var execution = new SeekRendererExecuteReturnEvidence(borrow, 46, 47, 48, 49, 50);
            var list = new NativeSingleExecutingList(51, 52, 53, 0, 1, Array.Empty<long>());
            var graph = new NativeSingleEventGraph(54, 55, 56, false, false, list, list, list, list);
            var evt = new StockRendererEventInventory(57, "event", graph, Array.Empty<StockRendererCachedListener>());
            Evidence = new(5, 40, new long[] { 46 }, new long[] { 48 }, Array.Empty<SeekRendererTweenQueueOccurrence>())
            {
                SubsequentChildReturn = new(1, 1, 1, true)
                {
                    PlanBorrow = borrow, ExecuteReturn = execution, InlineStartEvents = new(borrow)
                    { ChildOffsetCoverage = new(borrow, 5, 1, 2, 2) }
                },
                ExecuteManagerQueues = new(execution, true, true, Array.Empty<SeekRendererTweenQueueOccurrence>()),
                CallbackInventoryReason = StockRendererCallbackInventoryReason.Verified,
                CurrentCallbackInventory = new(execution, 58, new[] { evt }, new[] { evt })
            };
        }

        public IReadOnlyList<SeekRuntimeNote> RuntimeNotes { get; } =
            new SeekRuntimeNote[] { new(1, 21, new(0, 0), 22, 0, new(22, 23, 24, 25, false)) };
        public IReadOnlyList<SeekRendererChildRetirement> Retirements => Array.Empty<SeekRendererChildRetirement>();
        public void VerifyOwnerThread() { }
        public void VerifyLocal() => _guard?.Invoke();
        public void VerifySource() => VerifyLocal();
        public void BindLifetimeGuard(Action guard) => _guard = guard;
        public SeekRendererGraphSnapshot ReadSnapshot(int? selectedOrdinal = null) => State;
        public void ReserveEffects(int maximumNewChildren, int maximumNewBackings, int projectedCapacity)
            => Check(maximumNewChildren == 0 && maximumNewBackings == 0, "Returning an already pooled child budgeted a List append.");
        public SeekRendererTweenQueueEvidence ObserveTweenQueues(SeekRendererOwnershipConflict conflict) => Evidence;
        public void ClearReturnedPlan(SeekRendererPlanState expected, Action beforeStore)
        {
            Check(State.Plans.Single() == expected, "Cleanup received a different plan.");
            beforeStore();
            State = State with { Plans = new[] { expected with { Active = false } } };
            ++Stores;
        }
        public void Dispatch(int ordinal, SeekRendererCommandKind command, SeekRendererGraphSnapshot expected, Action beforeDispatch)
        {
            Check(command == SeekRendererCommandKind.Disappear && SeekRendererState.Same(State, expected)
                && !expected.Plans.Single().Active, "Native Disappear would return the pooled child twice.");
            beforeDispatch();
            ++Commands;
        }
        public void PrepareRestore(SeekRendererGraphSnapshot baseline) => _baseline = baseline;
        public void AcceptRecognizedAllocations(SeekRendererGraphSnapshot observed, IReadOnlyList<SeekRendererRetiredBackingState> retiredBackings) { }
        public void Restore(SeekRendererGraphSnapshot expected, SeekRendererGraphSnapshot baseline,
            IReadOnlyList<SeekRendererGraphSnapshot> recognized, Action beforeDispatch)
        {
            Check(ReferenceEquals(_baseline, baseline) && SeekRendererState.Same(State, expected),
                "The inverse lost the original renderer baseline or the actual current prefix.");
            beforeDispatch();
            State = baseline;
        }
        public void RequestDispose() { }
        public void Dispose() { }
    }
}
