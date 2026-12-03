using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.Gameplay;

internal sealed partial class NativePlaybackStockClockRouter
{
    private DestinationInitialization? _destinationInitialization;

    internal bool CanRegisterDestinationInitialization(GameEventState.PlaybackRunAssociation prior)
    {
        OpenOperation();
        return ReferenceEquals(_run, prior) && _session is { SupportsObservedSuccessors: true }
            && _destinationInitialization is null && !InitializationPending && _handoff is null && _resourceRetryCandidate is null
            && !_group!.HasRetainedDestinationInitializer;
    }

    internal DestinationInitialization? RegisterDestinationInitialization(GameEventState.PlaybackRunAssociation prior,
        NativeRuntime.RootHandle progress, long information, NativePlaybackDestinationClip expected, out string? reason,
        Func<bool>? stillBeforeProgressStart)
    {
        reason = "The destination has no available armed predecessor or initialization slot.";
        if (!CanRegisterDestinationInitialization(prior)) return null;
        var identity = progress.Target;
        if (identity == IntPtr.Zero || identity.ToInt64() == _binding.Progress || information == 0 || information == prior.Information)
            return null;
        expected.VerifyCurrent();
        if (stillBeforeProgressStart is not null && !stillBeforeProgressStart())
        {
            reason = "The same open destination and zero Progress.Start entries could no longer be proved immediately before registration.";
            return null;
        }
        if (!_group!.TryBindDestinationInitializer(_api, progress, expected.Resource, expected.Clip, out var native, out reason))
            return null;
        return _destinationInitialization = new(this, prior, _session!, identity, information, expected, native!);
    }

    private bool RouteDestinationInitializationBefore(NativePlaybackSourceObservation observation)
        => _destinationInitialization?.RouteBefore(observation) == true;

    internal void PumpDestinationInitialization()
    {
        VerifyRegisteredOwner();
        if (_destinationInitialization?.TryRelease() == true) _destinationInitialization = null;
    }

    internal sealed class DestinationInitialization
    {
        private readonly NativePlaybackStockClockRouter _owner;
        private readonly GameEventState.PlaybackRunAssociation _prior;
        private readonly Session _predecessor;
        private readonly IntPtr _progress;
        private readonly long _information;
        private readonly NativePlaybackDestinationClip _expected;
        private readonly NativePlaybackStockSourceHub.DestinationInitializerRegistration _native;
        private GameEventState.PlaybackRunAssociation? _matched;
        private IDisposable? _runWithdrawal;
        private bool _resourceBound, _retirementRequested, _released, _releaseUnknown;

        internal DestinationInitialization(NativePlaybackStockClockRouter owner, GameEventState.PlaybackRunAssociation prior,
            Session predecessor, IntPtr progress, long information, NativePlaybackDestinationClip expected,
            NativePlaybackStockSourceHub.DestinationInitializerRegistration native)
            => (_owner, _prior, _predecessor, _progress, _information, _expected, _native)
                = (owner, prior, predecessor, progress, information, expected, native);

        internal bool TryAssociate(GameEventState.PlaybackRunAssociation run)
        {
            if (_retirementRequested || _matched is not null || !ReferenceEquals(_owner._destinationInitialization, this)
                || !ReferenceEquals(_owner._run, _prior) || !ReferenceEquals(_owner._session, _predecessor)
                || run.RunId == _prior.RunId || run.SessionId != _prior.SessionId || run.Information != _information) return false;
            run.VerifyHostCurrent();
            _expected.VerifyCurrent(); _native.VerifyCurrent();
            run.VerifyHostCurrent();
            _runWithdrawal = run.OnHostWithdrawn(_ => RequestRetirement());
            _matched = run;
            return true;
        }

        internal bool MatchesRun(GameEventState.PlaybackRunAssociation run)
            => !_retirementRequested && ReferenceEquals(_owner._destinationInitialization, this) && ReferenceEquals(_matched, run);

        internal void VerifyHost(GameEventState.PlaybackRunAssociation run, long progress)
        {
            if (!MatchesRun(run) || progress != _progress.ToInt64())
                throw new GameplayStateException(ErrorCode.TargetExpired, "The completed native initializer does not belong to the exact matched destination.");
            _expected.VerifyCurrent(); _native.VerifyCurrent();
        }

        internal void VerifyCompletion(NativePlaybackStockSourceHub.InitializationInformation completed)
        {
            if (!MatchesCompletion(_resourceBound, _progress, _expected.Clip.Target, _native.Read(), completed))
                throw new GameplayStateException(ErrorCode.TargetExpired, "The destination did not complete with its independently rooted expected clip and a real state-zero resource receipt.");
        }

        internal static bool MatchesCompletion(bool resourceBound, IntPtr progress, IntPtr expectedClip,
            NativePlaybackStockSourceHub.DestinationInitializerInformation native,
            NativePlaybackStockSourceHub.InitializationInformation completed)
            => resourceBound && progress != IntPtr.Zero && expectedClip != IntPtr.Zero && native is { Phase: 4, Reason: 0 }
                && completed is { Phase: 4, Receipt: not 0, YieldSequence: not 0, FinalSequence: not 0, ChildToken: not 0 }
                && native.OwnerEpoch == completed.OwnerEpoch && native.Ordinal != 0 && native.Ordinal == completed.Ordinal
                && native.Progress == unchecked((ulong)progress.ToInt64()) && native.Progress == completed.Progress
                && native.Enumerator != 0 && native.Enumerator == completed.Enumerator
                && native.Source != 0 && native.Source == completed.Source
                && native.Clip == unchecked((ulong)expectedClip.ToInt64()) && native.Clip == completed.Clip
                && native.ChildSequence != 0 && native.ChildSequence == completed.ChildSequence;

        internal bool RouteBefore(NativePlaybackSourceObservation observation)
        {
            if (!_native.OwnsInitializerBefore(observation)) return false;
            try
            {
                if (!_retirementRequested && !_resourceBound && observation.Role == NativePlaybackSourceRole.ProgressStartMoveNext)
                {
                    _expected.VerifyCurrent();
                    _resourceBound = _native.TryBindResourceBefore(observation);
                    if (!_resourceBound) RequestRetirement();
                }
            }
            catch { RequestRetirement(); }
            finally { observation.DisposeOperation(); }
            return true;
        }

        internal void CancelUnmatched() { if (_matched is null) RequestRetirement(); }
        internal void RequestRetirement() => _retirementRequested = true;

        internal bool TryRelease()
        {
            if (_released) return true;
            if (!_retirementRequested || _releaseUnknown || !_native.TryRetire()) return false;
            try
            {
                try { _runWithdrawal?.Dispose(); }
                finally { _expected.Dispose(); }
                _released = true;
                return true;
            }
            catch { _releaseUnknown = true; return false; }
        }
    }
}
