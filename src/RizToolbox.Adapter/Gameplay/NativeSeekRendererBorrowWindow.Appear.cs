using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

internal sealed record SeekRendererPlanBorrow(long Ordinal, long Note, long RendererArray, int Slot, long Plan, long Parent);

internal sealed partial class NativeSeekRendererBorrowWindow
{
    internal const string AppearProbeVariable = "RIZTOOLBOX_SEEK_RENDERER_APPEAR_PROBE";
    internal const string AppearProbeArgument = "--riztoolbox-probe-renderer-appear";
    private const int MaximumAppearPlans = 16;
    private ExactHookBroker.Binding? _appearBinding;
    private ExactHookBroker.BoundaryProbeBinding? _appearProbe;
    private VerifiedHookTarget? _appearTarget;
    private NativeExactReadField? _appearArray, _appearPool, _appearParent, _appearChild, _appearActive;
    private IntPtr _appearanceReceiver;
    private Appearance? _appearance;
    private int _appearanceUnknown;
    internal string? AppearUnavailable { get; set; }

    internal static bool IsAppearProbeRequested(IReadOnlyList<string>? processArguments = null)
        => Environment.GetEnvironmentVariable(AppearProbeVariable) == "1"
            || (processArguments ?? Environment.GetCommandLineArgs()).Skip(1).Contains(AppearProbeArgument, StringComparer.Ordinal);

    internal bool AttachRequestedAppearObservation(ExactHookBroker broker,
        Func<(VerifiedHookTarget Target, IntPtr PlanClass)> prepare, IReadOnlyList<string>? processArguments = null)
    {
        _main.VerifyAccess();
        if (!IsAppearProbeRequested(processArguments))
            return false;
        var (target, planClass) = prepare();
        AttachAppearObservation(broker, target, planClass);
        return !Closed;
    }

    private void AttachAppearObservation(ExactHookBroker broker, VerifiedHookTarget target, IntPtr planClass)
    {
        _main.VerifyAccess();
        Run.VerifyHostCurrent();
        if (!Known || _appearBinding is not null || target.Abi != ExactHookAbi.InstanceVoid)
            throw new UnsupportedSignatureException("Renderer Appear observation is not available for this run.");
        _appearArray = _api.InspectExactDeclaredReadField(target.DeclaringClass,
            "noteRenderers", "InLevel.NoteInformation.NoteRenderer[]", false, 0x60);
        _appearPool = _api.InspectExactDeclaredReadField(planClass, "pool", "InLevel.EasyPool", false, 0x18);
        _appearParent = _api.InspectExactDeclaredReadField(planClass, "poolChildTransformPlan", "UnityEngine.Transform", false, 0x28);
        _appearChild = _api.InspectExactDeclaredReadField(planClass, "poolChild", "InLevel.EasyPoolChild", false, 0x20);
        _appearActive = _api.InspectExactDeclaredReadField(planClass, "active", "System.Boolean", false, 0x30);
        if (_appearPool.FieldClass != _borrowTarget.DeclaringClass || _appearChild.FieldClass != _returnTarget.DeclaringClass)
            throw new UnsupportedSignatureException("Renderer Appear declared another pool or child class.");
        _appearTarget = target;
        var binding = broker.BindEarlyRetainedObservation(target, MatchesAppear, CaptureAppear, CompleteAppear);
        try { _appearProbe = broker.BindBoundaryProbe(target, EnterAppear, ExitAppear); }
        catch { binding.Dispose(); throw; }
        _appearBinding = binding;
        if (Closed) DisposeAppearObservation();
    }

    private bool AppearKnown => Known && Volatile.Read(ref _appearanceUnknown) == 0;
    private void FaultAppear() => Volatile.Write(ref _appearanceUnknown, 1);
    private bool MatchesAppear(IntPtr note) => AppearKnown && note == _appearanceReceiver;

    private void EnterAppear(IntPtr note, byte _, IntPtr method)
    {
        if (!AppearKnown) return;
        if (!OwnerThread || note == IntPtr.Zero || _appearanceReceiver != IntPtr.Zero
            || method != IntPtr.Zero && method != _appearTarget!.MethodInfo)
        {
            FaultAppear();
            return;
        }
        _appearanceReceiver = note;
    }

    private Appearance CaptureAppear(IntPtr note) => _appearance = new(note);

    private void ExitAppear(IntPtr note, byte _, IntPtr method, bool returned)
    {
        if (!OwnerThread || _appearanceReceiver != note) return;
        _appearanceReceiver = IntPtr.Zero;
        var appearance = _appearance;
        _appearance = null;
        if (AppearKnown && returned && appearance is { OriginalMatched: true }) appearance.Exited = true;
    }

    private void CaptureAppearBeforeBorrow()
    {
        if (!AppearKnown || _appearance is not { Before: null } appearance) return;
        if (!ExactHookBroker.RendererAppearOwnsBorrow(_appearTarget!)) { FaultAppear(); return; }
        ++_rootReads;
        try { appearance.Before = ReadAppearGraph(appearance, capture: true); }
        catch { FaultAppear(); }
        finally { --_rootReads; if (Closed) Pump(); }
    }

    private void CaptureAppearBorrow(Borrow borrow, IntPtr parent)
    {
        if (!AppearKnown || _appearance is not { Before: not null } appearance) return;
        if (!ExactHookBroker.RendererAppearOwnsBorrow(_appearTarget!) || appearance.Borrows.Count >= MaximumAppearPlans)
        { FaultAppear(); return; }
        appearance.Borrows.Add((borrow, parent, borrow.Open));
    }

    private void CompleteAppear(Appearance appearance)
    {
        if (!AppearKnown || !ReferenceEquals(_appearance, appearance) || appearance.Before is not { } before
            || appearance.Borrows.Count == 0) return;
        ++_rootReads;
        try
        {
            var after = ReadAppearGraph(appearance, capture: false);
            var next = 0;
            var paired = new List<(Borrow Lease, long Ordinal, int Slot, AppearPlan Plan)>();
            for (var slot = 0; slot < before.Length; ++slot)
            {
                var a = before[slot]; var b = after[slot];
                if (a.Plan != b.Plan || a.Parent != b.Parent || a.Pool != b.Pool || !b.Active
                    || a.Active && a.Child != b.Child)
                    return;
                if (a.Active || !_pools.ContainsKey(a.Pool)) continue;
                if (next >= appearance.Borrows.Count) return;
                var (lease, parent, ordinal) = appearance.Borrows[next++];
                if (parent == IntPtr.Zero || parent != a.Parent || lease.Pool != a.Pool || lease.Child != b.Child
                    || lease.Open != ordinal || ordinal == 0)
                    return;
                paired.Add((lease, ordinal, slot, b));
            }
            if (!AppearKnown || next != appearance.Borrows.Count) return;
            foreach (var row in paired)
            {
                row.Lease.PlanOwner = new(appearance, row.Ordinal, row.Slot, row.Plan.Plan, row.Plan.Parent);
                ++appearance.Owners;
                if (_startEventsBinding is not null) ArmStartEvents(row.Lease);
            }
            appearance.Before = null;
            appearance.Borrows.Clear();
            appearance.OriginalMatched = true;
        }
        catch { FaultAppear(); }
        finally { --_rootReads; if (Closed) Pump(); }
    }

    private AppearPlan[] ReadAppearGraph(Appearance appearance, bool capture)
    {
        Run.VerifyHostCurrent();
        if (capture) appearance.NoteRoot = _api.RetainExactObject(appearance.Note, _appearTarget!.DeclaringClass);
        if (appearance.NoteRoot!.Target != appearance.Note)
            throw new UnsupportedSignatureException("Renderer Appear lost its exact note.");
        _api.PublishExactReferenceField(appearance.NoteRoot, _appearArray!, value =>
        {
            if (capture) appearance.ArrayRoot = _api.RetainExactObject(value, _appearArray!.FieldClass);
            else if (appearance.ArrayRoot!.Target != value)
                throw new UnsupportedSignatureException("Renderer Appear changed its exact renderer array.");
        });
        var plans = _api.ReadRootedReferenceArrayWithPublication(appearance.ArrayRoot!, _appearArray!.FieldClass,
            _appearActive!.DeclaringClass, MaximumAppearPlans, (slot, value) =>
            {
                if (capture) appearance.PlanRoots.Add(_api.RetainExactObject(value, _appearActive.DeclaringClass));
                else if (slot >= appearance.PlanRoots.Count || appearance.PlanRoots[slot].Target != value)
                    throw new UnsupportedSignatureException("Renderer Appear changed an exact renderer-array slot.");
            });
        if (plans.Length != appearance.PlanRoots.Count || plans.Items.Distinct().Count() != plans.Length)
            throw new UnsupportedSignatureException("Renderer Appear has duplicate or missing individual plans.");
        var rows = appearance.PlanRoots.Select(plan => ReadPlan(plan)).ToArray();
        if (!AppearKnown) throw new UnsupportedSignatureException("Renderer Appear is no longer observed.");
        return rows;
    }

    private AppearPlan ReadPlan(NativeRuntime.RootHandle root)
    {
        IntPtr ReadReference(NativeExactReadField field)
        {
            var pointer = IntPtr.Zero;
            _api.PublishExactReferenceField(root, field, value => pointer = value);
            return pointer;
        }
        return new(root.Target, ReadReference(_appearPool!), ReadReference(_appearParent!),
            ReadReference(_appearChild!), _api.ReadExactField<bool>(root, _appearActive!));
    }

    private SeekRendererPlanBorrow? ReadPlanBorrow(Borrow lease)
    {
        if (!AppearKnown || _appearance is not null || _appearProbe?.ReadActivity() is not { Known: true, InFlight: 0 }
            || lease.PlanOwner is not { } ticket || ticket.Ordinal != lease.Returned || !ticket.Appearance.Exited)
            return null;
        ++_rootReads;
        try
        {
            var rows = ReadAppearGraph(ticket.Appearance, capture: false);
            var plan = rows[ticket.Slot];
            return AppearKnown && ReferenceEquals(lease.PlanOwner, ticket) && lease.Returned == ticket.Ordinal
                && _appearProbe.ReadActivity() is { Known: true, InFlight: 0 }
                && plan.Active && plan.Plan == ticket.Plan && plan.Child == lease.Child && plan.Pool == lease.Pool && plan.Parent == ticket.Parent
                ? new(ticket.Ordinal, ticket.Appearance.Note.ToInt64(), ticket.Appearance.ArrayRoot!.Target.ToInt64(),
                    ticket.Slot, plan.Plan.ToInt64(), plan.Parent.ToInt64()) : null;
        }
        catch { FaultAppear(); return null; }
        finally { --_rootReads; if (Closed) Pump(); }
    }

    private void DisposeAppearObservation()
    {
        try { _appearProbe?.Dispose(); }
        finally { _appearBinding?.Dispose(); }
    }

    private sealed record AppearPlan(IntPtr Plan, IntPtr Pool, IntPtr Parent, IntPtr Child, bool Active);
    private sealed record PlanOwner(Appearance Appearance, long Ordinal, int Slot, IntPtr Plan, IntPtr Parent);
    private sealed class Appearance : IDisposable
    {
        internal Appearance(IntPtr note) => Note = note;
        internal IntPtr Note { get; }
        internal NativeRuntime.RootHandle? NoteRoot, ArrayRoot;
        internal readonly List<NativeRuntime.RootHandle> PlanRoots = new();
        internal AppearPlan[]? Before;
        internal readonly List<(Borrow Lease, IntPtr Parent, long Ordinal)> Borrows = new();
        internal bool OriginalMatched, Exited;
        internal int Owners;
        public void Dispose()
        {
            if (Owners == 0) Release();
        }
        internal void ReleaseOwner()
        {
            if (--Owners == 0) Release();
        }
        private void Release()
        {
            Exception? failure = null;
            foreach (var root in PlanRoots.Cast<NativeRuntime.RootHandle?>().Append(ArrayRoot).Append(NoteRoot))
                try { root?.Dispose(); } catch (Exception error) { failure ??= error; }
            PlanRoots.Clear(); ArrayRoot = NoteRoot = null;
            if (failure is not null) throw failure;
        }
    }
}
