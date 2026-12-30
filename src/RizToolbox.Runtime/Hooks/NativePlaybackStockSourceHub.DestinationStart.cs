using System.Runtime.InteropServices;

namespace RizToolbox.Runtime.Hooks;

internal sealed partial class NativePlaybackStockSourceHub
{
    internal enum DestinationStartStatus : uint { Watching = 1, Complete, Invalid }
    internal enum DestinationStartOutcome : uint { Pending, Returned, Abnormal }
    internal enum DestinationStartReason : uint { None, Identity, Reentry, Abnormal, OwnerUnavailable }
    internal enum DestinationClipResource : uint { NotObserved, Null, Present, Unreadable }

    [Flags]
    internal enum DestinationClipChildFlags : uint { None = 0, SourceMatches = 1, MethodMatches = 2, ClipClassMatches = 4 }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct DestinationStartEvent
    {
        internal ulong BeforeTick, ExitTick;
        internal int State;
        internal DestinationStartOutcome Outcome;
        internal uint RawAl, Reserved;

        internal readonly bool IsValid(ulong armedTick)
            => BeforeTick >= armedTick && Reserved == 0 && RawAl <= byte.MaxValue
                && (Outcome switch
                {
                    DestinationStartOutcome.Pending => ExitTick == 0 && RawAl == 0,
                    DestinationStartOutcome.Returned => ExitTick >= BeforeTick,
                    DestinationStartOutcome.Abnormal => ExitTick >= BeforeTick && RawAl == 0,
                    _ => false
                });

        internal readonly string DescribeTiming()
            => $"state={State}, outcome={Outcome}, rawAl={(Outcome == DestinationStartOutcome.Returned ? RawAl.ToString() : "none")}, beforeTicks={BeforeTick}, exitTicks={ExitTick}";
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct DestinationStartInformation
    {
        internal uint Version, Size;
        internal DestinationStartStatus Status;
        internal uint Count, Slot, ThreadId, EnumeratorPinned;
        internal DestinationStartReason Reason;
        internal ulong OwnerEpoch, Registration, Progress, Enumerator, ArmedTick;
        internal DestinationStartEvent First, Second;

        internal readonly string DescribeTiming()
        {
            var text = $"status={Status}, reason={Reason}, count={Count}, armedTicks={ArmedTick}";
            if (Count > 0) text += $", first=({First.DescribeTiming()})";
            if (Count > 1) text += $", second=({Second.DescribeTiming()})";
            return text;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct DestinationClipObservation
    {
        internal uint Version, Size;
        internal DestinationClipResource Resource;
        internal uint ChildCount;
        internal DestinationClipChildFlags ChildFlags;
        internal DestinationStartOutcome ChildOutcome;
        internal ulong OwnerEpoch, Registration, ChildBeforeTick, ChildExitTick;

        internal readonly bool Matches(DestinationStartInformation timing)
        {
            if (Version != 1 || Size != 56 || OwnerEpoch != timing.OwnerEpoch || Registration != timing.Registration
                || Resource > DestinationClipResource.Unreadable || ChildCount > 2
                || (ChildFlags & ~(DestinationClipChildFlags.SourceMatches | DestinationClipChildFlags.MethodMatches
                    | DestinationClipChildFlags.ClipClassMatches)) != 0) return false;
            if (Resource != DestinationClipResource.NotObserved
                && (timing.Count != 2 || timing.First.State != 0 || timing.First.Outcome != DestinationStartOutcome.Returned
                    || timing.First.RawAl != 1 || timing.Second.State != 1)) return false;
            return ChildCount == 0
                ? ChildFlags == DestinationClipChildFlags.None && ChildOutcome == DestinationStartOutcome.Pending
                    && ChildBeforeTick == 0 && ChildExitTick == 0
                : Resource != DestinationClipResource.NotObserved && ChildBeforeTick >= timing.Second.BeforeTick
                    && (ChildOutcome switch
                    {
                        DestinationStartOutcome.Pending => ChildExitTick == 0 && timing.Second.Outcome == DestinationStartOutcome.Pending,
                        DestinationStartOutcome.Returned or DestinationStartOutcome.Abnormal => ChildExitTick >= ChildBeforeTick
                            && (timing.Second.ExitTick == 0 || ChildExitTick <= timing.Second.ExitTick),
                        _ => false
                    });
        }

        internal readonly string Describe()
            => $"state1ProgressClip={Resource}, fixedSetClipCalls={(ChildCount == 2 ? "2+" : ChildCount.ToString())}, "
                + $"setClipFlags={ChildFlags}, setClipOutcome={(ChildCount == 0 ? "none" : ChildOutcome.ToString())}, "
                + $"setClipBeforeTicks={ChildBeforeTick}, setClipExitTicks={ChildExitTick}";
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ArmDestinationStartNative(IntPtr owner, ulong epoch, uint slot, IntPtr target, IntPtr method,
        IntPtr progress, IntPtr enumerator, out ulong registration);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ReadDestinationStartNative(IntPtr owner, ulong epoch, ulong registration, ref DestinationStartInformation info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int DisarmDestinationStartNative(IntPtr owner, ulong epoch, ulong registration);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ReadDestinationClipObservationNative(IntPtr owner, ulong epoch, ulong registration, ref DestinationClipObservation info);

    internal sealed record DestinationStartApi(ArmDestinationStartNative Arm, ReadDestinationStartNative Read,
        DisarmDestinationStartNative Disarm);

    private bool _destinationStartApiProbed;
    private DestinationStartApi? _destinationStartApi;
    private ReadDestinationClipObservationNative? _readDestinationClipObservation;
    private DestinationStartWatch? _destinationStartWatch;

    internal bool HasRetainedDestinationStartWatch => Volatile.Read(ref _destinationStartWatch) is not null;

    private bool IsDestinationStartOwnerThread
        => _thread == Environment.CurrentManagedThreadId && _ownerOsThreadId == NativeThread.GetCurrentThreadId();

    private DestinationStartApi? GetDestinationStartApi()
    {
        if (_destinationStartApiProbed) return _destinationStartApi;
        _destinationStartApiProbed = true;
        _image.VerifyOperationModule();
        if (Marshal.SizeOf<DestinationStartInformation>() == 136 && Marshal.SizeOf<DestinationStartEvent>() == 32
            && NativeLibrary.TryGetExport(_library, "RtPlaybackSourceArmDestinationStartV1", out var arm)
            && NativeLibrary.TryGetExport(_library, "RtPlaybackSourceReadDestinationStartV1", out var read)
            && NativeLibrary.TryGetExport(_library, "RtPlaybackSourceDisarmDestinationStartV1", out var disarm))
        {
            HookTargetValidation.VerifyExecutable(arm, _library);
            HookTargetValidation.VerifyExecutable(read, _library);
            HookTargetValidation.VerifyExecutable(disarm, _library);
            _destinationStartApi = new(Marshal.GetDelegateForFunctionPointer<ArmDestinationStartNative>(arm),
                Marshal.GetDelegateForFunctionPointer<ReadDestinationStartNative>(read),
                Marshal.GetDelegateForFunctionPointer<DisarmDestinationStartNative>(disarm));
            try
            {
                if (Marshal.SizeOf<DestinationClipObservation>() == 56 && NativeLibrary.TryGetExport(_library,
                    "RtPlaybackSourceReadDestinationClipObservationV1", out var readClip))
                {
                    HookTargetValidation.VerifyExecutable(readClip, _library);
                    _readDestinationClipObservation = Marshal.GetDelegateForFunctionPointer<ReadDestinationClipObservationNative>(readClip);
                }
            }
            catch (UnsupportedSignatureException) { /* V1 timing is independently available. */ }
        }
        return _destinationStartApi;
    }

    internal bool TryArmDestinationStartWatch(NativeRuntime api, NativeRuntime.RootHandle progress,
        NativeRuntime.RootHandle? enumerator, NativePlaybackStockSourceBridge channel, VerifiedHookTarget start,
        Action verifyMember, out DestinationStartWatch? watch, out string? unavailableReason)
    {
        watch = null;
        if (!IsDestinationStartOwnerThread)
            throw new UnsupportedSignatureException("Destination Start timing belongs to its actual owner thread.");
        if (_destinationStartWatch is not null)
        {
            unavailableReason = "A Destination Start watch still owns its native registration or roots.";
            return false;
        }

        DestinationStartApi? native;
        try { native = GetDestinationStartApi(); }
        catch (Exception) { native = null; }
        if (native is null || _progressWatchClass == IntPtr.Zero || start.MethodInfo == IntPtr.Zero
            || !ReferenceEquals(channel.Hub, this) || channel.Role != NativePlaybackSourceRole.ProgressStartMoveNext
            || channel.TargetAddress != start.Address)
        {
            unavailableReason = "The installed playback helper has no usable Destination Start timing protocol.";
            return false;
        }

        var candidate = new DestinationStartWatch(this, native, channel.Slot);
        Volatile.Write(ref _destinationStartWatch, candidate); // Reserve the slot before taking independent roots.
        var armed = false;
        try
        {
            candidate.Retain(api, progress, enumerator, _progressWatchClass, start.DeclaringClass);
            verifyMember();
            armed = candidate.Arm(start.Address, start.MethodInfo);
        }
        catch (Exception) { /* The diagnostic cannot fault the existing playback owner. */ }
        finally { candidate.FinishPreparing(); }
        if (!armed || candidate.DisarmRequested)
        {
            candidate.TryDisarm();
            unavailableReason = "The exact Destination Start watch could not be armed.";
            return false;
        }
        watch = candidate;
        unavailableReason = null;
        return true;
    }

    internal void RequestDestinationStartDisarm()
    {
        Volatile.Read(ref _destinationStartWatch)?.RequestDisarm();
        PumpDestinationStartDisarm();
    }

    internal void PumpDestinationStartDisarm()
    {
        if (_destinationStartWatch is { DisarmRequested: true } watch && IsDestinationStartOwnerThread)
            watch.TryDisarm();
    }

    internal sealed class DestinationStartWatch
    {
        private readonly NativePlaybackStockSourceHub _owner;
        private readonly DestinationStartApi _native;
        private readonly DestinationStartWatch _registered;
        private readonly uint _slot;
        private NativeRuntime.RootHandle? _progress, _enumerator;
        private IntPtr _progressAddress, _enumeratorAddress;
        private ulong _registration;
        private bool _preparing = true, _nativeDisarmed = true, _disarming, _released, _releaseUnknown;
        private bool _disarmRequested;

        internal DestinationStartWatch(NativePlaybackStockSourceHub owner, DestinationStartApi native, uint slot)
            => (_owner, _native, _slot, _registered) = (owner, native, slot, this);

        internal bool DisarmRequested => Volatile.Read(ref _disarmRequested);

        internal void Retain(NativeRuntime api, NativeRuntime.RootHandle progress, NativeRuntime.RootHandle? enumerator,
            IntPtr progressClass, IntPtr enumeratorClass)
        {
            VerifyPreparation();
            var address = progress.Target;
            _progress = api.RetainExactObject(address, progressClass);
            _progressAddress = _progress.Target;
            if (_progressAddress != address)
                throw new UnsupportedSignatureException("The independent Destination Start Progress root differs from its original address.");
            if (enumerator is not null)
            {
                address = enumerator.Target;
                _enumerator = api.RetainExactObject(address, enumeratorClass);
                _enumeratorAddress = _enumerator.Target;
                if (_enumeratorAddress != address)
                    throw new UnsupportedSignatureException("The independent Destination Start enumerator root differs from its original address.");
            }
        }

        internal bool Arm(IntPtr target, IntPtr method)
        {
            VerifyPreparation();
            if (DisarmRequested || Volatile.Read(ref _owner._withdrawn)) return false;
            VerifyRootAddresses();
            _owner._image.VerifyOperationModule();
            // If the call exits without a provable result, keep the roots
            // until native disarm can attest that neither pointer is borrowed.
            _nativeDisarmed = false;
            var result = _native.Arm(_owner._owner, _owner.Epoch, _slot, target, method,
                _progressAddress, _enumeratorAddress, out _registration);
            if (result == 0 && _registration == 0) _nativeDisarmed = true;
            return result == 1 && _registration != 0;
        }

        internal void FinishPreparing()
        {
            VerifyPreparation();
            _preparing = false;
        }
        internal void RequestDisarm() => Volatile.Write(ref _disarmRequested, true);

        internal DestinationStartInformation Read()
        {
            VerifyOwner();
            if (_preparing || _nativeDisarmed || _registration == 0 || !ReferenceEquals(_owner._destinationStartWatch, this))
                throw new UnsupportedSignatureException("The Destination Start timing registration is no longer readable.");
            VerifyRootAddresses();
            _owner._image.VerifyOperationModule();
            var value = new DestinationStartInformation { Version = 1, Size = 136 };
            if (_native.Read(_owner._owner, _owner.Epoch, _registration, ref value) != 1
                || value.Version != 1 || value.Size != 136 || value.Slot != _slot || value.ThreadId != _owner._ownerOsThreadId
                || value.OwnerEpoch != _owner.Epoch || value.Registration != _registration
                || value.Progress != unchecked((ulong)_progressAddress.ToInt64())
                || value.EnumeratorPinned != (_enumerator is null ? 0u : 1u)
                || _enumerator is not null && value.Enumerator != unchecked((ulong)_enumeratorAddress.ToInt64())
                || value.ArmedTick == 0 || value.Count > 2
                || value.Status is < DestinationStartStatus.Watching or > DestinationStartStatus.Invalid
                || value.Reason is > DestinationStartReason.OwnerUnavailable
                || value.Count > 0 && (value.Enumerator == 0 || !value.First.IsValid(value.ArmedTick))
                || value.Count > 1 && (value.First.Outcome == DestinationStartOutcome.Pending || !value.Second.IsValid(value.First.ExitTick)))
                throw new UnsupportedSignatureException("The live Destination Start timing snapshot differs from its native registration.");
            VerifyRootAddresses();
            return value;
        }

        internal string DescribeWithClipObservation()
        {
            var timing = Read();
            var text = timing.DescribeTiming();
            if (_owner._readDestinationClipObservation is not { } read || timing.Count != 2) return text;
            var clip = new DestinationClipObservation { Version = 1, Size = 56 };
            if (read(_owner._owner, _owner.Epoch, _registration, ref clip) != 1 || !clip.Matches(timing))
                return text + ", state1 clip observation unavailable";
            return text + ", " + clip.Describe();
        }

        internal bool TryDisarm()
        {
            VerifyOwner();
            if (_released) return true;
            if (!ReferenceEquals(_owner._destinationStartWatch, this))
                throw new UnsupportedSignatureException("The Destination Start watch has no registered root ownership.");
            RequestDisarm();
            if (_preparing || _disarming || _releaseUnknown) return false;
            _disarming = true;
            try
            {
                if (!_nativeDisarmed)
                {
                    if (_registration == 0) return false;
                    _owner._image.VerifyOperationModule();
                    if (_native.Disarm(_owner._owner, _owner.Epoch, _registration) != 1) return false;
                    _nativeDisarmed = true;
                }
                try
                {
                    try { _enumerator?.Dispose(); }
                    finally { _progress?.Dispose(); }
                }
                catch (Exception)
                {
                    _releaseUnknown = true;
                    return false;
                }
                _progress = null;
                _enumerator = null;
                Volatile.Write(ref _owner._destinationStartWatch, null);
                _released = true;
                return true;
            }
            catch (Exception) { return false; }
            finally { _disarming = false; }
        }

        private void VerifyOwner()
        {
            if (!ReferenceEquals(_registered, this) || !_owner.IsDestinationStartOwnerThread)
                throw new UnsupportedSignatureException("A copied or foreign Destination Start watch owns no native registration.");
        }

        private void VerifyPreparation()
        {
            VerifyOwner();
            if (!_preparing || !ReferenceEquals(_owner._destinationStartWatch, this)
                || !ReferenceEquals(_owner._destinationStartApi, _native))
                throw new UnsupportedSignatureException("Only the registered Destination Start watch can prepare its native registration.");
        }

        private void VerifyRootAddresses()
        {
            if (_progress?.Target != _progressAddress || _enumerator is { } enumerator && enumerator.Target != _enumeratorAddress)
                throw new UnsupportedSignatureException("A retained Destination Start root changed its address.");
        }
    }
}

internal sealed partial class ExactHookBroker
{
    internal sealed partial class PlaybackSourceInstallGroup
    {
        internal bool HasRetainedDestinationStartWatch => _hub?.HasRetainedDestinationStartWatch == true;

        internal bool TryArmDestinationStartWatch(NativeRuntime api, NativeRuntime.RootHandle progress,
            NativeRuntime.RootHandle? enumerator, out NativePlaybackStockSourceHub.DestinationStartWatch? watch,
            out string? unavailableReason)
        {
            VerifyOperationThread();
            lock (_verifyGate)
            lock (Gate)
            {
                if (!IsActive || !_sources.TryGetValue(NativePlaybackSourceRole.ProgressStartMoveNext, out var member))
                {
                    watch = null;
                    unavailableReason = "The retained playback group has no active Start.MoveNext channel.";
                    return false;
                }
                return _hub!.TryArmDestinationStartWatch(api, progress, enumerator, member.ConfiguredChannel,
                    _targets.ProgressStartMoveNext, () => VerifySourceOperationChannel(member), out watch, out unavailableReason);
            }
        }
    }
}

internal sealed partial class PlaybackSourceGroupLease
{
    internal bool HasRetainedDestinationStartWatch
    {
        get { VerifyOperationLease(); return _owner.HasRetainedDestinationStartWatch; }
    }

    internal bool TryArmDestinationStartWatch(NativeRuntime api, NativeRuntime.RootHandle progress,
        NativeRuntime.RootHandle? enumerator, out NativePlaybackStockSourceHub.DestinationStartWatch? watch,
        out string? unavailableReason)
    {
        VerifyOperationLease();
        return _owner.TryArmDestinationStartWatch(api, progress, enumerator, out watch, out unavailableReason);
    }
}
