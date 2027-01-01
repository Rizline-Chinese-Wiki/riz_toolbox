using System.Runtime.InteropServices;

namespace RizToolbox.Runtime;

/// <summary>Official declared-field evidence. A saved descriptor grants no access:
/// every read rechecks current metadata and the actual caller-owned receiver root.</summary>
internal sealed record NativeExactReadField(IntPtr Field, IntPtr Type, IntPtr DeclaringClass,
    IntPtr FieldClass, string Name, string TypeName, bool IsStatic, int Offset, int Size, uint Flags);

internal sealed partial class NativeRuntime
{
    // A descriptor never authorizes a read. Only share the name-to-field
    // enumeration for one synchronous projection. All storage, ownership
    // and shadowing checks below still run for each field of each receiver.
    internal sealed class FieldScan
    {
        private readonly Dictionary<IntPtr, Dictionary<string, IntPtr>> _tables = new();
        private NativeRuntime? _owner;
        private bool _closed;

        internal IntPtr Find(NativeRuntime api, IntPtr declaringClass, string name)
        {
            if (_closed || _owner is not null && !ReferenceEquals(_owner, api))
                throw new InvalidOperationException("The declared-field scan is closed or belongs to another runtime.");
            _owner ??= api;
            if (!_tables.TryGetValue(declaringClass, out var fields))
            {
                fields = Index(api, declaringClass);
                _tables.Add(declaringClass, fields);
            }
            return fields.GetValueOrDefault(name);
        }

        // Close before reading metadata so a failed exit cannot leave a usable scan.
        internal void VerifyExit()
        {
            if (_closed) throw new InvalidOperationException("The declared-field scan has already ended.");
            _closed = true;
            if (_owner is null) return;
            _owner.VerifyAccess();
            foreach (var (type, fields) in _tables)
            {
                var current = Index(_owner, type);
                if (current.Count != fields.Count || fields.Any(pair =>
                    !current.TryGetValue(pair.Key, out var value) || value != pair.Value))
                    throw new UnsupportedSignatureException("Declared fields changed during the graph projection.");
            }
        }

        private static Dictionary<string, IntPtr> Index(NativeRuntime api, IntPtr type)
        {
            var fields = new Dictionary<string, IntPtr>(StringComparer.Ordinal);
            foreach (var (name, field) in api.DeclaredFields(type))
                if (!fields.TryAdd(name, field)) fields[name] = IntPtr.Zero; // ambiguous
            return fields;
        }
    }

    private IEnumerable<(string Name, IntPtr Field)> DeclaredFields(IntPtr type)
    {
        var parent = ReadGraphExport<Ptr1>("il2cpp_field_get_parent");
        using var iterator = Arg.Value(IntPtr.Zero);
        for (var count = 0; count < 256; ++count)
        {
            var field = _fields(type, iterator.Pointer);
            if (field == IntPtr.Zero) yield break;
            if (parent(field) != type)
                throw new UnsupportedSignatureException("Declared read field enumeration returned a foreign owner.");
            yield return (Utf8(_fieldName(field)), field);
        }
        throw new UnsupportedSignatureException("Declared fields exceed their metadata bound.");
    }

    private IntPtr FindDeclaredField(IntPtr type, string name)
    {
        var found = IntPtr.Zero;
        foreach (var (key, field) in DeclaredFields(type))
        {
            if (key != name) continue;
            if (found != IntPtr.Zero) throw new UnsupportedSignatureException("Exact read field metadata is ambiguous.");
            found = field;
        }
        return found;
    }

    internal NativeExactReadField InspectExactDeclaredReadField(IntPtr declaringClass, string name,
        string expectedType, bool isStatic, int? expectedOffset = null, FieldScan? scan = null)
    {
        VerifyAccess();
        if (declaringClass == IntPtr.Zero || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(expectedType))
            throw new UnsupportedSignatureException("An exact read requires an official declaring class, field name and type.");
        var found = scan?.Find(this, declaringClass, name) ?? FindDeclaredField(declaringClass, name);
        if (found == IntPtr.Zero || Field(declaringClass, name) != found
            || scan is not null && (ReadGraphExport<Ptr1>("il2cpp_field_get_parent")(found) != declaringClass
                || Utf8(_fieldName(found)) != name))
            throw new UnsupportedSignatureException("Exact read field is absent, ambiguous, foreign or shadowed.");
        var flags = _fieldFlags(found); var type = _fieldType(found); var offset = _fieldOffset(found);
        if (((flags & 0x10u) != 0) != isStatic || (flags & 0x40u) != 0 || type == IntPtr.Zero || _byRef(type)
            || MetadataTypeName(type) != expectedType || offset < 0 || expectedOffset is { } expected && offset != expected)
            throw new UnsupportedSignatureException("Exact read field staticness, type or official offset differs.");
        var cls = _typeClass(type);
        if (cls == IntPtr.Zero || _typeClass(_classType(cls)) != cls || MetadataTypeName(_classType(cls)) != expectedType)
            throw new UnsupportedSignatureException("Exact read field class/type round trip differs.");
        var layout = Describe(type); var code = _typeCode(type);
        if (layout.ByRef || layout.Size <= 0 || layout.Class != cls || layout.Kind is NativeValueKind.Unsupported or NativeValueKind.Void
            || layout.Kind == NativeValueKind.Reference && (_isValueType(cls) || layout.Size != IntPtr.Size || code is not (14 or 18 or 20 or 21 or 28 or 29))
            || layout.Kind != NativeValueKind.Reference && (!_isValueType(cls) || _valueSize(cls, out _) != layout.Size))
            throw new UnsupportedSignatureException("Exact read field has changed or unsupported native storage.");
        if (!isStatic)
        {
            var instanceSize = ReadGraphExport<ArraySize>("il2cpp_class_instance_size")(declaringClass);
            if (offset < 2 * IntPtr.Size || (long)offset + layout.Size > instanceSize)
                throw new UnsupportedSignatureException("Exact read field exceeds its official declaring instance storage.");
        }
        return new(found, type, declaringClass, cls, name, expectedType, isStatic, offset, layout.Size, flags);
    }

    internal T ReadExactField<T>(RootHandle owner, NativeExactReadField field, FieldScan? scan = null) where T : struct
    {
        VerifyAccess(); var value = VerifyExactReadOwner(owner, field, false, scan);
        if (Describe(field.Type).Kind == NativeValueKind.Reference)
            throw new UnsupportedSignatureException("Reference field reads require immediate publication and root adoption.");
        return ReadField<T>(value, field.Field, false);
    }

    /// <summary>Exact static scalar/known value-layout observation. Reference
    /// fields still require publication; no instance owner or root is substituted.</summary>
    internal T ReadExactStaticField<T>(NativeExactReadField field) where T : struct
    {
        VerifyAccess(); VerifyExactReadOwner(null, field, true);
        if (Describe(field.Type).Kind == NativeValueKind.Reference)
            throw new UnsupportedSignatureException("Static reference fields require immediate publication and root adoption.");
        return ReadField<T>(IntPtr.Zero, field.Field, true);
    }

    /// <summary>The two game enums are observed as their verified Int32 bits only.
    /// This does not permit passing an Int32 in place of an enum to runtime_invoke.</summary>
    internal int ReadTweenInt32EnumField(RootHandle owner, NativeExactReadField field, FieldScan? scan = null)
    {
        VerifyAccess(); var value = VerifyExactReadOwner(owner, field, false, scan);
        var tween = Class("Assembly-CSharp.dll", "", "TweenInfo");
        if (field.DeclaringClass != tween || !(field.Name == "easeType" && field.TypeName == "TweenInfo.EaseType"
            || field.Name == "tweenType" && field.TypeName == "TweenInfo.TweenType") || !_isEnum(field.FieldClass))
            throw new UnsupportedSignatureException("The enum observation is not one of the two official TweenInfo fields.");
        return ReadInt32EnumStorage(value, field);
    }

    internal int ReadScoreDisplayMode(RootHandle owner, bool right)
    {
        var cls = Class("Assembly-CSharp.dll", "", "NormalModeInLevelController");
        var field = InspectExactDeclaredReadField(cls, right ? "_scoreDisplayTypeRight" : "_scoreDisplayTypeLeft",
            "SettingsControl.ScoreDisplayType", false, right ? 0x2dc : 0x2d8);
        var value = VerifyExactReadOwner(owner, field, false);
        return ReadInt32EnumStorage(value, field);
    }

    internal bool IsLeftPointerClick(RootHandle owner)
    {
        var pointer = Class("UnityEngine.UI.dll", "UnityEngine.EventSystems", "PointerEventData");
        var field = InspectExactDeclaredReadField(pointer, "<button>k__BackingField",
            "UnityEngine.EventSystems.PointerEventData.InputButton", false, 0x148);
        var value = VerifyExactReadOwner(owner, field, false);
        return ReadInt32EnumStorage(value, field) == 0;
    }

    private int ReadInt32EnumStorage(IntPtr owner, NativeExactReadField field)
    {
        var underlying = _enumBase(field.FieldClass);
        if (Describe(field.Type) is not { Kind: NativeValueKind.Enum, Size: 4 }
            || underlying == IntPtr.Zero || _byRef(underlying) || _typeCode(underlying) != 8
            || _typeClass(underlying) != Class("mscorlib.dll", "System", "Int32")
            || MetadataTypeName(underlying) != "System.Int32")
            throw new UnsupportedSignatureException($"Field '{field.Name}' does not have the declared Int32 enum storage.");
        using var output = new Arg(sizeof(int)); _fieldGet(owner, field.Field, output.Pointer);
        return Marshal.ReadInt32(output.Pointer);
    }

    internal void PublishExactReferenceField(RootHandle owner, NativeExactReadField field, Action<IntPtr> publish, FieldScan? scan = null)
    {
        VerifyAccess(); ArgumentNullException.ThrowIfNull(publish);
        PublishExactReferenceFieldCore(owner, field, false, publish, scan);
    }

    internal void PublishExactStaticReferenceField(NativeExactReadField field, Action<IntPtr> publish)
    {
        VerifyAccess(); ArgumentNullException.ThrowIfNull(publish);
        PublishExactReferenceFieldCore(null, field, true, publish);
    }

    private void PublishExactReferenceFieldCore(RootHandle? owner, NativeExactReadField field, bool isStatic, Action<IntPtr> publish, FieldScan? scan = null)
    {
        var call = new NativePublicationCall(VerifyAccess, Array.Empty<Arg>());
        try
        {
            var value = VerifyExactReadOwner(owner, field, isStatic, scan);
            if (Describe(field.Type).Kind != NativeValueKind.Reference)
                throw new UnsupportedSignatureException("Reference publication requires an exact reference field.");
            var result = ReadField<IntPtr>(value, field.Field, isStatic);
            // A field getter has already returned a reference. No class, target
            // or metadata inspection of that token precedes its owner's adoption.
            call.BeginPublication(result);
            try { publish(result); call.PublicationAccepted(); }
            catch { call.PublicationFailed(); throw; }
        }
        catch (Exception error) { call.OperationFailed(error); throw; }
        finally { call.Dispose(); }
    }

    private IntPtr VerifyExactReadOwner(RootHandle? owner, NativeExactReadField field, bool isStatic, FieldScan? scan = null)
    {
        ArgumentNullException.ThrowIfNull(field);
        IntPtr value = IntPtr.Zero;
        if (isStatic)
        {
            if (owner is not null) throw new UnsupportedSignatureException("A static read must not substitute an instance receiver.");
        }
        else { ArgumentNullException.ThrowIfNull(owner); value = owner.Target; }
        var current = InspectExactDeclaredReadField(field.DeclaringClass, field.Name, field.TypeName, isStatic, field.Offset, scan);
        if (current != field)
            throw new UnsupportedSignatureException("Saved exact read field differs from current official metadata.");
        if (isStatic)
        {
            return IntPtr.Zero;
        }
        var actual = _objectClass(value);
        if (actual == IntPtr.Zero || !_assignable(field.DeclaringClass, actual) || Field(actual, field.Name) != field.Field)
            throw new UnsupportedSignatureException("The rooted field owner is foreign or shadows the official declared field.");
        return value;
    }

    // Only fixed export names reach this reader. Recheck the address on every read,
    // but avoid rebuilding the same managed delegate for every field or array.
    private Dictionary<(string, Type), (IntPtr Address, Delegate Call)>? _graphExports;

    private T ReadGraphExport<T>(string name) where T : Delegate
    {
        VerifyAccess();
        try
        {
            var address = _exports(name);
            var cache = _graphExports ??= new();
            var key = (name, typeof(T));
            if (cache.TryGetValue(key, out var bound) && bound.Address == address) return (T)bound.Call;
            var call = Marshal.GetDelegateForFunctionPointer<T>(address);
            cache[key] = (address, call);
            return call;
        }
        catch (EntryPointNotFoundException error)
        { throw new UnsupportedSignatureException("Read-only graph observation requires official " + name + ": " + error.Message); }
    }
}
