using System.Collections.Concurrent;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

internal sealed record SeekRendererInlineStartEvents(SeekRendererPlanBorrow PlanBorrow)
{
    internal SeekRendererChildOffsetCoverage? ChildOffsetCoverage { get; init; }
}

internal sealed partial class NativeSeekRendererBorrowWindow
{
    internal const string TriggerProbeArgument = "--riztoolbox-probe-renderer-triggers";
    internal sealed record StartEventRoots(NativeRuntime.RootHandle ChildEvent, NativeRuntime.RootHandle StartEvents,
        NativeRuntime.RootHandle EventTrigger) : IDisposable
    {
        public void Dispose()
        {
            try { StartEvents.Dispose(); }
            finally
            {
                try { ChildEvent.Dispose(); }
                finally { EventTrigger.Dispose(); }
            }
        }
    }
    internal delegate (ExactHookBroker.Binding Binding, ExactHookBroker.BoundaryProbeBinding Activity) BindStartEventsObservation(
        Func<NativeVoidFrame, IDisposable?> enter, Action<IDisposable, NativeVoidFrame> exit, Action<NativeVoidFrame, string> fault);

    private ConcurrentDictionary<IntPtr, StartEventOwner>? _rendererTriggerEvents;
    private ExactHookBroker.Binding? _startEventsBinding;
    private ExactHookBroker.BoundaryProbeBinding? _startEventsActivity;
    private Func<NativeRuntime.RootHandle, StartEventRoots?>? _resolveStartEvents;
    private Func<NativeRendererTriggerCallers>? _verifyStartEventsCallers;
    private NativeRendererTriggerCallers _startEventsCallers;
    private int _startEventsFault;
    internal string? StartEventsUnavailable { get; set; }

    internal static bool IsTriggerProbeRequested(IReadOnlyList<string>? processArguments = null)
        => (processArguments ?? Environment.GetCommandLineArgs()).Skip(1).Contains(TriggerProbeArgument, StringComparer.Ordinal)
            && IsAppearProbeRequested(processArguments) && IsExecuteProbeRequested(processArguments);

    internal void AttachStartEventsObservation(NativeRendererTriggerCallers callers, Func<NativeRendererTriggerCallers> verifyCallers,
        Func<NativeRuntime.RootHandle, StartEventRoots?> resolve, BindStartEventsObservation bind)
    {
        _main.VerifyAccess(); Run.VerifyHostCurrent();
        if (!AppearKnown || _appearBinding is null || _startEventsBinding is not null || callers.ChildInvoke == IntPtr.Zero
            || callers.StartEventsInline == IntPtr.Zero || callers.ChildInvoke == callers.StartEventsInline)
            throw new UnsupportedSignatureException("Renderer StartEvents requires its exact early Appear observer and distinct native callers.");
        _startEventsCallers = callers;
        _verifyStartEventsCallers = verifyCallers;
        _resolveStartEvents = resolve;
        _rendererTriggerEvents = new();
        (_startEventsBinding, _startEventsActivity) = bind(EnterStartEvents,
            (context, frame) => ExitStartEvents((StartEventsScope)context, frame), FaultStartEvents);
        if (Closed) DisposeStartEventsObservation();
    }

    private bool StartEventsKnown => AppearKnown && Volatile.Read(ref _startEventsFault) == 0 && _startEventsBinding is not null;

    private void ArmStartEvents(Borrow lease)
    {
        if (!StartEventsKnown) return;
        StartEventRoots? roots = null;
        try
        {
            roots = _resolveStartEvents!(lease.Root);
            if (roots is null || !StartEventsKnown || lease.PlanOwner is not { } plan || plan.Ordinal != lease.Open) return;
            var owner = new StartEventOwner(lease, plan, roots);
            if (owner.Outer == owner.Inner || !_rendererTriggerEvents!.TryAdd(owner.Outer, owner))
            {
                Volatile.Write(ref _startEventsFault, 1);
                return;
            }
            if (!_rendererTriggerEvents.TryAdd(owner.Inner, owner))
            {
                _rendererTriggerEvents.TryRemove(owner.Outer, out _);
                Volatile.Write(ref _startEventsFault, 1);
                return;
            }
            lease.StartEvents = owner;
            roots = null;
        }
        catch { Volatile.Write(ref _startEventsFault, 1); }
        finally { roots?.Dispose(); }
    }

    private void ReleaseStartEvents(Borrow lease)
    {
        if (lease.StartEvents is not { } owner) return;
        lease.StartEvents = null;
        _rendererTriggerEvents!.TryRemove(owner.Outer, out _);
        _rendererTriggerEvents.TryRemove(owner.Inner, out _);
        owner.Roots.Dispose();
    }

    private StartEventsScope? EnterStartEvents(NativeVoidFrame frame)
    {
        if (!StartEventsKnown || !_rendererTriggerEvents!.TryGetValue(frame.Self, out var owner) || owner.Invalid) return null;
        if (owner.Lease.Open != owner.Plan.Ordinal || !owner.Plan.Appearance.Exited)
        {
            owner.Invalid = true;
            return null;
        }

        if (frame.Self == owner.Outer && frame.Caller == _startEventsCallers.ChildInvoke && !owner.Entered)
        {
            owner.Entered = true;
            if (VerifyStartEventsGraph(owner))
                return owner.OuterScope = new StartEventsScope(new StartEventsFrame(owner, IsOuter: true));
        }
        else if (frame.Self == owner.Inner && frame.Caller == _startEventsCallers.StartEventsInline
            && !owner.InnerEntered && owner.OuterScope is { } outer && _startEventsBinding!
                .IsImmediateNativeVoidParentDuringCapture(outer, owner.Outer))
        {
            owner.InnerEntered = true;
            return new StartEventsScope(new StartEventsFrame(owner, IsOuter: false));
        }
        owner.Invalid = true;
        return null;
    }

    private void ExitStartEvents(StartEventsScope scope, NativeVoidFrame _)
    {
        var owner = scope.Frame.Owner;
        if (!StartEventsKnown || owner.Invalid || owner.Lease.Open != owner.Plan.Ordinal
            || !ReferenceEquals(owner.Lease.PlanOwner, owner.Plan)) return;
        scope.Returned = true;
        if (scope.Frame.IsOuter) owner.Completed = owner.InnerReturned;
        else owner.InnerReturned = true;
    }

    private void FaultStartEvents(NativeVoidFrame frame, string _)
    {
        if (_rendererTriggerEvents?.ContainsKey(frame.Self) == true)
            Volatile.Write(ref _startEventsFault, 1);
    }

    private SeekRendererInlineStartEvents? ReadStartEvents(Borrow lease, SeekRendererPlanBorrow? plan)
    {
        if (!StartEventsKnown || plan is null || lease.StartEvents is not { Completed: true, Invalid: false } owner
            || lease.Returned != owner.Plan.Ordinal || plan.Ordinal != owner.Plan.Ordinal
            || _startEventsActivity?.ReadActivity() is not { Known: true, InFlight: 0 }) return null;
        try
        {
            if (_verifyStartEventsCallers!() != _startEventsCallers || !VerifyStartEventsGraph(owner)) return null;
            var offsetCoverage = ReadChildOffsetCoverage(lease, plan);
            return StartEventsKnown && !owner.Invalid && lease.Returned == plan.Ordinal && ReferenceEquals(lease.StartEvents, owner)
                && _startEventsActivity.ReadActivity() is { Known: true, InFlight: 0 }
                ? new(plan) { ChildOffsetCoverage = offsetCoverage } : null;
        }
        catch { return null; }
    }

    private bool VerifyStartEventsGraph(StartEventOwner owner)
    {
        ++_rootReads;
        try
        {
            using var current = _resolveStartEvents!(owner.Lease.Root);
            return StartEventsKnown && current is not null && owner.Roots.ChildEvent.Target == owner.Outer
                && owner.Roots.StartEvents.Target == owner.Inner
                && owner.Roots.EventTrigger.Target == owner.Trigger && current.EventTrigger.Target == owner.Trigger
                && current.ChildEvent.Target == owner.Outer && current.StartEvents.Target == owner.Inner;
        }
        finally { --_rootReads; if (Closed) Pump(); }
    }

    private void DisposeStartEventsObservation()
    {
        try { _childOffsetObserver?.Dispose(); }
        finally
        {
            try { _startEventsActivity?.Dispose(); }
            finally { _startEventsBinding?.Dispose(); }
        }
    }

    private sealed class StartEventOwner
    {
        internal StartEventOwner(Borrow lease, PlanOwner plan, StartEventRoots roots)
            => (Lease, Plan, Roots, Outer, Inner, Trigger) =
                (lease, plan, roots, roots.ChildEvent.Target, roots.StartEvents.Target, roots.EventTrigger.Target);
        internal Borrow Lease { get; }
        internal PlanOwner Plan { get; }
        internal StartEventRoots Roots { get; }
        internal IntPtr Outer { get; }
        internal IntPtr Inner { get; }
        internal IntPtr Trigger { get; }
        internal bool Entered, InnerEntered, InnerReturned, Completed, Invalid;
        internal StartEventsScope? OuterScope;
    }

    private sealed record StartEventsFrame(StartEventOwner Owner, bool IsOuter);

    private sealed class StartEventsScope : IDisposable
    {
        internal StartEventsScope(StartEventsFrame frame) => Frame = frame;
        internal StartEventsFrame Frame { get; }
        internal bool Returned { get; set; }
        public void Dispose()
        {
            if (Frame.IsOuter) Frame.Owner.OuterScope = null;
            if (!Returned) Frame.Owner.Invalid = true;
        }
    }
}
