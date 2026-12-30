using System.Runtime.InteropServices;

namespace RizToolbox.Runtime.Hooks;

internal sealed partial class NativePlaybackStockSourceHub
{
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct DestinationInitializerInformation
    {
        internal uint Version, Size, Phase, Reason;
        internal ulong OwnerEpoch, Progress, Enumerator, Ordinal, ChildSequence, Source, Clip;

        internal readonly string Describe()
            => $"phase={Phase}, reason={Reason}, ordinal={Ordinal}, childSequence={ChildSequence}";
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int BindDestinationInitializerNative(IntPtr owner, ulong epoch, uint slot, IntPtr method,
        IntPtr progress, IntPtr audioSource, IntPtr resourceReference, IntPtr expectedAudioClip, out IntPtr receipt);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int BindLateDestinationInitializerNative(IntPtr owner, ulong epoch, uint slot, IntPtr method,
        IntPtr progress, IntPtr audioSource, IntPtr wrapper, IntPtr wrapperClass, IntPtr asset, IntPtr assetClass,
        out IntPtr receipt);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int BindLateDestinationClipNative(IntPtr owner, IntPtr receipt, ulong finalSequence,
        ulong finalToken, IntPtr expectedAudioClip);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ReadDestinationInitializerNative(IntPtr owner, IntPtr receipt, ref DestinationInitializerInformation info);
    private BindDestinationInitializerNative? _bindDestinationInitializer;
    private BindLateDestinationInitializerNative? _bindLateDestinationInitializer;
    private BindLateDestinationClipNative? _bindLateDestinationClip;
    private ReadDestinationInitializerNative? _readDestinationInitializer;
    private bool _destinationInitializerApiProbed, _lateDestinationInitializerApiProbed;
    private DestinationInitializerRegistration? _destinationInitializer;

    internal bool HasRetainedDestinationInitializer => Volatile.Read(ref _destinationInitializer) is not null;

    private bool IsDestinationInitializerOwnerThread
        => _thread == Environment.CurrentManagedThreadId && _ownerOsThreadId == NativeThread.GetCurrentThreadId();

    private bool HasDestinationInitializerApi()
    {
        if (_destinationInitializerApiProbed) return _bindDestinationInitializer is not null;
        _destinationInitializerApiProbed = true;
        _image.VerifyOperationModule();
        if (Marshal.SizeOf<DestinationInitializerInformation>() != 72
            || !NativeLibrary.TryGetExport(_library, "RtPlaybackSourceBindDestinationInitializerV1", out var bind)
            || !NativeLibrary.TryGetExport(_library, "RtPlaybackSourceReadDestinationInitializerV1", out var read))
            return false;
        HookTargetValidation.VerifyExecutable(bind, _library);
        HookTargetValidation.VerifyExecutable(read, _library);
        _readDestinationInitializer = Marshal.GetDelegateForFunctionPointer<ReadDestinationInitializerNative>(read);
        _bindDestinationInitializer = Marshal.GetDelegateForFunctionPointer<BindDestinationInitializerNative>(bind);
        return true;
    }

    private bool HasLateDestinationInitializerApi()
    {
        if (_lateDestinationInitializerApiProbed) return _bindLateDestinationInitializer is not null;
        _lateDestinationInitializerApiProbed = true;
        _image.VerifyOperationModule();
        if (!NativeLibrary.TryGetExport(_library, "RtPlaybackSourceBindLateDestinationInitializerV1", out var bind)
            || !NativeLibrary.TryGetExport(_library, "RtPlaybackSourceBindLateDestinationClipV1", out var publish))
            return false;
        HookTargetValidation.VerifyExecutable(bind, _library);
        HookTargetValidation.VerifyExecutable(publish, _library);
        _bindLateDestinationClip = Marshal.GetDelegateForFunctionPointer<BindLateDestinationClipNative>(publish);
        _bindLateDestinationInitializer = Marshal.GetDelegateForFunctionPointer<BindLateDestinationInitializerNative>(bind);
        return true;
    }

    internal bool TryBindDestinationInitializer(ExactHookBroker.PlaybackSourceInstallGroup group,
        NativePlaybackStockSourceBridge channel, VerifiedHookTarget start,
        NativeRuntime api, NativeRuntime.RootHandle rootedProgress, NativeRuntime.RootHandle rootedExpectedResource,
        NativeRuntime.RootHandle? expectedAudioClip, NativeRuntime.RootHandle? rootedExpectedAsset,
        Action verifyMember, out DestinationInitializerRegistration? registration, out string? unavailableReason)
    {
        registration = null;
        if (!IsDestinationInitializerOwnerThread)
            throw new UnsupportedSignatureException("Destination initialization belongs to the actual native owner thread.");
        if (HasRetainedDestinationInitializer)
        {
            unavailableReason = "The previous destination initializer still owns its native registration or roots.";
            return false;
        }
        if (!_progressResourceEnabled || _progressWatchClass == IntPtr.Zero || _audioWatchClass == IntPtr.Zero
            || _unityBackingClipClass == IntPtr.Zero || start.MethodInfo == IntPtr.Zero
            || !ReferenceEquals(channel.Hub, this) || channel.Role != NativePlaybackSourceRole.ProgressStartMoveNext
            || channel.TargetAddress != start.Address || !HasDestinationInitializerApi())
        {
            unavailableReason = "The installed playback helper has no usable destination initialization protocol.";
            return false;
        }

        var late = rootedExpectedAsset is not null;
        if (late == (expectedAudioClip is not null))
        {
            unavailableReason = "Destination initialization requires exactly one rooted clip or loading asset.";
            return false;
        }
        if (late && !HasLateDestinationInitializerApi())
        {
            unavailableReason = "The installed playback helper has no usable late destination initialization protocol.";
            return false;
        }

        var candidate = new DestinationInitializerRegistration(this, group, api, channel, late);
        Volatile.Write(ref _destinationInitializer, candidate);
        var bound = false;
        string? failure = null;
        try
        {
            candidate.Retain(rootedProgress, rootedExpectedResource, expectedAudioClip, rootedExpectedAsset);
            verifyMember();
            bound = candidate.Bind(channel.Slot, start.MethodInfo);
        }
        catch (Exception error) { failure = error.Message; }
        finally { candidate.FinishPreparing(); }
        if (!bound || candidate.RetirementRequested)
        {
            candidate.TryRetire();
            unavailableReason = "The exact destination graph or native owner refused initializer registration."
                + (failure is null ? "" : " " + failure);
            return false;
        }
        registration = candidate;
        unavailableReason = null;
        return true;
    }

    internal void RequestDestinationInitializerRetirement()
        => Volatile.Read(ref _destinationInitializer)?.RequestRetirement();

    internal void PumpDestinationInitializerRetirement()
    {
        if (IsDestinationInitializerOwnerThread && _destinationInitializer is { RetirementRequested: true } candidate)
            candidate.TryRetire();
    }

    internal sealed class DestinationInitializerRegistration
    {
        private readonly NativePlaybackStockSourceHub _owner;
        private readonly ExactHookBroker.PlaybackSourceInstallGroup _group;
        private readonly NativeRuntime _api;
        private readonly NativePlaybackStockSourceBridge _startChannel;
        private readonly DestinationInitializerRegistration _registered;
        private NativeRuntime.RootHandle? _progress, _audioSource, _resourceReference, _asset, _expectedClip, _enumerator;
        private NativeExactReadField? _resourceField, _assetField;
        private ProgressWatch? _watch;
        private ProgressResourceTicket? _resourceTicket;
        private DestinationInitializerInformation? _lastStatus;
        private IntPtr _receipt;
        private ulong _finalBeforeSequence;
        private bool _preparing = true, _nativeMayBorrow, _bindingResource, _lateClipBound, _retiring, _released, _releaseUnknown;
        private bool _retirementRequested;

        internal DestinationInitializerRegistration(NativePlaybackStockSourceHub owner,
            ExactHookBroker.PlaybackSourceInstallGroup group, NativeRuntime api, NativePlaybackStockSourceBridge startChannel,
            bool late)
            => (_owner, _group, _api, _startChannel, IsLate, _registered) = (owner, group, api, startChannel, late, this);

        internal bool IsLate { get; }
        internal string? BindingFailure { get; private set; }
        internal bool RetirementRequested => Volatile.Read(ref _retirementRequested);
        internal void RequestRetirement() => Volatile.Write(ref _retirementRequested, true);

        internal void Retain(NativeRuntime.RootHandle progress, NativeRuntime.RootHandle expectedResource,
            NativeRuntime.RootHandle? clip, NativeRuntime.RootHandle? expectedAsset)
        {
            VerifyPreparing();
            _progress = _api.RetainExactObject(progress.Target, _owner._progressWatchClass);
            _api.RequireInstanceFieldLayout(_owner._progressWatchClass, "audioSource", "UnityEngine.AudioSource", 0x28);
            _audioSource = _api.RetainExactObject(_api.Read<IntPtr>(_progress.Target, "audioSource"), _owner._audioWatchClass);
            _resourceField = _api.InspectProgressClipResourceField(_owner._progressWatchClass);
            var expected = expectedResource.Target;
            _api.PublishExactReferenceField(_progress, _resourceField, value =>
            {
                if (value == expected) _resourceReference = _api.Root(value);
            });
            if (_resourceReference is null || _resourceReference.Target != expected
                || !_api.ExactHookReceiverMatches(_resourceReference.Target, _resourceField.FieldClass))
                throw new UnsupportedSignatureException("Destination initialization requires the caller's exact rooted current clip resource.");
            if (!IsLate)
            {
                _expectedClip = _api.RetainExactObject(clip!.Target, _owner._unityBackingClipClass);
                return;
            }
            _assetField = _api.InspectStockAudioAssetField(_resourceReference, _resourceField);
            if (_assetField.Offset != 0x10)
                throw new UnsupportedSignatureException("The destination asset field no longer matches the native layout.");
            var asset = expectedAsset!.Target;
            _api.PublishExactReferenceField(_resourceReference, _assetField, value =>
            {
                if (value == asset) _asset = _api.RetainExactObject(value, _assetField.FieldClass);
            });
            if (_asset is null || _asset.Target != asset)
                throw new UnsupportedSignatureException("Destination initialization requires the caller's exact rooted loading asset.");
        }

        internal bool Bind(uint slot, IntPtr method)
        {
            VerifyPreparing();
            if (RetirementRequested || Volatile.Read(ref _owner._withdrawn)) return false;
            _owner._image.VerifyOperationModule();
            var progress = _progress!.Target;
            var audioSource = _audioSource!.Target;
            var resource = _resourceReference!.Target;
            int result;
            if (IsLate)
            {
                var asset = _asset!.Target;
                _nativeMayBorrow = true;
                result = _owner._bindLateDestinationInitializer!(_owner._owner, _owner.Epoch, slot, method, progress, audioSource,
                    resource, _assetField!.DeclaringClass, asset, _assetField.FieldClass, out _receipt);
            }
            else
            {
                var clip = _expectedClip!.Target;
                _nativeMayBorrow = true;
                result = _owner._bindDestinationInitializer!(_owner._owner, _owner.Epoch, slot, method,
                    progress, audioSource, resource, clip, out _receipt);
            }
            if (result == 0 && _receipt == IntPtr.Zero) _nativeMayBorrow = false;
            if (_receipt == IntPtr.Zero) return false;
            _watch = new ProgressWatch(_owner, this, _progress, progress, _owner._progressWatchClass,
                IntPtr.Zero, _receipt, destinationInitializer: true);
            _owner._progressWatches.Add(_watch);
            if (result != 1) return false;
            _watch.VerifyOperation(this, active: false);
            return true;
        }

        internal void FinishPreparing()
        {
            VerifyPreparing();
            _preparing = false;
        }

        internal bool OwnsInitializerBefore(NativePlaybackSourceObservation observation)
        {
            VerifyOwner();
            if (_preparing || _released || _receipt == IntPtr.Zero
                || observation.Role is not (NativePlaybackSourceRole.ProgressStartMoveNext or NativePlaybackSourceRole.SetClip))
                return false;
            VerifyRegistered();
            if (observation.Role == NativePlaybackSourceRole.SetClip)
            {
                if (_finalBeforeSequence == 0 || observation.ParentSequence != _finalBeforeSequence
                    || observation.Depth != 2 || observation.Self != _audioSource!.Target
                    || observation.IncomingMethod != IntPtr.Zero)
                    return false;
                _group.VerifyIssuedOperationBefore(observation);
                return observation.Caller == _group.StockOperationLeafCaller(
                    NativePlaybackSourceRole.ProgressStartMoveNext, NativePlaybackSourceRole.SetClip);
            }
            if (observation.ParentSequence != 0 || observation.Depth != 1) return false;
            _group.VerifyIssuedOperationBefore(observation);
            var native = Read();
            if (native.Enumerator != unchecked((ulong)observation.Self.ToInt64())) return false;
            if (native.Phase == 3) _finalBeforeSequence = observation.Sequence;
            return true;
        }

        // The caller still owns the actual observation's native release. This
        // binds a resource only while its exact state-0 Before is on the stack.
        internal bool TryBindResourceBefore(NativePlaybackSourceObservation observation)
        {
            VerifyOwner();
            if (observation.Role != NativePlaybackSourceRole.ProgressStartMoveNext
                || observation.ParentSequence != 0 || observation.Depth != 1
                || _preparing || _bindingResource || _enumerator is not null || RetirementRequested || _released)
                return false;
            VerifyRegistered();
            _bindingResource = true;
            NativeRuntime.RootHandle? actualEnumerator = null;
            try
            {
                actualEnumerator = _group.RetainOperationInitializationEnumerator(_api, observation);
                if (Marshal.ReadInt32(actualEnumerator.Target, 0x10) != 0
                    || Marshal.ReadIntPtr(actualEnumerator.Target, 0x20) != _progress!.Target)
                    return false;
                var native = VerifyCurrentCore();
                if (native.Phase != 1 || native.Enumerator != unchecked((ulong)actualEnumerator.Target.ToInt64()))
                    return false;
                _enumerator = actualEnumerator;
                actualEnumerator = null;
                _resourceTicket = _group.CaptureOperationProgressResource(this, _api);
                _resourceTicket.BindOperationInitialization();
                return true;
            }
            catch (Exception error)
            {
                BindingFailure ??= error.Message;
                RequestRetirement();
                return false;
            }
            finally
            {
                try { actualEnumerator?.Dispose(); }
                finally { _bindingResource = false; }
            }
        }

        internal bool NeedsLateClipBefore(NativePlaybackSourceObservation observation)
            => IsLate && !_lateClipBound && observation.Role == NativePlaybackSourceRole.ProgressStartMoveNext
                && _finalBeforeSequence != 0 && observation.Sequence == _finalBeforeSequence;

        // Only the accepted state-one Before may resolve and root the expected
        // clip. A SetClip child never supplies the value used for this bind.
        internal bool TryBindLateClipBefore(NativePlaybackSourceObservation observation, Func<NativeRuntime.RootHandle> capture)
        {
            VerifyOwner();
            if (!NeedsLateClipBefore(observation) || _preparing || _bindingResource || RetirementRequested || _released
                || _resourceTicket is null || _enumerator is null || _expectedClip is not null)
                return false;
            VerifyRegistered();
            _bindingResource = true;
            try
            {
                if (!VerifyLateBefore(observation)) return false;
                _expectedClip = _api.RetainExactObject(capture().Target, _owner._unityBackingClipClass);
                if (RetirementRequested || Volatile.Read(ref _owner._withdrawn) || !VerifyLateBefore(observation))
                    return false;
                var frame = observation.ActualOrigin(_startChannel);
                if (frame.Token == 0 || _owner._bindLateDestinationClip!(_owner._owner, _receipt, frame.Sequence,
                    frame.Token, _expectedClip.Target) != 1) return false;
                _lateClipBound = true;
                VerifyCurrentCore();
                return true;
            }
            catch (Exception error)
            {
                BindingFailure ??= error.Message;
                RequestRetirement();
                return false;
            }
            finally { _bindingResource = false; }
        }

        private bool VerifyLateBefore(NativePlaybackSourceObservation observation)
        {
            if (observation.ParentSequence != 0 || observation.Depth != 1 || observation.Self != _enumerator!.Target)
                return false;
            _group.VerifyIssuedOperationBefore(observation);
            var native = VerifyCurrentCore();
            return native.Phase == 3 && Marshal.ReadInt32(_enumerator.Target, 0x10) == 1
                && Marshal.ReadIntPtr(_enumerator.Target, 0x20) == _progress!.Target;
        }

        internal DestinationInitializerInformation Read()
        {
            VerifyRegistered();
            _owner._image.VerifyOperationModule();
            var value = new DestinationInitializerInformation { Version = 1, Size = 72 };
            if (_receipt == IntPtr.Zero || _owner._readDestinationInitializer!(_owner._owner, _receipt, ref value) != 1
                || value.Version != 1 || value.Size != 72 || value.OwnerEpoch != _owner.Epoch
                || value.Progress != unchecked((ulong)_progress!.Target.ToInt64()) || value.Phase > 7 || value.Reason > 7)
                throw new UnsupportedSignatureException("The destination initializer status does not match its retained Progress.");
            _lastStatus = value;
            return value;
        }

        internal string DescribeLastStatus()
        {
            try { Read(); }
            catch (Exception) { /* Retirement can have drained the readable native receipt. */ }
            return _lastStatus is { } status ? $"nativePhase={status.Phase}, nativeReason={status.Reason}"
                : "nativePhase=unavailable, nativeReason=unavailable";
        }

        internal void VerifyCurrent() => VerifyCurrentCore();

        private DestinationInitializerInformation VerifyCurrentCore()
        {
            if (_preparing || RetirementRequested || _released)
                throw new UnsupportedSignatureException("The destination initializer is not available for its retained host.");
            var native = Read();
            _watch!.VerifyOperation(this, active: false);
            if (native.Phase == 5 || native.Reason != 0
                || _api.Read<IntPtr>(_progress!.Target, "audioSource") != _audioSource!.Target
                || _enumerator is { } enumerator && native.Enumerator != unchecked((ulong)enumerator.Target.ToInt64())
                || IsLate && native.Clip != (_lateClipBound ? unchecked((ulong)_expectedClip!.Target.ToInt64()) : 0))
                throw new UnsupportedSignatureException("The registered destination initializer lost its actual graph or native admission.");
            var expectedResource = _resourceReference!.Target;
            _api.PublishExactReferenceField(_progress, _resourceField!, actual =>
            {
                if (actual != expectedResource)
                    throw new UnsupportedSignatureException("The registered destination clip resource changed.");
            });
            _resourceTicket?.VerifyOperationCurrent(allowConsumed: native.Phase == 7);
            return native;
        }

        internal bool TryRetire()
        {
            VerifyOwner();
            if (_released) return true;
            VerifyRegistered();
            RequestRetirement();
            if (_preparing || _bindingResource || _retiring || _releaseUnknown) return false;
            _retiring = true;
            try
            {
                // A live phase-six handoff refuses watch retirement. Retiring
                // its resource ticket first would invalidate that native phase.
                if (_nativeMayBorrow && (_receipt == IntPtr.Zero || _watch is null
                    || !_owner._progressWatches.Contains(_watch) || !_owner.TryRetireProgressWatch(this))) return false;
                _nativeMayBorrow = false;
                if (_resourceTicket is not null && !_resourceTicket.TryRetire()) return false;
                try { ReleaseRoots(); }
                catch (Exception) { _releaseUnknown = true; return false; }
                _released = true;
                Volatile.Write(ref _owner._destinationInitializer, null);
                return true;
            }
            catch (Exception) { return false; }
            finally { _retiring = false; }
        }

        private void ReleaseRoots()
        {
            Exception? failure = null;
            foreach (var root in new[] { _enumerator, _expectedClip, _asset, _resourceReference, _audioSource, _progress })
                try { root?.Dispose(); }
                catch (Exception error) { failure ??= error; }
            if (failure is not null) throw failure;
            _enumerator = _expectedClip = _asset = _resourceReference = _audioSource = _progress = null;
        }

        private void VerifyOwner()
        {
            if (!ReferenceEquals(_registered, this) || !_owner.IsDestinationInitializerOwnerThread)
                throw new UnsupportedSignatureException("A copied or foreign destination initializer owns no roots.");
        }

        private void VerifyRegistered()
        {
            VerifyOwner();
            if (!ReferenceEquals(_owner._destinationInitializer, this))
                throw new UnsupportedSignatureException("The destination initializer no longer owns the group's registered Progress.");
        }

        private void VerifyPreparing()
        {
            VerifyRegistered();
            if (!_preparing) throw new UnsupportedSignatureException("The destination initializer is already prepared.");
        }
    }
}

internal sealed partial class ExactHookBroker
{
    internal sealed partial class PlaybackSourceInstallGroup
    {
        internal bool HasRetainedDestinationInitializer => _hub?.HasRetainedDestinationInitializer == true;

        internal bool TryBindDestinationInitializer(NativeRuntime api, NativeRuntime.RootHandle rootedProgress,
            NativeRuntime.RootHandle rootedExpectedResource, NativeRuntime.RootHandle? expectedAudioClip,
            NativeRuntime.RootHandle? rootedExpectedAsset,
            out NativePlaybackStockSourceHub.DestinationInitializerRegistration? registration,
            out string? unavailableReason)
        {
            VerifyOperationThread();
            lock (_verifyGate)
            lock (Gate)
            {
                if (!IsActive || !_sources.TryGetValue(NativePlaybackSourceRole.ProgressStartMoveNext, out var member))
                {
                    registration = null;
                    unavailableReason = "The playback group has no active Start.MoveNext channel.";
                    return false;
                }
                return _hub!.TryBindDestinationInitializer(this, member.ConfiguredChannel, _targets.ProgressStartMoveNext,
                    api, rootedProgress, rootedExpectedResource, expectedAudioClip, rootedExpectedAsset,
                    () => VerifySourceOperationChannel(member),
                    out registration, out unavailableReason);
            }
        }
    }
}

internal sealed partial class PlaybackSourceGroupLease
{
    internal bool HasRetainedDestinationInitializer
    {
        get { VerifyOperationLease(); return _owner.HasRetainedDestinationInitializer; }
    }

    internal bool TryBindDestinationInitializer(NativeRuntime api, NativeRuntime.RootHandle rootedProgress,
        NativeRuntime.RootHandle rootedExpectedResource, NativeRuntime.RootHandle? expectedAudioClip,
        out NativePlaybackStockSourceHub.DestinationInitializerRegistration? registration,
        out string? unavailableReason, NativeRuntime.RootHandle? rootedExpectedAsset = null)
    {
        VerifyOperationLease();
        return _owner.TryBindDestinationInitializer(api, rootedProgress, rootedExpectedResource, expectedAudioClip, rootedExpectedAsset,
            out registration, out unavailableReason);
    }
}
