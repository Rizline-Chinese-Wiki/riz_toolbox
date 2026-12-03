using System.Runtime.InteropServices;

sealed partial class FakeNative
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FixtureUseLateResource(IntPtr wrapper);

    private IntPtr _lateWrapperClass, _lateAssetClass;
    private uint _lateWrapperSize = 0x20;

    internal (IntPtr Progress, IntPtr Wrapper, IntPtr Asset) CreateUnityLateDestination(bool dynamicOriginalClip = true)
    {
        var wrapperType = AddType("AssetRefReference<UnityEngine.AudioClip>", 21, false, IntPtr.Size);
        var assetType = AddType("AssetStore.AssetRef<UnityEngine.AudioClip>", 21, false, IntPtr.Size);
        _lateWrapperClass = ClassOf(wrapperType);
        _lateAssetClass = ClassOf(assetType);
        // The frozen early original dispatches a getter at +0x10. Put its
        // synthetic managed fields after the original's resource record.
        _lateWrapperSize = dynamicOriginalClip ? 0x20u : 0x50u;
        var assetOffset = dynamicOriginalClip ? 0x10 : 0x40;
        var releasedOffset = dynamicOriginalClip ? 0x18 : 0x48;
        _unityParents[_lateWrapperClass] = ClassOf(_progressResourceType);
        UnityAddField(_lateWrapperClass, "assetRef", assetType, assetOffset);
        UnityAddField(_lateWrapperClass, "released", Boolean, releasedOffset);
        UnityAddField(_lateAssetClass, "refCount", Int32, 0x18);
        UnityAddField(_lateAssetClass, "obj", UnityType("UnityEngine.AudioClip"), 0x38);
        UnityAddField(_lateAssetClass, "<IsDone>k__BackingField", Boolean, 0x48);
        UnityAddField(_lateAssetClass, "<IsFailed>k__BackingField", Boolean, 0x49);

        var wrapper = AllocateLateObject(wrapperType, checked((int)_lateWrapperSize));
        var asset = AllocateLateObject(assetType, 0x50);
        Marshal.WriteIntPtr(wrapper, assetOffset, asset);
        Marshal.WriteInt32(asset, 0x18, 1);
        var progress = CreateUnityDestinationProgress();
        Marshal.WriteIntPtr(progress, 0x30, wrapper);
        if (dynamicOriginalClip)
            UnityExport<FixtureUseLateResource>("StockFixtureUseLateResourceReference")(wrapper);
        else
        {
            Marshal.WriteIntPtr(wrapper, 0x10, Marshal.ReadIntPtr(ProgressResourceB, 0x10));
            Marshal.WriteIntPtr(wrapper, 0x18, ProgressResourceClipB);
        }
        return (progress, wrapper, asset);
    }

    internal static void PublishUnityLateClip(IntPtr asset, IntPtr clip)
    {
        Marshal.WriteIntPtr(asset, 0x38, clip);
        Marshal.WriteByte(asset, 0x48, 1);
    }

    internal IntPtr PointUnityRunAtDestination(IntPtr progress)
    {
        var information = Box(_boxedTypes[GameplayInformation], new byte[16]);
        Marshal.WriteIntPtr(information, ClassOf(_boxedTypes[information]));
        _gameplayStorage[(information, _gameplayFields["info.progress"].Field)] = BitConverter.GetBytes(progress.ToInt64());
        _gameplayStorage[(progress, _gameplayFields["progress.info"].Field)] = BitConverter.GetBytes(information.ToInt64());
        SetGameplayField("controller.info", information);
        return information;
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
