using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.Gameplay;

// A demand-scoped observation of the official pools. Only actual borrowed children
// are rooted. Borrow callbacks do not traverse the chart or discover Tween graphs.
internal sealed partial class NativeSeekRendererBorrowWindow : IDisposable
{
    private readonly NativeRuntime _api;
    private readonly IMainThreadDispatcher _main;
    private readonly VerifiedHookTarget _borrowTarget, _returnTarget;
    private readonly NativeExactReadField _parentPool;
    private readonly Dictionary<IntPtr, NativeRuntime.RootHandle> _pools = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, Borrow> _children = new();
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly int _capacity;
    private ExactHookBroker.RendererPoolBorrowBinding? _borrowBinding;
    private ExactHookBroker.Binding? _returnBinding;
    private ExactHookBroker.BoundaryProbeBinding? _returnProbe;
    private IDisposable? _withdrawal;
    private IntPtr _borrowing;
    private Borrow? _returning;
    private int _unknown, _closed, _rootReads;
    private long _ordinal;
    private bool _released;

    internal NativeSeekRendererBorrowWindow(NativeRuntime api, IMainThreadDispatcher main, ExactHookBroker broker,
        GameEventState.PlaybackRunAssociation run, VerifiedHookTarget borrow, VerifiedHookTarget returns, IReadOnlyList<IntPtr> pools,
        Func<ExactHookBroker.RendererPoolBorrowProbe, ExactHookBroker.RendererPoolBorrowBinding>? bindBorrow = null)
    {
        (_api, _main, Run, _borrowTarget, _returnTarget) = (api, main, run, borrow, returns);
        if (pools.Count is < 1 or > 2 || pools.Contains(IntPtr.Zero) || pools.Distinct().Count() != pools.Count
            || borrow.ReturnClass != returns.DeclaringClass)
            throw new UnsupportedSignatureException("Renderer borrow observation requires its exact bounded pools and child class.");
        _capacity = 40 * pools.Count;
        _parentPool = api.InspectExactDeclaredReadField(returns.DeclaringClass, "parentPool", "InLevel.EasyPool", false, 0x28);
        if (_parentPool.FieldClass != borrow.DeclaringClass)
            throw new UnsupportedSignatureException("Renderer borrow observation rejected foreign parent-pool metadata.");
        _pools.EnsureCapacity(pools.Count);
        try
        {
            foreach (var pool in pools) _pools.Add(pool, api.RetainExactObject(pool, borrow.DeclaringClass));
            _returnBinding = broker.BindEarlyRetainedObservation(returns,
                child => child == _returning?.Child && Known, CaptureReturn, CompleteReturn);
            _returnProbe = broker.BindBoundaryProbe(returns, EnterReturn, ExitReturn);
            var probe = new ExactHookBroker.RendererPoolBorrowProbe(EnterBorrow, ExitBorrow);
            _borrowBinding = bindBorrow is null ? broker.BindRendererPoolBorrow(borrow, probe) : bindBorrow(probe);
            Run.VerifyHostCurrent();
            _withdrawal = Run.OnHostWithdrawn(_ => Dispose());
        }
        catch { Dispose(); throw; }
    }

    internal GameEventState.PlaybackRunAssociation Run { get; }
    internal bool Closed => Volatile.Read(ref _closed) != 0;
    internal bool Released => _released;
    private bool OwnerThread => Environment.CurrentManagedThreadId == _thread;
    private bool Known => !Closed && Volatile.Read(ref _unknown) == 0;
    private void Fault() => Interlocked.Exchange(ref _unknown, 1);

    private void EnterBorrow(IntPtr pool, IntPtr method)
    {
        if (!Known || !_pools.ContainsKey(pool)) return;
        if (!OwnerThread || _borrowing != IntPtr.Zero || _returning is not null
            || method != IntPtr.Zero && method != _borrowTarget.MethodInfo) { Fault(); return; }
        _borrowing = pool;
        CaptureAppearBeforeBorrow();
    }
    private void ExitBorrow(IntPtr pool, IntPtr parent, IntPtr result, bool returned)
    {
        if (pool == IntPtr.Zero || !OwnerThread || _borrowing != pool)
        {
            if (returned && _children.ContainsKey(result)) Fault();
            return;
        }
        try
        {
            if (!Known) return;
            if (!returned) { Fault(); return; }
            if (result == IntPtr.Zero) return;
            ++_rootReads;
            try
            {
                Run.VerifyHostCurrent();
                if (!_children.TryGetValue(result, out var lease))
                {
                    if (_children.Count >= _capacity) { Fault(); return; }
                    var root = _api.RetainExactObject(result, _returnTarget.DeclaringClass);
                    lease = new Borrow(result, pool, root);
                    if (!_children.TryAdd(result, lease))
                    {
                        root.Dispose(); Fault(); return;
                    }
                }
                if (lease.Pool != pool || lease.Open != 0 || _ordinal == long.MaxValue) { Fault(); return; }
                VerifyPool(lease);
                if (Known)
                {
                    ReleaseExecute(lease);
                    if (lease.StartEvents is not null) ReleaseStartEvents(lease);
                    lease.ReleasePlanOwner();
                    lease.Returned = 0; lease.Completed = 0; lease.Open = ++_ordinal;
                    if (lease.FirstBorrow == 0 && _childOffsetObserver is not null) lease.FirstBorrow = lease.Open;
                    CaptureAppearBorrow(lease, parent);
                }
            }
            finally { --_rootReads; if (Closed) Pump(); }
        }
        catch { Fault(); }
        finally { _borrowing = IntPtr.Zero; }
    }

    // Raw probes can run off-thread. Only compare scalar address keys here.
    private void EnterReturn(IntPtr child, byte _, IntPtr method)
    {
        if (!Known || !_children.TryGetValue(child, out var lease)) return;
        if (!OwnerThread || _returning is not null || _borrowing != IntPtr.Zero
            || method != IntPtr.Zero && method != _returnTarget.MethodInfo) { Fault(); return; }
        _returning = lease;
        lease.NormalReturn = false;
    }
    private Borrow CaptureReturn(IntPtr _)
    {
        var lease = VerifyReturn();
        CaptureCompletionChild(lease);
        return lease;
    }
    private Borrow VerifyReturn()
    {
        var lease = _returning ?? throw new InvalidOperationException("Renderer return has no exact physical owner.");
        try { Run.VerifyHostCurrent(); VerifyPool(lease); return lease; }
        catch { Fault(); throw; }
    }
    private void CompleteReturn(Borrow lease)
    {
        if (Known && ReferenceEquals(VerifyReturn(), lease)) lease.NormalReturn = true;
    }
    private void ExitReturn(IntPtr child, byte _, IntPtr method, bool returned)
    {
        if (!OwnerThread || _returning is not { } lease || lease.Child != child) return;
        _returning = null;
        if (!Known) return;
        if (!returned || !lease.NormalReturn || lease.Calls == long.MaxValue) { Fault(); return; }
        ++lease.Calls;
        lease.Returned = lease.Open;  // A duplicate never reuses the previous ordinal.
        lease.Open = 0;
        ConfirmCompletionChildExit(lease);
    }
    private void VerifyPool(Borrow lease)
    {
        ++_rootReads;
        try
        {
            if (_pools[lease.Pool].Target != lease.Pool || lease.Root.Target != lease.Child)
                throw new UnsupportedSignatureException("Observed renderer borrow lost its independent pool or child root.");
            _api.PublishExactReferenceField(lease.Root, _parentPool, parent =>
            {
                if (parent != lease.Pool || !Known)
                    throw new UnsupportedSignatureException("Observed renderer child no longer belongs to its exact pool or run.");
            });
        }
        finally { --_rootReads; if (Closed) Pump(); }
    }
    private bool Drained => Known && _borrowBinding?.Drained == true
        && _returnProbe?.ReadActivity() is { Known: true, InFlight: 0 };

    internal SeekRendererReturnOccurrence? Read(IntPtr child, IntPtr pool, IntPtr expectedTween = default, IntPtr expectedEvent = default)
    {
        _main.VerifyAccess();
        if (!Drained || !_children.TryGetValue(child, out var lease) || lease.Pool != pool || lease.Returned == 0) return null;
        var ordinal = lease.Returned;
        Run.VerifyHostCurrent(); VerifyPool(lease);
        var completed = ReadCompletion(lease, expectedTween, expectedEvent);
        var plan = ReadPlanBorrow(lease);
        var execute = ReadExecute(lease, completed, plan);
        var startEvents = lease.StartEvents is not null ? ReadStartEvents(lease, plan) : null;
        return Drained && lease.Returned == ordinal ? new(lease.Calls, ordinal, completed, ObservedBeforeSeek: true)
        {
            PlanBorrow = plan, ExecuteReturn = execute, InlineStartEvents = startEvents
        } : null;
    }

    public void Dispose()
    {
        _main.VerifyAccess();
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        try { _borrowBinding?.Dispose(); }
        finally
        {
            try { DisposeStartEventsObservation(); }
            finally
            {
                try { DisposeCompletionObservation(); }
                finally
                {
                    try { DisposeAppearObservation(); }
                    finally
                    {
                        try { _returnProbe?.Dispose(); }
                        finally
                        {
                            try { _returnBinding?.Dispose(); }
                            finally { try { _withdrawal?.Dispose(); } finally { Pump(); } }
                        }
                    }
                }
            }
        }
    }
    internal void Pump()
    {
        _main.VerifyAccess();
        if (!Closed || _released || _rootReads != 0) return;
        _released = true;
        Exception? failure = null;
        var pendingExecute = _pendingExecution;
        _pendingExecution = null;
        try { pendingExecute?.Dispose(); } catch (Exception error) { failure ??= error; }
        foreach (var lease in _children.Values)
        {
            try { ReleaseExecute(lease); } catch (Exception error) { failure ??= error; }
            if (lease.StartEvents is not null)
                try { ReleaseStartEvents(lease); } catch (Exception error) { failure ??= error; }
            try { lease.ReleasePlanOwner(); } catch (Exception error) { failure ??= error; }
        }
        foreach (var root in _children.Values.SelectMany(value => value.CompletionOwner is { } owner
            ? owner.OtherTweens.Concat(new[] { owner.EventRoot, owner.TweenRoot, value.Root }) : new[] { value.Root }).Concat(_pools.Values))
            try { root.Dispose(); } catch (Exception error) { failure ??= error; }
        if (failure is not null) throw failure;
    }

    private sealed class Borrow : IDisposable
    {
        internal Borrow(IntPtr child, IntPtr pool, NativeRuntime.RootHandle root)
            => (Child, Pool, Root) = (child, pool, root);
        internal IntPtr Child { get; }
        internal IntPtr Pool { get; }
        internal NativeRuntime.RootHandle Root { get; }
        internal long Open, Returned, Calls, Completed, FirstBorrow;
        internal bool NormalReturn, CompletionOwnerRejected;
        internal CompletionOwner? CompletionOwner;
        internal PlanOwner? PlanOwner;
        internal ExecuteCompletion? Execution;
        internal StartEventOwner? StartEvents;
        internal void ReleasePlanOwner()
        {
            var prior = PlanOwner;
            PlanOwner = null;
            prior?.Appearance.ReleaseOwner();
        }
        public void Dispose() { }
    }
}
