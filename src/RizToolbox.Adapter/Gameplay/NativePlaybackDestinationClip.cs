using RizToolbox.Runtime;

namespace RizToolbox.Adapter.Gameplay;

/// <summary>Owns independent roots for an official destination's loaded audio.
/// The expected clip comes from the asset store before the original SetClip call.</summary>
internal sealed class NativePlaybackDestinationClip : IDisposable
{
    private readonly NativeRuntime _api;
    private readonly NativeRuntime.RootHandle _progress;
    private readonly NativeExactReadField _resourceField, _assetField, _clipField, _released, _done, _failed;
    private readonly NativeRuntime.RootHandle _asset;
    internal NativeRuntime.RootHandle Resource { get; }
    internal NativeRuntime.RootHandle Clip { get; }

    private NativePlaybackDestinationClip(NativeRuntime api, NativeRuntime.RootHandle progress,
        NativeRuntime.RootHandle resource, NativeRuntime.RootHandle asset, NativeRuntime.RootHandle clip,
        NativeExactReadField resourceField, NativeExactReadField assetField, NativeExactReadField clipField)
    {
        (_api, _progress, Resource, _asset, Clip) = (api, progress, resource, asset, clip);
        (_resourceField, _assetField, _clipField) = (resourceField, assetField, clipField);
        _released = api.InspectExactDeclaredReadField(assetField.DeclaringClass, "released", "System.Boolean", false);
        _done = api.InspectExactDeclaredReadField(assetField.FieldClass, "<IsDone>k__BackingField", "System.Boolean", false);
        _failed = api.InspectExactDeclaredReadField(assetField.FieldClass, "<IsFailed>k__BackingField", "System.Boolean", false);
    }

    internal static NativePlaybackDestinationClip Capture(NativeRuntime api, NativeRuntime.RootHandle progress)
    {
        var cls = api.Class("Assembly-CSharp.dll", "InLevel", "ProgressControl");
        var ownedProgress = api.RetainExactObject(progress.Target, cls);
        NativeRuntime.RootHandle? resource = null, asset = null, clip = null;
        try
        {
            var resourceField = api.InspectProgressClipResourceField(cls);
            resource = ReadRoot(api, ownedProgress, resourceField);
            var assetField = api.InspectStockAudioAssetField(resource, resourceField);
            asset = ReadRoot(api, resource, assetField);
            if (api.ObjectClass(asset.Target) != assetField.FieldClass)
                throw new UnsupportedSignatureException("The destination changed its concrete asset type.");
            var clipField = api.InspectExactDeclaredReadField(assetField.FieldClass, "obj", "UnityEngine.AudioClip", false);
            clip = ReadRoot(api, asset, clipField);
            if (clipField.FieldClass != api.Class("UnityEngine.AudioModule.dll", "UnityEngine", "AudioClip")
                || api.ObjectClass(clip.Target) != clipField.FieldClass)
                throw new UnsupportedSignatureException("The destination asset does not contain an exact Unity AudioClip.");
            var result = new NativePlaybackDestinationClip(api, ownedProgress, resource, asset, clip, resourceField, assetField, clipField);
            result.VerifyCurrent();
            return result;
        }
        catch
        {
            Release(ownedProgress, resource, asset, clip);
            throw;
        }
    }

    private static NativeRuntime.RootHandle ReadRoot(NativeRuntime api, NativeRuntime.RootHandle owner, NativeExactReadField field)
    {
        NativeRuntime.RootHandle? root = null;
        try
        {
            api.PublishExactReferenceField(owner, field, token => root = api.Root(token));
            return root ?? throw new UnsupportedSignatureException("The destination audio reference has no root.");
        }
        catch { root?.Dispose(); throw; }
    }

    internal void VerifyCurrent()
    {
        if (_api.ReadExactField<bool>(Resource, _released) || !_api.ReadExactField<bool>(_asset, _done)
            || _api.ReadExactField<bool>(_asset, _failed))
            throw new UnsupportedSignatureException("The destination audio asset was released, is loading, or failed.");
        using var clip = ReadRoot(_api, _asset, _clipField);
        using var asset = ReadRoot(_api, Resource, _assetField);
        using var resource = ReadRoot(_api, _progress, _resourceField);
        if (clip.Target != Clip.Target || asset.Target != _asset.Target || resource.Target != Resource.Target)
            throw new UnsupportedSignatureException("The destination audio reference changed during capture.");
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

    public void Dispose() => Release(_progress, Resource, _asset, Clip);
}
