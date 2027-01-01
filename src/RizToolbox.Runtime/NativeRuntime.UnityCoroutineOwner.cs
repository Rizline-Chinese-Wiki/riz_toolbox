using System.Runtime.InteropServices;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Runtime;

/// <summary>Copied identities, not object liveness or a native installation receipt.
/// The caller keeps the borrowed receiver root alive for its entire observation.
/// A node, Coroutine wrapper and this native MonoBehaviour have separate identities.</summary>
internal readonly record struct NativeUnityCoroutineOwner(long ManagedReceiver, long NativeOwner, IntPtr ManagedClass);
internal readonly record struct NativeUnityCoroutineOwnerObservation(long ManagedReceiver, long CachedNativeOwner, IntPtr ManagedClass);

internal sealed partial class NativeRuntime
{
    // Unity can start a coroutine directly during scene activation, bypassing
    // both managed StartCoroutine methods. The frame's pointer is only a key:
    // never dereference it, create a wrapper, or ask Unity to load an asset.
    internal readonly record struct ActiveStartOwner(NativeEngineNodeFrame Start, NativeUnityCoroutineOwner Owner, int InstanceId)
    {
        internal bool Matches(NativeEngineNodeFrame frame, long receiver) =>
            Start.IsValid && Start.Kind == NativeEngineNodeKind.Start && Start.Arg2 != IntPtr.Zero
            && InstanceId != 0 && receiver != 0
            && Owner.ManagedReceiver == receiver && Owner.ManagedClass != IntPtr.Zero
            && frame.Kind == NativeEngineNodeKind.Start && frame.IsValid && frame.Arg0 != IntPtr.Zero
            && frame.Arg0.ToInt64() == Owner.NativeOwner && frame.Sequence == Start.Sequence
            && frame.Caller == Start.Caller && frame.Arg0 == Start.Arg0 && frame.Arg1 == Start.Arg1
            && frame.Arg2 == Start.Arg2 && frame.Arg3 == Start.Arg3;
    }

    internal int ReadBehaviourId(RootHandle root, long receiver)
    {
        VerifyAccess();
        var unity = Class("UnityEngine.CoreModule.dll", "UnityEngine", "Object");
        var id = Method(unity, "GetInstanceID", 0);
        if (_methodClass(id) != unity || DescribeReturnType(id) != "System.Int32")
            throw new UnsupportedSignatureException("Unity Object.GetInstanceID changed.");
        var current = root.Target;
        if (receiver == 0 || current.ToInt64() != receiver)
            throw new TargetExpiredException("The original behaviour changed before GetInstanceID.");
        var instance = Unbox<int>(Invoke(id, current));
        if (instance == 0 || root.Target != current)
            throw new TargetExpiredException("The original behaviour has no stable instance ID.");
        return instance;
    }

    // Only reached for a direct Unity start after both old objects have gone.
    // Keep the unique root alive through the caller's final boundary check.
    internal RootHandle? FindActiveStartOwner(IntPtr nativeOwner, Action guard)
    {
        VerifyAccess(); guard();
        if (nativeOwner == IntPtr.Zero) return null;
        var unity = Class("UnityEngine.CoreModule.dll", "UnityEngine", "Object");
        var mono = Class("UnityEngine.CoreModule.dll", "UnityEngine", "MonoBehaviour");
        RequireAssignable(unity, mono);
        var cached = InspectExactDeclaredReadField(unity, "m_CachedPtr", "System.IntPtr", false, 0x10);
        ValidateUnityBackingScalar(cached, "IntPtr", NativeValueKind.IntPtr, 24, IntPtr.Size);
        var find = Method(unity, "FindObjectsOfType", 1, true, new[] { "System.Type" });
        if (_methodClass(find) != unity || DescribeReturnType(find) != "UnityEngine.Object[]")
            throw new UnsupportedSignatureException("Unity object discovery signature changed.");

        guard();
        using var type = Root(Type(mono));
        guard();
        using var active = Root(Invoke(find, IntPtr.Zero, Arg.Ref(type.Target)));
        guard();
        var array = ObjectClass(active.Target);
        var element = ReadGraphExport<Ptr1>("il2cpp_class_get_element_class")(array);
        if (element != unity && element != mono)
            throw new UnsupportedSignatureException("Unexpected Unity behaviour vector.");
        using var slot = new Arg(IntPtr.Size);
        RootHandle? match = null;
        try
        {
            ReadRootedReferenceArrayCore(active, array, element, MaximumReadOnlyReferenceArrayLength,
                MaximumReadOnlyReferenceArrayLength, Inspect, guard);
            guard();
            var selected = match;
            match = null;
            return selected;
        }
        finally { match?.Dispose(); }

        void Inspect(int _, IntPtr token)
        {
            if (token == IntPtr.Zero) return;
            using var item = Root(token);
            var value = item.Target;
            RequireAssignable(mono, ObjectClass(value));
            _fieldGet(value, cached.Field, slot.Pointer);
            if (Marshal.ReadIntPtr(slot.Pointer) != nativeOwner) return;
            if (match is not null)
                throw new UnsupportedSignatureException("More than one active behaviour has the same native address.");
            match = Root(value);
        }
    }

    internal bool ConfirmActiveStartOwner(RootHandle root, NativeUnityCoroutineOwner expected, int instanceId, Action guard)
    {
        guard();
        var unity = Class("UnityEngine.CoreModule.dll", "UnityEngine", "Object");
        var resolve = Method(unity, "FindObjectFromInstanceID", 1, true, new[] { "System.Int32" });
        if (_methodClass(resolve) != unity || DescribeReturnType(resolve) != "UnityEngine.Object")
            throw new UnsupportedSignatureException("Unity instance lookup signature changed.");
        if (instanceId == 0 || ReadBehaviourId(root, expected.ManagedReceiver) != instanceId) return false;
        guard();
        if (Invoke(resolve, IntPtr.Zero, Arg.Value(instanceId)) != root.Target) return false;
        guard();
        return ReadUnityCoroutineOwner(root, expected.ManagedReceiver, guard) == expected;
    }

    /// <summary>Reads the official Object.m_CachedPtr field from an already rooted
    /// MonoBehaviour. The pinned Start icall loads the same receiver+0x10 value
    /// before passing RCX to the engine Start. No native owner/node is dereferenced,
    /// no object is created and a null cached pointer never invokes a fallback.</summary>
    internal NativeUnityCoroutineOwner ReadUnityCoroutineOwner(RootHandle receiverRoot, long expectedReceiver)
    {
        var value = ReadUnityCoroutineOwnerCore(receiverRoot, expectedReceiver, allowStableZero: false);
        return new(value.ManagedReceiver, value.CachedNativeOwner, value.ManagedClass);
    }

    /// <summary>Observes the same retained wrapper without interpreting a stable
    /// zero cached pointer as proof of death. The caller must keep its original
    /// owner identity and obtain independent destruction evidence. This method
    /// never dereferences that old native owner or invokes a Unity fallback.</summary>
    internal NativeUnityCoroutineOwnerObservation ObserveUnityCoroutineOwner(RootHandle receiverRoot, long expectedReceiver)
        => ReadUnityCoroutineOwnerCore(receiverRoot, expectedReceiver, allowStableZero: true);

    // Hold observations can be withdrawn by any official export callback. The
    // guarded overload checks the source between the individual native reads;
    // existing two-argument engine callers retain their original contract.
    internal NativeUnityCoroutineOwner ReadUnityCoroutineOwner(RootHandle receiverRoot, long expectedReceiver, Action guard)
    {
        var value = ReadUnityCoroutineOwnerGuarded(receiverRoot, expectedReceiver, allowStableZero: false, guard);
        return new(value.ManagedReceiver, value.CachedNativeOwner, value.ManagedClass);
    }

    internal NativeUnityCoroutineOwnerObservation ObserveUnityCoroutineOwner(RootHandle receiverRoot, long expectedReceiver, Action guard)
        => ReadUnityCoroutineOwnerGuarded(receiverRoot, expectedReceiver, allowStableZero: true, guard);

    private NativeUnityCoroutineOwnerObservation ReadUnityCoroutineOwnerGuarded(RootHandle receiverRoot,
        long expectedReceiver, bool allowStableZero, Action guard)
    {
        VerifyAccess(); ArgumentNullException.ThrowIfNull(receiverRoot); ArgumentNullException.ThrowIfNull(guard);
        guard();
        if (IntPtr.Size != 8 || expectedReceiver == 0)
            throw new UnsupportedSignatureException("Unity coroutine owner identity requires an exact rooted x64 receiver.");
        T O<T>(Func<T> read) => LineRingObserve(guard, read);

        // Canonical class resolution can call several exports on a cache miss;
        // its guarded path checks between those calls.
        var unityObject = LineEndpointClass("UnityEngine.CoreModule.dll", "UnityEngine", "Object", guard);
        var monoBehaviour = LineEndpointClass("UnityEngine.CoreModule.dll", "UnityEngine", "MonoBehaviour", guard);
        var receiver = O(() => receiverRoot.Target);
        if (receiver.ToInt64() != expectedReceiver)
            throw new TargetExpiredException("The retained coroutine receiver changed its managed identity.");
        var receiverClass = O(() => _objectClass(receiver));
        if (!O(() => _assignable(monoBehaviour, receiverClass))
            || !O(() => _assignable(unityObject, monoBehaviour)))
            throw new UnsupportedSignatureException("The source class is not assignable to the required target class.");

        // Field(Object, ...) would walk parent classes. The pinned Start icall
        // reads Object's own slot, so require the exact declaration directly.
        var field = O(() => _findField(unityObject, "m_CachedPtr"));
        var fieldParent = O(() => Api<Ptr1>("il2cpp_field_get_parent"));
        if (field == IntPtr.Zero || O(() => fieldParent(field)) != unityObject
            || (O(() => _fieldFlags(field)) & 0x10) != 0 || O(() => _fieldOffset(field)) != 0x10)
            throw new UnsupportedSignatureException("Unity Object cached-pointer metadata differs from the pinned owner layout.");
        var fieldType = O(() => _fieldType(field));
        var pointerClass = LineEndpointClass("mscorlib.dll", "System", "IntPtr", guard);
        var canonicalType = O(() => _classType(pointerClass));
        // Describe's type-name allocation can release through another export.
        // Check the exact scalar declaration here so every export in this
        // observation has a guard on both sides, including cache misses.
        if (fieldType == IntPtr.Zero || canonicalType == IntPtr.Zero
            || O(() => _typeClass(fieldType)) != pointerClass
            || O(() => _typeClass(canonicalType)) != pointerClass
            || O(() => _byRef(fieldType)) || O(() => _byRef(canonicalType))
            || O(() => _typeCode(fieldType)) != 24 || O(() => _typeCode(canonicalType)) != 24
            || !O(() => _isValueType(pointerClass)) || O(() => _isEnum(pointerClass))
            || O(() => _valueSize(pointerClass, out _)) != 8
            || Utf8(O(() => _classNamespace(pointerClass))) != "System"
            || Utf8(O(() => _className(pointerClass))) != "IntPtr")
            throw new UnsupportedSignatureException("Unity Object cached-pointer field is not a non-byref native pointer.");
        NativeAbi.ValidateValue(typeof(IntPtr), new("System.IntPtr", NativeValueKind.IntPtr, 8, Class: pointerClass));

        IntPtr ReadOwner()
        {
            var current = O(() => receiverRoot.Target);
            if (current != receiver) throw new TargetExpiredException("The retained coroutine receiver changed its managed identity.");
            using var output = new Arg(IntPtr.Size);
            O(() => { _fieldGet(current, field, output.Pointer); return 0; });
            guard(); var value = Marshal.ReadIntPtr(output.Pointer); guard();
            return value;
        }

        var owner = ReadOwner();
        if (owner == IntPtr.Zero && !allowStableZero)
            throw new TargetExpiredException("The retained Unity coroutine receiver has no live cached native owner.");
        if (O(() => receiverRoot.Target) != receiver || O(() => _objectClass(receiver)) != receiverClass
            || ReadOwner() != owner || O(() => receiverRoot.Target) != receiver
            || O(() => _objectClass(receiver)) != receiverClass || O(() => receiverRoot.Target) != receiver)
            throw new TargetExpiredException("The managed receiver or its cached native owner changed during capture.");
        guard();
        return new(expectedReceiver, owner.ToInt64(), receiverClass);
    }

    private NativeUnityCoroutineOwnerObservation ReadUnityCoroutineOwnerCore(RootHandle receiverRoot,
        long expectedReceiver, bool allowStableZero)
    {
        VerifyAccess(); ArgumentNullException.ThrowIfNull(receiverRoot);
        if (IntPtr.Size != 8 || expectedReceiver == 0)
            throw new UnsupportedSignatureException("Unity coroutine owner identity requires an exact rooted x64 receiver.");
        var receiver = receiverRoot.Target;
        if (receiver.ToInt64() != expectedReceiver)
            throw new TargetExpiredException("The retained coroutine receiver changed its managed identity.");
        var unityObject = Class("UnityEngine.CoreModule.dll", "UnityEngine", "Object");
        var monoBehaviour = Class("UnityEngine.CoreModule.dll", "UnityEngine", "MonoBehaviour");
        var receiverClass = ObjectClass(receiver);
        RequireAssignable(monoBehaviour, receiverClass);
        RequireAssignable(unityObject, monoBehaviour);
        var field = Field(unityObject, "m_CachedPtr");
        // Require the declaration on Object itself. A same-named subclass field
        // is not the cached pointer loaded by the native icall wrapper.
        if (Api<Ptr1>("il2cpp_field_get_parent")(field) != unityObject
            || (_fieldFlags(field) & 0x10) != 0 || _fieldOffset(field) != 0x10
            || _byRef(_fieldType(field)))
            throw new UnsupportedSignatureException("Unity Object cached-pointer metadata differs from the pinned owner layout.");
        var layout = Describe(_fieldType(field));
        if (layout.Name != "System.IntPtr" || layout.Kind != NativeValueKind.IntPtr || layout.Size != 8 || layout.ByRef)
            throw new UnsupportedSignatureException("Unity Object cached-pointer field is not a non-byref native pointer.");
        var owner = ReadField<IntPtr>(receiver, field, false);
        if (owner == IntPtr.Zero && !allowStableZero)
            throw new TargetExpiredException("The retained Unity coroutine receiver has no live cached native owner.");
        if (receiverRoot.Target != receiver || ObjectClass(receiver) != receiverClass
            || ReadField<IntPtr>(receiver, field, false) != owner || receiverRoot.Target != receiver
            || ObjectClass(receiver) != receiverClass || receiverRoot.Target != receiver)
            throw new TargetExpiredException("The managed receiver or its cached native owner changed during capture.");
        return new(expectedReceiver, owner.ToInt64(), receiverClass);
    }
}
