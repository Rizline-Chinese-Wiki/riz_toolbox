using System.Runtime.InteropServices;
using System.Text.Json;
using RizToolbox.Adapter;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

internal static partial class StartChecks
{
    private static int RunRendererReturnObservation(string[] args, bool mapped)
    {
        var mode = args[0];
        try
        {
            Check(args.Length == 3 || (!mapped && args.Length == 4),
                "Expected mode, exact owned or copied pinned image, inspected Dobby, and optional compiled RendererBorrowFixture.c.");
            var path = Path.GetFullPath(args[1]);
            if (mapped) CheckMappedRendererReturn(path, args[2]);
            else CheckOwnedRendererReturn(path, args[2], args.Length == 4 ? Path.GetFullPath(args[3]) : null);
            Console.WriteLine(JsonSerializer.Serialize(new { mode, passed = true, checks = _checks, gameExecuted = false }));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void CheckMappedRendererReturn(string path, string dobby)
    {
        Check(Path.GetFileName(path).Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase)
            && Hash(path) == NativeSeekRendererProfile.Fingerprint, "Expected the original renderer image as offline input.");
        var module = SeekProgressLoadLibraryEx(path, IntPtr.Zero, 1);
        Check(module != IntPtr.Zero, "Could not map the original image without imports or DllMain.");
        var address = IntPtr.Add(module, ExactHookBroker.StockRendererChildReturnRva);
        var method = Marshal.AllocHGlobal(Marshal.SizeOf<HookTargetValidation.MethodInfo2022>());
        var cls = Marshal.AllocHGlobal(8);
        Marshal.StructureToPtr(new HookTargetValidation.MethodInfo2022
        {
            MethodPointer = address, VirtualMethodPointer = address, Class = cls,
            Name = Marshal.StringToHGlobalAnsi("ReturnToPool"), ReturnType = Marshal.AllocHGlobal(8), Flags = 0x81
        }, method, false);
        var target = new VerifiedHookTarget("framework.seek.renderer-return", address, method, cls, ExactHookAbi.InstanceVoid);
        var broker = new ExactHookBroker(Path.GetFullPath(dobby), new Main(), new RendererReturnLogger());
        Check(!ExactHookBroker.TryVerifyRendererChildReturnBody(module, method, cls), "A cold image fabricated installed evidence.");
        RejectChangedByte(address, () => broker.EnsureRendererChildReturnObservationSite(module, target),
            "An unknown cold rewrite passed fixed-body admission.");
        Reject(() => broker.EnsureRendererChildReturnObservationSite(module, target with { DeclaringClass = IntPtr.Add(cls, 8) }),
            "A cold entry accepted foreign metadata before the actual write.");
        var cold = Marshal.ReadByte(address);
        broker.EnsureRendererChildReturnObservationSite(module, target);
        using (broker.Bind(target, _ => false, (_, _, _, _) => { }))
        {
            Check(Marshal.ReadByte(address) != cold
                && ExactHookBroker.TryVerifyRendererChildReturnBody(module, method, cls),
                "The actual detour no longer admits the renderer's whole original body.");
            Reject(() => ExactHookBroker.TryVerifyRendererChildReturnBody(module, IntPtr.Add(method, 8), cls),
                "A different method borrowed the permanent return evidence.");
        }
        var firstPatchedByte = Marshal.ReadByte(address);
        broker.EnsureRendererChildReturnObservationSite(module, target);
        using var rebound = broker.Bind(target, _ => false, (_, _, _, _) => { });
        Check(Marshal.ReadByte(address) == firstPatchedByte && ExactHookBroker.TryVerifyRendererChildReturnBody(module, method, cls)
            && broker.ReadActualPlaybackDobbyCallCounts() == (1, 1)
            && rebound.Describe() is { NativeCalls: 0, OriginalCalls: 0 }, "Rebinding disturbed the actual installed branch or called a game method.");
        var tail = IntPtr.Add(address, ExactHookBroker.StockRendererChildReturnLength - 1);
        RejectChangedByte(tail, () => ExactHookBroker.TryVerifyRendererChildReturnBody(module, method, cls),
            "A changed stock body suffix escaped complete verification.");
        var borrowAddress = IntPtr.Add(module, ExactHookBroker.StockRendererPoolBorrowRva);
        var borrowMethod = Marshal.AllocHGlobal(Marshal.SizeOf<HookTargetValidation.MethodInfo2022>());
        var poolClass = Marshal.AllocHGlobal(8);
        Marshal.StructureToPtr(new HookTargetValidation.MethodInfo2022
        {
            MethodPointer = borrowAddress, VirtualMethodPointer = borrowAddress, Class = poolClass,
            Name = Marshal.StringToHGlobalAnsi("GetItem"), ReturnType = Marshal.AllocHGlobal(8),
            ParameterCount = 1, Parameters = Marshal.AllocHGlobal(8), Flags = 0x81
        }, borrowMethod, false);
        var borrowTarget = new VerifiedHookTarget("framework.seek.renderer-borrow", borrowAddress, borrowMethod, poolClass,
            ExactHookAbi.RendererPoolBorrowReference1, cls);
        Check(!ExactHookBroker.TryVerifyRendererPoolBorrowBody(module, borrowMethod, poolClass, cls), "Cold GetItem fabricated installed evidence.");
        RejectChangedByte(borrowAddress, () => broker.EnsureRendererPoolBorrowObservationSite(module, borrowTarget),
            "An unknown GetItem entry passed fixed-body admission.");
        broker.EnsureRendererPoolBorrowObservationSite(module, borrowTarget);
        using (broker.BindRendererPoolBorrow(borrowTarget, new((_, _) => { }, (_, _, _) => { })))
        {
            Check(ExactHookBroker.TryVerifyRendererPoolBorrowBody(module, borrowMethod, poolClass, cls),
                "GetItem did not verify the complete original body after its real detour.");
            Reject(() => broker.BindRendererPoolBorrow(borrowTarget, new((_, _) => { }, (_, _, _) => { })),
                "A second simultaneous borrow observer replaced the original.");
            Reject(() => ExactHookBroker.TryVerifyRendererPoolBorrowBody(module, borrowMethod, poolClass, poolClass),
                "A foreign returned class borrowed GetItem evidence.");
        }
        broker.EnsureRendererPoolBorrowObservationSite(module, borrowTarget);
        using (broker.BindRendererPoolBorrow(borrowTarget, new((_, _) => { }, (_, _, _) => { })))
            Check(broker.ReadActualPlaybackDobbyCallCounts() == (2, 2), "Rebinding one of the two sites repeated Dobby preparation or commit.");
        RejectChangedByte(IntPtr.Add(borrowAddress, ExactHookBroker.StockRendererPoolBorrowLength - 1),
            () => ExactHookBroker.TryVerifyRendererPoolBorrowBody(module, borrowMethod, poolClass, cls),
            "GetItem suffix mutation escaped complete original-body verification.");
        Check(Hash(path) == NativeSeekRendererProfile.Fingerprint, "The stock input changed on disk.");
    }

    private sealed class RendererReturnLogger : ILogger
    {
        public void Log(LogLevel level, string message, Exception? error = null) => Console.Error.WriteLine(message + (error is null ? "" : " " + error.Message));
    }

    private static void CheckOwnedRendererReturn(string path, string dobby, string? borrowFixture)
    {
        Check(Hash(path) == PlaybackSourceGroupTargets.UnityBackingFixtureSha256, "Expected the exact owned executable fixture.");
        var module = NativeLibrary.Load(path);
        using var fake = new FakeNative();
        fake.ConfigureUnityBacking(module);
        var (child, pool, childClass, poolClass) = fake.PrepareOwnedRendererReturnSample();
        var entry = NativeLibrary.GetExport(module, "StockAudioPlay");
        var method = Export<Create>(module, "StockMethodAudioPlay")();
        var target = new VerifiedHookTarget("owned.renderer-return", entry, method, childClass, ExactHookAbi.InstanceVoid);
        var invoke = Marshal.GetDelegateForFunctionPointer<ExactHookBroker.InstanceVoid>(entry);
        var main = new Main();
        var broker = new ExactHookBroker(Path.GetFullPath(dobby), main, new Logger());
        var state = new GameEventState();
        GameEventState.PlaybackRunAssociation BeginRun()
        {
            state.Scene("Level");
            state.SetAvailability(scenes: true, runs: true, pause: true);
            state.Controller(fake.GameplayInformation.ToInt64(), true, false, "owned-renderer-return", fake.GameplayController.ToInt64());
            return state.CapturePlaybackRun(fake.GameplayInformation.ToInt64(), fake.GameplayController.ToInt64());
        }
        var run = BeginRun();
        var baselineRoots = fake.ActiveRoots;
        using var watch = new NativeSeekRendererReturnObservation(broker, main, fake.GameplayApi, target, child, pool, poolClass, run);
        var inOriginal = 0;
        var invalidInFlightRead = false;
        DirectBoundary boundary = (self, _, _, _, stage) =>
        {
            if (self != child || stage != 2) return;
            ++inOriginal;
            invalidInFlightRead |= watch.Read() is not null;
        };
        var configure = Export<ConfigureDirectBoundary>(module, "StockFixtureConfigureDirect");
        configure(0, boundary);
        try
        {
            invoke(fake.GameplaySource, method);
            Check(fake.ActiveRoots == baselineRoots + 2 && watch.Read() is { CompletedCalls: 0 }, "Foreign receiver published a return.");
            invoke(child, method);
            invoke(child, IntPtr.Zero);
            Check(inOriginal == 2 && !invalidInFlightRead && watch.Read() is { CompletedCalls: 2 },
                "The owned original did not publish its exact same-receiver normal returns after the boundary drained.");
            invoke(child, IntPtr.Add(method, 8));
            Check(watch.Read() is null, "A conflicting incoming method was allowed to supply current return evidence.");
            state.Scene("Select");
            Check(watch.Closed && watch.Released && watch.Read() is null && fake.ActiveRoots == baselineRoots,
                "The earlier run's observation or roots survived host withdrawal.");
        }
        finally { configure(0, null); GC.KeepAlive(boundary); }

        using var next = new NativeSeekRendererReturnObservation(broker, main, fake.GameplayApi, target, child, pool, poolClass, BeginRun());
        Check(!ReferenceEquals(run, next.Run) && next.Read() is { CompletedCalls: 0 },
            "A new run inherited return statistics from the earlier watch.");
        invoke(child, method);
        Check(next.Read() is { CompletedCalls: 1 }, "The rebound same physical entry did not observe the new run normally.");
        next.Dispose();
        if (borrowFixture is not null)
        {
            state.Scene("Select");
            CheckOwnedRendererBorrow(borrowFixture, dobby, fake, main, broker, target, child, pool, invoke, method, state, BeginRun);
        }
        fake.ReleaseUnityBackingStorage();
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OwnedBorrowBoundary(IntPtr pool, IntPtr parent, IntPtr method);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ConfigureOwnedBorrowBoundary(OwnedBorrowBoundary? boundary);

    private static void CheckOwnedRendererBorrow(string fixture, string dobby, FakeNative fake, Main main,
        ExactHookBroker broker, VerifiedHookTarget returns, IntPtr child, IntPtr pool, ExactHookBroker.InstanceVoid invokeReturn,
        IntPtr returnMethod, GameEventState state, Func<GameEventState.PlaybackRunAssociation> beginRun)
    {
        var module = NativeLibrary.Load(fixture);
        var borrowAddress = NativeLibrary.GetExport(module, "BorrowChild");
        var borrowMethod = Marshal.AllocHGlobal(8);
        var poolClass = Marshal.ReadIntPtr(pool);
        var target = new VerifiedHookTarget("owned.renderer-borrow", borrowAddress, borrowMethod, poolClass,
            ExactHookAbi.RendererPoolBorrowReference1, returns.DeclaringClass);
        var engine = new DobbyDetourEngine(Path.GetFullPath(dobby));
        var entry = new ExactHookBroker.Entry { Target = target, Engine = engine };
        entry.Replacement = new ExactHookBroker.RendererPoolBorrowReference1((self, parent, method) =>
            ExactHookBroker.InvokeRendererPoolBorrow(entry, self, parent, method));
        entry.Original = engine.Install(target, entry.Replacement);
        var borrow = Marshal.GetDelegateForFunctionPointer<ExactHookBroker.RendererPoolBorrowReference1>(borrowAddress);
        var configure = Export<ConfigureOwnedBorrowBoundary>(module, "ConfigureBorrowBoundary");
        NativeSeekRendererReturnObservation Watch() => new(broker, main, fake.GameplayApi, returns, child, pool, poolClass,
            beginRun(), target, probe =>
            {
                entry.PoolBorrowProbe = probe;
                return new ExactHookBroker.RendererPoolBorrowBinding(entry, probe, main);
            });

        using (var watch = Watch())
        {
            invokeReturn(child, returnMethod);
            Check(watch.Read() is { CompletedCalls: 1, ReturnedBorrowOrdinal: null }, "An unwitnessed borrow received an ordinal.");
            Check(borrow(fake.GameplaySource, child, borrowMethod) == child, "A foreign pool's original result changed.");
            Check(borrow(pool, fake.GameplaySource, borrowMethod) == fake.GameplaySource, "A foreign result was replaced.");
            invokeReturn(child, returnMethod);
            Check(watch.Read() is { CompletedCalls: 2, ReturnedBorrowOrdinal: null }, "A foreign pool or child supplied a matching borrow.");
            var inFlightRead = false;
            var originals = 0;
            OwnedBorrowBoundary body = (actual, parent, method) =>
            {
                if (actual != pool || parent != child || method != borrowMethod) return;
                ++originals;
                inFlightRead |= watch.Read() is not null;
            };
            configure(body);
            try { Check(borrow(pool, child, borrowMethod) == child && originals == 1 && !inFlightRead,
                "The physical GetItem did not preserve its arguments, return or blocked in-flight read."); }
            finally { configure(null); GC.KeepAlive(body); }
            Check(watch.Read() is { ReturnedBorrowOrdinal: null }, "An open borrow was reported as returned.");
            invokeReturn(child, returnMethod);
            Check(watch.Read() is { ReturnedBorrowOrdinal: 1 }, "The first observed borrow and physical child return did not pair.");
            Check(borrow(pool, child, IntPtr.Zero) == child && watch.Read() is { ReturnedBorrowOrdinal: null },
                "An exact same-address reborrow retained the prior return ordinal.");
            invokeReturn(child, returnMethod);
            Check(watch.Read() is { ReturnedBorrowOrdinal: 2 }, "The repeated address did not receive a distinct borrow ordinal.");
            invokeReturn(child, returnMethod);
            Check(watch.Read() is { ReturnedBorrowOrdinal: null }, "A duplicate return left stale paired evidence.");
            borrow(pool, child, borrowMethod);
            borrow(pool, child, borrowMethod);
            invokeReturn(child, returnMethod);
            Check(watch.Read() is null, "An overlapping borrow on the same child lent a stale ordinal to an ambiguous return.");
        }
        state.Scene("Select");
        using (var watch = Watch())
        {
            var depth = 0;
            var nestedResult = IntPtr.Zero;
            OwnedBorrowBoundary nested = (actual, parent, method) =>
            {
                if (++depth == 1) nestedResult = borrow(actual, parent, method);
                --depth;
            };
            configure(nested);
            try { Check(borrow(pool, child, borrowMethod) == child && nestedResult == child && watch.Read() is null,
                "Same-pool reentry changed an original result or produced evidence."); }
            finally { configure(null); GC.KeepAlive(nested); }
        }
        state.Scene("Select");
        using (var watch = Watch())
        {
            borrow(pool, child, IntPtr.Add(borrowMethod, 8));
            Check(watch.Read() is null, "A foreign incoming MethodInfo provided evidence.");
        }
        state.Scene("Select");
        using (var watch = Watch())
        {
            Check(Task.Run(() => borrow(pool, child, borrowMethod)).GetAwaiter().GetResult() == child && watch.Read() is null,
                "A worker used owner-thread borrow evidence or changed the original result.");
        }
        state.Scene("Select");
        using (var watch = Watch())
        {
            OwnedBorrowBoundary returnsDuringBorrow = (_, _, _) => invokeReturn(child, returnMethod);
            configure(returnsDuringBorrow);
            try { Check(borrow(pool, child, borrowMethod) == child && watch.Read() is null,
                "A nested child return inside GetItem was mistaken for a post-borrow return."); }
            finally { configure(null); GC.KeepAlive(returnsDuringBorrow); }
        }
        state.Scene("Select");
        using (var watch = Watch())
        {
            borrow(pool, child, borrowMethod);
            invokeReturn(child, returnMethod);
            Check(watch.Read() is { CompletedCalls: 1, ReturnedBorrowOrdinal: 1 }, "A new run inherited the other run's ordinal or invalidation.");
        }
        GC.KeepAlive(entry);
    }

}

sealed partial class FakeNative
{
    internal (IntPtr Child, IntPtr Pool, IntPtr ChildClass, IntPtr PoolClass) PrepareOwnedRendererReturnSample()
    {
        var childType = AddType("InLevel.EasyPoolChild", 18, false, 0x40);
        var poolType = AddType("InLevel.EasyPool", 18, false, 0x40);
        var child = GameplayAllocate(0x100);
        Marshal.Copy(new byte[0x100], 0, child, 0x100);
        var pool = GameplayAllocate(0x48);
        _boxedTypes[child] = childType;
        _boxedTypes[pool] = poolType;
        Marshal.WriteIntPtr(child, ClassOf(childType));
        Marshal.WriteIntPtr(pool, ClassOf(poolType));
        GameplayField("owned.return.parentPool", childType, "parentPool", poolType, child, pool);
        var field = _gameplayFields["owned.return.parentPool"].Field;
        _fieldMetadata[field] = ("parentPool", poolType, 0x28);
        return (child, pool, ClassOf(childType), ClassOf(poolType));
    }
}
