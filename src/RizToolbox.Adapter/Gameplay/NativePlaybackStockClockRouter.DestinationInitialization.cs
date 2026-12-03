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
        Func<bool>? stillBeforeProgressStart, Action<string> reportOutcome)
    {
        reason = "The destination has no available armed predecessor or initialization slot.";
        if (!CanRegisterDestinationInitialization(prior)) return null;
        var identity = progress.Target;
        if (identity == IntPtr.Zero || identity.ToInt64() == _binding.Progress || information == 0 || information == prior.Information)
            return null;
        var late = expected.IsAwaitingClip;
        if (late) expected.VerifyResourceCurrent();
        else expected.VerifyCurrent();
        if (stillBeforeProgressStart is not null && !stillBeforeProgressStart())
        {
            reason = "The same open destination and zero Progress.Start entries could no longer be proved immediately before registration.";
            return null;
        }
        if (!_group!.TryBindDestinationInitializer(_api, progress, expected.Resource, late ? null : expected.Clip,
            out var native, out reason, rootedExpectedAsset: late ? expected.Asset : null))
            return null;
        return _destinationInitialization = new(this, prior, _session!, identity, information, expected, native!, reportOutcome);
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
        private readonly Action<string> _reportOutcome;
        private GameEventState.PlaybackRunAssociation? _matched;
        private IDisposable? _runWithdrawal;
        private string? _failure;
        private bool _resourceBound, _lateClipBound, _retirementRequested, _reported, _released, _releaseUnknown;

        internal DestinationInitialization(NativePlaybackStockClockRouter owner, GameEventState.PlaybackRunAssociation prior,
            Session predecessor, IntPtr progress, long information, NativePlaybackDestinationClip expected,
            NativePlaybackStockSourceHub.DestinationInitializerRegistration native, Action<string> reportOutcome)
            => (_owner, _prior, _predecessor, _progress, _information, _expected, _native, _reportOutcome)
                = (owner, prior, predecessor, progress, information, expected, native, reportOutcome);

        internal bool TryAssociate(GameEventState.PlaybackRunAssociation run)
        {
            if (_retirementRequested || _matched is not null || !ReferenceEquals(_owner._destinationInitialization, this)
                || !ReferenceEquals(_owner._run, _prior) || !ReferenceEquals(_owner._session, _predecessor)
                || run.RunId == _prior.RunId || run.SessionId != _prior.SessionId || run.Information != _information) return false;
            run.VerifyHostCurrent();
            try { VerifyDestination(); }
            catch (Exception error) { _failure ??= error.Message; throw; }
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
            VerifyDestination();
        }

        private void VerifyDestination()
        {
            if (_native.IsLate && !_lateClipBound) _expected.VerifyResourceCurrent();
            else _expected.VerifyCurrent();
            _native.VerifyCurrent();
        }

        internal void VerifyCompletion(NativePlaybackStockSourceHub.InitializationInformation completed)
        {
            try
            {
                if (_native.IsLate && !_lateClipBound
                    || !MatchesCompletion(_resourceBound, _progress, _expected.Clip.Target, _native.Read(), completed))
                    throw new GameplayStateException(ErrorCode.TargetExpired, "The destination did not complete with both its independently rooted expected clip and its original state-zero resource receipt.");
            }
            catch (Exception error)
            {
                _failure ??= error.Message;
                throw;
            }
            ReportOutcome(completed: true);
        }

        internal string Describe()
            => $"mode={(_native.IsLate ? "late" : "early")}, state0ResourceBound={_resourceBound}, "
                + $"state1ClipBound={(_native.IsLate ? _lateClipBound.ToString() : "not-required")}, "
                + $"{_native.DescribeLastStatus()}, failure={_failure ?? _native.BindingFailure ?? "none"}";

        private void ReportOutcome(bool completed)
        {
            if (_reported) return;
            _reported = true;
            try { _reportOutcome($"initializerCompleted={completed}, run={_matched?.RunId}. {Describe()}"); }
            catch (Exception) { /* Diagnostics do not own initialization or its retirement. */ }
        }

        internal static bool MatchesCompletion(bool resourceBound, IntPtr progress, IntPtr expectedClip,
            NativePlaybackStockSourceHub.DestinationInitializerInformation native,
            NativePlaybackStockSourceHub.InitializationInformation completed)
            => completed.Receipt != 0 && MatchesReturnedStart(resourceBound, progress, expectedClip, native, completed);

        private static bool MatchesReturnedStart(bool resourceBound, IntPtr progress, IntPtr expectedClip,
            NativePlaybackStockSourceHub.DestinationInitializerInformation native,
            NativePlaybackStockSourceHub.InitializationInformation completed)
            => resourceBound && progress != IntPtr.Zero && expectedClip != IntPtr.Zero && native is { Phase: 4, Reason: 0 }
                && completed is { Phase: 4, YieldSequence: not 0, FinalSequence: not 0, ChildToken: not 0 }
                && native.OwnerEpoch == completed.OwnerEpoch && native.Ordinal != 0 && native.Ordinal == completed.Ordinal
                && native.Progress == unchecked((ulong)progress.ToInt64()) && native.Progress == completed.Progress
                && native.Enumerator != 0 && native.Enumerator == completed.Enumerator
                && native.Source != 0 && native.Source == completed.Source
                && native.Clip == unchecked((ulong)expectedClip.ToInt64()) && native.Clip == completed.Clip
                && native.ChildSequence != 0 && native.ChildSequence == completed.ChildSequence;

        internal bool MatchesExhaustedStart(GameEventState.PlaybackRunAssociation run,
            NativePlaybackStockSourceHub.InitializationInformation latest)
            => MatchesRun(run) && (!_native.IsLate || _lateClipBound)
                && latest is { Blocked: 1, Receipt: 0 }
                && MatchesReturnedStart(_resourceBound, _progress, _expected.Clip.Target, _native.Read(), latest);

        internal bool RouteBefore(NativePlaybackSourceObservation observation)
        {
            if (!_native.OwnsInitializerBefore(observation)) return false;
            try
            {
                if (_retirementRequested || observation.Role != NativePlaybackSourceRole.ProgressStartMoveNext) return true;
                if (!_resourceBound)
                {
                    if (_native.IsLate) _expected.VerifyResourceCurrent();
                    else _expected.VerifyCurrent();
                    _resourceBound = _native.TryBindResourceBefore(observation);
                    if (!_resourceBound) FailBinding(_native.BindingFailure ?? "The real state-zero resource bind was refused.");
                }
                else if (_native.NeedsLateClipBefore(observation))
                {
                    _lateClipBound = _native.TryBindLateClipBefore(observation, () =>
                    {
                        _expected.CapturePublishedClip();
                        if (_retirementRequested)
                            throw new GameplayStateException(ErrorCode.TargetExpired, "The destination withdrew while its clip was being captured.");
                        return _expected.Clip;
                    });
                    if (!_lateClipBound) FailBinding(_native.BindingFailure ?? "The real state-one clip bind was refused.");
                }
            }
            catch (Exception error) { FailBinding(error.Message); }
            finally { observation.DisposeOperation(); }
            return true;
        }

        private void FailBinding(string cause)
        {
            _failure ??= cause;
            RequestRetirement();
        }

        internal void CancelUnmatched() { if (_matched is null) RequestRetirement(); }
        internal void RequestRetirement() => _retirementRequested = true;

        internal bool TryRelease()
        {
            if (_released) return true;
            if (!_retirementRequested || _releaseUnknown) return false;
            ReportOutcome(completed: false);
            if (!_native.TryRetire()) return false;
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
