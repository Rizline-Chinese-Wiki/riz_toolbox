using System.Runtime.InteropServices;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;

internal static partial class NativePlaybackStockMetadataChecks
{
    internal static IEnumerable<(string Name, Action Run)> DestinationClipChecks =>
        new[] { "loaded", "loading", "failed", "released", "resource-replaced", "asset-replaced", "clip-replaced",
            "resource-null", "asset-null", "object-null", "released-null", "failed-null", "object-lost-after-capture",
            "late-published", "late-wrapper-changed", "late-asset-changed", "late-released", "late-refcount-zero",
            "late-failed", "late-not-done", "late-done-without-clip", "late-wrong-class", "late-obj-layout" }
        .Select(mode => ("official destination audio: " + mode, (Action)(() =>
        {
            using var fixture = new MetadataFixture(IntPtr.Zero);
            fixture.CheckStockAudioAsset(mode);
        })));

    private sealed partial class MetadataFixture
    {
        private sealed record AssetField(IntPtr Owner, string Name, IntPtr Type, int Offset);
        private readonly Dictionary<IntPtr, AssetField> _audioFields = new();
        private readonly Dictionary<IntPtr, IntPtr> _audioObjects = new();
        private readonly Dictionary<IntPtr, long> _audioValues = new();
        private IntPtr _wrapperClass, _assetClass;

        internal void CheckStockAudioAsset(string mode)
        {
            var wrapper = Base.AddType("AssetRefReference<UnityEngine.AudioClip>", 21, false, IntPtr.Size);
            var asset = Base.AddType("AssetStore.AssetRef<UnityEngine.AudioClip>", 21, false, IntPtr.Size);
            _wrapperClass = Base.ClassOf(wrapper); _assetClass = Base.ClassOf(asset);
            var clipType = Rows["Clip"].Parameters[0];
            var progressObj = AudioObject(_resourceProgress);
            var wrapperObj = AudioObject(_wrapperClass);
            var assetObj = AudioObject(_assetClass);
            var clipObj = AudioObject(Base.ClassOf(clipType));
            _audioFields.Add(ResourceField, new(_resourceProgress, "<Clip>k__BackingField", ResourceType, 0x30));
            _audioValues.Add(ResourceField, mode == "resource-null" ? 0 : wrapperObj.ToInt64());
            var assetField = AudioField(_wrapperClass, "assetRef", asset, 0x10, mode is "asset-null" or "released-null" ? 0 : assetObj.ToInt64());
            var releasedField = AudioField(_wrapperClass, "released", Base.Boolean, 0x18, mode is "released" or "released-null" ? 1 : 0);
            var late = mode.StartsWith("late-", StringComparison.Ordinal);
            var refCount = AudioField(_assetClass, "refCount", Base.Int32, 0x18, 1);
            var objField = AudioField(_assetClass, "obj", clipType, mode == "late-obj-layout" ? 0x28 : 0x38,
                late || mode is "object-null" or "failed-null" ? 0 : clipObj.ToInt64());
            var done = AudioField(_assetClass, "<IsDone>k__BackingField", Base.Boolean, 0x48, late || mode == "loading" ? 0 : 1);
            var failed = AudioField(_assetClass, "<IsFailed>k__BackingField", Base.Boolean, 0x49, mode is "failed" or "failed-null" ? 1 : 0);
            Export("il2cpp_class_instance_size", "ArraySize", nameof(AudioInstanceSize));
            Export("il2cpp_object_get_class", "Ptr1", nameof(AudioObjectClass));
            Export("il2cpp_class_is_assignable_from", "Assignable", nameof(AudioAssignable));
            Export("il2cpp_class_get_image", "Ptr1", nameof(AudioClassImage));
            Export("il2cpp_class_is_inflated", "Predicate", nameof(AudioInflated));
            Export("il2cpp_class_get_fields", "Ptr2", nameof(AudioFields));
            Export("il2cpp_class_get_field_from_name", "FieldLookup", nameof(AudioFieldNamed));
            Export("il2cpp_field_get_parent", "Ptr1", nameof(AudioFieldParent));
            Export("il2cpp_field_get_name", "Ptr1", nameof(AudioFieldName));
            Export("il2cpp_field_get_type", "Ptr1", nameof(AudioFieldType));
            Export("il2cpp_field_get_offset", "FieldOffset", nameof(AudioFieldOffset));
            Export("il2cpp_field_get_flags", "Flags", nameof(AudioFieldFlags));
            Export("il2cpp_field_get_value", "FieldGet", nameof(AudioRead));
            var api = new NativeRuntime(name => Marshal.GetFunctionPointerForDelegate(_exports[name]));
            api.BindCurrentThread();
            using var progress = api.Root(progressObj);
            if (late)
            {
                var accepted = false;
                var retained = false;
                try
                {
                    using var waiting = NativePlaybackDestinationClip.Capture(api, progress, allowLoadingObject: true);
                    Check(waiting.IsAwaitingClip && waiting.Resource.Target == wrapperObj && waiting.Asset.Target == assetObj
                        && Base.ActiveRoots == 4, "A loading destination must retain exactly the three owner roots.");
                    retained = true;
                    _audioValues[done] = mode == "late-not-done" ? 0 : 1;
                    _audioValues[objField] = mode == "late-done-without-clip" ? 0 : clipObj.ToInt64();
                    switch (mode)
                    {
                        case "late-wrapper-changed": _audioValues[ResourceField] = AudioObject(_wrapperClass).ToInt64(); break;
                        case "late-asset-changed": _audioValues[assetField] = AudioObject(_assetClass).ToInt64(); break;
                        case "late-released": _audioValues[releasedField] = 1; break;
                        case "late-failed": _audioValues[failed] = 1; break;
                        case "late-refcount-zero": _audioValues[refCount] = 0; break;
                        case "late-wrong-class": _audioValues[objField] = AudioObject(_assetClass).ToInt64(); break;
                    }
                    waiting.CapturePublishedClip();
                    waiting.CapturePublishedClip();
                    waiting.VerifyCurrent();
                    Check(!waiting.IsAwaitingClip && waiting.Clip.Target == clipObj && Base.ActiveRoots == 5,
                        "Completing a loading destination must retain the original owners and one independently read AudioClip.");
                    accepted = true;
                }
                catch (NativePlaybackDestinationClip.NotLoadedException) when (mode == "late-done-without-clip") { }
                catch (UnsupportedSignatureException) when (mode != "late-published") { }
                Check(retained == (mode != "late-obj-layout") && accepted == (mode == "late-published") && Base.ActiveRoots == 1 && Base.Invocations == 0,
                    "An invalid loading destination was admitted, invoked a getter, or retained a root.");
                return;
            }
            var expectedMissing = mode switch
            {
                "resource-null" => NativePlaybackDestinationClip.MissingReference.ProgressClip,
                "asset-null" => NativePlaybackDestinationClip.MissingReference.AssetRef,
                "object-null" => NativePlaybackDestinationClip.MissingReference.AudioClipObject,
                _ => (NativePlaybackDestinationClip.MissingReference?)null
            };
            var refused = false;
            try
            {
                using var destination = NativePlaybackDestinationClip.Capture(api, progress);
                Check(destination.Resource.Target == wrapperObj && destination.Clip.Target == clipObj, "Wrong destination identities.");
                if (mode == "resource-replaced") _audioValues[ResourceField] = AudioObject(_wrapperClass).ToInt64();
                if (mode == "asset-replaced") _audioValues[assetField] = AudioObject(_assetClass).ToInt64();
                if (mode == "clip-replaced") _audioValues[objField] = AudioObject(Base.ClassOf(clipType)).ToInt64();
                if (mode == "object-lost-after-capture") _audioValues[objField] = 0;
                destination.VerifyCurrent();
            }
            catch (NativePlaybackDestinationClip.NotLoadedException error) when (error.Reference == expectedMissing) { refused = true; }
            catch (UnsupportedSignatureException) when (mode != "loaded" && expectedMissing is null) { refused = true; }
            Check(refused == (mode != "loaded") && Base.ActiveRoots == 1 && Base.Invocations == 0,
                "The destination check missed a change, leaked a root, or invoked a game method.");
            if (expectedMissing is not null)
            {
                _audioValues[ResourceField] = wrapperObj.ToInt64();
                _audioValues[assetField] = assetObj.ToInt64();
                _audioValues[objField] = clipObj.ToInt64();
                using (var published = NativePlaybackDestinationClip.Capture(api, progress))
                    Check(published.Resource.Target == wrapperObj && published.Clip.Target == clipObj,
                        "Loading the verified null reference did not make the destination eligible for capture.");
                Check(Base.ActiveRoots == 1 && Base.Invocations == 0, "The successful retry leaked a root or invoked a game method.");
            }
        }

        private IntPtr AudioObject(IntPtr cls)
        {
            var obj = Allocate(64); Marshal.WriteIntPtr(obj, cls); _audioObjects.Add(obj, cls); return obj;
        }
        private IntPtr AudioField(IntPtr owner, string name, IntPtr type, int offset, long value)
        {
            var id = Allocate(16); _audioFields.Add(id, new(owner, name, type, offset)); _audioValues.Add(id, value); return id;
        }
        private uint AudioInstanceSize(IntPtr cls) => cls == _assetClass ? 0x50u : DeclaredClassInstanceSize(cls);
        private IntPtr AudioObjectClass(IntPtr obj) => _audioObjects.GetValueOrDefault(obj);
        private bool AudioAssignable(IntPtr target, IntPtr actual) => target == actual || target == ResourceClass && actual == _wrapperClass;
        private bool AudioInflated(IntPtr cls) => cls == _wrapperClass || cls == _assetClass || DeclaredClassInflated(cls);
        private IntPtr AudioClassImage(IntPtr cls) => cls == _wrapperClass || cls == _assetClass ? _gameImage : DeclaredClassImage(cls);
        private IntPtr AudioFields(IntPtr cls, IntPtr iterator)
        {
            var index = Marshal.ReadIntPtr(iterator).ToInt32();
            var field = _audioFields.Where(row => row.Value.Owner == cls).Skip(index).FirstOrDefault().Key;
            if (field != IntPtr.Zero) Marshal.WriteIntPtr(iterator, new IntPtr(index + 1));
            return field;
        }
        private IntPtr AudioFieldNamed(IntPtr cls, string name) =>
            _audioFields.FirstOrDefault(row => row.Value.Owner == cls && row.Value.Name == name).Key;
        private IntPtr AudioFieldParent(IntPtr field) => _audioFields[field].Owner;
        private IntPtr AudioFieldName(IntPtr field) => String(_audioFields[field].Name);
        private IntPtr AudioFieldType(IntPtr field) => _audioFields[field].Type;
        private int AudioFieldOffset(IntPtr field) => _audioFields[field].Offset;
        private uint AudioFieldFlags(IntPtr field) => 0;
        private void AudioRead(IntPtr obj, IntPtr field, IntPtr output)
        {
            if (_audioObjects[obj] != _audioFields[field].Owner) throw new InvalidOperationException("Wrong asset field owner.");
            if (_audioFields[field].Type == Base.Boolean) Marshal.WriteByte(output, checked((byte)_audioValues[field]));
            else if (_audioFields[field].Type == Base.Int32) Marshal.WriteInt32(output, checked((int)_audioValues[field]));
            else Marshal.WriteIntPtr(output, new IntPtr(_audioValues[field]));
        }
    }
}
