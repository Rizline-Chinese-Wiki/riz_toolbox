using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.Gameplay;

internal sealed record SeekRendererReturnOccurrence(long CompletedCalls);

// Watches one rooted child/pool selected by a failed Seek. The completed
// calls are observations of subsequent originals, without a GetItem epoch.
internal sealed class NativeSeekRendererReturnObservation : IDisposable
{
    private readonly IMainThreadDispatcher _main;
    private readonly VerifiedHookTarget _target;
    private readonly NativeRuntime _api;
    private readonly NativeExactReadField _parentPool;
    private readonly NativeRuntime.RootHandle _childRoot, _poolRoot;
    private readonly IntPtr _child, _pool;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly ReturnContext _context;
    private ExactHookBroker.Binding? _binding;
    private ExactHookBroker.BoundaryProbeBinding? _probe;
    private IDisposable? _withdrawal;
    private long _completed;
    private bool _inside, _originalReturned, _released;
    private int _unknown, _closed, _readingRoots;

    internal NativeSeekRendererReturnObservation(ExactHookBroker broker, IMainThreadDispatcher main, NativeRuntime api,
        VerifiedHookTarget target, IntPtr child, IntPtr pool, IntPtr poolClass, GameEventState.PlaybackRunAssociation run)
    {
        (_main, _api, _target, _child, _pool, Run) = (main, api, target, child, pool, run);
        _context = new(this);
        _parentPool = api.InspectExactDeclaredReadField(target.DeclaringClass, "parentPool", "InLevel.EasyPool", false, 0x28);
        if (_parentPool.FieldClass != poolClass)
            throw new UnsupportedSignatureException("The observed child does not declare the exact stock parent pool.");
        _childRoot = api.RetainExactObject(child, target.DeclaringClass);
        try { _poolRoot = api.RetainExactObject(pool, poolClass); }
        catch { _childRoot.Dispose(); throw; }
        try
        {
            Run.VerifyHostCurrent();
            VerifyParentPool();
            _binding = broker.BindEarlyRetainedObservation(target, Matches, Capture, context => context.OriginalReturned());
            _probe = broker.BindBoundaryProbe(target, Enter, Exit);
            _withdrawal = run.OnHostWithdrawn(_ => Dispose());
        }
        catch { Dispose(); throw; }
    }

    internal GameEventState.PlaybackRunAssociation Run { get; }
    internal bool Closed => Volatile.Read(ref _closed) != 0;
    internal bool Released => _released;
    internal bool Names(IntPtr child, IntPtr pool) => child == _child && pool == _pool;
    private bool Matches(IntPtr self) => self == _child && !Closed && Volatile.Read(ref _unknown) == 0 && _inside;

    // The physical probes can run on arbitrary threads. Keep them scalar-only.
    private void Enter(IntPtr self, byte _, IntPtr method)
    {
        if (self != _child || Closed) return;
        if (Environment.CurrentManagedThreadId != _thread || _inside
            || method != IntPtr.Zero && method != _target.MethodInfo)
        {
            Interlocked.Exchange(ref _unknown, 1);
            return;
        }
        _inside = true;
        _originalReturned = false;
    }

    private void Exit(IntPtr self, byte _, IntPtr method, bool returned)
    {
        if (self != _child || Environment.CurrentManagedThreadId != _thread || !_inside) return;
        _inside = false;
        if (Closed || Volatile.Read(ref _unknown) != 0) return;
        if (!returned || !_originalReturned || _completed == long.MaxValue)
            Interlocked.Exchange(ref _unknown, 1);
        else
            ++_completed;
    }

    private ReturnContext Capture(IntPtr _)
    {
        try { Run.VerifyHostCurrent(); VerifyParentPool(); }
        catch { Interlocked.Exchange(ref _unknown, 1); throw; }
        return _context;
    }

    private void VerifyParentPool()
    {
        if (_readingRoots != 0)
            throw new InvalidOperationException("Renderer return parent-pool observation cannot reenter.");
        ++_readingRoots;
        try
        {
            var expected = _poolRoot.Target;
            if (_childRoot.Target != _child || expected != _pool)
                throw new UnsupportedSignatureException("The renderer observation lost an exact retained root.");
            _api.PublishExactReferenceField(_childRoot, _parentPool, actual =>
            {
                if (actual != expected)
                    throw new UnsupportedSignatureException("The observed child left the exact retained parent pool.");
            });
            if (Closed)
                throw new UnsupportedSignatureException("The renderer return observation was withdrawn during capture.");
        }
        finally { --_readingRoots; if (Closed) Pump(); }
    }

    internal SeekRendererReturnOccurrence? Read()
    {
        _main.VerifyAccess();
        if (Closed || Volatile.Read(ref _unknown) != 0
            || _probe?.ReadActivity() is not { Known: true, InFlight: 0 }) return null;
        Run.VerifyHostCurrent();
        VerifyParentPool();
        return Closed || Volatile.Read(ref _unknown) != 0 ? null : new(_completed);
    }

    public void Dispose()
    {
        _main.VerifyAccess();
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        try { _probe?.Dispose(); }
        finally
        {
            try { _binding?.Dispose(); }
            finally { try { _withdrawal?.Dispose(); } finally { Pump(); } }
        }
    }

    internal void Pump()
    {
        _main.VerifyAccess();
        if (_released || !Closed || _readingRoots != 0) return;
        _released = true;
        try { _poolRoot.Dispose(); }
        finally { _childRoot.Dispose(); }
    }

    private sealed class ReturnContext : IDisposable
    {
        private readonly NativeSeekRendererReturnObservation _owner;
        internal ReturnContext(NativeSeekRendererReturnObservation owner) => _owner = owner;

        internal void OriginalReturned()
        {
            if (_owner.Closed || Volatile.Read(ref _owner._unknown) != 0) return;
            try
            {
                _owner.Run.VerifyHostCurrent();
                _owner.VerifyParentPool();
                _owner._originalReturned = true;
            }
            catch { Interlocked.Exchange(ref _owner._unknown, 1); throw; }
        }
        public void Dispose() { }
    }
}
