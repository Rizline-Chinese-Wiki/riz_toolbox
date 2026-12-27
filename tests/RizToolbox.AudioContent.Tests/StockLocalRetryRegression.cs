using System.Reflection;
using System.Runtime.InteropServices;
using RizToolbox.Adapter.AudioContent;
using RizToolbox.Runtime;
using RizToolbox.Core;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;
using static Assert;

internal static class StockLocalRetryRegression
{
    internal static readonly (string Name, Action Test)[] Cases = {
        ("Stock pause Retry writes only the owned fresh iterator state and retains the Unity unload", Adopt),
        ("Stock pause Retry refuses foreign and already-started iterators before any write", WrongIterator),
        ("Stock pause Retry checks the terminal readback and exact unload before handoff", BrokenHandoff),
        ("Stock pause Retry adopts the unload before Unity runs the original Start and reuses its transport", Success),
        ("Stock pause Retry preserves unrelated controllers, Start callers and managers", Foreign),
        ("Stock pause Retry requires a live LOCAL claim and the right trailing method", Admission),
        ("Stock pause Retry rejects unknown starts, abnormal exits and missing handoffs", Reject),
        ("Stock pause Retry refuses nested admission and duplicate iterators", Reentry),
        ("Stock pause Retry cannot borrow a detached or busy coroutine observer", Ownership),
        ("Stock pause Retry leaves no observer or controller exception after failure", Missing)
    };

    private static void Adopt()
    {
        using var native = new FakeNative();
        var api = native.RetryApi();
        var exact = api.ObjectClass(native.Instance);
        var operationClass = api.ObjectClass(native.OtherObject);
        NativeRuntime.RootHandle? retained = null;
        try
        {
            NativeLocalStockRetry.AdoptUnload(api, native.Instance, exact, native.RetryController,
                operationClass, p => retained = api.Root(p));
            Equal(1, native.ValueFieldWrites); Equal(0, native.ObjectFieldWrites);
            Equal(-1, BitConverter.ToInt32(native.LastWrittenBytes));
            Equal(native.Instance, native.LastWrittenOwner); Check(native.AllFieldOwnersRooted);
            Equal(native.OtherObject, retained!.Target); Equal(1, native.ActiveRoots);
        }
        finally { retained?.Dispose(); }
        Equal(0, native.ActiveRoots);
    }

    private static void WrongIterator()
    {
        foreach (var fault in new[] { "type", "controller", "current", "started", "finished" })
        {
            using var native = new FakeNative();
            var api = native.RetryApi();
            var operationClass = api.ObjectClass(native.OtherObject);
            if (fault == "started") native.RetryState = 1;
            if (fault == "finished") native.RetryState = -1;
            if (fault == "current") native.RetryCurrent = native.OtherObject;
            Throws<InvalidOperationException>(() => NativeLocalStockRetry.AdoptUnload(api, native.Instance,
                fault == "type" ? operationClass : api.ObjectClass(native.Instance),
                fault == "controller" ? new(98) : native.RetryController, operationClass,
                _ => throw new Exception("Foreign iterator adopted.")));
            Equal(0, native.FieldWrites); Equal(0, native.ActiveRoots);
        }
    }

    private static void BrokenHandoff()
    {
        foreach (var fault in new[] { "dropped", "changed", "missing", "foreign", "retention" })
        {
            using var native = new FakeNative();
            var api = native.RetryApi();
            native.DropRetryWrite = fault == "dropped";
            native.ChangeRetryOwner = fault == "changed";
            if (fault == "missing") native.RetryUnload = IntPtr.Zero;
            if (fault == "foreign") native.RetryUnload = native.Instance;
            var calls = 0;
            Throws<InvalidOperationException>(() => NativeLocalStockRetry.AdoptUnload(api, native.Instance,
                api.ObjectClass(native.Instance), native.RetryController, api.ObjectClass(native.OtherObject),
                _ => { calls++; throw new InvalidOperationException("Unable to retain operation."); }));
            Equal(fault == "retention" ? 1 : 0, calls);
            Equal(1, native.FieldWrites); Equal(0, native.ActiveRoots);
        }
    }

    private static void Success()
    {
        using var f = new Fixture();
        f.Command(f.Controller, default);
        Equal(0, f.NativeCommands); Equal(1, f.Claims);
        f.Run();
        Equal("command adopt start ", f.Order);
        Equal(1, f.NativeCommands); Equal(1, f.Adoptions); Equal(0, f.UnadoptedStarts);
        Equal(1L, f.Gate.DescribePolicy().Continued);
        f.Command(f.Controller, default);
        Equal(2, f.Claims); Equal(1, f.NativeCommands);
        f.StartMethod = new(503); f.Result = 585;
        f.Run();
        Equal(2, f.NativeCommands); Equal(2, f.Adoptions); Equal(0, f.UnadoptedStarts);
        Equal(1, f.Installs); Equal(2, f.OrdinaryStarts); Equal(2, f.OrdinaryReturns);
        Equal((nuint)585, f.LastResult);
    }

    private static void Foreign()
    {
        using var f = new Fixture();
        f.BeforeStart = () => {
            f.Start(new(93), f.Caller, f.Iterator);
            f.Start(f.Manager, new(94), f.Iterator);
            f.Command(new(95), default);
        };
        f.Run();
        Equal(2, f.NativeCommands); Equal(1, f.Adoptions); Equal(3, f.OrdinaryReturns);
        f.Start(f.Manager, f.Caller, f.Iterator);
        Equal(1, f.Adoptions); Equal(4, f.OrdinaryReturns);
    }

    private static void Admission()
    {
        using var f = new Fixture { Protected = false };
        Throws<InvalidOperationException>(() => f.Run());
        Equal(0, f.NativeCommands);
        f.Protected = true;
        f.Method = new(99);
        Throws<InvalidOperationException>(() => f.Run());
        Equal(0, f.NativeCommands);
        f.Gate.Dispose();
        Throws<InvalidOperationException>(() => f.Run());
        Equal(0, f.NativeCommands);
    }

    private static void Reject()
    {
        foreach (var fault in new[] { "null", "manager", "caller", "method", "handoff", "exit" })
        {
            using var f = new Fixture { Fault = fault };
            Throws<InvalidOperationException>(() => f.Run());
            Equal(1, f.NativeCommands);
            Equal(fault is "handoff" or "exit" ? 1 : 0, f.Adoptions);
            Equal(fault == "method" ? 1 : 0, f.OrdinaryFaults);
            f.Command(f.Controller, default); Equal(1, f.Claims);
        }
    }

    private static void Reentry()
    {
        using var f = new Fixture();
        f.BeforeStart = () => f.Command(f.Controller, default);
        Throws<InvalidOperationException>(() => f.Run());
        Equal(1, f.NativeCommands); Equal(1, f.Adoptions);
        using var g = new Fixture { Fault = "repeat" };
        Throws<InvalidOperationException>(() => g.Run());
        Equal(1, g.NativeCommands); Equal(1, g.Adoptions);
        using var h = new Fixture();
        var refused = false;
        h.BeforeStart = () => { try { h.Run(); } catch (InvalidOperationException) { refused = true; } };
        h.Run(); Check(refused); Equal(1, h.NativeCommands); Equal(1, h.Adoptions);
    }

    private static void Ownership()
    {
        using var f = new Fixture { Busy = true };
        Throws<InvalidOperationException>(() => f.Run());
        f.Busy = false; f.Observed.Dispose();
        Throws<InvalidOperationException>(() => f.Run());
        Equal(0, f.NativeCommands); Equal(1, f.Installs);
    }

    private static void Missing()
    {
        using var f = new Fixture { Fault = "late" };
        Throws<InvalidOperationException>(() => f.Run());
        f.Start(f.Manager, f.Caller, f.Iterator);
        Equal(0, f.Adoptions); Equal(1, f.OrdinaryReturns);
        f.Command(f.Controller, default);
        Equal(1, f.NativeCommands); Equal(1, f.Claims);
        f.Fault = null; f.Run();
        Equal(2, f.NativeCommands); Equal(1, f.Adoptions);
    }

    private sealed class Fixture : INativeDetourEngine, IPreparedNativeDetourEngine, INativeCoroutineContextBridge, ILogger, IDisposable
    {
        private static long _address = 0x7a3000000;
        private readonly ExactHookBroker _broker;
        private readonly ExactHookBroker.LocalRetryTarget _target;
        internal readonly ExactHookBroker.LocalRunCommandBinding Gate;
        internal readonly ExactHookBroker.Binding Observed;
        internal readonly IntPtr Controller = new(81), Iterator = new(82), Manager = new(83), Caller = new(0x3c151b);
        internal IntPtr Method = new(501), StartMethod;
        internal nuint Result, LastResult;
        internal bool Protected = true, Busy;
        internal int NativeCommands, Claims, Installs, Adoptions, UnadoptedStarts, OrdinaryStarts, OrdinaryReturns, OrdinaryFaults;
        internal string Order = "";
        internal string? Fault;
        internal Action? BeforeStart;
        internal ExactHookBroker.InstanceVoid Command = null!;
        private Func<NativeCoroutineFrame, nuint> _enter = null!;
        private Action<NativeCoroutineFrame, nuint, nuint, NativeCoroutineExitFlags> _exit = null!;

        internal Fixture()
        {
            _broker = new(this, new MainThreadDispatcher(), this);
            var command = new VerifiedHookTarget("test.pause", new(Interlocked.Add(ref _address, 128)),
                Method, new(401), ExactHookAbi.InstanceVoid);
            var start = new VerifiedHookTarget("test.start", new(Interlocked.Add(ref _address, 128)),
                new(502), new(402), ExactHookAbi.CoroutineStartReference1, new(405));
            var alias = start with { Id = "test.auto", MethodInfo = new(503) };
            var request = (ExactHookBroker.LocalRunCommandTarget)typeof(ExactHookBroker.LocalRunCommandTarget)
                .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                .Invoke(new object[] { command, ExactHookBroker.LocalRunCommand.ControllerRetry });
            _target = (ExactHookBroker.LocalRetryTarget)typeof(ExactHookBroker.LocalRetryTarget)
                .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                .Invoke(new object[] { command, start, alias, Caller, new IntPtr(404) });
            Gate = _broker.BindLocalRunCommandPolicy(request,
                c => Protected && c == Controller ? ExactHookBroker.LocalRunCommandDecision.ClaimLocal
                    : ExactHookBroker.LocalRunCommandDecision.ContinueOriginal, _ => Claims++);
            Observed = _broker.BindNativeCoroutineObservation<Observation>(start, NativeCoroutineKind.Start, () => this,
                _ => { OrdinaryStarts++; return new Observation(); },
                (_, _, value) => { OrdinaryReturns++; LastResult = value; }, (_, _) => OrdinaryFaults++, alias);
        }

        private sealed class Observation : IDisposable { public void Dispose() { } }
        internal void Run() => _broker.RunLocalPauseRetry(_target, Controller, Manager, () => Command(Controller, Method),
            it => { Equal(Iterator, it); Adoptions++; Order += "adopt "; if (Fault == "handoff") throw new IOException("adoption failed"); });

        internal void Start(IntPtr manager, IntPtr caller, IntPtr iterator)
        {
            var frame = new NativeCoroutineFrame { Version = 1, Size = 0x30, Kind = NativeCoroutineKind.Start,
                Self = manager, Enumerator = iterator, Caller = caller, Method = Fault == "method" ? new(901) : StartMethod };
            var before = Adoptions;
            var token = _enter(frame);
            if (before == Adoptions) UnadoptedStarts++;
            Order += "start ";
            _exit(frame, token, Result, Fault == "exit" ? NativeCoroutineExitFlags.Abnormal : NativeCoroutineExitFlags.Returned);
        }

        public Delegate Install(VerifiedHookTarget target, Delegate replacement)
        {
            Command = (ExactHookBroker.InstanceVoid)replacement;
            return new ExactHookBroker.InstanceVoid((c, _) => {
                NativeCommands++;
                if (c != Controller) return;
                Order += "command "; BeforeStart?.Invoke();
                if (Fault == "late") return;
                Start(Fault == "manager" ? new(900) : Manager, Fault == "caller" ? new(903) : Caller,
                    Fault == "null" ? default : Iterator);
                if (Fault == "repeat") Start(Manager, Caller, Iterator);
            });
        }
        public NativeCoroutineKind Kind => NativeCoroutineKind.Start;
        public IntPtr EntryAddress => new(601);
        public IntPtr Prepare(VerifiedHookTarget target, IntPtr replacement) => new(602);
        public void Commit(VerifiedHookTarget target) => Installs++;
        public void Configure(IntPtr original, Func<NativeCoroutineFrame, nuint> enter,
            Action<NativeCoroutineFrame, nuint, nuint, NativeCoroutineExitFlags> exit) => (_enter, _exit) = (enter, exit);
        public ExactHookBroker.ManagedBoundaryActivity ReadActivity() => new(Busy ? 1 : 0, true);
        public void Dispose() { Observed.Dispose(); Gate.Dispose(); }
        public void Log(LogLevel level, string message, Exception? exception = null) { }
    }
}

// Link the real runtime field reader, rooted writer and handle lifetime to
// an iterator with four distinct fields. No game DLLs are loaded by this seam.
sealed partial class FakeNative
{
    internal IntPtr RetryController = new(90), RetryCurrent, RetryUnload;
    internal int RetryState;
    internal bool DropRetryWrite, ChangeRetryOwner;

    internal NativeRuntime RetryApi()
    {
        FieldType = Int32;
        RetryUnload = OtherObject;
        Add("il2cpp_class_get_field_from_name", "FieldLookup", nameof(RetryField));
        Add("il2cpp_field_get_value", "FieldGet", nameof(RetryRead));
        var api = new NativeRuntime(ExportPointer);
        api.BindCurrentThread();
        return api;
    }

    private IntPtr RetryField(IntPtr cls, string name)
    {
        if (cls != TypeClass(Receiver)) return IntPtr.Zero;
        if (name == "<>1__state") return Field;
        var key = name switch { "<>2__current" => 31, "<>4__this" => 32, "unloadScene" => 33, _ => 0 };
        if (key != 0) _fieldMetadata[new(key)] = (name, Object, 0);
        return new(key);
    }

    private void RetryRead(IntPtr instance, IntPtr field, IntPtr output)
    {
        if (field == Field)
        {
            Marshal.WriteInt32(output, FieldWrites == 0 || DropRetryWrite ? RetryState : BitConverter.ToInt32(LastWrittenBytes));
            return;
        }
        Marshal.WriteIntPtr(output, field.ToInt32() switch
        {
            31 => RetryCurrent,
            32 => ChangeRetryOwner && FieldWrites != 0 ? new IntPtr(97) : RetryController,
            33 => RetryUnload,
            _ => IntPtr.Zero
        });
    }
}
