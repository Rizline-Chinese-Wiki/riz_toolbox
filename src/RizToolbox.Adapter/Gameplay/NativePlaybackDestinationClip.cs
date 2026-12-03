using RizToolbox.Runtime;

namespace RizToolbox.Adapter.Gameplay;

/// <summary>Owns independent roots for an official destination's loaded audio.
/// The expected clip comes from the asset store before the original SetClip call.</summary>
internal sealed class NativePlaybackDestinationClip : IDisposable
{
    internal enum MissingReference { ProgressClip, AssetRef, AudioClipObject }

    internal sealed class NotLoadedException : InvalidOperationException
    {
        internal NotLoadedException(MissingReference reference) : base(reference switch
        {
            MissingReference.ProgressClip => "Progress.<Clip> is null.",
            MissingReference.AssetRef => "Progress.<Clip>.assetRef is null.",
            MissingReference.AudioClipObject => "Progress.<Clip>.assetRef.obj is null.",
            _ => throw new ArgumentOutOfRangeException(nameof(reference))
        }) => Reference = reference;

        internal MissingReference Reference { get; }
    }

    private readonly NativeRuntime _api;
    private readonly NativeRuntime.RootHandle _progress;
    private readonly NativeExactReadField _resourceField, _assetField, _clipField, _released, _done, _failed;
    private readonly NativeRuntime.RootHandle _asset;
    internal NativeRuntime.RootHandle Resource { get; }
    internal NativeRuntime.RootHandle Asset => _asset;
    private readonly NativeExactReadField? _refCount;
    private NativeRuntime.RootHandle? _clip;
    internal bool IsAwaitingClip => _clip is null;
    internal NativeRuntime.RootHandle Clip => _clip ?? throw new NotLoadedException(MissingReference.AudioClipObject);

    private NativePlaybackDestinationClip(NativeRuntime api, NativeRuntime.RootHandle progress,
        NativeRuntime.RootHandle resource, NativeRuntime.RootHandle asset, NativeRuntime.RootHandle? clip,
        NativeExactReadField resourceField, NativeExactReadField assetField, NativeExactReadField clipField)
    {
        (_api, _progress, Resource, _asset, _clip) = (api, progress, resource, asset, clip);
        (_resourceField, _assetField, _clipField) = (resourceField, assetField, clipField);
        _released = api.InspectExactDeclaredReadField(assetField.DeclaringClass, "released", "System.Boolean", false);
        _done = api.InspectExactDeclaredReadField(assetField.FieldClass, "<IsDone>k__BackingField", "System.Boolean", false);
        _failed = api.InspectExactDeclaredReadField(assetField.FieldClass, "<IsFailed>k__BackingField", "System.Boolean", false);
        if (clip is null)
        {
            // The late native registration reads these fields directly at the two original callbacks.
            if (resourceField.Offset != 0x30 || assetField.Offset != 0x10 || _released.Offset != 0x18
                || clipField.Offset != 0x38 || _done.Offset != 0x48 || _failed.Offset != 0x49)
                throw new UnsupportedSignatureException("The official destination loading fields differ from the fixed native layout.");
            _refCount = api.InspectExactDeclaredReadField(assetField.FieldClass, "refCount", "System.Int32", false, 0x18);
        }
    }

    internal static NativePlaybackDestinationClip Capture(NativeRuntime api, NativeRuntime.RootHandle progress, bool allowLoadingObject = false)
    {
        var cls = api.Class("Assembly-CSharp.dll", "InLevel", "ProgressControl");
        var ownedProgress = api.RetainExactObject(progress.Target, cls);
        NativeRuntime.RootHandle? resource = null, asset = null, clip = null;
        var captured = false;
        try
        {
            var resourceField = api.InspectProgressClipResourceField(cls);
            resource = ReadRoot(api, ownedProgress, resourceField, MissingReference.ProgressClip);
            var assetField = api.InspectStockAudioAssetField(resource, resourceField);
            asset = ReadRoot(api, resource, assetField, MissingReference.AssetRef);
            if (api.ObjectClass(asset.Target) != assetField.FieldClass)
                throw new UnsupportedSignatureException("The destination changed its concrete asset type.");
            var clipField = api.InspectExactDeclaredReadField(assetField.FieldClass, "obj", "UnityEngine.AudioClip", false);
            if (clipField.FieldClass != api.Class("UnityEngine.AudioModule.dll", "UnityEngine", "AudioClip"))
                throw new UnsupportedSignatureException("The destination asset does not declare an exact Unity AudioClip.");
            clip = TryReadRoot(api, asset, clipField);
            if (clip is null && !allowLoadingObject) throw new NotLoadedException(MissingReference.AudioClipObject);
            if (clip is not null && api.ObjectClass(clip.Target) != clipField.FieldClass)
                throw new UnsupportedSignatureException("The destination asset does not contain an exact Unity AudioClip.");
            var result = new NativePlaybackDestinationClip(api, ownedProgress, resource, asset, clip, resourceField, assetField, clipField);
            if (clip is null) result.VerifyPendingObject(); else result.VerifyCurrent();
            captured = true;
            return result;
        }
        catch (NotLoadedException)
        {
            if (resource is not null && ReadFlag(resource, "released") || asset is not null && ReadFlag(asset, "<IsFailed>k__BackingField"))
                throw new UnsupportedSignatureException("The destination audio asset was released or failed.");
            throw;
        }
        finally { if (!captured) Release(ownedProgress, resource, asset, clip); }

        bool ReadFlag(NativeRuntime.RootHandle owner, string name) => api.ReadExactField<bool>(owner,
            api.InspectExactDeclaredReadField(api.ObjectClass(owner.Target), name, "System.Boolean", false));
    }

    private static NativeRuntime.RootHandle ReadRoot(NativeRuntime api, NativeRuntime.RootHandle owner, NativeExactReadField field,
        MissingReference? reportMissing = null)
    {
        var root = TryReadRoot(api, owner, field);
        if (root is null && reportMissing is { } missing) throw new NotLoadedException(missing);
        return root ?? throw new UnsupportedSignatureException("The destination audio reference has no root.");
    }

    private static NativeRuntime.RootHandle? TryReadRoot(NativeRuntime api, NativeRuntime.RootHandle owner, NativeExactReadField field)
    {
        NativeRuntime.RootHandle? root = null;
        try
        {
            api.PublishExactReferenceField(owner, field, token => { if (token != IntPtr.Zero) root = api.Root(token); });
            return root;
        }
        catch { root?.Dispose(); throw; }
    }

    // A loading object has no authority to operate on a song. Its independently rooted
    // owners are retained until the real state-one callback or cancellation.
    internal void VerifyResourceCurrent()
    {
        if (_api.ReadExactField<bool>(Resource, _released) || _api.ReadExactField<bool>(_asset, _failed)
            || _refCount is not null && _api.ReadExactField<int>(_asset, _refCount) < 1)
            throw new UnsupportedSignatureException("The destination audio reference was released or failed.");
        using var asset = ReadRoot(_api, Resource, _assetField);
        using var resource = ReadRoot(_api, _progress, _resourceField);
        if (asset.Target != _asset.Target || resource.Target != Resource.Target)
            throw new UnsupportedSignatureException("The destination no longer holds the retained audio asset.");
    }

    private void VerifyPendingObject()
    {
        VerifyResourceCurrent();
        using var clip = TryReadRoot(_api, _asset, _clipField);
        if (clip is not null)
            throw new UnsupportedSignatureException("The destination clip changed while its loading owners were being captured.");
    }

    // The native state-one Before supplies the call boundary. Resolve the expected
    // clip from the asset independently of the value the game later passes to SetClip.
    internal void CapturePublishedClip()
    {
        if (_clip is not null) { VerifyCurrent(); return; }
        VerifyResourceCurrent();
        var clip = ReadRoot(_api, _asset, _clipField, MissingReference.AudioClipObject);
        try
        {
            if (_api.ObjectClass(clip.Target) != _clipField.FieldClass)
                throw new UnsupportedSignatureException("The newly published destination has the wrong clip class.");
            VerifyClip(clip);
            _clip = clip;
        }
        catch { clip.Dispose(); throw; }
    }

    internal void VerifyCurrent() => VerifyClip(Clip);

    private void VerifyClip(NativeRuntime.RootHandle expected)
    {
        if (!_api.ReadExactField<bool>(_asset, _done))
            throw new UnsupportedSignatureException("The destination audio asset is still loading.");
        using var clip = ReadRoot(_api, _asset, _clipField);
        if (clip.Target != expected.Target)
            throw new UnsupportedSignatureException("The destination clip changed during capture.");
        VerifyResourceCurrent();
    }

    private static void Release(NativeRuntime.RootHandle progress, NativeRuntime.RootHandle? resource,
        NativeRuntime.RootHandle? asset, NativeRuntime.RootHandle? clip)
    {
        try { clip?.Dispose(); }
        finally
        {
            try { asset?.Dispose(); }
            finally { try { resource?.Dispose(); } finally { progress.Dispose(); } }
        }
    }

    public void Dispose() => Release(_progress, Resource, _asset, _clip);
}
