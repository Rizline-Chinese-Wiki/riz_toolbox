using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

internal sealed partial class NativeSeekRendererBorrowWindow
{
    internal sealed record CompletionOwner(IntPtr Tween, IntPtr Event, NativeRuntime.RootHandle TweenRoot,
        NativeRuntime.RootHandle EventRoot, IReadOnlyList<NativeRuntime.RootHandle> OtherTweens);
    internal delegate (ExactHookBroker.Binding Binding, ExactHookBroker.BoundaryProbeBinding Activity) BindCompletionObservation(
        Func<NativeVoidFrame, CompletionScope?> enter, Action<CompletionScope, NativeVoidFrame> exit, Action<NativeVoidFrame, string> fault);
    private ExactHookBroker.Binding? _completionBinding;
    private ExactHookBroker.BoundaryProbeBinding? _completionActivity;
    private (IntPtr Play, IntPtr Execute) _completionCallers;
    private Func<(IntPtr Play, IntPtr Execute)>? _verifyCompletionCallers;
    private Func<NativeRuntime.RootHandle, CompletionOwner?>? _resolveCompletion;
    private NativeExactReadField? _completionField, _completionEnabled;
    private CompletionScope? _completionScope;

    internal string? CompletionUnavailable { get; set; }

    internal void AttachCompletionObservation(NativeTweenSourceMetadata metadata, (IntPtr Play, IntPtr Execute) callers,
        Func<(IntPtr Play, IntPtr Execute)> verifyCallers, Func<NativeRuntime.RootHandle, CompletionOwner?> resolve,
        BindCompletionObservation bind)
    {
        _main.VerifyAccess(); Run.VerifyHostCurrent();
        if (!Known || _completionBinding is not null || callers.Play == IntPtr.Zero || callers.Execute == IntPtr.Zero || callers.Play == callers.Execute)
            throw new UnsupportedSignatureException("The early renderer completion requires two distinct verified original callers.");
        _completionCallers = callers;
        _verifyCompletionCallers = verifyCallers;
        _completionField = metadata.OnComplete;
        _completionEnabled = _api.InspectExactDeclaredReadField(metadata.TweenClass, "useOnComplete", "System.Boolean", false, 0x46);
        _resolveCompletion = resolve;
        (_completionBinding, _completionActivity) = bind(EnterCompletion, ExitCompletion, FaultCompletion);
        if (Closed) DisposeCompletionObservation();
    }

    internal sealed class CompletionScope : IDisposable
    {
        private readonly NativeSeekRendererBorrowWindow _owner;
        internal IntPtr Event { get; }
        internal IntPtr Caller { get; }
        internal object? Borrow { get; set; }
        internal long Ordinal { get; set; }
        internal bool Ambiguous { get; set; }
        internal bool ChildReturned { get; set; }
        internal IDisposable? Execution { get; set; }
        internal CompletionScope(NativeSeekRendererBorrowWindow owner, IntPtr callbackEvent, IntPtr caller)
            => (_owner, Event, Caller) = (owner, callbackEvent, caller);
        public void Dispose()
        {
            if (ReferenceEquals(_owner._completionScope, this)) _owner._completionScope = null;
            Execution?.Dispose();
        }
    }

    private CompletionScope? EnterCompletion(NativeVoidFrame frame)
    {
        if (!Known || _completionBinding is null || _completionScope is not null
            || (frame.Caller != _completionCallers.Play && frame.Caller != _completionCallers.Execute)) return null;
        return _completionScope = new(this, frame.Self, frame.Caller);
    }

    private bool IsCurrentCompletion(CompletionScope scope)
        => _completionBinding is { } binding
            && binding.TryGetCurrentNativeVoidContext<CompletionScope>(scope.Event, out var current, out _)
            && ReferenceEquals(current, scope);

    private void CaptureCompletionChild(Borrow lease)
    {
        var scope = _completionScope;
        if (!Known || Volatile.Read(ref _completionFault) != 0 || scope is null || lease.Open == 0
            || lease.CompletionOwnerRejected || !IsCurrentCompletion(scope)) return;
        if (scope.Borrow is not null) { scope.Ambiguous = true; return; }
        ++_rootReads;
        try
        {
            // Only an actual tracked child returning within the original Invoke
            // can demand the small sibling lookup. Reuse the independently held
            // result for this child throughout the run, even across reborrows.
            lease.CompletionOwner ??= _resolveCompletion!(lease.Root);
            if (lease.CompletionOwner is not { } owner)
            {
                lease.CompletionOwnerRejected = true;
                return;
            }
            if (owner.Event != scope.Event || !VerifyCompletionOwner(owner)) return;
            if (!Known || !IsCurrentCompletion(scope) || _returning != lease || lease.Open == 0) return;
            scope.Borrow = lease;
            scope.Ordinal = lease.Open;
            try { CaptureExecuteCompletion(scope, lease, owner); }
            catch { Volatile.Write(ref _executeFault, 1); }
        }
        catch { lease.CompletionOwnerRejected = true; }
        finally { --_rootReads; if (Closed) Pump(); }
    }

    private void ConfirmCompletionChildExit(Borrow lease)
    {
        if (_completionScope is { } scope && ReferenceEquals(scope.Borrow, lease) && lease.Returned == scope.Ordinal
            && IsCurrentCompletion(scope)) scope.ChildReturned = true;
    }

    private void ExitCompletion(CompletionScope scope, NativeVoidFrame frame)
    {
        if (!Known || scope.Ambiguous || !scope.ChildReturned || scope.Borrow is not Borrow lease
            || lease.CompletionOwner is not { } owner || lease.Returned != scope.Ordinal) return;
        if (VerifyCompletionOwner(owner) && Known)
        {
            lease.Completed = scope.Ordinal;
            ConfirmExecuteCompletion(scope);
        }
    }

    private void FaultCompletion(NativeVoidFrame frame, string _)
    {
        if (frame.Caller == _completionCallers.Play || frame.Caller == _completionCallers.Execute)
            Volatile.Write(ref _completionFault, 1);
    }
    private int _completionFault;

    private bool VerifyCompletionOwner(CompletionOwner owner)
    {
        ++_rootReads;
        try
        {
            if (!Known || owner.TweenRoot.Target != owner.Tween || owner.EventRoot.Target != owner.Event
                || !_api.ReadExactField<bool>(owner.TweenRoot, _completionEnabled!)) return false;
            var matches = false;
            _api.PublishExactReferenceField(owner.TweenRoot, _completionField!, pointer => matches = pointer == owner.Event);
            if (!matches) return false;
            foreach (var other in owner.OtherTweens)
            {
                if (_api.ReadExactField<bool>(other, _completionEnabled!)) return false;
                _api.PublishExactReferenceField(other, _completionField!, pointer => matches &= pointer != owner.Event);
                if (!matches) return false;
            }
            return Known;
        }
        catch { return false; }
        finally { --_rootReads; if (Closed) Pump(); }
    }

    private long? ReadCompletion(Borrow lease, IntPtr expectedTween, IntPtr expectedEvent)
    {
        if (Volatile.Read(ref _completionFault) != 0 || _completionScope is not null || lease.Completed != lease.Returned
            || lease.CompletionOwner is not { } owner || owner.Tween != expectedTween || owner.Event != expectedEvent
            || _completionActivity?.ReadActivity() is not { Known: true, InFlight: 0 }) return null;
        try
        {
            return _verifyCompletionCallers!() == _completionCallers && VerifyCompletionOwner(owner) && lease.Completed == lease.Returned
                && _completionActivity.ReadActivity() is { Known: true, InFlight: 0 } ? lease.Completed : null;
        }
        catch { return null; }
    }

    private void DisposeCompletionObservation()
    {
        try { _executeBinding?.Dispose(); }
        finally
        {
            try { _completionActivity?.Dispose(); }
            finally { _completionBinding?.Dispose(); }
        }
    }
}
