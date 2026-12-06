using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.Judgements;

internal sealed partial class NativeJudgementBackend
{
    private sealed partial class NativeSeekRendererAccess
    {
        private sealed record TweenQueueRead(long GameObject, long[] Siblings, long AddTween, long DelegateArray, long[] Delegates,
            long[] Managers, SeekRendererTweenQueue[] Queues)
        {
            internal bool Same(TweenQueueRead other)
                => GameObject == other.GameObject && AddTween == other.AddTween && DelegateArray == other.DelegateArray
                    && Siblings.SequenceEqual(other.Siblings) && Delegates.SequenceEqual(other.Delegates)
                    && Managers.SequenceEqual(other.Managers) && Queues.Length == other.Queues.Length
                    && Queues.Zip(other.Queues).All(pair => pair.First.Same(pair.Second));
        }

        public SeekRendererTweenQueueEvidence ObserveTweenQueues(SeekRendererOwnershipConflict conflict)
        {
            if (_profile is not NativeSeekRendererProfile stock)
                throw new NotSupportedException("Stock renderer TweenManager observation requires the pinned renderer profile.");
            VerifySource();
            var child = conflict.Plan.Child;
            var member = conflict.Membership ?? throw new InvalidDataException("The renderer child has no exact observed pool membership.");
            var api = _owner._api;
            var window = _owner._rendererBorrowWindow;
            var sameWindow = window is { Closed: false } && window.Run.RunId == _run.RunId
                && window.Run.SceneGeneration == _run.SceneGeneration ? window : null;
            var metadata = Native(() => api.InspectTweenSourcesMetadata(stock.Module));
            var expectedAdd = Native(() => api.ResolveTweenOperation(stock.Module, NativeTweenOperation.AddTweenToWaitingList));
            var gameObjectClass = Native(() => api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "GameObject"));
            var getGameObject = RetirementMethod(_componentClass, "get_gameObject", "UnityEngine.GameObject");
            var getComponents = RetirementMethod(gameObjectClass, "GetComponentsInternal", "System.Array", "System.Type", "System.Boolean",
                "System.Boolean", "System.Boolean", "System.Boolean", "System.Object");
            var type = Native(() => Adopt(api.Type(metadata.TweenClass)));
            var addTween = Native(() => api.InspectExactDeclaredReadField(metadata.ManagerClass, "AddTween", "System.Action<TweenInfo>", true));
            var delegateClass = Native(() => api.Class("mscorlib.dll", "System", "Delegate"));
            var multicastClass = Native(() => api.Class("mscorlib.dll", "System", "MulticastDelegate"));
            var delegates = Native(() => api.InspectExactDeclaredReadField(multicastClass, "delegates", "System.Delegate[]", false, 0x78));
            var target = Native(() => api.InspectExactDeclaredReadField(delegateClass, "m_target", "System.Object", false, 0x20));
            var trackSize = Native(() => api.InspectExactDeclaredReadField(metadata.ManagerClass, "tweenTrackSize", "System.Int32", false, 0x38));
            var workingSize = Native(() => api.InspectExactDeclaredReadField(metadata.ManagerClass, "_workingTweenTrackSize", "System.Int32", false, 0x3c));
            var scheduledLayout = Native(() => api.InspectTweenQueueClass(metadata.Scheduled.FieldClass, NativeTweenQueueKind.List, metadata.TweenClass));
            var readyLayout = Native(() => api.InspectTweenQueueClass(metadata.Ready.FieldClass, NativeTweenQueueKind.Stack, metadata.TweenClass));

            VerifyConflict();
            var first = Read();
            var second = Read();
            VerifyConflict();
            VerifySource();
            if (!first.Same(second))
                throw new InvalidOperationException("The actual sibling or registered TweenManager graph changed across paired reads.");
            var evidence = SeekRendererTweenQueues.Match(child, second.GameObject, Array.AsReadOnly(second.Siblings),
                Array.AsReadOnly(second.Managers), second.Queues);
            var inventoryRequested = StockRendererCallbackInventory.IsRequested();
            if (inventoryRequested)
                evidence = evidence with
                {
                    CallbackInventoryReason = sameWindow?.ExecutesObserved == true
                        ? StockRendererCallbackInventoryReason.ExactExecuteReturnMissing
                        : StockRendererCallbackInventoryReason.ExecuteProbeUnavailable
                };
            try
            {
                if (StockRendererReturnVariant.TweenCount(conflict.Plan.PoolIndex) == second.Siblings.Length && second.Siblings.Length != 0
                    && conflict.Plan.Pool == member.Pool && member.ListKind == "available"
                    && conflict.Child is { Dirty: false, TargetComponent: 0 } pooled && pooled.ParentPool == member.Pool
                    && conflict.PooledChild is { MatchesPooledTransform: true, Prefab.TargetComponent: 0 } pooledEvidence)
                {
                    var pool = ReadRendererPool(member.Pool);
                    if (pool.PoolSize != 40 || pool.Prefab != pooledEvidence.Prefab.Reference
                        || ReadRendererChild(pool.Prefab) != pooledEvidence.Prefab)
                        throw new UnsupportedSignatureException("Renderer return no longer names its exact pool prefab.");
                    var prefabGameObject = GameObjectOf(pool.Prefab);
                    if (prefabGameObject == second.GameObject)
                        throw new UnsupportedSignatureException("Renderer conflict names its prefab GameObject as an instance.");
                    var prefab = ReadReturnGraph(pool.Prefab, prefabGameObject, ReadSiblings(prefabGameObject));
                    var instance = ReadReturnGraph(child, second.GameObject, second.Siblings);
                    var completionTween = StockRendererReturnVariant.Verify(conflict.Plan.PoolIndex, prefab, instance);
                    VerifyConflict();
                    var observed = _owner.ObserveRendererChildReturn(stock, _run, child, member.Pool, completionTween,
                        (watch, broker) => AttachCompletion(watch, broker, completionTween, second.Siblings), out var completionFailure);
                    if (observed?.PlanBorrow is { } acquired)
                    {
                        var noteOrdinal = Array.IndexOf(_noteRefs, acquired.Note);
                        var note = noteOrdinal < 0 ? null : ReadRendererNote(noteOrdinal);
                        if (acquired.Plan != conflict.Plan.Reference || acquired.Parent != conflict.Plan.TargetParent
                            || note is null || note.Array != acquired.RendererArray || (uint)acquired.Slot >= note.Plans.Count
                            || note.Plans[acquired.Slot] != acquired.Plan)
                            observed = observed with { PlanBorrow = null, ExecuteReturn = null, InlineStartEvents = null };
                    }
                    evidence = evidence with
                    {
                        SubsequentChildReturn = observed,
                        TweenCompletionObservationFailure = completionFailure,
                        AppearObservationFailure = sameWindow?.AppearUnavailable,
                        ExecuteObservationFailure = sameWindow?.ExecuteUnavailable,
                        StartEventsObservationFailure = sameWindow?.StartEventsUnavailable,
                        ChildOffsetObservationUnavailable = sameWindow?.ChildOffsetObservationUnavailable == true
                    };
                    if (sameWindow is not null && observed?.ExecuteReturn is { } execution)
                    {
                        var managerReadUnavailable = false;
                        try { evidence = evidence with { ExecuteManagerQueues = ReadExecuteQueues(sameWindow, execution, second) }; }
                        catch (Exception error)
                        {
                            evidence = evidence with { ExecuteObservationFailure = error.Message };
                            managerReadUnavailable = true;
                        }
                        if (inventoryRequested)
                        {
                            var reason = managerReadUnavailable ? StockRendererCallbackInventoryReason.ManagerReadNotAllowed
                                : StockRendererCallbackInventory.MissingPrerequisite(evidence.ExecuteManagerQueues);
                            if (reason is { } missing)
                                evidence = evidence with { CallbackInventoryReason = missing };
                            else
                            {
                                var readPhase = StockRendererCallbackInventoryReason.ManagerReadNotAllowed;
                                try
                                {
                                    var (inventory, outcome) = ReadCurrentInventory(ref readPhase);
                                    evidence = evidence with { CurrentCallbackInventory = inventory, CallbackInventoryReason = outcome };
                                }
                                catch (StockRendererCallbackInventoryMismatch error)
                                {
                                    evidence = evidence with
                                    {
                                        CallbackInventoryReason = error.Reason,
                                        CallbackInventoryCacheMismatch = error.EventCache,
                                        CallbackInventoryListenerFailure = error.Listener
                                    };
                                }
                                catch (Exception)
                                {
                                    evidence = evidence with { CallbackInventoryReason = readPhase };
                                }
                            }
                        }

                        (StockRendererCallbackInventory?, StockRendererCallbackInventoryReason) ReadCurrentInventory(
                            ref StockRendererCallbackInventoryReason phase)
                        {
                            if (second.DelegateArray != 0 || second.Delegates.Length != 1 || second.Delegates[0] != second.AddTween
                                || second.Managers.Length != 1 || second.Managers[0] != execution.Manager)
                                return (null, StockRendererCallbackInventoryReason.ManagerDelegateMismatch);
                            var addMethod = Native(() => api.InspectDeclaredMethod(metadata.ManagerClass, "AddTweenToWaitingList",
                                new[] { "TweenInfo" }, "System.Void", stock.Module));
                            if (addMethod.MethodInfo != expectedAdd.MethodInfo || addMethod.Entry?.Rva != 0x396be0)
                                return (null, StockRendererCallbackInventoryReason.ManagerDelegateMismatch);
                            var firstInventory = CaptureInventory(ref phase);
                            var secondInventory = CaptureInventory(ref phase);
                            phase = StockRendererCallbackInventoryReason.ManagerReadNotAllowed;
                            return firstInventory.Same(secondInventory)
                                && StockRendererCallbackInventory.MissingPrerequisite(ReadExecuteQueues(sameWindow, execution, second)) is null
                                ? (secondInventory, StockRendererCallbackInventoryReason.Verified)
                                : (null, StockRendererCallbackInventoryReason.ChangedDuringRead);

                            StockRendererCallbackInventory CaptureInventory(ref StockRendererCallbackInventoryReason readStage)
                            {
                                readStage = StockRendererCallbackInventoryReason.ManagerReadNotAllowed;
                                if (!IsDirectStockRendererDelegate(Root(second.AddTween), addTween.FieldClass, execution.Manager, addMethod, stock.Module))
                                    throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.ManagerDelegateMismatch);
                                readStage = StockRendererCallbackInventoryReason.PrefabReadNotAllowed;
                                if (ReadRendererPool(member.Pool).Prefab != pool.Prefab
                                    || ReadRendererChild(pool.Prefab) != pooledEvidence.Prefab || GameObjectOf(pool.Prefab) != prefabGameObject)
                                    throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.ChangedDuringRead);
                                var prefabEvents = new List<StockRendererEventInventory>();
                                var childEvents = new List<StockRendererEventInventory>();
                                var currentPrefab = ReadReturnGraph(pool.Prefab, prefabGameObject, ReadSiblings(prefabGameObject),
                                    prefabEvents, StockRendererEventScope.Prefab);
                                readStage = StockRendererCallbackInventoryReason.InstanceReadNotAllowed;
                                var currentChild = ReadReturnGraph(child, second.GameObject, second.Siblings,
                                    childEvents, StockRendererEventScope.Instance);
                                StockRendererTweenMember verified;
                                try { verified = StockRendererReturnVariant.Verify(conflict.Plan.PoolIndex, currentPrefab, currentChild); }
                                catch (UnsupportedSignatureException)
                                {
                                    throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.StockGraphMismatch);
                                }
                                if (verified.Reference != execution.Tween
                                    || prefabEvents.Concat(childEvents).Select(item => item.Graph.Event).Distinct().Count()
                                        != prefabEvents.Count + childEvents.Count)
                                    throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.StockGraphMismatch);
                                return new(execution, second.AddTween, prefabEvents.AsReadOnly(), childEvents.AsReadOnly());
                            }
                        }
                    }
                }
            }
            catch (Exception error)
            {
                evidence = evidence with
                {
                    ChildReturnObservationFailure = error.Message,
                    CallbackInventoryReason = inventoryRequested ? StockRendererCallbackInventoryReason.RendererReadNotAllowed : null
                };
            }
            return evidence;

            SeekRendererExecuteManagerQueueEvidence? ReadExecuteQueues(NativeSeekRendererBorrowWindow window,
                SeekRendererExecuteReturnEvidence execution, TweenQueueRead expected)
            {
                if (!window.PublishExecuteManager(new(child), new(member.Pool), execution, value => Adopt(value)))
                    return null;
                var manager = Root(execution.Manager);
                if (ClassOf(manager) != metadata.ManagerClass) return null;
                var over = Field(metadata.TweenClass, "isOver", "System.Boolean", 0xd8);
                bool[] ReadSiblingsOver() => expected.Siblings.Select(sibling => Native(() => api.ReadExactField<bool>(Root(sibling), over))).ToArray();
                var beforeOver = ReadSiblingsOver();
                var before = ReadManagerQueues(manager);
                var actual = Read();
                var after = ReadManagerQueues(manager);
                var afterOver = ReadSiblingsOver();
                VerifyConflict();
                VerifySource();
                if (!expected.Same(actual) || !beforeOver.SequenceEqual(afterOver)
                    || !before.Zip(after).All(pair => pair.First.Same(pair.Second))
                    || window.Read(new(child), new(member.Pool), new(execution.Tween), new(execution.CompletionEvent))?.ExecuteReturn != execution)
                    return null;
                var matches = SeekRendererTweenQueues.Match(child, actual.GameObject, actual.Siblings,
                    actual.Managers, after).Occurrences;
                return new(execution, actual.Managers.Contains(execution.Manager), afterOver.All(value => value), matches);
            }

            void VerifyConflict()
            {
                var pool = ReadRendererPool(member.Pool);
                var available = pool.Available;
                if (ReadRendererPlan(conflict.Plan.Reference) != conflict.Plan
                    || ReadRendererChild(child) != conflict.Child || pool.ChildCount != available.Size
                    || available.Reference != member.List || available.Backing != member.Backing
                    || available.Size != member.Size || available.Version != member.Version
                    || member.Slot < 0 || member.Slot >= available.Size || available.CapacitySlots[member.Slot] != child)
                    throw new InvalidOperationException("The exact plan or pooled child changed during TweenManager observation.");
            }
            NativeRuntime.RootHandle? ReadReference(NativeRuntime.RootHandle? receiver, NativeExactReadField field)
            {
                NativeRuntime.RootHandle? root = null;
                Native(() =>
                {
                    void Publish(IntPtr pointer) { if (pointer != IntPtr.Zero) root = Adopt(pointer); }
                    if (receiver is null) api.PublishExactStaticReferenceField(field, Publish);
                    else api.PublishExactReferenceField(receiver, field, Publish);
                    return 0;
                });
                return root;
            }
            long[] ReadArray(NativeRuntime.RootHandle array, IntPtr arrayClass, IntPtr elementClass, int limit)
                => Native(() => api.ReadRootedReferenceArrayWithPublication(array, arrayClass, elementClass, limit,
                    (_, pointer) => { if (pointer != IntPtr.Zero) Adopt(pointer); })).Items.Select(value => value.ToInt64()).ToArray();
            void AttachCompletion(NativeSeekRendererReturnObservation watch, ExactHookBroker broker,
                StockRendererTweenMember completing, long[] siblings)
            {
                // Adopt the existing caller-aware helper only. A missing
                // publication leaves the independent GetItem/Return watch live.
                var producer = NativeFirstInstall.RequireReady();
                var source = producer.RequireTweenSourceReady();
                var callers = source.ReadRendererCompletionCallers(stock.Module);
                var invoke = Native(() => api.ResolveObservedInstanceVoid0(stock.Module, metadata.OnComplete.FieldClass, "Invoke", producer.ImageProfile.UnityRva, producer.ImageProfile));
                var otherSiblings = siblings.Where(value => value != completing.Reference).Select(value => new IntPtr(value)).ToArray();
                watch.AttachTweenCompletion(broker, metadata, new(completing.Reference), otherSiblings, new(completing.CompletionEvent),
                    invoke, callers, () => source.ReadRendererCompletionCallers(stock.Module));
            }
            IntPtr UnityClass(string name) => Native(() => api.Class("UnityEngine.CoreModule.dll", "UnityEngine.Events", name));
            NativeExactReadField Field(IntPtr cls, string name, string typeName, int offset)
                => Native(() => api.InspectExactDeclaredReadField(cls, name, typeName, false, offset));
            NativeRuntime.RootHandle Required(NativeRuntime.RootHandle owner, NativeExactReadField field)
                => ReadReference(owner, field) ?? throw new UnsupportedSignatureException("Renderer trigger graph lost " + field.Name + ".");

            long[] ReadList(NativeRuntime.RootHandle list, IntPtr itemClass, string itemName, int max)
            {
                var listClass = ClassOf(list);
                var itemsField = Field(listClass, "_items", itemName + "[]", 0x10);
                var size = Field(listClass, "_size", "System.Int32", 0x18);
                var version = Field(listClass, "_version", "System.Int32", 0x1c);
                var count = Native(() => api.ReadExactField<int>(list, size));
                var initialVersion = Native(() => api.ReadExactField<int>(list, version));
                if (count < 0 || count > max) throw new UnsupportedSignatureException("Renderer trigger list exceeded its stock bounds.");
                var items = Required(list, itemsField);
                var rows = ReadArray(items, itemsField.FieldClass, itemClass, 64);
                if (count > rows.Length || rows.Take(count).Any(value => value == 0)
                    || Native(() => api.ReadExactField<int>(list, size)) != count
                    || Native(() => api.ReadExactField<int>(list, version)) != initialVersion
                    || Target(Required(list, itemsField)) != Target(items))
                    throw new UnsupportedSignatureException("Renderer trigger list changed its exact storage or members.");
                return rows[..count];
            }
            StockRendererPersistentCall[] ReadPersistentCalls(NativeRuntime.RootHandle eventRoot, IntPtr exactClass)
            {
                if (ClassOf(eventRoot) != exactClass)
                    throw new UnsupportedSignatureException("Renderer trigger changed its actual UnityEvent class.");
                var group = Required(eventRoot, Field(UnityClass("UnityEventBase"), "m_PersistentCalls", "UnityEngine.Events.PersistentCallGroup", 0x18));
                var calls = Required(group, Field(UnityClass("PersistentCallGroup"), "m_Calls", "System.Collections.Generic.List<UnityEngine.Events.PersistentCall>", 0x10));
                var callClass = UnityClass("PersistentCall");
                var receiver = Field(callClass, "m_Target", "UnityEngine.Object", 0x10);
                var method = Field(callClass, "m_MethodName", "System.String", 0x20);
                var mode = Field(callClass, "m_Mode", "UnityEngine.Events.PersistentListenerMode", 0x28);
                var state = Field(callClass, "m_CallState", "UnityEngine.Events.UnityEventCallState", 0x38);
                return ReadList(calls, callClass, "UnityEngine.Events.PersistentCall", 4).Select(ReadRow).ToArray();

                StockRendererPersistentCall ReadRow(long pointer)
                {
                    var row = Root(pointer);
                    var target = Target(Required(row, receiver)).ToInt64();
                    var methodName = Target(Required(row, method));
                    return new(target, Native(() => api.TextWithPublication(methodName)),
                        (int)Native(() => api.ReadExactField<UnityEngine.Events.PersistentListenerMode>(row, mode)) == 1
                        && (int)Native(() => api.ReadExactField<UnityEngine.Events.UnityEventCallState>(row, state)) == 2);
                }
            }
            StockRendererReturnGraph ReadReturnGraph(long renderer, long gameObject, IReadOnlyList<long> siblings,
                List<StockRendererEventInventory>? inventory = null, StockRendererEventScope scope = default)
            {
                var triggerClass = Native(() => api.Class("Assembly-CSharp.dll", "", "EventTrigger"));
                var (childOffset, childCalls) = ReadTrigger(renderer, stock.ChildClass, "InLevel.EasyPoolChild.Trigger", 0x30);
                if (childCalls.Length != 2 || childCalls[0].Method != "StartEvents" || ClassOf(Root(childCalls[0].Target)) != triggerClass
                    || GameObjectOf(childCalls[0].Target) != gameObject)
                    throw new UnsupportedSignatureException("Renderer child trigger does not target its own exact EventTrigger.");
                var trigger = childCalls[0].Target;
                var (triggerOffset, playCalls) = ReadTrigger(trigger, triggerClass, "EventTrigger.Trigger", 0x28);
                if (inventory is not null)
                {
                    var triggerRoot = Root(trigger);
                    var flags = new[] { ("playOnStart", 0x20), ("playOnEnable", 0x21), ("playOnDisable", 0x22),
                        ("refuseInvokeBeforeEventsFinished", 0x23), ("refuseInvokeWhileTouchBlocked", 0x24), ("_refuseInvoke", 0x30) };
                    if (flags.Any(flag => Native(() => api.ReadExactField<bool>(triggerRoot,
                        Field(triggerClass, flag.Item1, "System.Boolean", flag.Item2)))))
                        throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.StockGraphMismatch);
                }
                var tweenClass = metadata.TweenClass;
                var tweenKind = Field(tweenClass, "tweenType", "TweenInfo.TweenType", 0x40);
                var ease = Field(tweenClass, "easeType", "TweenInfo.EaseType", 0x30);
                var duration = Field(tweenClass, "duration", "System.Single", 0x28);
                var delay = Field(tweenClass, "delay", "System.Single", 0x2c);
                var autoPlay = Field(tweenClass, "autoPlay", "System.Boolean", 0xa0);
                var useStart = Field(tweenClass, "useOnStart", "System.Boolean", 0x45);
                var useComplete = Field(tweenClass, "useOnComplete", "System.Boolean", 0x46);
                var sendMessage = inventory is null ? null : Field(tweenClass, "caMessage", "System.String", 0xa8);
                var tweens = new List<StockRendererTweenMember>(siblings.Count);
                foreach (var sibling in siblings)
                {
                    var root = Root(sibling);
                    var playSlot = inventory is null ? -1 : Array.FindIndex(playCalls, call => call.Target == sibling);
                    if (inventory is not null && playSlot < 0)
                        throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.StockGraphMismatch);
                    string TweenEvent(string name) => $"TweenInfo[{playSlot}].{name}";
                    var end = ReadReference(root, metadata.OnComplete);
                    if (ReadReference(root, metadata.OnStart) is { } start
                        && CaptureCalls(sibling, TweenEvent(metadata.OnStart.Name), start, metadata.OnStart.FieldClass).Length != 0)
                        throw new UnsupportedSignatureException("Renderer Tween has a foreign start listener.");
                    if (inventory is not null && ReadReference(root, metadata.OnTween) is { } onTween
                        && CaptureCalls(sibling, TweenEvent(metadata.OnTween.Name), onTween, metadata.OnTween.FieldClass).Length != 0)
                        throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.StockGraphMismatch);
                    if (sendMessage is not null && ReadReference(root, sendMessage) is { } message
                        && Native(() => api.TextWithPublication(Target(message))).Length != 0)
                        throw new StockRendererCallbackInventoryMismatch(StockRendererCallbackInventoryReason.StockGraphMismatch);
                    tweens.Add(new(sibling, end is null ? 0 : Target(end).ToInt64(), Native(() => api.ReadTweenInt32EnumField(root, tweenKind)),
                        Native(() => api.ReadTweenInt32EnumField(root, ease)), Native(() => api.ReadExactField<float>(root, duration)),
                        Native(() => api.ReadExactField<float>(root, delay)), Native(() => api.ReadExactField<bool>(root, autoPlay)),
                        Native(() => api.ReadExactField<bool>(root, useStart)), Native(() => api.ReadExactField<bool>(root, useComplete)),
                        end is null ? Array.Empty<StockRendererPersistentCall>()
                            : CaptureCalls(sibling, TweenEvent(metadata.OnComplete.Name), end, metadata.OnComplete.FieldClass)));
                }
                return new(renderer, trigger, childOffset, triggerOffset, childCalls, playCalls, tweens);

                (float Offset, StockRendererPersistentCall[] Calls) ReadTrigger(long owner, IntPtr cls, string itemName, int offset)
                {
                    var itemClass = Native(() => api.NestedClass(cls, "Trigger"));
                    var list = Required(Root(owner), Field(cls, "triggers", $"System.Collections.Generic.List<{itemName}>", offset));
                    var rows = ReadList(list, itemClass, itemName, 1);
                    if (rows.Length != 1) throw new UnsupportedSignatureException("Renderer trigger source must have exactly one event.");
                    var item = Root(rows[0]);
                    var events = Required(item, Field(itemClass, "events", "UnityEngine.Events.UnityEvent", 0x10));
                    var offsetField = Field(itemClass, "offset", "System.Single", 0x18);
                    return (Native(() => api.ReadExactField<float>(item, offsetField)),
                        CaptureCalls(owner, itemName, events, metadata.OnComplete.FieldClass));
                }

                StockRendererPersistentCall[] CaptureCalls(long owner, string name, NativeRuntime.RootHandle evt, IntPtr exactClass)
                {
                    var calls = ReadPersistentCalls(evt, exactClass);
                    inventory?.Add(ReadStockRendererEventInventory(owner, name, evt, calls, metadata, stock.Module, scope));
                    return calls;
                }
            }
            SeekRendererTweenQueue ReadQueue(NativeRuntime.RootHandle manager, NativeExactReadField field,
                NativeTweenQueueLayout layout, SeekRendererTweenQueueKind kind)
            {
                var queue = ReadReference(manager, field) ?? throw new InvalidDataException("A registered TweenManager queue is absent.");
                if (ClassOf(queue) != layout.Class) throw new UnsupportedSignatureException("A registered TweenManager queue changed its exact class.");
                var count = Native(() => api.ReadExactField<int>(queue, layout.SizeField));
                var version = Native(() => api.ReadExactField<int>(queue, layout.VersionField));
                var backing = ReadReference(queue, layout.BackingField) ?? throw new InvalidDataException("A TweenManager queue backing is absent.");
                var slots = ReadArray(backing, layout.ArrayClass, layout.ElementClass, NativeRuntime.MaximumReadOnlyReferenceArrayLength);
                return new(Target(manager).ToInt64(), kind, Target(queue).ToInt64(), Target(backing).ToInt64(), count, version, slots);
            }
            SeekRendererTweenQueue[] ReadManagerQueues(NativeRuntime.RootHandle manager)
            {
                var playing = ReadReference(manager, metadata.Playing)
                    ?? throw new InvalidDataException("An actual TweenManager has no playing array.");
                var playingId = Target(playing).ToInt64();
                var slots = ReadArray(playing, metadata.Playing.FieldClass, metadata.TweenClass, NativeRuntime.MaximumReadOnlyReferenceArrayLength);
                var track = Native(() => api.ReadExactField<int>(manager, trackSize));
                var working = Native(() => api.ReadExactField<int>(manager, workingSize));
                if (track < 0 || track > slots.Length || working < 0 || working > track)
                    throw new InvalidDataException("An actual TweenManager has contradictory playing array counts.");
                return new[]
                {
                    new SeekRendererTweenQueue(Target(manager).ToInt64(), SeekRendererTweenQueueKind.Playing,
                        playingId, playingId, working, 0, slots, track),
                    ReadQueue(manager, metadata.Scheduled, scheduledLayout, SeekRendererTweenQueueKind.Scheduled),
                    ReadQueue(manager, metadata.Ready, readyLayout, SeekRendererTweenQueueKind.Ready)
                };
            }
            long GameObjectOf(long component)
                => Target(RetirementReference(Root(component), getGameObject, gameObjectClass)).ToInt64();

            long[] ReadSiblings(long objectId)
            {
                var gameObject = Root(objectId);
                NativeRuntime.RootHandle? array = null;
                using var tweenType = A.Ref(Target(type));
                using var typedArray = A.Value(true);
                using var recursive = A.Value(false);
                using var includeInactive = A.Value(true);
                using var reverse = A.Value(false);
                using var noResultList = A.Ref(IntPtr.Zero);
                Native(() => api.InvokeReferenceWithPublication(getComponents.MethodInfo, Target(gameObject),
                    pointer => { if (pointer != IntPtr.Zero) array = Adopt(pointer); },
                    tweenType, typedArray, recursive, includeInactive, reverse, noResultList));
                if (array is null) throw new InvalidDataException("The exact child GameObject published no sibling TweenInfo array.");
                var siblings = ReadArray(array, metadata.Playing.FieldClass, metadata.TweenClass, 64);
                foreach (var sibling in siblings)
                {
                    var component = Root(sibling);
                    if (ClassOf(component) != metadata.TweenClass
                        || Target(RetirementReference(component, getGameObject, gameObjectClass)).ToInt64() != objectId)
                        throw new InvalidOperationException("A sibling TweenInfo belongs to a different GameObject.");
                }

                return siblings;
            }
            TweenQueueRead Read()
            {
                var objectId = GameObjectOf(child);
                var siblings = ReadSiblings(objectId);
                var add = ReadReference(null, addTween);
                if (add is null)
                {
                    // An executing manager is retained independently of its
                    // current registration. Preserve exact absence only in
                    // the active diagnostic, never as callback retirement.
                    if (sameWindow?.ExecutesObserved == true)
                        return new(objectId, siblings, 0, 0, Array.Empty<long>(), Array.Empty<long>(), Array.Empty<SeekRendererTweenQueue>());
                    throw new InvalidDataException("The current TweenManager.AddTween registration is absent.");
                }
                if (ClassOf(add) != addTween.FieldClass) throw new UnsupportedSignatureException("TweenManager.AddTween changed its exact delegate class.");
                var arrayOfDelegates = ReadReference(add, delegates);
                var entries = arrayOfDelegates is null ? new[] { Target(add).ToInt64() }
                    : ReadArray(arrayOfDelegates, delegates.FieldClass, delegateClass, 32);
                if (entries.Length == 0) throw new InvalidDataException("The current TweenManager.AddTween multicast has no leaves.");
                var managers = new HashSet<long>();
                var queues = new List<SeekRendererTweenQueue>();
                foreach (var entry in entries)
                {
                    var leaf = Root(entry);
                    var manager = ReadReference(leaf, target);
                    if (manager is null || ClassOf(leaf) != addTween.FieldClass || ClassOf(manager) != metadata.ManagerClass || !Alive(manager))
                        throw new UnsupportedSignatureException("An actual TweenManager.AddTween leaf has an unsupported receiver or delegate class.");
                    var method = Native(() => api.InspectRootedDelegateMethod(leaf, addTween.FieldClass, stock.Module));
                    var managerId = Target(manager).ToInt64();
                    if (method.Target.ToInt64() != managerId || method.Virtual || method.Method.MethodInfo != expectedAdd.MethodInfo)
                        throw new UnsupportedSignatureException("An actual TweenManager.AddTween leaf is not the pinned queue admission.");
                    if (!managers.Add(managerId)) continue;
                    queues.AddRange(ReadManagerQueues(manager));
                }
                var delegateArray = arrayOfDelegates is null ? 0 : Target(arrayOfDelegates).ToInt64();
                return new(objectId, siblings, Target(add).ToInt64(), delegateArray, entries, managers.OrderBy(value => value).ToArray(), queues.ToArray());
            }
        }
    }
}
