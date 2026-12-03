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
            long[] Managers, SeekRendererTweenQueue[] Queues);

        public SeekRendererTweenQueueEvidence ObserveTweenQueues(SeekRendererOwnershipConflict conflict)
        {
            if (_profile is not NativeSeekRendererProfile stock)
                throw new NotSupportedException("Stock renderer TweenManager observation requires the pinned renderer profile.");
            VerifySource();
            var child = conflict.Plan.Child;
            var member = conflict.Membership ?? throw new InvalidDataException("The renderer child has no exact observed pool membership.");
            var api = _owner._api;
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
            if (first.GameObject != second.GameObject || first.AddTween != second.AddTween || first.DelegateArray != second.DelegateArray
                || !first.Siblings.SequenceEqual(second.Siblings) || !first.Delegates.SequenceEqual(second.Delegates)
                || !first.Managers.SequenceEqual(second.Managers) || first.Queues.Length != second.Queues.Length
                || !first.Queues.Zip(second.Queues).All(pair => pair.First.Same(pair.Second)))
                throw new InvalidOperationException("The actual sibling or registered TweenManager graph changed across paired reads.");
            var evidence = SeekRendererTweenQueues.Match(child, second.GameObject, Array.AsReadOnly(second.Siblings),
                Array.AsReadOnly(second.Managers), second.Queues);
            try
            {
                if (conflict.Plan.PoolIndex == 1 && conflict.Plan.Pool == member.Pool && second.Siblings.Length == 2
                    && conflict.Child is { Dirty: false, TargetComponent: 0 } pooled && pooled.ParentPool == member.Pool
                    && conflict.PooledChild is { MatchesPooledTransform: true, Prefab.TargetComponent: 0 })
                {
                    var observed = _owner.ObserveRendererChildReturn(stock, _run, child, member.Pool,
                        (watch, broker) => AttachCompletion(watch, broker, second.Siblings), out var completionFailure);
                    evidence = evidence with { SubsequentChildReturn = observed, TweenCompletionObservationFailure = completionFailure };
                }
            }
            catch (Exception error) { evidence = evidence with { ChildReturnObservationFailure = error.Message }; }
            return evidence;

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
            void AttachCompletion(NativeSeekRendererReturnObservation watch, ExactHookBroker broker, long[] siblings)
            {
                // Adopt the existing caller-aware helper only. A missing
                // publication leaves the independent GetItem/Return watch live.
                var source = NativeFirstInstall.RequireReady().RequireTweenSourceReady();
                var callers = source.ReadRendererCompletionCallers(stock.Module);
                var useComplete = Native(() => api.InspectExactDeclaredReadField(metadata.TweenClass,
                    "useOnComplete", "System.Boolean", false, 0x46));
                var enabled = siblings.Where(value => Native(() => api.ReadExactField<bool>(Root(value), useComplete))).ToArray();
                if (enabled.Length != 1 || siblings[0] == siblings[1])
                    throw new UnsupportedSignatureException("Renderer completion requires precisely one enabled sibling.");
                var completing = enabled[0];
                var other = siblings.Single(value => value != completing);
                var eventRoot = ReadReference(Root(completing), metadata.OnComplete)
                    ?? throw new UnsupportedSignatureException("Renderer completion has no actual event.");
                VerifyPersistentReturn(eventRoot);
                var invoke = Native(() => api.ResolveObservedInstanceVoid0(stock.Module, metadata.OnComplete.FieldClass, "Invoke", 0x15642e0));
                watch.AttachTweenCompletion(broker, metadata, new(completing), new(other), Target(eventRoot), invoke, callers, () => source.ReadRendererCompletionCallers(stock.Module));
            }
            void VerifyPersistentReturn(NativeRuntime.RootHandle eventRoot)
            {
                IntPtr UnityClass(string name) => Native(() => api.Class("UnityEngine.CoreModule.dll", "UnityEngine.Events", name));
                NativeExactReadField Field(IntPtr cls, string name, string typeName, int offset)
                    => Native(() => api.InspectExactDeclaredReadField(cls, name, typeName, false, offset));
                NativeRuntime.RootHandle Required(NativeRuntime.RootHandle owner, NativeExactReadField field)
                    => ReadReference(owner, field) ?? throw new UnsupportedSignatureException("Renderer completion lost " + field.Name + ".");

                var group = Required(eventRoot, Field(UnityClass("UnityEventBase"), "m_PersistentCalls", "UnityEngine.Events.PersistentCallGroup", 0x18));
                var calls = Required(group, Field(UnityClass("PersistentCallGroup"), "m_Calls", "System.Collections.Generic.List<UnityEngine.Events.PersistentCall>", 0x10));
                var listClass = ClassOf(calls);
                var itemsField = Field(listClass, "_items", "UnityEngine.Events.PersistentCall[]", 0x10);
                var size = Field(listClass, "_size", "System.Int32", 0x18);
                var version = Field(listClass, "_version", "System.Int32", 0x1c);
                var initialVersion = Native(() => api.ReadExactField<int>(calls, version));
                var items = Required(calls, itemsField);
                var callClass = UnityClass("PersistentCall");
                var rows = ReadArray(items, itemsField.FieldClass, callClass, 64);
                if (Native(() => api.ReadExactField<int>(calls, size)) != 1 || rows.Length == 0 || rows[0] == 0
                    || Native(() => api.ReadExactField<int>(calls, version)) != initialVersion)
                    throw new UnsupportedSignatureException("Renderer completion does not have its exact single persistent return listener.");
                var row = Root(rows[0]);
                var receiver = Required(row, Field(callClass, "m_Target", "UnityEngine.Object", 0x10));
                var method = Required(row, Field(callClass, "m_MethodName", "System.String", 0x20));
                var mode = Field(callClass, "m_Mode", "UnityEngine.Events.PersistentListenerMode", 0x28);
                var state = Field(callClass, "m_CallState", "UnityEngine.Events.UnityEventCallState", 0x38);
                if (Target(receiver).ToInt64() != child || Native(() => api.TextWithPublication(Target(method))) != "ReturnToPool"
                    || (int)Native(() => api.ReadExactField<UnityEngine.Events.PersistentListenerMode>(row, mode)) != 1
                    || (int)Native(() => api.ReadExactField<UnityEngine.Events.UnityEventCallState>(row, state)) != 2)
                    throw new UnsupportedSignatureException("Renderer completion listener is not the runtime-only void return on this child.");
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
            TweenQueueRead Read()
            {
                var gameObject = RetirementReference(Root(child), getGameObject, gameObjectClass);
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
                var objectId = Target(gameObject).ToInt64();
                foreach (var sibling in siblings)
                {
                    var component = Root(sibling);
                    if (ClassOf(component) != metadata.TweenClass
                        || Target(RetirementReference(component, getGameObject, gameObjectClass)).ToInt64() != objectId)
                        throw new InvalidOperationException("A sibling TweenInfo belongs to a different GameObject.");
                }

                var add = ReadReference(null, addTween) ?? throw new InvalidDataException("The current TweenManager.AddTween registration is absent.");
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
                    var playing = ReadReference(manager, metadata.Playing)
                        ?? throw new InvalidDataException("A registered TweenManager has no playing array.");
                    var playingId = Target(playing).ToInt64();
                    var slots = ReadArray(playing, metadata.Playing.FieldClass, metadata.TweenClass, NativeRuntime.MaximumReadOnlyReferenceArrayLength);
                    var track = Native(() => api.ReadExactField<int>(manager, trackSize));
                    var working = Native(() => api.ReadExactField<int>(manager, workingSize));
                    if (track < 0 || track > slots.Length || working < 0 || working > track)
                        throw new InvalidDataException("A registered TweenManager has contradictory playing array counts.");
                    queues.Add(new(managerId, SeekRendererTweenQueueKind.Playing, playingId, playingId, working, 0, slots, track));
                    queues.Add(ReadQueue(manager, metadata.Scheduled, scheduledLayout, SeekRendererTweenQueueKind.Scheduled));
                    queues.Add(ReadQueue(manager, metadata.Ready, readyLayout, SeekRendererTweenQueueKind.Ready));
                }
                var delegateArray = arrayOfDelegates is null ? 0 : Target(arrayOfDelegates).ToInt64();
                return new(objectId, siblings, Target(add).ToInt64(), delegateArray, entries, managers.OrderBy(value => value).ToArray(), queues.ToArray());
            }
        }
    }
}
