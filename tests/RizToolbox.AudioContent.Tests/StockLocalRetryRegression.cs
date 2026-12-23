using System.Reflection;
using RizToolbox.Core;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;
using static Assert;

internal static class StockLocalRetryRegression
{
    internal static readonly (string Name, Action Test)[] Cases = {
        ("Stock pause Retry runs once and consumes the verified first yield before Unity can load a stock chart", Success),
        ("Stock pause Retry preserves other controllers and unrelated iterator results", Foreign),
        ("Stock pause Retry requires a live LOCAL claim and the right trailing method", Admission),
        ("Stock pause Retry never starts an unverified loader on capture, yield or state failure", Reject),
        ("Stock pause Retry refuses nested admission and a repeated iterator", Reentry),
        ("Stock pause Retry retains the LOCAL stop if Unity did not run its first step synchronously", Missing)
    };

    private static void Success()
    {
        using var f = new Fixture();
        f.Command(f.Controller, default);
        Equal(0, f.NativeCommands); Equal(1, f.Claims);
        f.Run();
        Equal("command capture move yield ", f.Order);
        Equal(1, f.NativeCommands); Equal(1, f.Moves); Equal(0, f.Loads);
        Equal(1L, f.Gate.DescribePolicy().Continued);
        f.Command(f.Controller, default);
        Equal(2, f.Claims); Equal(1, f.NativeCommands);
        f.Run();
        Equal(2, f.NativeCommands); Equal(2, f.Moves); Equal(0, f.Loads);
    }

    private static void Foreign()
    {
        using var f = new Fixture();
        f.BeforeMove = () => {
            Equal((byte)197, f.Move(new(93), default));
            f.Command(new(94), default);
        };
        f.Run();
        Equal(2, f.NativeCommands); Equal(2, f.Moves); Equal(0, f.Loads);
        Equal((byte)197, f.Move(new(95), default));
        Equal(3, f.Moves);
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
        foreach (var fault in new[] { "receiver", "capture", "yield", "empty", "method" })
        {
            using var f = new Fixture { Fault = fault };
            Throws<InvalidOperationException>(() => f.Run());
            Equal(1, f.NativeCommands); Equal(0, f.Loads);
            Equal(fault is "empty" or "yield" ? 1 : 0, f.Moves);
            f.Command(f.Controller, default); Equal(1, f.Claims);
        }
    }

    private static void Reentry()
    {
        using var f = new Fixture();
        f.BeforeMove = () => f.Command(f.Controller, default);
        Throws<InvalidOperationException>(() => f.Run());
        Equal(1, f.NativeCommands); Equal(0, f.Loads); Equal(0, f.Moves);
        using var g = new Fixture { Fault = "repeat" };
        Throws<InvalidOperationException>(() => g.Run());
        Equal(1, g.NativeCommands); Equal(1, g.Moves); Equal(0, g.Loads);
    }

    private static void Missing()
    {
        using var f = new Fixture { Fault = "late" };
        Throws<InvalidOperationException>(() => f.Run());
        Equal((byte)0, f.Move(f.Iterator, default));
        Equal((byte)197, f.Move(new(96), default));
        Equal(1, f.Moves);
        Throws<InvalidOperationException>(() => f.Run());
        Equal(1, f.NativeCommands);
    }

    private sealed class Fixture : INativeDetourEngine, ILogger, IDisposable
    {
        private static long _address = 0x7a3000000;
        private readonly ExactHookBroker _broker;
        private readonly ExactHookBroker.LocalRetryTarget _target;
        internal readonly ExactHookBroker.LocalRunCommandBinding Gate;
        internal readonly IntPtr Controller = new(81), Iterator = new(82);
        internal IntPtr Method = new(501);
        internal bool Protected = true;
        internal int NativeCommands, Claims, Moves, Loads;
        internal string Order = "";
        internal string? Fault;
        internal Action? BeforeMove;
        internal ExactHookBroker.InstanceVoid Command = null!;
        internal ExactHookBroker.InstanceBooleanReturn0 Move = null!;

        internal Fixture()
        {
            _broker = new(this, new MainThreadDispatcher(), this);
            var command = new VerifiedHookTarget("test.pause", new(Interlocked.Add(ref _address, 128)),
                Method, new(401), ExactHookAbi.InstanceVoid);
            var move = new VerifiedHookTarget("test.retry", new(Interlocked.Add(ref _address, 128)),
                new(502), new(402), ExactHookAbi.InstanceBooleanReturn0);
            var request = (ExactHookBroker.LocalRunCommandTarget)typeof(ExactHookBroker.LocalRunCommandTarget)
                .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                .Invoke(new object[] { command, ExactHookBroker.LocalRunCommand.ControllerRetry });
            _target = (ExactHookBroker.LocalRetryTarget)typeof(ExactHookBroker.LocalRetryTarget)
                .GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single()
                .Invoke(new object[] { command, move });
            Gate = _broker.BindLocalRunCommandPolicy(request,
                c => Protected && c == Controller ? ExactHookBroker.LocalRunCommandDecision.ClaimLocal
                    : ExactHookBroker.LocalRunCommandDecision.ContinueOriginal, _ => Claims++);
        }

        internal void Run() => _broker.RunLocalPauseRetry(_target, Controller, () => Command(Controller, Method),
            it => Fault == "receiver" ? throw new IOException() : it == Iterator,
            it => { if (Fault == "capture") throw new IOException(); Equal(Iterator, it); Order += "capture "; },
            it => { if (Fault == "yield") throw new IOException(); Equal(Iterator, it); Order += "yield "; });

        public Delegate Install(VerifiedHookTarget target, Delegate replacement)
        {
            if (target.Abi == ExactHookAbi.InstanceVoid)
            {
                Command = (ExactHookBroker.InstanceVoid)replacement;
                return new ExactHookBroker.InstanceVoid((c, _) => {
                    NativeCommands++;
                    if (c != Controller) return;
                    Order += "command ";
                    BeforeMove?.Invoke();
                    if (Fault == "late") return;
                    if (Move(Iterator, Fault == "method" ? new(909) : new(502)) != 0) Loads++;
                    if (Fault == "repeat" && Move(Iterator, default) != 0) Loads++;
                });
            }
            Move = (ExactHookBroker.InstanceBooleanReturn0)replacement;
            return new ExactHookBroker.InstanceBooleanReturn0((_, _) => {
                Order += "move "; Moves++; return Fault == "empty" ? (byte)0 : (byte)197;
            });
        }
        public void Dispose() => Gate.Dispose();
        public void Log(LogLevel level, string message, Exception? exception = null) { }
    }
}
