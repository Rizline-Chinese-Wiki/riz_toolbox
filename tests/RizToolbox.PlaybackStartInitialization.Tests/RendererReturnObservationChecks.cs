using System.Runtime.InteropServices;
using System.Text.Json;
using RizToolbox.Adapter;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

internal static partial class StartChecks
{
    private static int RunRendererReturnObservation(string[] args, bool mapped)
    {
        var mode = args[0];
        try
        {
            Check(args.Length == 3 || (!mapped && args.Length is 4 or 5),
                "Expected mode, exact owned or copied pinned image, inspected Dobby, optional compiled RendererBorrowFixture.c, and optional native void context helper.");
            var path = Path.GetFullPath(args[1]);
            if (mapped) { CheckMappedRendererReturn(path, args[2]); CheckStockRendererReturnVariants(); }
            else CheckOwnedRendererReturn(path, args[2], args.Length >= 4 ? Path.GetFullPath(args[3]) : null,
                args.Length == 5 ? Path.GetFullPath(args[4]) : null);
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
                "A second simultaneous primary borrow observer replaced the original.");
            using var selected = broker.BindSelectedRendererPoolBorrow(borrowTarget, new((_, _) => { }, (_, _, _) => { }));
            Check(selected.Drained && broker.ReadActualPlaybackDobbyCallCounts() == (2, 2),
                "A later selected child could not share the already observed borrow transport.");
            Reject(() => broker.BindSelectedRendererPoolBorrow(borrowTarget, new((_, _) => { }, (_, _, _) => { })),
                "A second selected child exceeded the bounded sharing contract.");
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

    private static void CheckOwnedRendererReturn(string path, string dobby, string? borrowFixture, string? voidHelper)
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
            CheckOwnedRendererBorrow(borrowFixture, dobby, fake, main, broker, target, child, pool, invoke, method, state, BeginRun, voidHelper);
        }
        fake.ReleaseUnityBackingStorage();
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OwnedBorrowBoundary(IntPtr pool, IntPtr parent, IntPtr method);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ConfigureOwnedBorrowBoundary(OwnedBorrowBoundary? boundary);

    private static void CheckOwnedRendererBorrow(string fixture, string dobby, FakeNative fake, Main main,
        ExactHookBroker broker, VerifiedHookTarget returns, IntPtr child, IntPtr pool, ExactHookBroker.InstanceVoid invokeReturn,
        IntPtr returnMethod, GameEventState state, Func<GameEventState.PlaybackRunAssociation> beginRun, string? voidHelper)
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
        state.Scene("Select");
        var baselineRoots = fake.ActiveRoots;
        using (var early = new NativeSeekRendererBorrowWindow(fake.GameplayApi, main, broker, beginRun(), target, returns,
            new[] { pool }, probe =>
            {
                entry.PoolBorrowProbe = probe;
                return new ExactHookBroker.RendererPoolBorrowBinding(entry, probe, main);
            }))
        {
            invokeReturn(child, returnMethod);
            Check(early.Read(child, pool) is null, "An original return before the first witnessed borrow was retroactively attributed.");
            Check(borrow(fake.GameplaySource, child, borrowMethod) == child, "Early observation changed a foreign pool's native return.");
            invokeReturn(child, returnMethod);
            Check(early.Read(child, pool) is null, "The early observer attributed a foreign pool allocation.");
            Check(borrow(pool, child, borrowMethod) == child && early.Read(child, pool) is null,
                "The first exact original borrow changed or was recorded as already returned.");
            invokeReturn(child, returnMethod);
            Check(early.Read(child, pool) is { CompletedCalls: 1, ReturnedBorrowOrdinal: 1, CompletionReturnBorrowOrdinal: null, ObservedBeforeSeek: true }
                && early.Read(child, fake.GameplaySource) is null && fake.ActiveRoots == baselineRoots + 2,
                "The first diagnostic read missed the earlier actual borrow and return or lost its exact roots.");
            using (var selected = new NativeSeekRendererReturnObservation(broker, main, fake.GameplayApi, returns, child, pool,
                poolClass, early.Run, target, probe =>
                {
                    entry.SelectedPoolBorrowProbe = probe;
                    return new ExactHookBroker.RendererPoolBorrowBinding(entry, probe, main);
                }))
            {
                borrow(pool, child, borrowMethod);
                Check(early.Read(child, pool) is null, "The early observer reused a receipt after the same child was reborrowed.");
                invokeReturn(child, returnMethod);
                Check(early.Read(child, pool) is { ReturnedBorrowOrdinal: 2 } && selected.Read() is { ReturnedBorrowOrdinal: 1 },
                    "The early run and selected child did not both observe the real physical borrow without confusing ordinals.");
            }
            invokeReturn(child, returnMethod);
            Check(early.Read(child, pool) is null, "The early observer reused an ordinal after a duplicate return.");
            borrow(pool, child, borrowMethod);
            borrow(pool, child, borrowMethod);
            invokeReturn(child, returnMethod);
            Check(early.Read(child, pool) is null, "Overlapping borrows claimed an ambiguous physical return.");
            state.Scene("Select");
            Check(early.Closed && early.Released && early.Read(child, pool) is null && fake.ActiveRoots == baselineRoots,
                "Withdrawal failed to retire the early borrow window and its exact roots.");
        }
        if (voidHelper is not null)
        {
            state.Scene("Select");
            CheckOwnedRendererTweenCompletion(module, voidHelper, fake, broker, child, pool, returnMethod,
                borrow, borrowMethod, invokeReturn, Watch, state, () => new NativeSeekRendererBorrowWindow(fake.GameplayApi, main,
                    broker, beginRun(), target, returns, new[] { pool }, probe =>
                    {
                        entry.PoolBorrowProbe = probe;
                        return new ExactHookBroker.RendererPoolBorrowBinding(entry, probe, main);
                    }));
        }
        GC.KeepAlive(entry);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ConfigureOwnedCompletionBody(ExactHookBroker.InstanceVoid? body);

    private static void CheckOwnedRendererTweenCompletion(IntPtr module, string voidHelper, FakeNative fake, ExactHookBroker broker,
        IntPtr child, IntPtr pool, IntPtr returnMethod,
        ExactHookBroker.RendererPoolBorrowReference1 borrow, IntPtr borrowMethod, ExactHookBroker.InstanceVoid returnChild,
        Func<NativeSeekRendererReturnObservation> watchForRun, GameEventState state, Func<NativeSeekRendererBorrowWindow> earlyForRun)
    {
        var (metadata, tween, siblings, managedEvent) = fake.PrepareOwnedRendererTweenSample();
        var invokeAddress = NativeLibrary.GetExport(module, "InvokeCompletion");
        var invokeMethod = Marshal.AllocHGlobal(8);
        var target = new VerifiedHookTarget("owned.renderer-tween-complete", invokeAddress, invokeMethod, metadata.OnComplete.FieldClass,
            ExactHookAbi.NativeVoid0);
        var play = Export<ExactHookBroker.InstanceVoid>(module, "PlayCompletion");
        var execute = Export<ExactHookBroker.InstanceVoid>(module, "ExecuteCompletion");
        var direct = Export<ExactHookBroker.InstanceVoid>(module, "InvokeCompletion");
        var readCaller = Export<Create>(module, "LastCompletionCaller");
        var configureBody = Export<ConfigureOwnedCompletionBody>(module, "ConfigureCompletionBody");
        play(managedEvent, invokeMethod); var playCaller = readCaller();
        execute(managedEvent, invokeMethod); var executeCaller = readCaller();
        Check(playCaller != IntPtr.Zero && executeCaller != IntPtr.Zero && playCaller != executeCaller,
            "The native fixture did not generate two distinct completion return PCs.");
        var verifiedCallers = (playCaller, executeCaller);
        NativeSeekRendererReturnObservation Watch(IntPtr completing = default, IntPtr[]? others = null, IntPtr completion = default)
        {
            if (completing == IntPtr.Zero) (completing, others, completion) = (tween, siblings, managedEvent);
            var watch = watchForRun();
            watch.AttachTweenCompletion(broker, metadata, completing, others!, completion, target, (playCaller, executeCaller),
                () => verifiedCallers, bind: (capture, after, fault) =>
                {
                    var binding = broker.BindNativeVoidObservation(target, () => new NativeVoidContextBridge(voidHelper, new Logger()),
                        capture, after, fault);
                    return (binding, broker.BindBoundaryProbe(target, (_, _, _) => { }, (_, _, _, _) => { }));
                });
            return watch;
        }
        using (var watch = Watch())
        {
            bool inFlightClaim = false;
            ExactHookBroker.InstanceVoid body = (_, _) =>
            {
                returnChild(child, returnMethod);
                inFlightClaim |= watch.Read()?.CompletionReturnBorrowOrdinal is not null;
            };
            configureBody(body);
            try
            {
                execute(managedEvent, invokeMethod);
                Check(watch.Read() is { ReturnedBorrowOrdinal: null, CompletionReturnBorrowOrdinal: null },
                    "An observed completion claimed an unobserved historical borrow.");
                borrow(pool, child, borrowMethod);
                direct(managedEvent, invokeMethod);
                Check(watch.Read() is { ReturnedBorrowOrdinal: 1, CompletionReturnBorrowOrdinal: null },
                    "A call from a foreign source PC was attributed to native Tween completion.");
                borrow(pool, child, borrowMethod);
                execute(managedEvent, invokeMethod);
                Check(!inFlightClaim && watch.Read() is { ReturnedBorrowOrdinal: 2, CompletionReturnBorrowOrdinal: 2 },
                    "The actual Execute caller, child return and drained normal completion did not pair.");
                borrow(pool, child, borrowMethod);
                Check(watch.Read() is { CompletionReturnBorrowOrdinal: null }, "A real reborrow retained the prior callback receipt.");
                play(managedEvent, invokeMethod);
                Check(watch.Read() is { ReturnedBorrowOrdinal: 3, CompletionReturnBorrowOrdinal: 3 },
                    "The actual Play caller did not supply its independent completion evidence.");
                borrow(pool, child, borrowMethod);
                execute(fake.GameplaySource, invokeMethod);
                Check(watch.Read() is { ReturnedBorrowOrdinal: 4, CompletionReturnBorrowOrdinal: null },
                    "A foreign UnityEvent supplied completion evidence.");
            }
            finally { configureBody(null); GC.KeepAlive(body); }
        }
        state.Scene("Select");
        using (var watch = Watch())
        {
            ExactHookBroker.InstanceVoid nested = (self, _) =>
            {
                if (self == managedEvent) direct(fake.GameplaySource, invokeMethod);
                else returnChild(child, returnMethod);
            };
            configureBody(nested);
            try
            {
                borrow(pool, child, borrowMethod);
                execute(managedEvent, invokeMethod);
                Check(watch.Read() is { ReturnedBorrowOrdinal: 1, CompletionReturnBorrowOrdinal: null },
                    "A nested foreign Invoke borrowed its parent's completion context.");
            }
            finally { configureBody(null); GC.KeepAlive(nested); }
        }
        state.Scene("Select");
        using (var watch = Watch())
        {
            var depth = 0;
            ExactHookBroker.InstanceVoid nested = (self, method) =>
            {
                if (++depth == 1) execute(self, method);
                else returnChild(child, returnMethod);
                --depth;
            };
            configureBody(nested);
            try
            {
                borrow(pool, child, borrowMethod);
                execute(managedEvent, invokeMethod);
                Check(watch.Read() is { ReturnedBorrowOrdinal: 1, CompletionReturnBorrowOrdinal: null },
                    "Reentered exact completion was allowed to claim the same borrowed child.");
            }
            finally { configureBody(null); GC.KeepAlive(nested); }
        }
        state.Scene("Select");
        using (var watch = Watch())
        {
            ExactHookBroker.InstanceVoid body = (_, _) => returnChild(child, returnMethod);
            configureBody(body);
            try
            {
                borrow(pool, child, borrowMethod);
                execute(managedEvent, invokeMethod);
                verifiedCallers = (executeCaller, playCaller);
                Check(watch.Read() is { ReturnedBorrowOrdinal: 1, CompletionReturnBorrowOrdinal: null },
                    "A replaced caller receipt retained stock Tween completion evidence.");
            }
            finally { configureBody(null); GC.KeepAlive(body); }
        }
        state.Scene("Select");
        verifiedCallers = (playCaller, executeCaller);
        var poolZero = fake.PrepareOwnedRendererTweenSample(extraSiblings: true);
        using (var watch = Watch(poolZero.Tween, poolZero.Siblings, poolZero.Event))
        {
            ExactHookBroker.InstanceVoid body = (_, _) => returnChild(child, returnMethod);
            configureBody(body);
            try
            {
                borrow(pool, child, borrowMethod);
                execute(poolZero.Event, invokeMethod);
                Check(watch.Read() is { ReturnedBorrowOrdinal: 1, CompletionReturnBorrowOrdinal: 1 },
                    "The four-member renderer could not pair the actual sole completion and return.");
                borrow(pool, child, borrowMethod);
                fake.EnableOwnedRendererCompletion(poolZero.Siblings[2]);
                execute(poolZero.Event, invokeMethod);
                Check(watch.Read() is { ReturnedBorrowOrdinal: 2, CompletionReturnBorrowOrdinal: null },
                    "An enable mutation of a third sibling still produced a completion receipt.");
            }
            finally { configureBody(null); GC.KeepAlive(body); }
        }
        state.Scene("Select");
        var expectedRoots = fake.ActiveRoots;
        using var early = earlyForRun();
        var lookups = 0;
        early.AttachCompletionObservation(metadata, (playCaller, executeCaller), () => (playCaller, executeCaller), root =>
        {
            ++lookups;
            if (root.Target != child) return null;
            var api = fake.GameplayApi;
            return new(tween, managedEvent, api.RetainExactObject(tween, metadata.TweenClass),
                api.RetainExactObject(managedEvent, metadata.OnComplete.FieldClass),
                siblings.Select(value => api.RetainExactObject(value, metadata.TweenClass)).ToArray());
        }, (capture, after, fault) =>
        {
            var binding = broker.BindNativeVoidObservation(target, () => new NativeVoidContextBridge(voidHelper, new Logger()),
                capture, after, fault);
            return (binding, broker.BindBoundaryProbe(target, (_, _, _) => { }, (_, _, _, _) => { }));
        });
        var earlyReturnedDuringOriginal = false;
        ExactHookBroker.InstanceVoid earlyBody = (_, _) =>
        {
            returnChild(child, returnMethod);
            earlyReturnedDuringOriginal |= early.Read(child, pool, tween, managedEvent)?.CompletionReturnBorrowOrdinal is not null;
        };
        configureBody(earlyBody);
        try
        {
            borrow(pool, child, borrowMethod);
            execute(managedEvent, invokeMethod);
            Check(!earlyReturnedDuringOriginal && early.Read(child, pool, tween, managedEvent) is
                { ReturnedBorrowOrdinal: 1, CompletionReturnBorrowOrdinal: 1, ObservedBeforeSeek: true } && lookups == 1,
                "The first diagnostic read did not borrow the exact original startup completion receipt after native drain.");
            Check(early.Read(child, pool, tween, fake.GameplaySource) is { ReturnedBorrowOrdinal: 1, CompletionReturnBorrowOrdinal: null },
                "The paused reader admitted a different expected event.");
            borrow(pool, child, borrowMethod);
            direct(managedEvent, invokeMethod);
            Check(early.Read(child, pool, tween, managedEvent) is { ReturnedBorrowOrdinal: 2, CompletionReturnBorrowOrdinal: null },
                "A new borrow or foreign Invoke caller reused the last completion receipt.");
            borrow(pool, child, borrowMethod);
            play(managedEvent, invokeMethod);
            Check(early.Read(child, pool, tween, managedEvent) is { ReturnedBorrowOrdinal: 3, CompletionReturnBorrowOrdinal: 3 } && lookups == 1,
                "Same-address reborrow did not reuse exactly the rooted sibling identity and obtain an independent exit.");
            borrow(pool, child, borrowMethod);
            fake.EnableOwnedRendererCompletion(siblings[0]);
            execute(managedEvent, invokeMethod);
            Check(early.Read(child, pool, tween, managedEvent) is { ReturnedBorrowOrdinal: 4, CompletionReturnBorrowOrdinal: null },
                "A sibling changing its completion role promoted an ambiguous return.");
        }
        finally { configureBody(null); GC.KeepAlive(earlyBody); }
        state.Scene("Select");
        Check(early.Closed && early.Released && early.Read(child, pool, tween, managedEvent) is null && fake.ActiveRoots == expectedRoots,
            "A previous run left completion credit or roots after withdrawal.");
    }

    private static void CheckStockRendererReturnVariants()
    {
        static StockRendererReturnGraph Graph(long start, int count)
        {
            var tweens = Enumerable.Range(0, count).Select(index => new StockRendererTweenMember(start + 10 + index,
                start + 20 + index, index == 0 ? 3 : 7, 2, 1, 0, false, false, index == count - 1,
                index == count - 1 ? new[] { new StockRendererPersistentCall(start, "ReturnToPool", true) }
                    : Array.Empty<StockRendererPersistentCall>())).ToArray();
            return new(start, start + 1, 0, 0,
                new[] { new StockRendererPersistentCall(start + 1, "StartEvents", true), new StockRendererPersistentCall(start, "SetDirty", true) },
                tweens.Select(tween => new StockRendererPersistentCall(tween.Reference, "Play", true)).ToArray(), tweens);
        }
        var prefab = Graph(100, 4);
        var clone = Graph(200, 4);
        Check(StockRendererReturnVariant.Verify(0, prefab, clone with { Tweens = clone.Tweens.Reverse().ToArray() }).Reference == 213,
            "Pool zero did not select the actual fourth Play target by event identity.");
        Check(StockRendererReturnVariant.Verify(1, Graph(300, 2), Graph(400, 2)).Reference == 411, "Pool one regressed.");
        Reject(() => StockRendererReturnVariant.Verify(1, prefab, clone), "A four-member graph borrowed the pool one declaration.");
        Reject(() => StockRendererReturnVariant.Verify(0, prefab, clone with { PlayCalls = clone.PlayCalls.Reverse().ToArray() }),
            "Reordered Play listeners were accepted.");
        Reject(() => StockRendererReturnVariant.Verify(0, prefab, clone with { TriggerOffset = 0.01f }), "A delayed Trigger was accepted.");
        Reject(() => StockRendererReturnVariant.Verify(0, prefab, clone with { ChildCalls = prefab.ChildCalls }),
            "An instance triggered its prefab rather than its independently identified members.");
        var tweens = clone.Tweens.ToArray();
        tweens[3] = tweens[3] with { CompletionCalls = prefab.Tweens[3].CompletionCalls };
        Reject(() => StockRendererReturnVariant.Verify(0, prefab, clone with { Tweens = tweens }),
            "Four siblings with a completion on the wrong child were accepted.");
        tweens[3] = clone.Tweens[3] with { CompletionEvent = clone.Tweens[0].CompletionEvent };
        Reject(() => StockRendererReturnVariant.Verify(0, prefab, clone with { Tweens = tweens }),
            "An aliased callback event had a unique renderer owner.");
        tweens[3] = clone.Tweens[3];
        tweens[1] = clone.Tweens[1] with { UseOnComplete = true };
        Reject(() => StockRendererReturnVariant.Verify(0, prefab, clone with { Tweens = tweens }),
            "A second enabled completion still matched the stock variant.");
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

    internal (NativeTweenSourceMetadata Metadata, IntPtr Tween, IntPtr[] Siblings, IntPtr Event) PrepareOwnedRendererTweenSample(bool extraSiblings = false)
    {
        var tweenType = extraSiblings ? _ownedRendererTweenType : AddType("TweenInfo", 18, false, 0xa0);
        var eventType = extraSiblings ? _ownedRendererEventType : AddType("UnityEngine.Events.UnityEvent", 18, false, 0x40);
        (_ownedRendererTweenType, _ownedRendererEventType) = (tweenType, eventType);
        var tween = GameplayAllocate(0xa0);
        var siblings = Enumerable.Range(0, extraSiblings ? 3 : 1).Select(_ => GameplayAllocate(0xa0)).ToArray();
        var callbackEvent = GameplayAllocate(0x40);
        foreach (var row in siblings.Select(value => (value, tweenType)).Append((tween, tweenType)).Append((callbackEvent, eventType)))
        {
            _boxedTypes[row.Item1] = row.Item2;
            Marshal.WriteIntPtr(row.Item1, ClassOf(row.Item2));
        }
        if (!extraSiblings)
        {
            GameplayField("owned.completion.enabled", tweenType, "useOnComplete", Boolean, tween, true);
            GameplayField("owned.completion.event", tweenType, "onComplete", eventType, tween, callbackEvent);
        }
        SetGameplayFieldForOwner("owned.completion.enabled", tween, true);
        SetGameplayFieldForOwner("owned.completion.event", tween, callbackEvent);
        foreach (var sibling in siblings)
        {
            SetGameplayFieldForOwner("owned.completion.enabled", sibling, false);
            SetGameplayFieldForOwner("owned.completion.event", sibling, IntPtr.Zero);
        }
        _fieldMetadata[_gameplayFields["owned.completion.enabled"].Field] = ("useOnComplete", Boolean, 0x46);
        _fieldMetadata[_gameplayFields["owned.completion.event"].Field] = ("onComplete", eventType, 0x90);
        var complete = GameplayApi.InspectExactDeclaredReadField(ClassOf(tweenType), "onComplete", "UnityEngine.Events.UnityEvent", false, 0x90);
        var metadata = new NativeTweenSourceMetadata(ClassOf(tweenType), IntPtr.Zero, null!, null!, null!, null!, complete, null!);
        return (metadata, tween, siblings, callbackEvent);
    }

    private IntPtr _ownedRendererTweenType, _ownedRendererEventType;

    internal void EnableOwnedRendererCompletion(IntPtr sibling) => SetGameplayFieldForOwner("owned.completion.enabled", sibling, true);

    private void SetGameplayFieldForOwner(string key, IntPtr owner, object value)
    {
        var saved = _gameplayFields[key];
        _gameplayFields[key] = (owner, saved.Field);
        try { SetGameplayField(key, value); }
        finally { _gameplayFields[key] = saved; }
    }

}
