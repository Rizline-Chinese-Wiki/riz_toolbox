namespace RizToolbox.Sdk;

public static class HookCapabilityIds { public const string Observe = "riz.hooks.observe"; }
public enum HookPhase { Before, After }
public sealed record HookPoint<T>(string Id, Version Version);
public sealed record HookTargetDescriptor(string Id, Version Version, Type PayloadType, string Signature,
    string BuildFingerprint, string Evidence, bool NativeInstalled = false)
{
    /// <summary>Last failure attaching this target. A declared target is initially idle until subscribed.</summary>
    public OperationError? AttachError { get; init; }
}
public sealed record HookDiagnostics(string Id, long NativeCalls, long OriginalCalls, long BeforeDeliveries,
    long AfterDeliveries, long SuppressedReentries, long SuppressedWrongThread, int Subscribers);

/// <summary>Ordinary snapshots only. Arguments and original-call control cannot be changed by subscribers.</summary>
public interface IHookService
{
    IReadOnlyList<HookTargetDescriptor> GetTargets();
    IReadOnlyList<HookDiagnostics> GetDiagnostics();
    OperationResult<IDisposable> Subscribe<T>(HookPoint<T> point, HookPhase phase, Action<T> handler, int priority = 0);
    OperationResult RequestMutation(string targetId);
}

public sealed record JudgeHookObservation(long Invocation, int JudgeType, float DeltaTime);
/// <summary>Pairs the before and normal return of one call at one hook point.
/// A return does not prove that a retry, exit or skip was accepted.</summary>
public sealed record ControllerHookObservation(long Invocation);
public static class GameHookPoints
{
    public static HookPoint<JudgeHookObservation> Judge { get; } = new("game.normal.judge", new(1, 0));
    public static HookPoint<ControllerHookObservation> Pause { get; } = new("game.normal.pause", new(1, 0));
    public static HookPoint<ControllerHookObservation> Resume { get; } = new("game.normal.resume", new(1, 0));
    /// <summary>NormalModeInLevelController.Retry, distinct from the results screen retry.</summary>
    public static HookPoint<ControllerHookObservation> Retry { get; } = new("game.normal.retry", new(1, 0));
    /// <summary>PauseUIControl.Back, distinct from a confirmed return to song selection.</summary>
    public static HookPoint<ControllerHookObservation> Back { get; } = new("game.pause.back", new(1, 0));
    /// <summary>NormalModeInLevelController.Skip. The original method can decline this request.</summary>
    public static HookPoint<ControllerHookObservation> Skip { get; } = new("game.normal.skip", new(1, 0));
}
