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
            if (mapped) { CheckMappedRendererReturn(path, args[2]); CheckStockRendererReturnVariants(); CheckStockRendererCallbackInventory(); }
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
        Check(Path.GetFileName(path).Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase),
            "Expected a pinned GameAssembly.dll as offline input.");
        var image = NativeFirstInstallImageProfile.FromHash(Hash(path));
        var childSite = ExactHookBroker.RendererChildReturnSite(image);
        var borrowSite = ExactHookBroker.RendererPoolBorrowSite(image);
        var appearSite = ExactHookBroker.RendererAppearSite(image);
        var module = SeekProgressLoadLibraryEx(path, IntPtr.Zero, 1);
        Check(module != IntPtr.Zero, "Could not map the original image without imports or DllMain.");
        CheckMappedRendererTriggerCallers(module, image);
        var address = IntPtr.Add(module, childSite.Rva);
        var method = Marshal.AllocHGlobal(Marshal.SizeOf<HookTargetValidation.MethodInfo2022>());
        var cls = Marshal.AllocHGlobal(8);
        Marshal.StructureToPtr(new HookTargetValidation.MethodInfo2022
        {
            MethodPointer = address, VirtualMethodPointer = address, Class = cls,
            Name = Marshal.StringToHGlobalAnsi("ReturnToPool"), ReturnType = Marshal.AllocHGlobal(8), Flags = 0x81
        }, method, false);
        var target = new VerifiedHookTarget("framework.seek.renderer-return", address, method, cls, ExactHookAbi.InstanceVoid);
        var broker = new ExactHookBroker(Path.GetFullPath(dobby), new Main(), new RendererReturnLogger());
        Check(!ExactHookBroker.TryVerifyRendererChildReturnBody(module, method, cls, image), "A cold image fabricated installed evidence.");
        RejectChangedByte(address, () => broker.EnsureRendererChildReturnObservationSite(module, target, image),
            "An unknown cold rewrite passed fixed-body admission.");
        Reject(() => broker.EnsureRendererChildReturnObservationSite(module, target with { DeclaringClass = IntPtr.Add(cls, 8) }, image),
            "A cold entry accepted foreign metadata before the actual write.");
        var cold = Marshal.ReadByte(address);
        broker.EnsureRendererChildReturnObservationSite(module, target, image);
        using (broker.Bind(target, _ => false, (_, _, _, _) => { }))
        {
            Check(Marshal.ReadByte(address) != cold
                && ExactHookBroker.TryVerifyRendererChildReturnBody(module, method, cls, image),
                "The actual detour no longer admits the renderer's whole original body.");
            Reject(() => ExactHookBroker.TryVerifyRendererChildReturnBody(module, IntPtr.Add(method, 8), cls, image),
                "A different method borrowed the permanent return evidence.");
        }
        var firstPatchedByte = Marshal.ReadByte(address);
        broker.EnsureRendererChildReturnObservationSite(module, target, image);
        using var rebound = broker.Bind(target, _ => false, (_, _, _, _) => { });
        Check(Marshal.ReadByte(address) == firstPatchedByte && ExactHookBroker.TryVerifyRendererChildReturnBody(module, method, cls, image)
            && broker.ReadActualPlaybackDobbyCallCounts() == (1, 1)
            && rebound.Describe() is { NativeCalls: 0, OriginalCalls: 0 }, "Rebinding disturbed the actual installed branch or called a game method.");
        var tail = IntPtr.Add(address, childSite.Length - 1);
        RejectChangedByte(tail, () => ExactHookBroker.TryVerifyRendererChildReturnBody(module, method, cls, image),
            "A changed stock body suffix escaped complete verification.");
        var borrowAddress = IntPtr.Add(module, borrowSite.Rva);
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
        Check(!ExactHookBroker.TryVerifyRendererPoolBorrowBody(module, borrowMethod, poolClass, cls, image), "Cold GetItem fabricated installed evidence.");
        RejectChangedByte(borrowAddress, () => broker.EnsureRendererPoolBorrowObservationSite(module, borrowTarget, image),
            "An unknown GetItem entry passed fixed-body admission.");
        broker.EnsureRendererPoolBorrowObservationSite(module, borrowTarget, image);
        using (broker.BindRendererPoolBorrow(borrowTarget, new((_, _) => { }, (_, _, _, _) => { })))
        {
            Check(ExactHookBroker.TryVerifyRendererPoolBorrowBody(module, borrowMethod, poolClass, cls, image),
                "GetItem did not verify the complete original body after its real detour.");
            Reject(() => broker.BindRendererPoolBorrow(borrowTarget, new((_, _) => { }, (_, _, _, _) => { })),
                "A second simultaneous primary borrow observer replaced the original.");
            using var selected = broker.BindSelectedRendererPoolBorrow(borrowTarget, new((_, _) => { }, (_, _, _, _) => { }));
            Check(selected.Drained && broker.ReadActualPlaybackDobbyCallCounts() == (2, 2),
                "A later selected child could not share the already observed borrow transport.");
            Reject(() => broker.BindSelectedRendererPoolBorrow(borrowTarget, new((_, _) => { }, (_, _, _, _) => { })),
                "A second selected child exceeded the bounded sharing contract.");
            Reject(() => ExactHookBroker.TryVerifyRendererPoolBorrowBody(module, borrowMethod, poolClass, poolClass, image),
                "A foreign returned class borrowed GetItem evidence.");
        }
        broker.EnsureRendererPoolBorrowObservationSite(module, borrowTarget, image);
        using (broker.BindRendererPoolBorrow(borrowTarget, new((_, _) => { }, (_, _, _, _) => { })))
            Check(broker.ReadActualPlaybackDobbyCallCounts() == (2, 2), "Rebinding one of the two sites repeated Dobby preparation or commit.");
        RejectChangedByte(IntPtr.Add(borrowAddress, borrowSite.Length - 1),
            () => ExactHookBroker.TryVerifyRendererPoolBorrowBody(module, borrowMethod, poolClass, cls, image),
            "GetItem suffix mutation escaped complete original-body verification.");
        var appearAddress = IntPtr.Add(module, appearSite.Rva);
        var appearMethod = Marshal.AllocHGlobal(Marshal.SizeOf<HookTargetValidation.MethodInfo2022>());
        Marshal.StructureToPtr(new HookTargetValidation.MethodInfo2022
        {
            MethodPointer = appearAddress, VirtualMethodPointer = appearAddress, Class = cls,
            Name = Marshal.StringToHGlobalAnsi("Appear"), ReturnType = Marshal.AllocHGlobal(8), Flags = 0x81
        }, appearMethod, false);
        var appearTarget = new VerifiedHookTarget("framework.seek.renderer-appear", appearAddress, appearMethod, cls, ExactHookAbi.InstanceVoid);
        Check(!ExactHookBroker.TryVerifyRendererAppearBody(module, appearMethod, cls, image), "Cold Appear fabricated installed evidence.");
        broker.EnsureRendererAppearObservationSite(module, appearTarget, image);
        Check(ExactHookBroker.TryVerifyRendererAppearBody(module, appearMethod, cls, image)
            && broker.ReadActualPlaybackDobbyCallCounts() == (3, 3), "Appear did not retain its exact original and complete body.");
        RejectChangedByte(IntPtr.Add(appearAddress, appearSite.Length - 1),
            () => ExactHookBroker.TryVerifyRendererAppearBody(module, appearMethod, cls, image),
            "Appear suffix mutation escaped complete original-body verification.");
        var executeProfile = TweenOperationProfile.Get(NativeTweenOperation.ExecuteTween);
        var executeBody = new byte[0x398554 - executeProfile.Rva];
        Marshal.Copy(IntPtr.Add(module, executeProfile.Rva), executeBody, 0, executeBody.Length);
        var executeHash = image.ImageSha256 == NativeFirstInstallImageProfile.Steam27110683
            ? "EB0A1A394E14E5140A391E2C0C52D355CA6FC08EF8E45BBBB0E81F3C0A7FD510"
            : "F2A209B87B946F88E6D817F4991A61D38BA056B24E72D62B152CD023EBC48F55";
        Check(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(executeBody)) == executeHash,
            "The entire mapped ExecuteTween original differs from the published native profile.");
        const int callback = 0x3984c2, continuation = callback + 5;
        var callbackOffset = callback - executeProfile.Rva;
        Check(executeBody[callbackOffset] == 0xe8 && continuation + BitConverter.ToInt32(executeBody, callbackOffset + 1) == image.UnityRva
            && executeBody.AsSpan(continuation - executeProfile.Rva, 7).SequenceEqual(new byte[] { 0xc6, 0x86, 0xd8, 0, 0, 0, 1 }),
            "The stock UnityEvent callback does not lead directly to the TweenInfo.isOver store.");
        Check(Hash(path) == image.ImageSha256, "The stock input changed on disk.");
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
        NativeSeekRendererBorrowWindow EarlyWindow() => new(fake.GameplayApi, main, broker, beginRun(), target, returns,
            new[] { pool }, probe =>
            {
                entry.PoolBorrowProbe = probe;
                return new ExactHookBroker.RendererPoolBorrowBinding(entry, probe, main);
            });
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
        state.Scene("Select");
        CheckOwnedRendererAppear(module, fake, broker, state, EarlyWindow, pool, child, borrow, borrowMethod, invokeReturn, returnMethod);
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
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ConfigureOwnedBorrowResult(IntPtr child);

    private static void CheckOwnedRendererAppear(IntPtr module, FakeNative fake, ExactHookBroker broker, GameEventState state,
        Func<NativeSeekRendererBorrowWindow> window, IntPtr pool, IntPtr firstChild, ExactHookBroker.RendererPoolBorrowReference1 borrow,
        IntPtr borrowMethod, ExactHookBroker.InstanceVoid returnChild, IntPtr returnMethod)
    {
        var (note, noteClass, planClass, array, plans, parent, secondChild) = fake.PrepareOwnedRendererAppear(pool, firstChild);
        var address = NativeLibrary.GetExport(module, "AppearOwned");
        var method = new IntPtr(0x77100);
        var target = new VerifiedHookTarget("owned.renderer-appear", address, method, noteClass, ExactHookAbi.InstanceVoid);
        using var held = broker.Bind(target, _ => false, (_, _, _, _) => { });
        Private<ExactHookBroker.Entry>(held, "_entry").RendererAppearObservation = true;
        var appear = Export<ExactHookBroker.InstanceVoid>(module, "AppearOwned");
        var configureBody = Export<ConfigureOwnedCompletionBody>(module, "ConfigureAppearBody");
        var configureResult = Export<ConfigureOwnedBorrowResult>(module, "ConfigureBorrowResult");
        var baselineRoots = fake.ActiveRoots;
        var children = new[] { firstChild, secondChild };
        const string probe = NativeSeekRendererBorrowWindow.AppearProbeVariable;
        const string argument = NativeSeekRendererBorrowWindow.AppearProbeArgument;
        var prior = Environment.GetEnvironmentVariable(probe);
        try
        {
            Run("unset", null);
            Run("disabled", "0");
            Run("argument", "0", argument);
            Run("wrong-case", null, argument.ToUpperInvariant());
            Run("argument-suffix", null, argument + "=1");
            Run("prepare-failure", null, argument);
            foreach (var scenario in new[] { "exact", "wrong-parent", "swapped-store", "changed-array", "before-original" })
                Run(scenario, "1");
        }
        finally { Environment.SetEnvironmentVariable(probe, prior); }

        void Run(string scenario, string? optIn, params string[] arguments)
        {
            Environment.SetEnvironmentVariable(probe, optIn);
            state.Scene("Select");
            for (var slot = 0; slot < plans.Length; ++slot) fake.SetOwnedRendererPlan(plans[slot], IntPtr.Zero, false);
            using var early = window();
            var prepared = 0;
            var attachExpected = optIn == "1" || scenario == "argument";
            var attached = false;
            try
            {
                attached = early.AttachRequestedAppearObservation(broker, () =>
                {
                    ++prepared;
                    if (scenario == "prepare-failure") throw new UnsupportedSignatureException("Owned fixture preparation failed.");
                    return (target, planClass);
                }, new[] { "Rizline.exe" }.Concat(arguments).ToArray());
            }
            catch (UnsupportedSignatureException) when (scenario == "prepare-failure") { }
            Check(attached == attachExpected && prepared == (attachExpected || scenario == "prepare-failure" ? 1 : 0),
                "Probe configuration did not gate preparation and confirm actual attachment: " + scenario);
            ExactHookBroker.InstanceVoid body = (_, _) =>
            {
                for (var slot = 0; slot < plans.Length; ++slot)
                {
                    configureResult(children[slot]);
                    var observed = borrow(pool, scenario == "wrong-parent" && slot == 1 ? note : parent, borrowMethod);
                    fake.SetOwnedRendererPlan(plans[slot], scenario == "swapped-store" ? children[1 - slot] : observed, true);
                }
            };
            using var before = scenario == "before-original" ? broker.Bind(target, _ => true, (phase, _, _, _) =>
            {
                if (phase == HookPhase.Before) body(note, method);
            }) : null;
            configureBody(before is null ? body : null);
            try
            {
                appear(note, method);
                foreach (var child in children) returnChild(child, returnMethod);
                if (scenario == "changed-array") fake.ReverseOwnedRendererPlans(array, plans);
                for (var slot = 0; slot < plans.Length; ++slot)
                {
                    var receipt = early.Read(children[slot], pool);
                    var expected = new SeekRendererPlanBorrow(slot + 1, note.ToInt64(), array.ToInt64(), slot,
                        plans[slot].ToInt64(), parent.ToInt64());
                    Check(receipt?.ReturnedBorrowOrdinal == slot + 1 && (scenario is "exact" or "argument"
                        ? receipt.PlanBorrow == expected : receipt.PlanBorrow is null),
                        "Appear ownership did not follow the exact same-pool siblings, original stores and parent: " + scenario);
                }
                if (scenario == "exact")
                {
                    configureResult(firstChild);
                    borrow(pool, parent, borrowMethod);
                    returnChild(firstChild, returnMethod);
                    Check(early.Read(firstChild, pool) is { ReturnedBorrowOrdinal: 3, PlanBorrow: null }
                        && early.Read(secondChild, pool)?.PlanBorrow?.Ordinal == 2,
                        "An out-of-Appear reborrow reused prior plan authority or erased the sibling.");
                }
            }
            finally
            {
                if (scenario == "changed-array") fake.ReverseOwnedRendererPlans(array, plans.Reverse().ToArray());
                configureResult(IntPtr.Zero);
                configureBody(null);
                GC.KeepAlive(body);
            }
            state.Scene("Select");
            Check(early.Released && fake.ActiveRoots == baselineRoots, "The Appear receipt leaked roots after run withdrawal.");
        }
    }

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
        CheckEarlyExecute(module, voidHelper, fake, broker, state, earlyForRun, target, (playCaller, executeCaller),
            pool, child, borrow, borrowMethod, returnChild, returnMethod, invokeMethod, execute);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ConfigureOwnedExecuteTween(IntPtr method, uint markOver, IntPtr nestedTween);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OwnedExecuteTween(IntPtr manager, IntPtr tween, IntPtr method);

    private static void CheckEarlyExecute(IntPtr module, string helper, FakeNative fake, ExactHookBroker broker,
        GameEventState state, Func<NativeSeekRendererBorrowWindow> window, VerifiedHookTarget completionTarget,
        (IntPtr Play, IntPtr Execute) callers, IntPtr pool, IntPtr child, ExactHookBroker.RendererPoolBorrowReference1 borrow,
        IntPtr borrowMethod, ExactHookBroker.InstanceVoid returnChild, IntPtr returnMethod, IntPtr invokeMethod,
        ExactHookBroker.InstanceVoid callbackWithoutParent)
    {
        var (note, noteClass, planClass, array, plans, parent, otherChild) = fake.PrepareOwnedRendererAppear(pool, child);
        var (originalMetadata, tween, siblings, completionEvent) = fake.PrepareOwnedRendererTweenSample(extraSiblings: true);
        var manager = fake.GameplaySource;
        var metadata = originalMetadata with { ManagerClass = Marshal.ReadIntPtr(manager) };
        var appearTarget = new VerifiedHookTarget("owned.renderer-early-execute-appear", NativeLibrary.GetExport(module, "AppearExecuteOwned"),
            new IntPtr(0x77120), noteClass, ExactHookAbi.InstanceVoid);
        using var appearBinding = broker.Bind(appearTarget, _ => false, (_, _, _, _) => { });
        Private<ExactHookBroker.Entry>(appearBinding, "_entry").RendererAppearObservation = true;
        var appear = Export<ExactHookBroker.InstanceVoid>(module, "AppearExecuteOwned");
        var executeTarget = new VerifiedHookTarget("owned.renderer-early-execute", NativeLibrary.GetExport(module, "ExecuteTween"),
            new IntPtr(0x77128), metadata.ManagerClass, ExactHookAbi.OperationReference1Void);
        var execute = Export<OwnedExecuteTween>(module, "ExecuteTween");
        var configureExecute = Export<ConfigureOwnedExecuteTween>(module, "ConfigureExecuteTween");
        var configureAppear = Export<ConfigureOwnedCompletionBody>(module, "ConfigureAppearBody");
        var configureBody = Export<ConfigureOwnedCompletionBody>(module, "ConfigureCompletionBody");
        var configureBorrow = Export<ConfigureOwnedBorrowResult>(module, "ConfigureBorrowResult");
        const string variable = NativeSeekRendererBorrowWindow.ExecuteProbeVariable;
        var prior = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, null);
        var roots = fake.ActiveRoots;
        try
        {
            foreach (var scenario in new[] { "off", "before-seek", "no-parent", "no-store", "nested", "wrong-tween", "wrong-manager" })
                Run(scenario);
        }
        finally { Environment.SetEnvironmentVariable(variable, prior); }
        CheckInlineRendererStartEvents(module, helper, fake, broker, state, window, completionTarget, callers,
            pool, child, borrow, borrowMethod, returnChild, returnMethod, invokeMethod, appearTarget, (note, planClass, plans, parent, otherChild));

        void Run(string scenario)
        {
            state.Scene("Select");
            using var early = window();
            var appeared = early.AttachRequestedAppearObservation(broker, () => (appearTarget, planClass),
                new[] { "Rizline.exe", NativeSeekRendererBorrowWindow.AppearProbeArgument });
            Check(appeared, "The early combined fixture could not observe Appear.");
            early.AttachCompletionObservation(metadata, callers, () => callers, _ =>
            {
                var api = fake.GameplayApi;
                return new(tween, completionEvent, api.RetainExactObject(tween, metadata.TweenClass),
                    api.RetainExactObject(completionEvent, metadata.OnComplete.FieldClass),
                    siblings.Select(value => api.RetainExactObject(value, metadata.TweenClass)).ToArray());
            }, (capture, after, fault) =>
            {
                var binding = broker.BindNativeVoidObservation(completionTarget, () => new NativeVoidContextBridge(helper, new Logger()),
                    capture, after, fault);
                return (binding, broker.BindBoundaryProbe(completionTarget, (_, _, _) => { }, (_, _, _, _) => { }));
            });
            var configured = early.AttachRequestedExecuteObservation(metadata, (enter, exit, fault) =>
                broker.BindNativeOperationObservation(executeTarget, NativeOperationKind.Reference1,
                    () => new NativeOperationContextBridge(helper, NativeOperationKind.Reference1, new Logger()), enter, exit, fault),
                scenario == "off" ? new[] { "Rizline.exe" } : new[] { "Rizline.exe", NativeSeekRendererBorrowWindow.ExecuteProbeArgument });
            Check(configured == (scenario != "off"), "Execute observation did not obey its independent opt-in.");
            fake.SetOwnedRendererPlan(plans[0], IntPtr.Zero, false);
            fake.SetOwnedRendererPlan(plans[1], otherChild, true);
            Marshal.WriteByte(tween, 0xd8, 0);
            Marshal.WriteByte(siblings[0], 0xd8, 0);
            Marshal.WriteIntPtr(siblings[0], 0x90, completionEvent);
            var inFlightCredit = false;
            ExactHookBroker.InstanceVoid appearBody = (_, _) =>
            {
                configureBorrow(child);
                var result = borrow(pool, parent, borrowMethod);
                fake.SetOwnedRendererPlan(plans[0], result, true);
            };
            ExactHookBroker.InstanceVoid completionBody = (_, _) =>
            {
                returnChild(child, returnMethod);
                inFlightCredit |= early.Read(child, pool, tween, completionEvent)?.ExecuteReturn is not null;
            };
            configureAppear(appearBody);
            configureBody(completionBody);
            try
            {
                appear(note, appearTarget.MethodInfo);
                configureExecute(invokeMethod, scenario == "no-store" ? 0u : 1u, scenario == "nested" ? tween : IntPtr.Zero);
                if (scenario == "no-parent") callbackWithoutParent(completionEvent, invokeMethod);
                else execute(scenario == "wrong-manager" ? note : manager, scenario is "nested" or "wrong-tween" ? siblings[0] : tween,
                    executeTarget.MethodInfo);
                var result = early.Read(child, pool, tween, completionEvent);
                var expected = new SeekRendererPlanBorrow(1, note.ToInt64(), array.ToInt64(), 0, plans[0].ToInt64(), parent.ToInt64());
                Check(!inFlightCredit && result is { PlanBorrow: { } witnessed, ReturnedBorrowOrdinal: 1, CompletionReturnBorrowOrdinal: 1 }
                    && witnessed == expected && (scenario == "before-seek" ? result.ExecuteReturn is not null : result.ExecuteReturn is null),
                    "Early original association granted or lost an Execute receipt: " + scenario);
                if (result!.ExecuteReturn is { } executed)
                {
                    NativeRuntime.RootHandle? readerRoot = null;
                    var publications = 0;
                    try
                    {
                        var published = early.PublishExecuteManager(child, pool, executed, value =>
                        {
                            ++publications;
                            readerRoot = fake.GameplayApi.RetainExactObject(value, metadata.ManagerClass);
                        });
                        Check(published && publications == 1 && readerRoot?.Target == manager
                            && executed.PlanBorrow == expected && executed.Manager == manager.ToInt64()
                            && executed.Tween == tween.ToInt64() && executed.CompletionEvent == completionEvent.ToInt64()
                            && executed.OperationSequence != 0 && executed.ExecuteCompletionCaller == callers.Execute.ToInt64(),
                            "The Execute receipt did not transfer its actual manager into the independent reader's roots.");
                        Check(!early.PublishExecuteManager(child, pool, executed with { Manager = note.ToInt64() }, _ => ++publications)
                            && publications == 1, "A foreign manager was published using the actual Execute receipt.");
                    }
                    finally { readerRoot?.Dispose(); }
                    configureBody(null);
                    Check(!early.PublishExecuteManager(child, pool, executed, _ => execute(manager, tween, executeTarget.MethodInfo)),
                        "An extra exact Execute during publication left the old manager evidence valid.");
                    Check(early.Read(child, pool, tween, completionEvent) is { CompletionReturnBorrowOrdinal: 1, ExecuteReturn: null }
                        && !early.PublishExecuteManager(child, pool, executed, _ => ++publications) && publications == 1,
                        "An extra exact Execute left a stale post-original receipt.");
                }
            }
            finally
            {
                configureBody(null);
                configureAppear(null);
                configureBorrow(IntPtr.Zero);
                GC.KeepAlive(appearBody);
                GC.KeepAlive(completionBody);
            }
            state.Scene("Select");
            Check(early.Released && fake.ActiveRoots == roots, "The early Execute window leaked its actual manager or plan roots.");
        }
    }

    private static void CheckStockRendererCallbackInventory()
    {
        static NativeSingleExecutingList Calls(long list, params long[] rows)
            => new(1, list, list + 10, rows.Length, 4, rows);

        const string appearFlag = NativeSeekRendererBorrowWindow.AppearProbeArgument;
        const string executeFlag = NativeSeekRendererBorrowWindow.ExecuteProbeArgument;
        const string appearVariable = NativeSeekRendererBorrowWindow.AppearProbeVariable;
        const string executeVariable = NativeSeekRendererBorrowWindow.ExecuteProbeVariable;
        var previousAppear = Environment.GetEnvironmentVariable(appearVariable);
        var previousExecute = Environment.GetEnvironmentVariable(executeVariable);
        try
        {
            Environment.SetEnvironmentVariable(appearVariable, null);
            Environment.SetEnvironmentVariable(executeVariable, null);
            Check(StockRendererCallbackInventory.IsRequested(new[] { "Rizline.exe", appearFlag, executeFlag })
                && !StockRendererCallbackInventory.IsRequested(new[] { "Rizline.exe", appearFlag })
                && !StockRendererCallbackInventory.IsRequested(new[] { "Rizline.exe", executeFlag })
                && !StockRendererCallbackInventory.IsRequested(new[] { "Rizline.exe", appearFlag.ToUpperInvariant(), executeFlag }),
                "Callback inventory accepted a missing or non-exact process opt-in.");
            Environment.SetEnvironmentVariable(executeVariable, "1");
            Check(!StockRendererCallbackInventory.IsRequested(new[] { "Rizline.exe" })
                && StockRendererCallbackInventory.IsRequested(new[] { "Rizline.exe", appearFlag }),
                "Callback inventory bypassed or lost the other opt-in when enabled by environment.");
        }
        finally
        {
            Environment.SetEnvironmentVariable(appearVariable, previousAppear);
            Environment.SetEnvironmentVariable(executeVariable, previousExecute);
        }

        var cold = new NativeSingleEventGraph(1, 2, 3, true, true, Calls(4, 21, 22), Calls(5), Calls(6), Calls(7));
        var cached = cold with { CallsDirty = false, NeedsUpdate = false, PersistentCalls = Calls(5, 31, 32), ExecutingCalls = Calls(7, 31, 32) };
        Check(StockRendererEventInventory.CacheMismatch(cold, 2) is null
            && StockRendererEventInventory.CacheMismatch(cold with { NeedsUpdate = false }, 2) is null,
            "Unity constructor and ClearPersistent/deserialization cold shapes must both be accepted.");
        Check(StockRendererEventInventory.CacheMismatch(cached, 2) is null, "The actual persistent executing order was rejected.");
        var pending = cached with { NeedsUpdate = true, ExecutingCalls = Calls(7) };
        Check(StockRendererEventInventory.CacheMismatch(pending, 2) is null
            && StockRendererEventInventory.CacheMismatch(pending with { ExecutingCalls = Calls(7, 31) }, 2) is null
            && StockRendererEventInventory.CacheMismatch(pending with { ExecutingCalls = Calls(7, 31, 32) }, 2) is null,
            "A pending Unity executing snapshot must accept only empty or exact current prefix rows.");
        Check(StockRendererEventInventory.CacheMismatch(cached with { RuntimeCalls = Calls(6, 30) }, 2)
            == StockRendererEventCacheCondition.RuntimeListenersPresent, "A live runtime listener disappeared from the callback inventory.");
        Check(StockRendererEventInventory.CacheMismatch(cached with { ExecutingCalls = Calls(7, 31, 32, 30) }, 2)
            == StockRendererEventCacheCondition.CleanExecutingCountMismatch
            && StockRendererEventInventory.CacheMismatch(cached with { ExecutingCalls = Calls(7, 31) }, 2)
                == StockRendererEventCacheCondition.CleanExecutingCountMismatch,
            "A clean executing list accepted an extra or missing row.");
        Check(StockRendererEventInventory.CacheMismatch(cached with { ExecutingCalls = Calls(7, 32, 31) }, 2)
            == StockRendererEventCacheCondition.CleanExecutingOrderMismatch, "An altered clean executing order was accepted.");
        Check(StockRendererEventInventory.CacheMismatch(pending with { ExecutingCalls = Calls(7, 31, 32, 30) }, 2)
            == StockRendererEventCacheCondition.PendingExecutingCountExceedsPersistent
            && StockRendererEventInventory.CacheMismatch(pending with { ExecutingCalls = Calls(7, 32) }, 2)
                == StockRendererEventCacheCondition.PendingExecutingNotPersistentPrefix
            && StockRendererEventInventory.CacheMismatch(pending with { ExecutingCalls = Calls(7, 30) }, 2)
                == StockRendererEventCacheCondition.PendingExecutingNotPersistentPrefix,
            "A stale snapshot hid an extra, foreign or out-of-order executing listener.");
        Check(StockRendererEventInventory.CacheMismatch(cold with { CallsDirty = false }, 2)
            == StockRendererEventCacheCondition.MaterializedPersistentCountMismatch
            && StockRendererEventInventory.CacheMismatch(cached with { CallsDirty = true }, 2)
                == StockRendererEventCacheCondition.DirtyPersistentCacheNotEmpty,
            "A missing clean cache or cache in the middle of a dirty persistent rebuild was accepted.");
        Check(StockRendererEventInventory.CacheMismatch(cached with { PersistentGroupCalls = Calls(4, 21) }, 2)
            == StockRendererEventCacheCondition.SerializedCountMismatch
            && StockRendererEventInventory.CacheMismatch(cached with { RuntimeCalls = Calls(6) with { Count = 1 } }, 2)
                == StockRendererEventCacheCondition.LogicalCountMismatch,
            "Changed serialized count or contradictory logical count was accepted.");
        var padded = cached with
        {
            PersistentGroupCalls = Calls(4, 21, 22, 0, 0) with { Count = 2 },
            PersistentCalls = Calls(5, 31, 32, 0, 0) with { Count = 2 },
            RuntimeCalls = Calls(6, 45, 0) with { Count = 0 },
            ExecutingCalls = Calls(7, 31, 32, 46) with { Count = 2 }
        };
        Check(StockRendererEventInventory.CacheMismatch(padded, 2) is null,
            "The live two-listener shape was rejected because Unity retained spare capacity.");
        Check(StockRendererEventInventory.CacheMismatch(padded with
            { NeedsUpdate = true, ExecutingCalls = Calls(7, 31, 46, 47) with { Count = 1 } }, 2) is null,
            "Spare slots in a pending executing prefix were treated as listeners.");
        Check(StockRendererEventInventory.CacheMismatch(padded with
            { ExecutingCalls = Calls(7, 32, 31, 0, 0) with { Count = 2 } }, 2)
            == StockRendererEventCacheCondition.CleanExecutingOrderMismatch
            && StockRendererEventInventory.CacheMismatch(padded with
                { RuntimeCalls = padded.RuntimeCalls with { Count = -1 } }, 2) == StockRendererEventCacheCondition.LogicalCountMismatch,
            "Spare capacity concealed a reordered active listener or an invalid size.");
        var roles = new[] { new StockRendererCachedListener(31, 41, 51, 61), new StockRendererCachedListener(32, 42, 52, 62) };
        var snapshot = new StockRendererEventInventory(80, "test", cached, roles);
        Check(snapshot.Same(snapshot with { Graph = cached with { ExecutingCalls = Calls(7, 31, 32) } }),
            "Equal independently captured inventories differ.");
        Check(!snapshot.Same(snapshot with { Graph = cached with { RuntimeCalls = Calls(6) with { Version = 5 } } })
            && !snapshot.Same(snapshot with { CachedListeners = new[] { roles[0], roles[1] with { Receiver = 99 } } }),
            "Pairing ignored runtime-list version or changed leaf identity.");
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
    private IntPtr _ownedPlanArrayClass, _ownedPlanElementClass;
    internal (IntPtr Note, IntPtr NoteClass, IntPtr PlanClass, IntPtr Array, IntPtr[] Plans, IntPtr Parent, IntPtr OtherChild)
        PrepareOwnedRendererAppear(IntPtr pool, IntPtr firstChild)
    {
        const string planName = "InLevel.NoteInformation.NoteRenderer";
        var noteType = AddType("InLevel.NoteInformation", 18, false, 0x80);
        var planType = AddType(planName, 18, false, 0x40);
        var arrayType = AddType(planName + "[]", 29, false, IntPtr.Size);
        var parentType = AddType("UnityEngine.Transform", 18, false, 0x40);
        _ownedPlanElementClass = ClassOf(planType);
        _ownedPlanArrayClass = ClassOf(arrayType);
        var note = ObjectFor(noteType, 0x80);
        var parent = ObjectFor(parentType, 0x40);
        var array = ObjectFor(arrayType, 0x30);
        var plans = new[] { ObjectFor(planType, 0x40), ObjectFor(planType, 0x40) };
        var otherChild = ObjectFor(_boxedTypes[firstChild], 0x100);
        SetGameplayFieldForOwner("owned.return.parentPool", otherChild, pool);
        Field("owned.appear.array", noteType, "noteRenderers", arrayType, note, array, 0x60);
        Field("owned.appear.pool", planType, "pool", _boxedTypes[pool], plans[0], pool, 0x18);
        Field("owned.appear.child", planType, "poolChild", _boxedTypes[firstChild], plans[0], IntPtr.Zero, 0x20);
        Field("owned.appear.parent", planType, "poolChildTransformPlan", parentType, plans[0], parent, 0x28);
        Field("owned.appear.active", planType, "active", Boolean, plans[0], false, 0x30);
        foreach (var plan in plans)
        {
            SetGameplayFieldForOwner("owned.appear.pool", plan, pool);
            SetGameplayFieldForOwner("owned.appear.parent", plan, parent);
        }
        ReverseOwnedRendererPlans(array, plans.Reverse().ToArray());
        Add("il2cpp_class_get_rank", "Flags", nameof(OwnedRendererArrayRank));
        Add("il2cpp_class_get_element_class", "Ptr1", nameof(OwnedRendererArrayElementClass));
        Add("il2cpp_array_element_size", "ArrayElementSize", nameof(OwnedRendererArrayElementSize));
        Add("il2cpp_array_object_header_size", "ReferenceArrayHeaderSize", nameof(OwnedRendererArrayHeaderSize));
        Add("il2cpp_array_length", "ArraySize", nameof(OwnedRendererArrayLength));
        Add("il2cpp_array_get_byte_length", "ArraySize", nameof(OwnedRendererArrayBytes));
        Add("il2cpp_object_get_size", "ArraySize", nameof(OwnedRendererArrayObjectSize));
        return (note, ClassOf(noteType), ClassOf(planType), array, plans, parent, otherChild);

        IntPtr ObjectFor(IntPtr type, int size)
        {
            var value = Box(type, new byte[size]);
            Marshal.WriteIntPtr(value, ClassOf(type));
            return value;
        }
        void Field(string key, IntPtr ownerType, string name, IntPtr valueType, IntPtr owner, object value, int offset)
        {
            GameplayField(key, ownerType, name, valueType, owner, value);
            _fieldMetadata[_gameplayFields[key].Field] = (name, valueType, offset);
        }
    }

    internal void SetOwnedRendererPlan(IntPtr plan, IntPtr child, bool active)
    {
        SetGameplayFieldForOwner("owned.appear.child", plan, child);
        SetGameplayFieldForOwner("owned.appear.active", plan, active);
    }
    internal void ReverseOwnedRendererPlans(IntPtr array, IntPtr[] original)
    {
        Marshal.WriteIntPtr(array, 0x20, original[1]);
        Marshal.WriteIntPtr(array, 0x28, original[0]);
    }
    private uint OwnedRendererArrayRank(IntPtr cls) => cls == _ownedPlanArrayClass ? 1u : 0u;
    private IntPtr OwnedRendererArrayElementClass(IntPtr cls) => cls == _ownedPlanArrayClass ? _ownedPlanElementClass : IntPtr.Zero;
    private int OwnedRendererArrayElementSize(IntPtr _) => IntPtr.Size;
    private uint OwnedRendererArrayHeaderSize() => 0x20;
    private uint OwnedRendererArrayLength(IntPtr _) => 2;
    private uint OwnedRendererArrayBytes(IntPtr _) => 0x10;
    private uint OwnedRendererArrayObjectSize(IntPtr _) => 0x30;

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
        var tweenType = extraSiblings ? _ownedRendererTweenType : AddType("TweenInfo", 18, false, 0xe0);
        var eventType = extraSiblings ? _ownedRendererEventType : AddType("UnityEngine.Events.UnityEvent", 18, false, 0x40);
        (_ownedRendererTweenType, _ownedRendererEventType) = (tweenType, eventType);
        var tween = GameplayAllocate(0xe0);
        var siblings = Enumerable.Range(0, extraSiblings ? 3 : 1).Select(_ => GameplayAllocate(0xe0)).ToArray();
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
            GameplayField("owned.completion.over", tweenType, "isOver", Boolean, tween, false);
            var overField = _gameplayFields["owned.completion.over"].Field;
            _fieldMetadata[overField] = ("isOver", Boolean, 0xd8);
            ReadGameplayNativeField = (owner, field) => field == overField
                ? new[] { Marshal.ReadByte(owner, 0xd8) } : null;
        }
        SetGameplayFieldForOwner("owned.completion.enabled", tween, true);
        SetGameplayFieldForOwner("owned.completion.event", tween, callbackEvent);
        Marshal.WriteIntPtr(tween, 0x90, callbackEvent);
        Marshal.WriteByte(tween, 0xd8, 0);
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
