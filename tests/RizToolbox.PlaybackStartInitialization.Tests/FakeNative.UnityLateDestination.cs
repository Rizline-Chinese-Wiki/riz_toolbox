using System.Runtime.InteropServices;

sealed partial class FakeNative
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FixtureUseLateResource(IntPtr wrapper);

    private IntPtr _lateWrapperClass, _lateAssetClass;

    internal (IntPtr Progress, IntPtr Wrapper, IntPtr Asset) CreateUnityLateDestination()
    {
        var wrapperType = AddType("AssetRefReference<UnityEngine.AudioClip>", 21, false, IntPtr.Size);
        var assetType = AddType("AssetStore.AssetRef<UnityEngine.AudioClip>", 21, false, IntPtr.Size);
        _lateWrapperClass = ClassOf(wrapperType);
        _lateAssetClass = ClassOf(assetType);
        _unityParents[_lateWrapperClass] = ClassOf(_progressResourceType);
        UnityAddField(_lateWrapperClass, "assetRef", assetType, 0x10);
        UnityAddField(_lateWrapperClass, "released", Boolean, 0x18);
        UnityAddField(_lateAssetClass, "refCount", Int32, 0x18);
        UnityAddField(_lateAssetClass, "obj", UnityType("UnityEngine.AudioClip"), 0x38);
        UnityAddField(_lateAssetClass, "<IsDone>k__BackingField", Boolean, 0x48);
        UnityAddField(_lateAssetClass, "<IsFailed>k__BackingField", Boolean, 0x49);

        var wrapper = AllocateLateObject(wrapperType, 0x20);
        var asset = AllocateLateObject(assetType, 0x50);
        Marshal.WriteIntPtr(wrapper, 0x10, asset);
        Marshal.WriteInt32(asset, 0x18, 1);
        var progress = CreateUnityDestinationProgress();
        Marshal.WriteIntPtr(progress, 0x30, wrapper);
        UnityExport<FixtureUseLateResource>("StockFixtureUseLateResourceReference")(wrapper);
        return (progress, wrapper, asset);
    }

    internal static void PublishUnityLateClip(IntPtr asset, IntPtr clip)
    {
        Marshal.WriteIntPtr(asset, 0x38, clip);
        Marshal.WriteByte(asset, 0x48, 1);
    }

    private IntPtr AllocateLateObject(IntPtr type, int bytes)
    {
        var address = GameplayAllocate(bytes);
        Marshal.Copy(new byte[bytes], 0, address, bytes);
        Marshal.WriteIntPtr(address, ClassOf(type));
        _boxedTypes[address] = type;
        return address;
    }

    private bool TryReadUnityLateResourceField(IntPtr owner, IntPtr field, IntPtr output)
    {
        if (_lateWrapperClass == IntPtr.Zero || !_gameplayFieldParents.TryGetValue(field, out var declaring)
            || declaring != _lateWrapperClass && declaring != _lateAssetClass) return false;
        ++FieldReads;
        AllGameplayReceiversRooted &= HasRootFor(owner);
        var (_, type, offset) = _fieldMetadata[field];
        if (type == Boolean) Marshal.WriteByte(output, Marshal.ReadByte(owner, offset));
        else if (type == Int32) Marshal.WriteInt32(output, Marshal.ReadInt32(owner, offset));
        else Marshal.WriteIntPtr(output, Marshal.ReadIntPtr(owner, offset));
        return true;
    }
}
