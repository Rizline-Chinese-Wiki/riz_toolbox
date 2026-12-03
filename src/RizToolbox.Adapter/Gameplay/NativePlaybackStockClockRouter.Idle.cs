using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.Gameplay;

internal sealed partial class NativePlaybackStockClockRouter
{
    // Scheduling only. Arm and publication independently validate their
    // live paused receipt, native Clock gate and source authority.
    internal bool CanAdvanceFirstPausedClock(Session session, GameEventState.PlaybackRunAssociation run,
        PlaybackSourceGroupLease group)
    {
        VerifyRegisteredOwner();
        if (_thread != Environment.CurrentManagedThreadId)
            throw new GameplayStateException(ErrorCode.WrongThread, "Playback scheduling belongs to the route owner thread.");
        return !_disposed && _physicalFailure is null && _physicalFaults.IsEmpty && _transferFailure is null
            && ReferenceEquals(_group, group) && group.IsActive && ReferenceEquals(_run, run)
            && run.WithdrawalReason is null && ReferenceEquals(_session, session) && !session.IsWithdrawn
            && !InitializationPending && _handoff is null;
    }

    // No accepted validation is retained here. This only avoids requesting a
    // first Clock when no native completion has produced a paused candidate.
    internal bool WaitsForFirstReadback(GameEventState.PlaybackRunAssociation run)
    {
        VerifyRegisteredOwner();
        if (_thread != Environment.CurrentManagedThreadId)
            throw new GameplayStateException(ErrorCode.WrongThread, "Playback scheduling belongs to the route owner thread.");
        run.VerifyHostCurrent();
        if (!ReferenceEquals(run, _run) || _disposed || _physicalFailure is not null || !_physicalFaults.IsEmpty
            || _transferFailure is not null || _source is null || _sourceRoute is null || _group is not { IsActive: true }
            || _session is not null || _handoff is not null || InitializationPending || _destinationInitialization is not null
            || _resourceRetryCandidate is not null || _initializationRetryKind != InitializationRetryKind.None
            || _directPitchCalls.Count != 0)
            return false;

        // A completed handoff owns a new source. The old provider facade can
        // still exist, but the new Clock cannot be prepared until this source
        // receives its own Pause. The caller continues draining on every poll.
        if (_admitted is not null) return !_source.HasFirstPausedReadbackCandidate;

        if (_freshCapture is null || _freshAdoption is null || _freshHostEnded || _rateHost is not null
            || _initialHost is not null || _freshInitializer is not null || _freshInitializationRoots is not null
            || _formalSuccessor is not null || _retiredFreshAdoptions.Count != 0 || _retainedSources.Count != 0
            || _retainedInitializers.Count != 0 || _retainedObservedInitializers.Count != 0
            || _retainedInitializationAdmissions.Count != 0 || _unreleasedObservedGraphs.Count != 0)
            return false;
        _freshAdoption.VerifySourceRegistration(_source);
        return !_source.HasFirstPausedReadbackCandidate;
    }
}
