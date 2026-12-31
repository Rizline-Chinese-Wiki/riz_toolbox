using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

// Coverage begins before the first observed borrow in this run window.
// A prior unobserved window still owns its own coroutine responsibility.
internal sealed record SeekRendererChildOffsetCoverage(SeekRendererPlanBorrow PlanBorrow, long Child, long RunEpoch,
    ulong StartCallsAtAttachment, ulong StartCallsAtRead);

internal sealed partial class NativeSeekRendererBorrowWindow
{
    private ExactHookBroker.Binding? _childOffsetSource, _childOffsetObserver;
    private Action? _verifyChildOffsetSource;
    private HashSet<IntPtr>? _childOffsetAttempts;
    private int _childOffsetFault;
    private ulong _childOffsetStartCalls;
    internal bool ChildOffsetObservationUnavailable { get; set; }

    internal void AttachChildOffsetObservation(ExactHookBroker.Binding ownedStart, Action verifySource)
    {
        _main.VerifyAccess();
        Run.VerifyHostCurrent();
        if (!CanStartChildOffsetCoverage() || _childOffsetAttempts is not null || _startEventsCallers.ChildOffsetDispatch == IntPtr.Zero)
            throw new UnsupportedSignatureException("Renderer offset coverage must start before the first actual renderer borrow.");
        verifySource();
        if (!CanStartChildOffsetCoverage() || ownedStart.ReadDrainedCoroutineStartCoverage() is not { } baseline)
            throw new UnsupportedSignatureException("Renderer offset coverage requires the already-owned, idle coroutine channel.");

        var attempts = new HashSet<IntPtr>();
        _childOffsetAttempts = attempts;
        var observer = ownedStart.ObserveOwnedCoroutineStart(CaptureChildOffsetAttempt, FaultChildOffset);
        try
        {
            verifySource();
            if (!CanStartChildOffsetCoverage() || Volatile.Read(ref _childOffsetFault) != 0
                || observer.ReadDrainedCoroutineStartCoverage() != baseline)
                throw new UnsupportedSignatureException("Renderer offset coverage crossed a borrow or lost its coroutine channel during attachment.");
            _childOffsetSource = ownedStart;
            _childOffsetObserver = observer;
            _verifyChildOffsetSource = verifySource;
            _childOffsetStartCalls = baseline;
        }
        catch
        {
            observer.Dispose();
            throw;
        }
    }

    private bool CanStartChildOffsetCoverage()
        => StartEventsKnown && Drained && _ordinal == 0 && _borrowing == IntPtr.Zero;

    private void CaptureChildOffsetAttempt(NativeCoroutineFrame frame)
    {
        if (Closed || frame.Caller != _startEventsCallers.ChildOffsetDispatch
            || Volatile.Read(ref _childOffsetFault) != 0 || _childOffsetAttempts is not { } attempts) return;
        // Even an attempt that fails to return normally disqualifies this child.
        // Record exact caller receivers before GetItem publishes them too.
        if (attempts.Count == _capacity && !attempts.Contains(frame.Self))
            Volatile.Write(ref _childOffsetFault, 1);
        else attempts.Add(frame.Self);
    }

    private void FaultChildOffset(NativeCoroutineFrame frame, string _)
    {
        if (frame.Caller == _startEventsCallers.ChildOffsetDispatch)
            Volatile.Write(ref _childOffsetFault, 1);
    }

    private SeekRendererChildOffsetCoverage? ReadChildOffsetCoverage(Borrow lease, SeekRendererPlanBorrow plan)
    {
        if (!ChildOffsetCoverageCurrent(lease, plan)) return null;
        try
        {
            _verifyChildOffsetSource!();
            Run.VerifyHostCurrent();
            return ChildOffsetCoverageCurrent(lease, plan) && _childOffsetObserver!.ReadDrainedCoroutineStartCoverage() is { } current
                && current >= _childOffsetStartCalls && Volatile.Read(ref _childOffsetFault) == 0
                ? new(plan, lease.Child.ToInt64(), Run.Epoch, _childOffsetStartCalls, current) : null;
        }
        catch
        {
            Volatile.Write(ref _childOffsetFault, 1);
            return null;
        }
    }

    private bool ChildOffsetCoverageCurrent(Borrow lease, SeekRendererPlanBorrow plan)
        => StartEventsKnown && Volatile.Read(ref _childOffsetFault) == 0
            && lease.FirstBorrow == plan.Ordinal && lease.Returned == plan.Ordinal
            && lease.PlanOwner is { } owner && owner.Ordinal == plan.Ordinal
            && _childOffsetAttempts is { } attempts && !attempts.Contains(lease.Child)
            && _childOffsetSource is { IsDisposed: false }
            && _childOffsetObserver is { IsDisposed: false };
}
