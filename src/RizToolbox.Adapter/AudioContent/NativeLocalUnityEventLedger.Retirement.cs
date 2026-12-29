using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.AudioContent;

internal sealed partial class NativeLocalUnityEventLedger : INativeLocalObserverRetirementOwner
{
    private NativeLocalObserverRetirementTransaction? _activeObserverRetirement;
    private ListenerWriterSourceClosure? _returnedObservation;
    private NativeLocalActiveSourceClosureSeal? _returnedSources;

    // Stop only our read-only subscriptions. We cannot revoke arbitrary Unity
    // references, and do not claim that external listener writers have stopped.
    // The source, all event roots and session protection survive this operation.
    internal bool TryEndReturnedObservation(LocalRunLaunchCommitState launch, NativeLocalActiveSourceClosureSeal sources)
    {
        _main.VerifyAccess();
        ArgumentNullException.ThrowIfNull(launch);
        ArgumentNullException.ThrowIfNull(sources);
        if (!ReferenceEquals(launch, _launch) || !sources.Production || _backend is not NativeLocalUnityEventBackend backend
            || _activeObserverRetirement is not null || _returnedSources is not null && !ReferenceEquals(sources, _returnedSources))
            throw new InvalidOperationException("Only the original production listener owner can stop its returned observation once.");
        try
        {
            if (_returnedObservation is not null) { VerifyReturnedObservation(launch); return false; }
            sources.ValidateFor(launch);
            _authority.VerifyObservation();
            var session = launch.Registry.Read(launch.Session);
            if (!session.ReturnRequested || session.Phase != LocalRunSessionPhase.Returning || !session.ProviderWithdrawn
                || _tweenInlineWork is not null || _adoptingTweenChildEvents || !TryConfirmNativeIdle()
                || !ReadListenerEffects().AllInvokedEffectsAccounted) return false;
            var exact = new ListenerWriterSourceClosure(this, launch, backend);
            exact.RequireCurrentSource(this);
            backend.WithdrawReturnedBindings();
            _returnedObservation = exact;
            _returnedSources = sources;
            VerifyReturnedObservation(launch);
            return true;
        }
        catch (Exception error) { Fault(error.Message); throw; }
    }

    private void VerifyReturnedObservation(LocalRunLaunchCommitState launch)
    {
        if (_returnedSources is null || _returnedObservation is null || !ReferenceEquals(launch, _launch)
            || _tweenInlineWork is not null || _adoptingTweenChildEvents || _backend is not NativeLocalUnityEventBackend backend)
            throw new InvalidOperationException("The retained listener observation no longer matches the returned launch.");
        _returnedSources.ValidateFor(launch);
        _authority.VerifyObservation();
        _returnedObservation.RequireCurrentSource(this);
        backend.RequireReturnedBindings();
    }

    internal NativeLocalObserverRetirementReceipt? TryRetireAfterActiveClose(NativeLocalActiveObserverRetirementContext context)
    {
        _main.VerifyAccess();
        if (_launch is null || _backend is not NativeLocalUnityEventBackend backend)
            throw new InvalidOperationException("Production listener retirement requires its actual retained backend.");
        _activeObserverRetirement ??= new(_main, this, context);
        void Facts()
        {
            var value = ReadActivityCounts();
            if (Unknown || _busy || _initializing || _physicalDepth != 0 || _current is not null || value.NativeInFlight != 0
                || value.Invocations != value.ReturnedInvocations || value.InvokableDispatches != value.ReturnedDispatches
                || value.ObservedMutations != value.ReturnedMutations || value.AbnormalDispatches != 0)
                throw new InvalidOperationException("UnityEvent owner retains a physical invocation, mutation or invokable completion duty.");
        }
        return _activeObserverRetirement.TryComplete(context, backend, Facts,
            () => { _ready = false; lock (Gate) Owners.Remove(this); }, FailActiveRetirement);
    }
    private void FailActiveRetirement(string failure)
    { _failure ??= failure; Interlocked.Exchange(ref _fault, 1); _authority.ObserveFaultFromAnyThread(); }
    void INativeLocalObserverRetirementOwner.RequireRetirementTransaction(NativeLocalObserverRetirementTransaction transaction,
        NativeLocalActiveObserverRetirementContext context)
    {
        _main.VerifyAccess();
        if (!ReferenceEquals(_activeObserverRetirement, transaction) || !ReferenceEquals(_launch, context.Launch)
            || !context.Production || Unknown)
            throw new InvalidOperationException("UnityEvent retirement lost its exact owner/launch transaction.");
    }
}

internal sealed partial class NativeLocalUnityEventBackend : INativeLocalObserverRetirementBackend
{
    private IDisposable[]? _withdrawnBindings;
    private static bool IsWithdrawn(IDisposable binding) => binding switch
    {
        ExactHookBroker.Binding hook => hook.IsDisposed,
        ExactHookBroker.BoundaryProbeBinding probe => probe.IsDisposed,
        _ => throw new InvalidOperationException("Unrecognized listener binding.")
    };
    internal void WithdrawReturnedBindings()
    {
        _main.VerifyAccess(); RequireObservationKnown();
        var source = _source.Read();
        var bindings = ((INativeLocalObserverRetirementBackend)this).RetirementBindings();
        if (_withdrawnBindings is not null || source.Unknown || source.Session != _launch.Identity
            || source.Source is not { Alive: false } || source.InFlight != 0 || source.Entered != source.Exited
            || bindings.Length != 3 + UnityEventOperationProfile.All.Count || bindings.Any(IsWithdrawn)
            || bindings.Distinct(ReferenceEqualityComparer.Instance).Count() != bindings.Length
            || ReadActivity() is not { Known: true, InFlight: 0 })
            throw new InvalidOperationException("Listener withdrawal requires the dead Trigger and all original idle subscriptions.");
        // Dispose unregisters only these observers from the shared broker. A
        // captured invocation may still exit later, hence the separate drains.
        _withdrawnBindings = bindings;
        foreach (var binding in bindings) binding.Dispose();
    }
    internal void RequireReturnedBindings(IDisposable[]? current = null)
    {
        _main.VerifyAccess();
        current ??= ((INativeLocalObserverRetirementBackend)this).RetirementBindings();
        if (_withdrawnBindings is null || !current.SequenceEqual(_withdrawnBindings, ReferenceEqualityComparer.Instance)
            || current.Any(binding => !IsWithdrawn(binding)))
            throw new InvalidOperationException("A returned listener binding was replaced or remains active.");
    }

    private readonly bool[] _activeRetirementFreeAttempted = new bool[MaximumRoots];
    IDisposable[] INativeLocalObserverRetirementBackend.RetirementBindings()
        => new IDisposable[] { _invokeBinding ?? throw new InvalidOperationException("Invoke binding absent."),
            _prepareBinding ?? throw new InvalidOperationException("Prepare binding absent."),
            _invokeProbe ?? throw new InvalidOperationException("Invoke probe absent.") }.Concat(_mutationBindings).ToArray();
    RizToolbox.Runtime.Hooks.ExactHookBroker.ManagedBoundaryActivity INativeLocalObserverRetirementBackend.ReadRetirementActivity() => ReadActivity();
    int INativeLocalObserverRetirementBackend.RetirementRootSlots => _roots.Length;
    int INativeLocalObserverRetirementBackend.RetirementRootCount => RootRecords;
    bool INativeLocalObserverRetirementBackend.HasRetirementRoot(int slot) => _roots[slot] is not null;
    void INativeLocalObserverRetirementBackend.FreeRetirementRootOnce(int slot)
    {
        _main.VerifyAccess();
        if (_activeRetirementFreeAttempted[slot] || _roots[slot] is not { } root || !ObservationKnown)
            throw new InvalidOperationException("Listener root is absent, Unknown or already attempted.");
        _activeRetirementFreeAttempted[slot] = true;
        try { root.Dispose(); _roots[slot] = null; } catch { CleanupUnknown = true; throw; }
    }
}
