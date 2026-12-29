using RizToolbox.Runtime;

namespace RizToolbox.Adapter.AudioContent;

internal sealed partial class NativeLocalRunLaunchCoordinator
{
    private readonly object _completedCommandIssuer = new();
    internal bool CommandOutcomeUnknown { get { _main.VerifyAccess(); return _phase == NativeLocalRunLaunchPhase.Unknown; } }
    // Do not read the entire native graph after a failure. The commit state
    // preserves the first callback failure, including one on another thread.
    internal string? CommandFailure
    {
        get
        {
            _main.VerifyAccess();
            return _phase == NativeLocalRunLaunchPhase.Unknown
                ? _reservation?.State.Read().Failure ?? _failure
                : null;
        }
    }

    internal bool HasConfirmedBack(LocalRunSessionRegistry.SessionHandle session)
        => ReferenceEquals(_session, session) && _modification?.HasConfirmedBack(session) == true;

    internal NativeLocalMenuLedger RequireResultMenu(LocalRunSessionRegistry.SessionHandle session)
    {
        RequireCommandOwner(_host.Sessions, session);
        return _menu ?? throw new InvalidOperationException("The LOCAL result page requires its original menu ledger.");
    }

    internal IntPtr RequireResultClip(LocalRunSessionRegistry.SessionHandle session, LocalRunSessionSnapshot expected)
    {
        RequireCommandOwner(_host.Sessions, session);
        // Forced shutdown suppresses the action animation. The launch queue
        // is authoritative even when the page has no action to animate.
        if (_activeReturnQueued || _activeReturnBegun)
            throw new InvalidOperationException("The LOCAL launch already queued its return.");
        return (_bundle ?? throw new InvalidOperationException("The LOCAL launch released its bundle."))
            .RequireResultClip(session, expected);
    }

    // A programmatic request is authorised by the exact retained launch and cached result.
    internal NativeRuntime.RootHandle? QueueOwnedResultReturn(LocalRunSessionRegistry registry,
        LocalRunSessionRegistry.SessionHandle session, LocalRunCapturedResult result, bool retry)
    {
        RequireCommandOwner(registry, session);
        var current = registry.Read(session);
        if (current.Phase != LocalRunSessionPhase.ResultReady || current.ReturnRequested
            || current.Identity != result.Session || !ReferenceEquals(current.Result, result))
            throw new InvalidOperationException("Only this launch's exact current cached result may queue a host return.");
        return QueueReturn(retry, paused: false);
    }

    internal NativeRuntime.RootHandle? QueueOwnedBoundaryReturn(LocalRunSessionRegistry registry,
        LocalRunSessionRegistry.SessionHandle session, LocalBoundaryKind boundary, long receiver, bool retry)
    {
        RequireCommandOwner(registry, session);
        var current = registry.Read(session);
        if (boundary is not (LocalBoundaryKind.ControllerRetry or LocalBoundaryKind.ResultRetry or LocalBoundaryKind.ResultBack)
            || receiver == 0 || !ReferenceEquals(registry.FindProtectedSession(boundary, receiver), session)
            || (boundary == LocalBoundaryKind.ControllerRetry ? current.Phase != LocalRunSessionPhase.Committed
                : current.Phase != LocalRunSessionPhase.ResultReady))
            throw new InvalidOperationException("The queued command is not this actual protected controller/result boundary.");
        return QueueReturn(retry, boundary == LocalBoundaryKind.ControllerRetry);
    }

    private bool _retryQueued, _pausedStopQueued;
    private long _retryPrefabIdentity;
    private NativeRuntime.RootHandle? QueueReturn(bool retry, bool paused)
    {
        if (_activeReturnQueued || _activeReturnBegun)
            throw new InvalidOperationException("This run already has an owned return.");
        // Retain the prefab selected from the original loaded card before
        // retiring this attempt. There are no level cards in the retry scene.
        NativeRuntime.RootHandle? retained = null;
        if (retry)
        {
            var pointer = VerifiedRetryPrefab();
            _retryPrefabIdentity = pointer.ToInt64();
            retained = _api.Root(pointer);
        }
        _retryQueued = retry;
        _pausedStopQueued = paused;
        _activeReturnQueued = true;
        return retained;
    }

    private IntPtr VerifiedRetryPrefab()
    {
        var value = _prefabRoot?.Target ?? IntPtr.Zero;
        var unityObject = _api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "Object");
        var alive = _api.InspectDeclaredStaticMethod(unityObject, "op_Implicit",
            new[] { "UnityEngine.Object" }, "System.Boolean", _module);
        if (alive.Entry?.Rva != 0x1540AE0 || alive.GenericMethod || alive.InflatedMethod || (alive.Flags & 0x410) != 0x10)
            throw new UnsupportedSignatureException("LOCAL retry prefab liveness metadata changed.");
        if (value == IntPtr.Zero || _api.ObjectClass(value) != _api.Class("Assembly-CSharp.dll", "", "NormalModeInLevelController")
            || !_api.InvokeValueWithPublication<bool>(alive.MethodInfo, IntPtr.Zero, NativeRuntime.Arg.Ref(value)))
            throw new InvalidOperationException("The retained normal-mode controller prefab expired before retry.");
        return value;
    }

    private void RequireCommandOwner(LocalRunSessionRegistry registry, LocalRunSessionRegistry.SessionHandle session)
    {
        _main.VerifyAccess();
        var current = registry.Read(session);
        if (!ReferenceEquals(_host.Sessions, registry) || !ReferenceEquals(_session, session)
            || _reservation is null || current.Identity != _reservation.State.Identity || current.ControllerIdentity == 0
            || _phase == NativeLocalRunLaunchPhase.Unknown || _wholeLaunchRetired || current.CleanupAttempted
            || current.ProtectionRetired || current.Phase == LocalRunSessionPhase.CleanupUnknown || current.Failure is not null)
            throw new InvalidOperationException("The result command lost its exact live launch owner.");
        lock (Gate) if (!ProcessOwners.Contains(this))
            throw new InvalidOperationException("The result command has no retained actual launch coordinator.");
    }

    internal CompletedCommandReceipt? TryReadCompletedCommandReceipt(LocalRunSessionRegistry registry,
        LocalRunSessionRegistry.SessionHandle session)
    {
        _main.VerifyAccess();
        if (!ReferenceEquals(_host.Sessions, registry) || !ReferenceEquals(_session, session))
            throw new InvalidOperationException("A completed command receipt belongs to a different registry/session.");
        if (!_wholeLaunchRetired) return null;
        var receipt = new CompletedCommandReceipt(this, _completedCommandIssuer, session);
        receipt.ValidateFor(this, registry, session); return receipt;
    }

    internal sealed class CompletedCommandReceipt
    {
        private readonly NativeLocalRunLaunchCoordinator _owner;
        private readonly object _issuer;
        private readonly LocalRunSessionRegistry.SessionHandle _session;
        internal CompletedCommandReceipt(NativeLocalRunLaunchCoordinator owner, object issuer,
            LocalRunSessionRegistry.SessionHandle session) => (_owner, _issuer, _session) = (owner, issuer, session);
        internal NativeLocalRunReturnTransitionReceipt RetrySource(NativeRuntime.RootHandle retained)
        {
            ValidateFor(_owner, _owner._host.Sessions, _session);
            var receipt = _owner._activeReturnOperation!.CompletedReceipt;
            if (!_owner._retryQueued || !receipt.Retry || receipt.Session != _owner._reservation!.State.Identity
                || _owner._retryPrefabIdentity == 0 || retained.Target.ToInt64() != _owner._retryPrefabIdentity)
                throw new InvalidOperationException("Retry requires the exact prior prefab and observed temporary scene.");
            return receipt;
        }

        internal void ValidateFor(NativeLocalRunLaunchCoordinator owner, LocalRunSessionRegistry registry,
            LocalRunSessionRegistry.SessionHandle session)
        {
            owner._main.VerifyAccess();
            if (!ReferenceEquals(owner, _owner) || !ReferenceEquals(_issuer, owner._completedCommandIssuer)
                || !ReferenceEquals(_session, session) || !ReferenceEquals(owner._session, session)
                || !ReferenceEquals(owner._host.Sessions, registry) || owner._reservation is null
                || !owner._wholeLaunchRetired || owner.CommandOutcomeUnknown || !owner._factoryRootsReleased
                || !owner._activeTerminationReceiptConsumed || string.IsNullOrWhiteSpace(owner._activeFinalOwnerEvidence))
                throw new InvalidOperationException("Retry requires the actual completed all-owner launch receipt.");
            var current = registry.Read(session);
            if (current.Identity != owner._reservation.State.Identity || current.Phase != LocalRunSessionPhase.Closed
                || !current.ProtectionRetired || !current.CleanupAttempted || current.OutstandingOwnershipRecords != 0)
                throw new InvalidOperationException("The completed launch no longer matches the exact closed registry generation.");
            lock (Gate) if (ProcessOwners.Contains(owner))
                throw new InvalidOperationException("The old launch remains a process owner; a new launch cannot begin.");
        }
    }
}
