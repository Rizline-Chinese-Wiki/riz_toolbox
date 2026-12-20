using RizToolbox.Adapter.Gameplay;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.AudioContent;

/// <summary>Correlates one retained LOCAL launch with playback observed by the shared lifecycle.</summary>
internal sealed class LocalRunModification
{
    internal const string Source = AudioContentCapabilityIds.LocalCatalog;

    private readonly GameEventState _lifecycle;
    private readonly RunEffectRecorder _recorder;
    private readonly LocalRunLaunchCommitState _launch;
    private readonly string? _priorRunId;
    private IDisposable? _effect;
    private GameplayObservationBoundary _observed;

    internal LocalRunModification(GameEventState lifecycle, RunEffectRecorder recorder, LocalRunLaunchCommitState launch)
        => (_lifecycle, _recorder, _launch, _priorRunId) = (lifecycle, recorder, launch, lifecycle.RunId);

    internal void Observe()
    {
        if (_effect is not null || !_launch.IsCommittedReady) return;
        var observed = _lifecycle.GameplayObservationBoundary();
        if (!observed.CurrentRun || observed.RunId == _priorRunId) return;

        var graph = _launch.Read();
        if (graph.Phase != LocalRunLaunchCommitPhase.CommittedReady || graph.EarlyTerminal
            || graph.Controller == 0 || graph.Information == 0
            || graph.Controller != observed.Controller || graph.Information != observed.Information) return;

        var session = _launch.Registry.Read(_launch.Session);
        if (session.Phase != LocalRunSessionPhase.Committed || session.ReturnRequested || session.ProtectionRetired
            || session.ResultCallClaimed || session.CleanupAttempted || session.Identity != graph.Identity
            || session.ControllerIdentity != graph.Controller || session.MetadataIdentity != _launch.MetadataIdentity) return;

        var identity = session.Identity;
        _effect = _recorder.BeginObservedRun(new(identity.Song.Namespace, Source, "apply-local-chart", identity.Song.Id,
            RunModificationCategory.LocalContent, RunModificationOutcome.Applied,
            FormattableString.Invariant($"Catalog song {identity.Song.Id} revision {identity.SongRevision}, chart {identity.ChartId}. LOCAL playback uses this content and the host-owned result path."),
            observed.RunId, observed.SessionId, observed.Revision));
        _observed = observed;
        _lifecycle.ObservedLocalRun = this;
    }

    internal bool MatchesActiveController(long controller, long information)
    {
        if (_effect is null || !ReferenceEquals(_lifecycle.ObservedLocalRun, this) || !_launch.CanObserveLiveSong
            || controller != _observed.Controller || information != _observed.Information) return false;
        var current = _lifecycle.GameplayObservationBoundary();
        if (!current.CurrentRun || current.Controller != controller || current.Information != information
            || current.SceneGeneration != _observed.SceneGeneration || current.RunId != _observed.RunId) return false;
        var session = _launch.Registry.Read(_launch.Session);
        return session is { Phase: LocalRunSessionPhase.Committed, ResultCallClaimed: false, ProviderWithdrawn: false,
                ReturnRequested: false, ProtectionRetired: false, CleanupAttempted: false }
            && session.ControllerIdentity == controller && session.MetadataIdentity == _launch.MetadataIdentity
            && session.Identity == _launch.Identity && _launch.CanObserveLiveSong;
    }

    private GameplayLocalAttempt? _attempt;

    internal GameplayLocalAttempt? ReadAttempt(long controller, long information)
    {
        if (!MatchesActiveController(controller, information)) return null;
        var source = _launch.Identity;
        return _attempt ??= new(_observed.SessionId!, _observed.RunId!, _observed.SceneGeneration,
            source.SessionId, source.RunGeneration, source.Song, source.SongRevision, source.ChartId);
    }

    private bool _confirmedBack;

    internal void ObserveConfirmedBack(ObservedRunCancellationToken token)
    {
        if (_effect is null || !ReferenceEquals(_lifecycle.ObservedLocalRun, this)
            || token.SessionId != _observed.SessionId || token.RunId != _observed.RunId
            || token.SceneGeneration != _observed.SceneGeneration || token.Information != _observed.Information
            || token.Revision < _observed.Revision || _lifecycle.Revision != token.Revision + 1
            || _lifecycle.Phase != RunLifecyclePhase.Finished) return;
        _confirmedBack = true;
    }

    internal bool HasConfirmedBack(LocalRunSessionRegistry.SessionHandle session)
    {
        if (!_confirmedBack || _effect is null || !ReferenceEquals(_lifecycle.ObservedLocalRun, this)
            || !ReferenceEquals(_launch.Session, session) || !_launch.IsCommittedReady
            || _lifecycle.SceneGeneration != _observed.SceneGeneration || _lifecycle.RunId != _observed.RunId
            || _lifecycle.Phase != RunLifecyclePhase.Finished) return false;
        var graph = _launch.Read();
        return !graph.EarlyTerminal && graph.Controller == _observed.Controller && graph.Information == _observed.Information;
    }

    internal void ObservePausedStop()
    {
        if (_effect is null || !ReferenceEquals(_lifecycle.ObservedLocalRun, this)) return;
        var graph = _launch.Read();
        if (!_lifecycle.MatchesCurrentGameplayRun(graph.Information, graph.Controller, _observed.RunId!, _observed.SceneGeneration)) return;
        var token = _lifecycle.CaptureCancellationToken(graph.Information);
        if (token is null || token.SessionId != _observed.SessionId || token.RunId != _observed.RunId
            || token.SceneGeneration != _observed.SceneGeneration) return;
        _lifecycle.AbortFromVerifiedCallback(token,
            "LOCAL pause Retry stopped the retained controller and deactivated its original LevelInformation.");
    }

    // The coordinator calls this after all of its native return owners retire.
    internal void ReleaseAfterReturn()
    {
        if (_effect is not { } effect) return;
        var session = _launch.Registry.Read(_launch.Session);
        if (session.Identity != _launch.Identity || session.Phase != LocalRunSessionPhase.Closed || !session.ReturnRequested
            || !session.ProtectionRetired || !session.CleanupAttempted || session.OutstandingOwnershipRecords != 0
            || string.IsNullOrWhiteSpace(session.ConsumerEndEvidence)) return;
        _effect = null;
        if (ReferenceEquals(_lifecycle.ObservedLocalRun, this)) _lifecycle.ObservedLocalRun = null;
        effect.Dispose();
    }
}
