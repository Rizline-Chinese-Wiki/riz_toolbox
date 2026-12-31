using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

internal sealed record SeekRendererExecuteReturnEvidence(SeekRendererPlanBorrow PlanBorrow, long Tween, long CompletionEvent,
    long Manager, ulong OperationSequence, long ExecuteCompletionCaller);

internal sealed partial class NativeSeekRendererBorrowWindow
{
    internal const string ExecuteProbeVariable = "RIZTOOLBOX_SEEK_RENDERER_EXECUTE_PROBE";
    internal const string ExecuteProbeArgument = "--riztoolbox-probe-renderer-execute";
    internal delegate ExactHookBroker.Binding BindExecuteObservation(Func<NativeOperationFrame, IDisposable?> enter,
        Action<IDisposable, NativeOperationFrame, NativeOperationExitFlags> exit, Action<NativeOperationFrame, string> fault);

    private ExactHookBroker.Binding? _executeBinding;
    private NativeExactReadField? _executeOver;
    private IntPtr _executeManagerClass;
    private readonly ExecuteObserver _executeObserver = new();
    private readonly Dictionary<IntPtr, Borrow> _returnedExecutions = new();
    private ExecuteCompletion? _pendingExecution;
    private int _executeFault;

    internal string? ExecuteUnavailable { get; set; }
    internal bool ExecutesObserved => ExecuteKnown && _executeBinding is not null;

    internal static bool IsExecuteProbeRequested(IReadOnlyList<string>? processArguments = null)
        => Environment.GetEnvironmentVariable(ExecuteProbeVariable) == "1"
            || (processArguments ?? Environment.GetCommandLineArgs()).Skip(1).Contains(ExecuteProbeArgument, StringComparer.Ordinal);

    internal bool AttachRequestedExecuteObservation(NativeTweenSourceMetadata metadata, BindExecuteObservation bind,
        IReadOnlyList<string>? processArguments = null)
    {
        _main.VerifyAccess();
        if (_appearBinding is null || _completionBinding is null || !IsExecuteProbeRequested(processArguments))
            return false;
        Run.VerifyHostCurrent();
        if (!Known || _executeBinding is not null || metadata.OnComplete != _completionField || metadata.ManagerClass == IntPtr.Zero)
            throw new UnsupportedSignatureException("Renderer Execute observation requires the exact live Appear and completion owner.");
        _executeOver = _api.InspectExactDeclaredReadField(metadata.TweenClass, "isOver", "System.Boolean", false, 0xd8);
        _executeManagerClass = metadata.ManagerClass;
        _executeBinding = bind(EnterExecute, ExitExecute, FaultExecute);
        if (Closed) _executeBinding.Dispose();
        return !Closed;
    }

    private bool ExecuteKnown => AppearKnown && Volatile.Read(ref _completionFault) == 0 && Volatile.Read(ref _executeFault) == 0;

    private IDisposable? EnterExecute(NativeOperationFrame frame)
    {
        if (!ExecuteKnown) return null;
        if (_returnedExecutions.TryGetValue(frame.Arg0, out var lease)) ReleaseExecute(lease);
        // Siblings are independently discovered only at their actual callback.
        // The broker retains physical frame identity without a per-call object here.
        return _executeObserver;
    }

    private void FaultExecute(NativeOperationFrame _, string __) => Volatile.Write(ref _executeFault, 1);

    private void CaptureExecuteCompletion(CompletionScope scope, Borrow lease, CompletionOwner owner)
    {
        if (!ExecuteKnown || scope.Caller != _completionCallers.Execute || lease.PlanOwner is not { } plan
            || plan.Ordinal != scope.Ordinal || !plan.Appearance.Exited
            || _executeBinding?.TryGetOutermostNativeOperation(_executeObserver, out var frame) != true
            || frame.Arg0 != owner.Tween) return;
        // The original callback precedes the proved isOver store at 0x3984c7.
        if (_api.ReadExactField<bool>(owner.TweenRoot, _executeOver!)) return;
        var manager = _api.RetainExactObject(frame.Self, _executeManagerClass);
        try
        {
            if (ExecuteKnown && !scope.Ambiguous && ReferenceEquals(lease.PlanOwner, plan)
                && IsCurrentCompletion(scope)
                && _executeBinding.TryGetOutermostNativeOperation(_executeObserver, out var current) && current.Sequence == frame.Sequence)
                scope.Execution = new ExecuteCompletion(lease, plan, owner, manager, frame, scope.Caller);
        }
        finally { if (scope.Execution is null) manager.Dispose(); }
    }

    private void ConfirmExecuteCompletion(CompletionScope scope)
    {
        if (!ExecuteKnown || scope.Execution is not ExecuteCompletion execution || execution.Lease.Completed != execution.Plan.Ordinal
            || _executeBinding?.TryGetOutermostNativeOperation(_executeObserver, out var frame) != true
            || frame.Sequence != execution.Frame.Sequence) return;
        if (_pendingExecution is not null)
        {
            Volatile.Write(ref _executeFault, 1);
            return;
        }
        _pendingExecution = execution;
        scope.Execution = null;
    }

    private void ExitExecute(IDisposable _, NativeOperationFrame frame, NativeOperationExitFlags flags)
    {
        if (_pendingExecution is not { } execution || frame.Sequence != execution.Frame.Sequence) return;
        _pendingExecution = null;
        var accepted = false;
        ++_rootReads;
        try
        {
            var lease = execution.Lease;
            if (!ExecuteKnown || flags != NativeOperationExitFlags.Returned || frame.Arg0 != execution.Owner.Tween
                || frame.Self != execution.Manager.Target || lease.Returned != execution.Plan.Ordinal
                || lease.Completed != lease.Returned || !ReferenceEquals(lease.PlanOwner, execution.Plan)
                || !_api.ReadExactField<bool>(execution.Owner.TweenRoot, _executeOver!) || !ExecuteKnown)
                return;
            if (!_returnedExecutions.TryAdd(frame.Arg0, lease))
            {
                Volatile.Write(ref _executeFault, 1);
                return;
            }
            lease.Execution = execution;
            accepted = true;
        }
        catch { Volatile.Write(ref _executeFault, 1); }
        finally
        {
            try { if (!accepted) execution.Dispose(); }
            finally { --_rootReads; if (Closed) Pump(); }
        }
    }

    private SeekRendererExecuteReturnEvidence? ReadExecute(Borrow lease, long? completion, SeekRendererPlanBorrow? plan)
    {
        if (!ExecuteKnown || plan is null || completion != plan.Ordinal || lease.Execution is not { } execution
            || execution.Plan.Ordinal != plan.Ordinal || !ReferenceEquals(lease.PlanOwner, execution.Plan)
            || _executeBinding?.ReadActivity() is not { Known: true, InFlight: 0 }) return null;
        ++_rootReads;
        try
        {
            if (!_api.ReadExactField<bool>(execution.Owner.TweenRoot, _executeOver!))
            {
                ReleaseExecute(lease);
                return null;
            }
            return ExecuteKnown && ReferenceEquals(lease.Execution, execution) && lease.Returned == plan.Ordinal
                && execution.Manager.Target == execution.Frame.Self && _executeBinding.ReadActivity() is { Known: true, InFlight: 0 }
                ? new(plan, execution.Owner.Tween.ToInt64(), execution.Owner.Event.ToInt64(), execution.Frame.Self.ToInt64(),
                    execution.Frame.Sequence, execution.Caller.ToInt64()) : null;
        }
        catch { Volatile.Write(ref _executeFault, 1); return null; }
        finally { --_rootReads; if (Closed) Pump(); }
    }

    internal bool PublishExecuteManager(IntPtr child, IntPtr pool, SeekRendererExecuteReturnEvidence expected,
        Action<IntPtr> publish)
    {
        using var root = RetainExecuteManager(child, pool, expected);
        if (root is null) return false;
        var manager = root.Target;
        if (manager.ToInt64() != expected.Manager) return false;
        // Publish the reference while this window still roots it. The caller
        // must adopt it in its own root ledger before reading native fields.
        publish(manager);
        return root.Target == manager
            && Read(child, pool, new(expected.Tween), new(expected.CompletionEvent))?.ExecuteReturn == expected;
    }

    private NativeRuntime.RootHandle? RetainExecuteManager(IntPtr child, IntPtr pool, SeekRendererExecuteReturnEvidence expected)
    {
        _main.VerifyAccess();
        if (Read(child, pool, new(expected.Tween), new(expected.CompletionEvent))?.ExecuteReturn != expected
            || !_children.TryGetValue(child, out var lease) || lease.Execution is not { } execution)
            return null;
        ++_rootReads;
        try
        {
            var root = _api.RetainExactObject(execution.Manager.Target, _executeManagerClass);
            var retained = false;
            try
            {
                retained = ExecuteKnown && root.Target.ToInt64() == expected.Manager && ReferenceEquals(lease.Execution, execution);
                return retained ? root : null;
            }
            finally { if (!retained) root.Dispose(); }
        }
        finally { --_rootReads; if (Closed) Pump(); }
    }

    private void ReleaseExecute(Borrow lease)
    {
        if (lease.Execution is not { } execution) return;
        lease.Execution = null;
        _returnedExecutions.Remove(execution.Owner.Tween);
        execution.Dispose();
    }

    private sealed class ExecuteObserver : IDisposable
    {
        public void Dispose() { }
    }

    private sealed record ExecuteCompletion(Borrow Lease, PlanOwner Plan, CompletionOwner Owner,
        NativeRuntime.RootHandle Manager, NativeOperationFrame Frame, IntPtr Caller) : IDisposable
    {
        public void Dispose() => Manager.Dispose();
    }
}
