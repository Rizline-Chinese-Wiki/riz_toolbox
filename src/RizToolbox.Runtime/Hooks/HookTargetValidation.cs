using System.Runtime.InteropServices;

namespace RizToolbox.Runtime.Hooks;

internal enum ExactHookAbi { InstanceVoid, InstanceEnum32SingleVoid, InstanceReferenceReturn0, InstanceEnum32Void, InstanceInt32SingleVoid, InstanceBooleanReturn0,
    StaticTimelineModeVoid, StaticTimelineInstantaneousHandle, StaticTimelineEndRangeVoid,
    LocalInitializationReference1, LocalProgressPlayBooleanVoid, StaticTimelineTooltipVoid, InstanceBooleanVoid, CoroutineStartReference1, CoroutineFactoryReference0, NativeVoid0,
    OperationVoid0, OperationReference1Void, OperationReference2Void, OperationSingle1Void, InstanceSingleReturn0,
    PlaybackVoid0, PlaybackSingle1Void, PlaybackBoolean1Void, PlaybackDouble1Void, PlaybackPitchSingle1Void, PlaybackReference1Void, PlaybackBooleanReturn0, PlaybackUInt64_1Void,
    PlaybackIcallSingle1Void, RendererPoolBorrowReference1 }
internal sealed record VerifiedHookTarget(string Id, IntPtr Address, IntPtr MethodInfo, IntPtr DeclaringClass, ExactHookAbi Abi, IntPtr ReturnClass = default);

/// <summary>Unity 2022 MethodInfo layout is explicit and independently cross-checked against exported metadata APIs.</summary>
internal static class HookTargetValidation
{
    internal static void ValidateBooleanArgumentSignature(NativeTypeLayout returns, IReadOnlyList<NativeTypeLayout> parameters)
    {
        if (returns.Kind != NativeValueKind.Void || returns.ByRef || parameters.Count != 1
            || parameters[0] is not { Name: "System.Boolean", Kind: NativeValueKind.Boolean, Size: 1, ByRef: false })
            throw new UnsupportedSignatureException("Boolean-argument observation requires exactly one non-byref System.Boolean byte and void return.");
    }
    internal static void ValidateTimelineHandleLayout(NativeTypeLayout layout, uint alignment)
    {
        if (IntPtr.Size != 8 || layout is not { Name: "Steamworks.Data.TimelineEventHandle", Kind: NativeValueKind.Struct, Size: 8, ByRef: false }
            || alignment != 8 || layout.Fields is null || layout.Fields.Count != 1
            || layout.Fields[0] != new NativeFieldLayout("Value", "System.UInt64", 0)
            || Marshal.SizeOf<ExactHookBroker.TimelineEventHandle>() != 8
            || Marshal.OffsetOf<ExactHookBroker.TimelineEventHandle>(nameof(ExactHookBroker.TimelineEventHandle.Value)) != IntPtr.Zero)
            throw new UnsupportedSignatureException("TimelineEventHandle differs from its exact single UInt64 value/return ABI.");
    }
    // Source: BepInEx/Il2CppInterop MethodInfo_29_1.cs, ApplicableToUnityVersionsSince("2022.1.0").
    // 2023.2+ has a distinct handler and is intentionally outside this build allowlist.
    [StructLayout(LayoutKind.Sequential)]
    internal struct MethodInfo2022
    {
        public IntPtr MethodPointer, VirtualMethodPointer, Invoker, Name, Class, ReturnType, Parameters, RuntimeData, GenericData;
        public uint Token;
        public ushort Flags, ImplementationFlags, Slot;
        public byte ParameterCount, Bitfield;
    }
    internal static void ValidateMetadata(MethodInfo2022 layout, IntPtr apiName, IntPtr apiClass, IntPtr apiReturn,
        uint apiFlags, uint parameterCount, IntPtr expectedAddress)
    {
        if (layout.Name != apiName || layout.Class != apiClass || layout.ReturnType != apiReturn || layout.Flags != (ushort)apiFlags
            || layout.ParameterCount != parameterCount || layout.MethodPointer != expectedAddress || expectedAddress == IntPtr.Zero)
            throw new UnsupportedSignatureException("MethodInfo2022 layout, methodPointer or exact build RVA differs from exported metadata.");
    }
    internal static void VerifyReadable(IntPtr address, nuint bytes) => _ = QueryReadable(address, bytes);

    private static MemoryInformation QueryReadable(IntPtr address, nuint bytes)
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8) throw new PlatformNotSupportedException("Exact hooks require Windows x64.");
        if (address == IntPtr.Zero || VirtualQuery(address, out var info, (nuint)Marshal.SizeOf<MemoryInformation>()) == 0
            || info.State != 0x1000 || (info.Protect & (0x100u | 0x01u)) != 0 || bytes > info.RegionSize
            || (ulong)address.ToInt64() - (ulong)info.BaseAddress.ToInt64() > (ulong)(info.RegionSize - bytes))
            throw new UnsupportedSignatureException("Native metadata memory is unreadable or crosses an uncommitted region.");
        return info;
    }
    // QueryReadable guarantees the whole interval fits in one committed
    // region. Both end points therefore have the same protection and owner.
    internal static void VerifyRelayRange(IntPtr address, nuint length, bool requirePrivateBase = false)
    {
        var region = QueryReadable(address, length);
        if (length == 0 || region.Protect != 0x20)
            throw new UnsupportedSignatureException("A relay must occupy a nonempty read-execute region.");
        if (requirePrivateBase && (region.Type != 0x20000 || region.AllocationBase != address))
            throw new UnsupportedSignatureException("The relay no longer starts at its private allocation base.");
    }

    internal static void VerifyExecutable(IntPtr address, IntPtr module)
        => _ = QueryExecutable(address, module, 1);

    internal static void VerifyExecutableRange(IntPtr address, IntPtr module, nuint length, uint expectedProtection)
    {
        var info = QueryExecutable(address, module, length);
        if (length == 0 || info.Protect != expectedProtection || !NativeListenerPublication.ExecutableProtection(info.Protect))
            throw new UnsupportedSignatureException("The executable range is empty or its native page protection changed.");
    }

    // A single synchronous verification pass can cover several adjacent
    // operations in one Windows region. This cursor stays on the caller's
    // stack. Only equal protection, module and a fully contained range match.
    internal ref struct ExecutableRegion
    {
        private MemoryInformation _region;

        internal void Verify(IntPtr address, IntPtr module, nuint length, uint protection)
        {
            if (length == 0 || !NativeListenerPublication.ExecutableProtection(protection))
                throw new UnsupportedSignatureException("Expected a nonempty executable range.");
            if (_region.AllocationBase != module || _region.Protect != protection || length > _region.RegionSize
                || unchecked((ulong)address.ToInt64() - (ulong)_region.BaseAddress.ToInt64()) > (ulong)(_region.RegionSize - length))
            {
                var current = QueryExecutable(address, module, length);
                if (current.Protect != protection)
                    throw new UnsupportedSignatureException("Native operation page protection changed.");
                _region = current;
            }
        }
    }

    internal static void VerifyExecutableAddress(IntPtr address)
    {
        var info = QueryReadable(address, 1);
        if ((info.Protect & 0xf0) == 0)
            throw new UnsupportedSignatureException("The producer retained an original or relay outside executable memory.");
    }

    private static MemoryInformation QueryExecutable(IntPtr address, IntPtr module, nuint length)
    {
        // Use one fresh observation for readability, protection and image owner.
        // Never mix attributes from two mappings or cache them across calls.
        var info = QueryReadable(address, length);
        if (info.AllocationBase != module || info.Type != 0x1000000 || (info.Protect & 0xF0) == 0)
            throw new UnsupportedSignatureException("Method entry is not executable memory in the validated GameAssembly image.");
        return info;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInformation
    {
        public IntPtr BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nuint RegionSize;
        public uint State, Protect, Type;
    }
    [DllImport("kernel32")] private static extern nuint VirtualQuery(IntPtr address, out MemoryInformation info, nuint length);
}
