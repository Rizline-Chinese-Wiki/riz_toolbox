using RizToolbox.Adapter;
using RizToolbox.Adapter.Modules;
using RizToolbox.Core;
using RizToolbox.Core.Hooks;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

internal static class ControllerHookChecks
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
    }

    // Exercise the production declaration, broker and plugin scopes. Only
    // symbol lookup, native installation and the game bodies are replaced.
    private sealed class Engine : INativeDetourEngine
    {
        public Dictionary<IntPtr, Delegate> Entries { get; } = new();
        public List<string> Steps { get; } = new();
        public bool ThrowOnCall;
        public Delegate Install(VerifiedHookTarget target, Delegate replacement)
        {
            Entries.Add(target.Address, replacement);
            if (target.Abi == ExactHookAbi.InstanceEnum32SingleVoid)
                return new ExactHookBroker.InstanceJudge((_, _, _, _) => Steps.Add("judge"));
            return new ExactHookBroker.InstanceVoid((_, _) =>
            {
                Steps.Add("original");
                if (ThrowOnCall) throw new InvalidOperationException("fixture original");
            });
        }
    }

    private static VerifiedHookTarget Address(ControllerEventProfile.Method entry, string id)
        => new(id, new IntPtr(0x70000000 + entry.Rva), new IntPtr(0x1234), new IntPtr(0x4321), entry.Abi);

    public static void Run()
    {
        using var main = new MainThreadDispatcher();
        var log = new TestLogger();
        using var hooks = new HookDispatcher(main, log);
        using var fixture = new LifecycleFixture();
        var profile = new AdapterBuildProfile("fixture", new string('a',64), "game", "2022.3.62f2",
            "Tick", "Update", new Dictionary<string, TypeBinding>());
        var module = new ExactGameplayHookModule(null!, main, log, profile, hooks, "unused");
        var engine = new Engine();
        var broker = new ExactHookBroker(engine, main, log);
        int resolves = 0, brokerRequests = 0;
        bool missing = true;
        VerifiedHookTarget Resolve(ControllerEventProfile.Method entry, string id)
        {
            resolves++;
            if (entry == ControllerEventProfile.Back && missing)
                throw new MissingMethodException("PauseUIControl.Back");
            return Address(entry, id);
        }
        void Declare() => module.DeclareTargets(() => { brokerRequests++; return broker; }, Resolve, (r, c) => r == c);
        Declare();
        IHookService a = null!, b = null!;
        fixture.Register("hook-a", c => a = hooks.ForPlugin(c));
        fixture.Register("hook-b", c => b = hooks.ForPlugin(c));
        Check(fixture.Host.Enable("hook-a").Success && fixture.Host.Enable("hook-b").Success, "enable");
        var retry = GameHookPoints.Retry;
        var back = GameHookPoints.Back;
        HookTargetDescriptor Target(string id) => hooks.GetTargets().Single(x => x.Id == id);
        HookDiagnostics Stats() => hooks.GetDiagnostics().Single(x => x.Id == retry.Id);
        Check(a.GetTargets().Count == 6 && !b.GetTargets().Any(t => t.NativeInstalled || t.AttachError != null)
            && Stats().Subscribers == 0 && resolves == 0 && brokerRequests == 0, "catalog inspection is cold");
        Check(!a.Subscribe(retry with { Version = new Version(7, 0) }, HookPhase.Before, _ => { }).Success &&
            !b.Subscribe(new HookPoint<int>(retry.Id, retry.Version), HookPhase.Before, _ => { }).Success &&
            !a.Subscribe(retry, (HookPhase)42, _ => { }).Success &&
            !a.Subscribe(retry, HookPhase.Before, null!).Success && resolves == 0, "reject before attach");
        var failed = a.Subscribe(back, HookPhase.Before, _ => { });
        Check(!failed.Success && failed.Error?.Code == ErrorCode.UnsupportedSignature &&
            failed.Error == Target(back.Id).AttachError && !Target(back.Id).NativeInstalled &&
            a.GetTargets().Count(x => x.AttachError != null) == 1 && brokerRequests == 0, "target-only error");

        var target = Address(ControllerEventProfile.Retry, "framework.lifecycle.retry");
        using var retained = broker.BindRetainedObservation(target, r => r == target.DeclaringClass,
            _ => new BackTestLease(() => engine.Steps.Add("dispose")), _ => engine.Steps.Add("lifecycle"));
        var invoke = (ExactHookBroker.InstanceVoid)engine.Entries[target.Address];
        long before = 0, after = 0;
        Check(a.Subscribe(retry, HookPhase.Before, x => { before = x.Invocation; engine.Steps.Add("before"); }).Success &&
            b.Subscribe(retry, HookPhase.After, x => { after = x.Invocation; engine.Steps.Add("after"); }).Success &&
            resolves == 2 && brokerRequests == 1 && engine.Entries.Count == 1 &&
            Stats().Subscribers == 2 && Target(retry.Id).NativeInstalled, "shared retry");
        void Call(string expected, IntPtr? receiver = null)
        {
            engine.Steps.Clear();
            invoke(receiver ?? target.DeclaringClass, target.MethodInfo);
            Check(string.Join(",",engine.Steps) == expected, "call order " + string.Join(",",engine.Steps));
        }
        Call("before,original,lifecycle,after,dispose");
        Check(before == after && before > 0 && Stats() is { OriginalCalls: 1, AfterDeliveries: 1 }, "paired invocation");
        Call("original", new IntPtr(1));
        Check(Stats() is { OriginalCalls: 2, BeforeDeliveries: 1, AfterDeliveries: 1 }, "foreign receiver");
        engine.ThrowOnCall = true;
        try { Call(""); throw new Exception("lost original failure"); }
        catch (InvalidOperationException e) when (e.Message == "fixture original") { }
        Check(string.Join(",",engine.Steps) == "before,original,dispose" && before != after, "no false return");
        engine.ThrowOnCall = false;
        Check(fixture.Host.Disable("hook-a").Success && Stats().Subscribers == 1, "remove first owner");
        Call("original,lifecycle,after,dispose");
        Check(fixture.Host.Disable("hook-b").Success && Stats() is { Subscribers: 0, OriginalCalls: 4 } &&
            !Target(retry.Id).NativeInstalled, "last subscriber releases logical sink");
        Call("original,lifecycle,dispose");
        Check(fixture.Host.Enable("hook-a").Success, "re-enable");
        for (var i = 0; i < 20; i++)
        {
            var result = a.Subscribe(retry, HookPhase.Before, _ => engine.Steps.Add("again"));
            Check(result.Success && Stats().Subscribers == 1 && engine.Entries.Count == 1, "reuse entry");
            Call("again,original,lifecycle,dispose");
            result.Value!.Dispose();
            Check(Stats().Subscribers == 0 && !Target(retry.Id).NativeInstalled, "detach");
        }
        missing = false;
        var controls = new[]
        {
            (back, ControllerEventProfile.Back), (GameHookPoints.Skip, ControllerEventProfile.Skip),
            (GameHookPoints.Pause, ControllerEventProfile.Pause), (GameHookPoints.Resume, ControllerEventProfile.Resume)
        };
        foreach (var (point, method) in controls)
        {
            long first = 0, second = 0;
            Check(a.Subscribe(point, HookPhase.Before, x => first = x.Invocation).Success &&
                a.Subscribe(point, HookPhase.After, x => second = x.Invocation).Success &&
                Target(point.Id) is { AttachError: null, NativeInstalled: true }, point.Id);
            var call = Address(method, point.Id);
            ((ExactHookBroker.InstanceVoid)engine.Entries[call.Address])(call.DeclaringClass, call.MethodInfo);
            Check(first == second && first > 0, "controller payload " + point.Id);
        }
        JudgeHookObservation? snapshot = null;
        Check(a.Subscribe(GameHookPoints.Judge, HookPhase.After, x => snapshot = x).Success, "judge attach");
        var judge = Address(ControllerEventProfile.Judge, GameHookPoints.Judge.Id);
        ((ExactHookBroker.InstanceJudge)engine.Entries[judge.Address])(judge.DeclaringClass, 3, -0.04f, judge.MethodInfo);
        Check(snapshot is { JudgeType: 3, DeltaTime: -0.04f } && engine.Entries.Count == 6, "judge preserved");
        module.Release();
        Check(hooks.GetTargets().Count == 0, "withdraw");
        Declare();
        Check(hooks.GetDiagnostics().All(x => x.Subscribers == 0) &&
            hooks.GetTargets().All(x => !x.NativeInstalled), "old observers stay withdrawn");
        Call("original,lifecycle,dispose");
        module.Release();
    }

    public static void Interrupted()
    {
        using var main = new MainThreadDispatcher();
        using var hooks = new HookDispatcher(main, new TestLogger());
        using var fixture = new LifecycleFixture();
        IHookService service = null!;
        fixture.Register("hook-c", c => service = hooks.ForPlugin(c));
        Check(fixture.Host.Enable("hook-c").Success, "enable");
        var point = GameHookPoints.Skip;
        var lease = new BackTestLease();
        OperationResult<IDisposable> Watch() => service.Subscribe(point, HookPhase.After, _ => { });
        OperationError? nested = null;
        Check(hooks.Declare(point, "skip", "image", "fixture", () =>
        {
            nested = Watch().Error;
            hooks.Withdraw(point.Id);
            hooks.Declare(point, "skip", "image", "fixture");
            return OperationResult<HookDispatcher.Source>.Ok(new(lease, () => new(point.Id,0,0,0,0,0,0,0)));
        }).Success, "declare");
        Check(Watch().Error?.Code == ErrorCode.CapabilityUnavailable && nested?.Code == ErrorCode.Conflict &&
            lease.Disposals == 1 && hooks.GetDiagnostics().Single().Subscribers == 0, "withdraw while attaching");
        Check(Watch().Success && hooks.GetDiagnostics().Single().Subscribers == 1, "replacement usable");
    }
}
