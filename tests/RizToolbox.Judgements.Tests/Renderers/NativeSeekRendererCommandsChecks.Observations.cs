using System.Reflection;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;

namespace RizToolbox.Judgements.Tests.NoteFlags;

internal static partial class NativeSeekRendererCommandsChecks
{
    private static void Aliases()
    {
        using (var f = new Fixture(FakeNative.RendererShape.Inactive, 4, n => n.RendererAliasPlan(1, 0)))
        {
            var p = f.Prepare(f.All(SeekRendererCommandKind.Appear)); var result = p.Execute(); Known(result, 5);
            // Snapshot rows are keyed/sorted by native address, whose allocator
            // order is independent of the original actual-note array slots.
            var first = result.Baseline!.Notes.Single(note => note.Reference == f.Native.RendererNotes[0].ToInt64());
            var alias = result.Baseline.Notes.Single(note => note.Reference == f.Native.RendererNotes[1].ToInt64());
            var shared = f.Native.RendererPlans[0].ToInt64();
            Check(f.Native.RendererGets.Count == 4 && first.Plans.Single() == shared && alias.Plans.Single() == shared
                && f.Native.RendererInstantiations == 0, "Shared renderer identity was expanded into duplicate native acquisitions.");
        }
        using (var f = new Fixture(FakeNative.RendererShape.Active, 0, n => n.RendererAliasActiveChild(1, 0)))
        {
            var failure = Expect<InvalidDataException>(() => f.Prepare());
            var owners = f.Native.RendererPlans.Take(2).Select(plan => plan.ToInt64()).ToHashSet();
            Check(failure.Data[nameof(SeekRendererOwnershipConflict)] is SeekRendererOwnershipConflict
                { OtherActivePlan: { } other, Membership: null } conflict
                && owners.SetEquals(new[] { conflict.Plan.Reference, other.Reference })
                && conflict.Plan.Child == other.Child && conflict.Plan.Child != 0
                && failure.Message.Contains($"otherActivePlan=0x{other.Reference:x}")
                && f.Native.RendererCalls.Count == 0, "Duplicate active plans lost exact ownership evidence or entered native code.");
        }
        foreach (var backing in new[] { false, true })
        {
            using var f = new Fixture(FakeNative.RendererShape.Inactive, 2, n =>
            {
                var pool = n.RendererPools[0]; var available = n.RendererReference(pool, "_childList");
                if (backing) n.RendererSet(n.RendererReference(pool, "_dirtyChildList"), "_items", n.RendererReference(available, "_items"));
                else { n.RendererSet(pool, "_dirtyChildList", available); n.RendererSet(pool, "poolSize", 4); }
            });
            Expect<NotSupportedException>(() => f.Prepare()); Check(f.Native.RendererCalls.Count == 0, "Unsupported pool List/storage aliases dispatched native commands.");
        }
        using (var f = new Fixture(FakeNative.RendererShape.Growth, 0, n =>
        {
            var pool = n.RendererPools[0]; var available = n.RendererReference(pool, "_childList");
            n.RendererSet(n.RendererReference(pool, "_dirtyChildList"), "_items", n.RendererReference(available, "_items"));
        }))
        {
            var p = f.Prepare(f.All(SeekRendererCommandKind.Appear)); Known(p.Execute(), 5);
            Check(f.Native.RendererInstantiations == 5, "A harmless shared empty backing was rejected or used as positive inventory.");
        }
    }
    private static void ActiveOwnershipRefusal()
    {
        foreach (var missingChild in new[] { true, false })
        {
            using var f = new Fixture(FakeNative.RendererShape.Active, 0, n =>
            {
                var plan = n.RendererPlans[0];
                var child = n.RendererReference(plan, "poolChild");
                if (missingChild) n.RendererSet(plan, "poolChild", IntPtr.Zero);
                else n.RendererSet(child, "parentPool", IntPtr.Zero);
            });
            var failure = Expect<InvalidDataException>(() => f.Prepare());
            Check(failure.Data[nameof(SeekRendererOwnershipConflict)] is SeekRendererOwnershipConflict
                { OtherActivePlan: null, Membership: null } conflict
                && conflict.Plan.Reference == f.Native.RendererPlans[0].ToInt64()
                && (missingChild ? conflict.Plan.Child == 0 && conflict.Child is null : conflict.Child is { ParentPool: 0 })
                && failure.Message.Contains(missingChild ? "missingChild" : "parentPool=0x0")
                && f.Native.RendererCalls.Count == 0, "Missing active child or parent pool lost exact evidence or entered native code.");
        }
        foreach (var dirty in new[] { false, true })
        {
            var field = dirty ? "_dirtyChildList" : "_childList";
            var kind = dirty ? "dirty" : "available";
            var slot = dirty ? 0 : 35;
            using var f = new Fixture(FakeNative.RendererShape.Active, dirty ? 2 : 38, n =>
            {
                var plan = n.RendererPlans[0];
                var child = n.RendererReference(plan, "poolChild");
                var pool = n.RendererPools[0];
                var list = n.RendererReference(pool, field);
                n.RendererSet(plan, "poolIndex", 1);
                if (dirty)
                {
                    n.RendererSet(child, "dirty", true);
                    n.RendererReplaceBacking(list, 1);
                    n.RendererSet(list, "_size", 1);
                }
                else
                {
                    n.RendererSet(list, "_version", 48);
                    n.RendererSetTrs(n.RendererChildTransform(child),
                        new(n.RendererChildTransform(pool), new(0, 0, 0), new(0, 0, 0, 1), new(0, 0, 0)));
                }
                n.RendererSetSlot(n.RendererReference(list, "_items"), slot, child);
            });
            var failure = Expect<InvalidDataException>(() => f.Prepare(f.All(SeekRendererCommandKind.Disappear)));
            var pool = f.Native.RendererPools[0];
            var list = f.Native.RendererList(f.Native.RendererReference(pool, field));
            var poolTransform = f.Native.RendererChildTransform(pool).ToInt64();
            var prefab = f.Native.RendererReference(pool, "easyPoolChild").ToInt64();
            Check(failure.Data[nameof(SeekRendererOwnershipConflict)] is SeekRendererOwnershipConflict { OtherActivePlan: null } conflict
                && conflict.Plan.Reference == f.Native.RendererPlans[0].ToInt64() && conflict.Plan.Pool == pool.ToInt64()
                && conflict.Plan.PoolIndex == 1
                && conflict.Child is { } child && child.Reference == conflict.Plan.Child && child.ParentPool == pool.ToInt64()
                && conflict.Membership == new SeekRendererActiveMembership(pool.ToInt64(), kind, list.Reference.ToInt64(),
                    list.Backing.ToInt64(), slot, list.Size, list.Version)
                && conflict.PooledChild is { ChildTransform: { } transform } pooled
                && pooled.PoolTransform == poolTransform && pooled.Prefab.Reference == prefab
                && pooled.MatchesPooledTransform == !dirty && transform.Reference == child.Transform
                && (transform.Parent == poolTransform) == !dirty
                && failure.Message.Contains($"memberListKind={kind}") && failure.Message.Contains($"memberSlot={slot}")
                && failure.Message.Contains($"matchesPooledTransform={!dirty}")
                && failure.Message.Contains($"memberPoolPrefab=0x{prefab:x}")
                && (dirty || failure.Message.Contains("callbackQuiescence=Unknown")
                    && failure.Data["SeekRendererTweenQueueObservationFailure"] is NotSupportedException
                    && failure.Data[nameof(SeekRendererTweenQueueEvidence)] is null)
                && f.Native.RendererCalls.Count == 0, "Active pool List membership lost its exact evidence or entered native code.");
        }
    }

    private sealed record TweenQueueObserver(Func<SeekRendererOwnershipConflict, SeekRendererTweenQueueEvidence> Read)
        : INativeSeekRendererTweenObservation
    {
        public SeekRendererTweenQueueEvidence ObserveTweenQueues(SeekRendererOwnershipConflict conflict) => Read(conflict);
    }

    private static void SiblingTweenQueues()
    {
        var plan = new SeekRendererPlanState(1, 1, 2, 3, 4, true);
        var conflict = new SeekRendererOwnershipConflict(plan, null, null, null, null);
        var original = new InvalidDataException("Synthetic active pooled child refusal.");
        var observer = new TweenQueueObserver(actual =>
        {
            Check(actual == conflict, "Tween evidence received a different renderer conflict.");
            return SeekRendererTweenQueues.Match(actual.Plan.Child, 5, new long[] { 10, 11 }, new long[] { 6, 7 }, new[]
            {
                new SeekRendererTweenQueue(6, SeekRendererTweenQueueKind.Playing, 8, 8, 1, 3, new long[] { 10, 11, 0 }),
                new SeekRendererTweenQueue(6, SeekRendererTweenQueueKind.Scheduled, 9, 12, 1, 4, new long[] { 11, 10 }),
                new SeekRendererTweenQueue(7, SeekRendererTweenQueueKind.Ready, 13, 14, 2, -1, new long[] { 10, 10, 11 })
            });
        });
        var refusal = SeekRendererTweenQueues.AddEvidence(original, conflict, observer);
        Check(refusal.InnerException == original && ReferenceEquals(refusal.Data[nameof(SeekRendererOwnershipConflict)], conflict)
            && refusal.Data[nameof(SeekRendererTweenQueueEvidence)] is SeekRendererTweenQueueEvidence observation
            && observation.Occurrences.SequenceEqual(new[]
            {
                new SeekRendererTweenQueueOccurrence(6, SeekRendererTweenQueueKind.Playing, 10, 0, true),
                new SeekRendererTweenQueueOccurrence(6, SeekRendererTweenQueueKind.Playing, 11, 1, false),
                new SeekRendererTweenQueueOccurrence(6, SeekRendererTweenQueueKind.Scheduled, 11, 0, true),
                new SeekRendererTweenQueueOccurrence(7, SeekRendererTweenQueueKind.Ready, 10, 0, true),
                new SeekRendererTweenQueueOccurrence(7, SeekRendererTweenQueueKind.Ready, 10, 1, true)
            })
            && refusal.Message.Contains("playingMatches=2, scheduledMatches=1, readyMatches=2")
            && refusal.Message.Contains("callbackQuiescence=Unknown"), "The refusal lost actual queue occurrences or implied callback quiescence.");
        var empty = SeekRendererTweenQueues.AddEvidence(original, conflict,
            new TweenQueueObserver(actual => SeekRendererTweenQueues.Match(actual.Plan.Child, 5, new long[] { 10 }, new long[] { 6 },
                new[] { new SeekRendererTweenQueue(6, SeekRendererTweenQueueKind.Scheduled, 9, 12, 0, 4, new long[] { 10 }) })));
        Check(empty.Message.Contains("playingMatches=0, scheduledMatches=0, readyMatches=0")
            && !empty.Message.Contains("callbackInventory=") && empty.Message.Contains("callbackQuiescence=Unknown"),
            "An absent registered queue occurrence incorrectly enabled inventory or closed callback ownership.");
        var missing = SeekRendererTweenQueues.AddEvidence(original, conflict,
            new TweenQueueObserver(_ => throw new InvalidOperationException("Synthetic unavailable queue.")));
        Check(missing.InnerException == original && missing.Data[nameof(SeekRendererTweenQueueEvidence)] is null
            && missing.Message.Contains("tweenQueueObservationUnavailable=Synthetic unavailable queue.")
            && missing.Message.Contains("callbackQuiescence=Unknown"), "Unavailable queue evidence was converted into an empty result.");

        var execute = new SeekRendererExecuteReturnEvidence(new SeekRendererPlanBorrow(3, 1, 2, 0, 3, 4), 5, 6, 7, 8, 9);
        var queues = new SeekRendererExecuteManagerQueueEvidence(execute, true, true, Array.Empty<SeekRendererTweenQueueOccurrence>());
        Check(StockRendererCallbackInventory.MissingPrerequisite(queues) is null
            && StockRendererCallbackInventory.MissingPrerequisite(null) == StockRendererCallbackInventoryReason.ManagerQueuesUnavailable
            && StockRendererCallbackInventory.MissingPrerequisite(queues with { CurrentlyRegistered = false }) == StockRendererCallbackInventoryReason.ManagerNotRegistered
            && StockRendererCallbackInventory.MissingPrerequisite(queues with { SiblingsMarkedOver = false }) == StockRendererCallbackInventoryReason.SiblingStillActive
            && StockRendererCallbackInventory.MissingPrerequisite(queues with
            {
                Occurrences = new[] { new SeekRendererTweenQueueOccurrence(7, SeekRendererTweenQueueKind.Playing, 5, 1, false) }
            }) == StockRendererCallbackInventoryReason.SiblingStillQueued, "A manager prerequisite lost its specific inventory refusal.");

        var eventList = new NativeSingleExecutingList(42, 43, 44, 0, 1, Array.Empty<long>());
        var graph = new NativeSingleEventGraph(42, 45, 46, false, false, eventList, eventList, eventList, eventList);
        var evt = new StockRendererEventInventory(47, "event", graph, Array.Empty<StockRendererCachedListener>());
        var inventory = new StockRendererCallbackInventory(execute, 0x1234abcd, new[] { evt }, new[] { evt, evt });
        CheckReceipt(StockRendererCallbackInventoryReason.ExactExecuteReturnMissing, "MissingPrerequisite");
        CheckReceipt(StockRendererCallbackInventoryReason.PrefabReadNotAllowed, "ReadUnavailable");
        var cacheFailure = new StockRendererEventCacheMismatch(StockRendererEventScope.Instance, "TweenInfo[3].onComplete",
            StockRendererEventCacheCondition.PendingExecutingNotPersistentPrefix, 1, 1, 1, 0, 1, false, true);
        CheckReceipt(StockRendererCallbackInventoryReason.EventCacheMismatch, "Mismatch", cache: cacheFailure);
        CheckReceipt(StockRendererCallbackInventoryReason.EventCacheMismatch, "Mismatch", cache: cacheFailure with
        {
            Scope = StockRendererEventScope.Prefab, Field = "InLevel.EasyPoolChild.Trigger"
        });
        CheckReceipt(StockRendererCallbackInventoryReason.ChangedDuringRead, "Mismatch");
        CheckReceipt(StockRendererCallbackInventoryReason.Verified, "VerifiedPaired", inventory);
        CheckReceipt(StockRendererCallbackInventoryReason.InstanceReadNotAllowed, "ReadUnavailable", listener: new(
            StockRendererEventScope.Instance, "InLevel.EasyPoolChild.Trigger", 1, StockRendererListenerStage.DelegateProjection));
        WarmListenerDelegate();

        void CheckReceipt(StockRendererCallbackInventoryReason reason, string status,
            StockRendererCallbackInventory? sample = null, StockRendererEventCacheMismatch? cache = null,
            StockRendererListenerFailure? listener = null)
        {
            var result = SeekRendererTweenQueues.AddEvidence(original, conflict,
                new TweenQueueObserver(_ => new SeekRendererTweenQueueEvidence(4, 5, new long[] { 10 }, new long[] { 7 },
                    Array.Empty<SeekRendererTweenQueueOccurrence>())
                {
                    CallbackInventoryReason = reason, CurrentCallbackInventory = sample,
                    CallbackInventoryCacheMismatch = cache, CallbackInventoryListenerFailure = listener
                }));
            Check(result.Message.Contains($"callbackInventory={status}, callbackInventoryReason={reason}")
                && result.Message.Contains("callbackQuiescence=Unknown")
                && !result.Message.Contains("1234abcd", StringComparison.OrdinalIgnoreCase)
                && (sample is null ? !result.Message.Contains("callbackInventoryPrefabEvents=")
                    : result.Message.Contains("callbackInventoryPrefabEvents=1, callbackInventoryInstanceEvents=2")),
                "A callback inventory receipt lost its safe explicit result or implied callback retirement.");
            if (cache is not null)
                Check(result.Message.Contains($"callbackCacheScope={cache.Scope}, callbackCacheField={cache.Field}, "
                    + "callbackCacheCondition=PendingExecutingNotPersistentPrefix, callbackCacheExpected=1, callbackCacheSerialized=1, "
                    + "callbackCachePersistent=1, callbackCacheRuntime=0, callbackCacheExecuting=1, callbackCacheCallsDirty=False, callbackCacheNeedsUpdate=True")
                    && result.Message.Split("callbackCacheScope=", StringSplitOptions.None).Length == 2,
                    "The receipt did not identify one precise cache condition with the full raw count shape.");
            if (listener is not null)
                Check(result.Message.Contains("callbackListenerScope=Instance, callbackListenerField=InLevel.EasyPoolChild.Trigger, "
                    + "callbackListenerSlot=1, callbackListenerStage=DelegateProjection"),
                    "The refusal lost the first failing warm listener's field, slot or safe stage.");
        }
    }

    private static void WarmListenerDelegate()
    {
        using var f = new Fixture();
        var access = Field(f.Prepare(), "_access");
        var (invokable, invokableClass, action, actionClass, replacement, wrong) = f.Native.RendererWarmListener();
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        var adopt = access.GetType().GetMethod("Adopt", privateInstance)!;
        var read = access.GetType().GetMethod("ReadStockRendererListenerDelegate", privateInstance)!;
        var receiver = (NativeRuntime.RootHandle)adopt.Invoke(access, new object[] { invokable })!;
        var published = false;
        f.Native.AfterRendererRoot = (_, target) => published |= target == action;
        var first = Read(root => published && root.Target == action);
        Check(first?.Target == action && published, "The first warm listener read inspected a delegate before independently rooting it.");

        f.Native.RendererSet(invokable, "Delegate", IntPtr.Zero);
        Check(Read(_ => throw new InvalidOperationException("Null delegate reached leaf verification.")) is null,
            "A missing warm listener delegate was accepted.");
        f.Native.RendererSet(invokable, "Delegate", wrong);
        var error = Expect<TargetInvocationException>(() => Read(_ => throw new InvalidOperationException("Wrong class reached leaf verification.")));
        Check(error.InnerException is UnsupportedSignatureException, "A foreign object reached the warm listener verifier.");

        f.Native.RendererSet(invokable, "Delegate", action);
        Check(Read(root =>
        {
            Check(root.Target == action, "The retained listener changed before the leaf projection.");
            f.Native.RendererSet(invokable, "Delegate", replacement);
            return true;
        }) is null, "A same-class replacement was accepted after original leaf verification.");

        NativeRuntime.RootHandle? Read(Func<NativeRuntime.RootHandle, bool> verify)
            => (NativeRuntime.RootHandle?)read.Invoke(access, new object[] { receiver, invokableClass, actionClass, verify });
    }

    private static void FullArrays()
    {
        using var f = new Fixture(FakeNative.RendererShape.Inactive, 1, n =>
        {
            var list = n.RendererReference(n.RendererPools[0], "_childList"); n.RendererReplaceBacking(list, 5001);
            var array = n.RendererReference(list, "_items"); var child = n.RendererList(list).Capacity[0];
            n.RendererSetSlot(array, 4097, child); n.RendererSetSlot(array, 4999, child); n.RendererSetSlot(array, 5000, IntPtr.Zero);
        });
        var raw = f.Native.RendererList(f.Native.RendererReference(f.Native.RendererPools[0], "_childList")); var p = f.Prepare();
        var baseline = p.GetJournal().Baseline!; var stored = baseline.Pools.Single().Available;
        Check(stored.CapacitySlots.Count == 5001 && stored.CapacitySlots.SequenceEqual(raw.Capacity.Select(value => value.ToInt64()))
            && stored.Size == 1 && stored.Version == int.MaxValue && baseline.Pools.Single().Dirty.Version == int.MinValue
            && stored.CapacitySlots[4097] == stored.CapacitySlots[4999] && stored.CapacitySlots[5000] == 0,
            "The new renderer reference-array bridge truncated at 4096 or discarded complete duplicate/null tail storage.");
        Known(p.Execute(), 0);
        // Returned journal rows remain immutable managed samples when native
        // tail storage changes after successful execution.
        f.Native.RendererSetSlot(raw.Backing, 4999, IntPtr.Zero);
        Check(stored.CapacitySlots[4999] == raw.Capacity[4999].ToInt64() && p.GetJournal().Baseline!.Pools.Single().Available.CapacitySlots[4999] != 0,
            "A journal exposed a mutable native-array view after the observation completed.");
    }
    private static void Rejections()
    {
        for (var mode = 0; mode < 5; ++mode)
        {
            using var f = new Fixture(); var all = f.All(SeekRendererCommandKind.Preserve);
            IReadOnlyList<SeekRendererCommand> invalid = mode switch
            {
                0 => all.Take(4).ToArray(), 1 => all.Append(all[0]).ToArray(),
                2 => all.Select((command, index) => index == 4 ? all[0] : command).ToArray(),
                3 => all.Select((command, index) => index == 4 ? command with { Reference = 0 } : command).ToArray(),
                _ => all.Select((command, index) => index == 4 ? command with { Kind = (SeekRendererCommandKind)99 } : command).ToArray()
            };
            Expect<InvalidDataException>(() => f.Prepare(invalid));
            Check(f.Native.RendererCalls.Count == 0 && f.Native.RendererInstantiations == 0, "An incomplete or malformed explicit command sequence acquired pool effects.");
        }
        foreach (var fault in Enum.GetValues<FakeNative.RendererMetadataFault>())
        {
            using var f = new Fixture(configure: n => n.RendererChangeMetadata(fault));
            Expect<UnsupportedSignatureException>(() => f.Prepare());
            Check(f.Native.RendererCalls.Count == 0 && f.Native.RendererInstantiations == 0, "Unsupported exact List/array metadata reached renderer dispatch.");
        }
    }
    private static void ForeignGrowth()
    {
        foreach (var reuse in new[] { true, false })
        {
            using var f = new Fixture(FakeNative.RendererShape.Growth); var p = f.Prepare(f.All(SeekRendererCommandKind.Appear));
            if (reuse) f.Native.RendererReusePrefabOnGrowth = true;
            else f.Native.AfterRendererCommand = _ => f.Native.RendererReplaceBacking(f.Native.RendererReference(f.Native.RendererPools[0], "_childList"), 7);
            var failure = Expect<InvalidOperationException>(() => p.Execute()); f.ClearCallbacks();
            var journal = p.GetJournal();
            Check(p.AttemptedCommands == 1 && f.Native.RendererCalls.Count == 1 && journal.Commands.Single().NativeEntered
                && !journal.Commands.Single().ExpectedReachableStateObserved && journal.Commands.Single().SideEffectsUnknown,
                "A known-child substitution or non-doubling growth array was accepted as attributable fresh native growth.");
            RetainEffects(f, p, failure);
        }
    }
}
