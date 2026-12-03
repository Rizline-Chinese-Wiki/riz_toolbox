// Reads the already-loaded official AssetRef. The game owns the load and release.
namespace RizToolbox.Runtime;

internal sealed partial class NativeRuntime
{
    internal NativeExactReadField InspectStockAudioAssetField(RootHandle resource, NativeExactReadField progressClip)
    {
        VerifyAccess();
        var wrapper = ObjectClass(resource.Target);
        var image = Api<Ptr1>("il2cpp_class_get_image");
        var stockImage = image(progressClip.DeclaringClass);
        if (stockImage == IntPtr.Zero || image(wrapper) != stockImage
            || !_assignable(progressClip.FieldClass, wrapper) || _isValueType(wrapper)
            || !Api<Predicate>("il2cpp_class_is_inflated")(wrapper)
            || InspectMetadataClass(wrapper).TypeName != "AssetRefReference<UnityEngine.AudioClip>")
            throw new UnsupportedSignatureException("The destination does not use the official AudioClip asset reference.");

        var type = MetadataTypeName(_fieldType(Field(wrapper, "assetRef")));
        if (type.Replace('/', '.').Replace('+', '.') != "AssetStore.AssetRef<UnityEngine.AudioClip>")
            throw new UnsupportedSignatureException("The official wrapper does not declare the expected AudioClip asset.");
        var asset = InspectExactDeclaredReadField(wrapper, "assetRef", type, false);
        if (asset.Size != IntPtr.Size || _isValueType(asset.FieldClass) || image(asset.FieldClass) != stockImage
            || !Api<Predicate>("il2cpp_class_is_inflated")(asset.FieldClass))
            throw new UnsupportedSignatureException("The destination asset is not a closed game reference class.");
        return asset;
    }
}
