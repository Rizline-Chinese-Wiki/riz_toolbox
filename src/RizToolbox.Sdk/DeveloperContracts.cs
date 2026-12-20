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

/// <summary>A detached hierarchy row. No native handle, displayed text, input value or callback.
/// Component is a recognized UI role, not an exhaustive component inventory.</summary>
public sealed record DeveloperUiNode(string Name, string Component, bool Active, bool? Interactable, int ChildCount);

/// <summary>A bounded page in sibling order. Use Parent to read another page at this level.
/// The top level is the list of supported stock roots in Scene.</summary>
public sealed record DeveloperUiPage(string Scene, DeveloperUiNode Parent, int Offset, IReadOnlyList<DeveloperUiNode> Children);

public interface IDeveloperDiagnosticsService
{
    /// <summary>Returns the latest published host snapshot. Main thread only.
    /// The revision is shared by all readers and advances on status capture, not on each frame.</summary>
    OperationResult<DeveloperSnapshot> Read();
}
