namespace RizToolbox.Sdk;

public static class DeveloperCapabilityIds
{
    /// <summary>Only present in a valid Developer session. Never forces a new game probe.</summary>
    public const string Inspect = "riz.developer.inspect";
}

/// <summary>Detached rows for the Creator panel. No native objects or game handles.</summary>
public sealed record DeveloperModInfo(string Id, InstalledModState State, bool DesiredEnabled, int? Scopes,
    int? RetainedResources, int? ServiceViews, ErrorCode? Failure, string? Detail, bool? RestartRequired)
{
    /// <summary>The latest disk check saw only a changed reloadable entry DLL. This is a hint.
    /// RequestReloadAsync validates the package again before asking for confirmation.</summary>
    public bool EntryChanged { get; init; }
}
public sealed record DeveloperCapabilityInfo(string Id, Version Version, bool Available, long Generation,
    string? UnavailableReason);
public sealed record DeveloperModuleInfo(string Id, AdapterModuleState State, AdapterVerificationTier Verification,
    int ProbeAttempts, ErrorCode? Failure, string? Detail);
public sealed record DeveloperLifecycleInfo(long Revision, long SceneGeneration, GameLifecycleChangeKind Kind,
    RunLifecyclePhase Phase, LifecycleObservationSource Source, RunEndReason? EndReason);

/// <summary>Latest completed status capture. Missing observations stay null, and rows
/// omitted by the host's bounded copy budget are reflected in TruncatedValues.</summary>
public sealed record DeveloperSnapshot(long Revision, long HostTick, string? Scene, long? SceneGeneration,
    string? RunId, string? ChartId, RunLifecyclePhase? Phase, bool? Paused, bool? ControllerObserved,
    bool? InformationObserved, long TruncatedValues, IReadOnlyList<DeveloperModInfo> Mods,
    IReadOnlyList<DeveloperCapabilityInfo> Capabilities, IReadOnlyList<DeveloperModuleInfo> Modules,
    IReadOnlyList<DeveloperLifecycleInfo> Changes)
{
    /// <summary>Null when no be.789 observer set was requested at startup.</summary>
    public string? ObserverStatus { get; init; }
}

public interface IDeveloperDiagnosticsService
{
    /// <summary>Returns the latest published host snapshot. Main thread only.
    /// The revision is shared by all readers and advances on status capture, not on each frame.</summary>
    OperationResult<DeveloperSnapshot> Read();
}
