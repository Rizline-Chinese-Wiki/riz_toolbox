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
            Check(args.Length == 3, "Expected mode, exact owned or copied pinned image, and inspected Dobby.");
            var path = Path.GetFullPath(args[1]);
            if (mapped) CheckMappedRendererReturn(path, args[2]);
            else CheckOwnedRendererReturn(path, args[2]);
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
        Check(Hash(path) == NativeSeekRendererProfile.Fingerprint, "The stock input changed on disk.");
    }

    private sealed class RendererReturnLogger : ILogger
    {
        public void Log(LogLevel level, string message, Exception? error = null) => Console.Error.WriteLine(message + (error is null ? "" : " " + error.Message));
    }

    private static void CheckOwnedRendererReturn(string path, string dobby)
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
        fake.ReleaseUnityBackingStorage();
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
