using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Judgements;

internal sealed partial class NativeJudgementBackend
{
    private void AttachRendererStartEvents(NativeSeekRendererBorrowWindow window, IntPtr module,
        IntPtr childClass, VerifiedHookTarget invoke, ExactHookBroker broker)
    {
        var producer = NativeFirstInstall.RequireReady();
        var callers = producer.ReadRendererTriggerCallers(module);
        var eventType = invoke.DeclaringClass;
        var triggerClass = _api.Class("Assembly-CSharp.dll", "", "EventTrigger");
        var poolItemClass = _api.NestedClass(childClass, "Trigger");
        var eventItemClass = _api.NestedClass(triggerClass, "Trigger");
        var childTriggers = List(Field(childClass, "triggers", "System.Collections.Generic.List<InLevel.EasyPoolChild.Trigger>", 0x30),
            "InLevel.EasyPoolChild.Trigger", poolItemClass);
        var eventTriggers = List(Field(triggerClass, "triggers", "System.Collections.Generic.List<EventTrigger.Trigger>", 0x28),
            "EventTrigger.Trigger", eventItemClass);
        var childEventField = Field(poolItemClass, "events", "UnityEngine.Events.UnityEvent", 0x10);
        var eventEventField = Field(eventItemClass, "events", "UnityEngine.Events.UnityEvent", 0x10);
        var persistentGroup = _api.Class("UnityEngine.CoreModule.dll", "UnityEngine.Events", "PersistentCallGroup");
        var persistentCall = _api.Class("UnityEngine.CoreModule.dll", "UnityEngine.Events", "PersistentCall");
        var groupField = Field(_api.Class("UnityEngine.CoreModule.dll", "UnityEngine.Events", "UnityEventBase"),
            "m_PersistentCalls", "UnityEngine.Events.PersistentCallGroup", 0x18);
        var groupList = List(Field(persistentGroup, "m_Calls", "System.Collections.Generic.List<UnityEngine.Events.PersistentCall>", 0x10),
            "UnityEngine.Events.PersistentCall", persistentCall);
        var target = Field(persistentCall, "m_Target", "UnityEngine.Object", 0x10);
        var method = Field(persistentCall, "m_MethodName", "System.String", 0x20);
        var mode = Field(persistentCall, "m_Mode", "UnityEngine.Events.PersistentListenerMode", 0x28);
        var state = Field(persistentCall, "m_CallState", "UnityEngine.Events.UnityEventCallState", 0x38);
        var component = _api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "Component");
        var gameObject = _api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "GameObject");
        var getGameObject = _api.InspectDeclaredMethod(component, "get_gameObject", Array.Empty<string>(), "UnityEngine.GameObject", module);

        window.AttachStartEventsObservation(callers, () => producer.ReadRendererTriggerCallers(module), Resolve,
            (enter, exit, fault) => broker.BindNativeVoidObservationWithActivity(invoke, enter, exit, fault));
        if (_rendererCoroutineStart is { } start)
            try { window.AttachChildOffsetObservation(start, () => NativeSeekRendererProfile.VerifyStockCoroutineStart(start, module)); }
            catch (Exception) { window.ChildOffsetObservationUnavailable = true; }
        else window.ChildOffsetObservationUnavailable = true;

        NativeSeekRendererBorrowWindow.StartEventRoots? Resolve(NativeRuntime.RootHandle child)
        {
            using var temporary = new Roots();
            var self = child.Target;
            if (self == IntPtr.Zero) return null;
            var events = ReadRows(child, childTriggers, 1, temporary);
            if (events is null) return null;
            var childEvent = Rooted(events[0], childEventField, eventType, temporary);
            var group = Rooted(childEvent, groupField, persistentGroup, temporary);
            var listeners = ReadRows(group, groupList, 2, temporary);
            if (listeners is null) return null;
            var trigger = Rooted(listeners[0], target, triggerClass, temporary);
            var ownRoot = Rooted(listeners[1], target, childClass, temporary);
            if (ownRoot.Target != self || !Role(listeners[0], "StartEvents") || !Role(listeners[1], "SetDirty")
                || GameObjectOf(trigger, temporary).Target != GameObjectOf(child, temporary).Target)
                return null;
            var triggerRows = ReadRows(trigger, eventTriggers, 1, temporary);
            if (triggerRows is null) return null;
            var startEvent = Rooted(triggerRows[0], eventEventField, eventType, temporary);
            var outer = childEvent.Target;
            var inner = startEvent.Target;
            if (outer == inner || child.Target != self) return null;
            NativeRuntime.RootHandle? keptOuter = null, keptInner = null, keptTrigger = null;
            try
            {
                keptOuter = _api.RetainExactObject(outer, eventType);
                keptInner = _api.RetainExactObject(inner, eventType);
                keptTrigger = _api.RetainExactObject(trigger.Target, triggerClass);
                temporary.Dispose();
                return new(keptOuter, keptInner, keptTrigger);
            }
            catch
            {
                try { keptInner?.Dispose(); }
                finally
                {
                    try { keptOuter?.Dispose(); }
                    finally { keptTrigger?.Dispose(); }
                }
                throw;
            }

            bool Role(NativeRuntime.RootHandle root, string expected)
                => _api.TextWithPublication(Rooted(root, method, method.FieldClass, temporary).Target) == expected
                    && (int)_api.ReadExactField<UnityEngine.Events.PersistentListenerMode>(root, mode) == 1
                    && (int)_api.ReadExactField<UnityEngine.Events.UnityEventCallState>(root, state) == 2;
        }

        NativeRuntime.RootHandle GameObjectOf(NativeRuntime.RootHandle owner, Roots roots)
        {
            NativeRuntime.RootHandle? retained = null;
            _api.InvokeReferenceWithPublication(getGameObject.MethodInfo, owner.Target,
                value => retained = roots.Add(_api.RetainExactObject(value, gameObject)));
            return retained ?? throw new UnsupportedSignatureException("Renderer trigger has no actual GameObject.");
        }

        NativeExactReadField Field(IntPtr owner, string name, string type, int offset)
            => _api.InspectExactDeclaredReadField(owner, name, type, false, offset);

        StartEventsList List(NativeExactReadField field, string itemName, IntPtr itemClass)
            => new(field, itemClass, Field(field.FieldClass, "_items", itemName + "[]", 0x10),
                Field(field.FieldClass, "_size", "System.Int32", 0x18), Field(field.FieldClass, "_version", "System.Int32", 0x1c));

        NativeRuntime.RootHandle Rooted(NativeRuntime.RootHandle owner, NativeExactReadField field, IntPtr exactClass, Roots roots)
        {
            NativeRuntime.RootHandle? retained = null;
            _api.PublishExactReferenceField(owner, field, value => retained = roots.Add(_api.RetainExactObject(value, exactClass)));
            return retained ?? throw new UnsupportedSignatureException("Renderer trigger graph missed a required exact reference.");
        }

        NativeRuntime.RootHandle[]? ReadRows(NativeRuntime.RootHandle owner, StartEventsList layout, int expected, Roots roots)
        {
            var list = Rooted(owner, layout.Field, layout.Field.FieldClass, roots);
            if (_api.ReadExactField<int>(list, layout.Size) != expected) return null;
            var version = _api.ReadExactField<int>(list, layout.Version);
            var array = Rooted(list, layout.Items, layout.Items.FieldClass, roots);
            var rows = new NativeRuntime.RootHandle[expected];
            var read = _api.ReadRootedReferenceArrayWithPublication(array, layout.Items.FieldClass, layout.ItemClass, 64, (slot, value) =>
            {
                if (slot < rows.Length) rows[slot] = roots.Add(_api.RetainExactObject(value, layout.ItemClass));
            });
            return read.Length >= expected && rows.All(root => root is not null)
                && _api.ReadExactField<int>(list, layout.Size) == expected && _api.ReadExactField<int>(list, layout.Version) == version
                && Rooted(list, layout.Items, layout.Items.FieldClass, roots).Target == array.Target
                && Rooted(owner, layout.Field, layout.Field.FieldClass, roots).Target == list.Target ? rows : null;
        }
    }

    private sealed record StartEventsList(NativeExactReadField Field, IntPtr ItemClass, NativeExactReadField Items,
        NativeExactReadField Size, NativeExactReadField Version);
}
