using System.Runtime.InteropServices;
using System.Text.Json;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime.Hooks;

internal static partial class StartChecks
{
    private static int RunSeekStartObserverBody(string[] args)
    {
        const string mode = "seek-start-observer-body";
        try
        {
            Check(args.Length == 3, "Expected the mode, copied pinned GameAssembly.dll and inspected Dobby DLL.");
            var path = Path.GetFullPath(args[1]);
            Check(Path.GetFileName(path).Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase),
                "Expected an isolated GameAssembly.dll.");
            var fingerprint = Hash(path);
            var image = NativeFirstInstallImageProfile.FromHash(fingerprint);
            var updated = fingerprint == NativeFirstInstallImageProfile.Steam27110683;
            var startRva = updated ? ExactHookBroker.UpdatedLevelStartBodyRva : ExactHookBroker.LevelStartBodyRva;
            var bodyLength = updated ? ExactHookBroker.UpdatedLevelStartBodyLength : ExactHookBroker.LevelStartBodyLength;
            var module = SeekProgressLoadLibraryEx(path, IntPtr.Zero, 1); // Never resolve imports, call DllMain or execute a game method.
            Check(module != IntPtr.Zero, "Could not map the pinned source code into this isolated fixture process.");
            var address = IntPtr.Add(module, startRva);
            // The game image does not initialize IL2CPP in this child. Provide the exact
            // metadata shape without entering the image. A permanent broker owns these
            // process-lifetime test allocations just as it owns the real detour.
            var metadata = Marshal.AllocHGlobal(Marshal.SizeOf<HookTargetValidation.MethodInfo2022>());
            var name = Marshal.StringToHGlobalAnsi("Start");
            var declaringClass = Marshal.AllocHGlobal(8);
            var returnType = Marshal.AllocHGlobal(8);
            Marshal.StructureToPtr(new HookTargetValidation.MethodInfo2022
            {
                MethodPointer = address, VirtualMethodPointer = address, Name = name,
                Class = declaringClass, ReturnType = returnType, Flags = 0x81
            }, metadata, false);
            void Verify() => NativeSeekTargetNativeProfile.VerifyLevelStartBody(module, metadata, declaringClass, image);

            Check(!ExactHookBroker.TryVerifyLevelStartOriginalBody(module, metadata, declaringClass, startRva),
                "A cold body must not claim a published broker detour.");
            Verify();
            var coldEntry = Marshal.ReadByte(address);
            RejectChangedByte(address, Verify, "An unknown entry rewrite acquired authority without a broker owner.");
            var broker = new ExactHookBroker(Path.GetFullPath(args[2]), new Main(), new Logger());
            var target = new VerifiedHookTarget("local.initialization.start", address, metadata, declaringClass, ExactHookAbi.InstanceVoid);
            using var observer = broker.ObserveLevelStart<IDisposable>(target, _ => throw new InvalidOperationException("The game must not execute."),
                _ => throw new InvalidOperationException("The game must not execute."), _ => throw new InvalidOperationException("The game must not execute."));
            Check(Marshal.ReadByte(address) != coldEntry && broker.ReadActualPlaybackDobbyCallCounts() == (1, 1),
                "The real broker must install one physical branch through actual Prepare/Commit.");
            Check(ExactHookBroker.TryVerifyLevelStartOriginalBody(module, metadata, declaringClass, startRva),
                "The broker did not prove its exact installed original.");
            var other = NativeFirstInstallImageProfile.FromHash(updated
                ? NativeFirstInstallImageProfile.Steam25977441 : NativeFirstInstallImageProfile.Steam27110683);
            Reject(() => NativeSeekTargetNativeProfile.VerifyLevelStartBody(module, metadata, declaringClass, other),
                "The image admitted the other version's original body proof.");
            Verify();
            Reject(() => NativeSeekTargetNativeProfile.VerifyLevelStartBody(module, IntPtr.Add(metadata, 8), declaringClass, image),
                "Another MethodInfo borrowed the installed Start proof.");
            Reject(() => NativeSeekTargetNativeProfile.VerifyLevelStartBody(module, metadata, IntPtr.Add(declaringClass, 8), image),
                "Another class borrowed the installed Start proof.");

            var bodyTail = IntPtr.Add(address, bodyLength - 1);
            RejectChangedByte(bodyTail, Verify, "A rewrite outside the detour escaped the reconstructed whole-body check.");
            Verify();
            Check(observer.Describe() is { NativeCalls: 0, OriginalCalls: 0 }, "Validation unexpectedly executed a game method.");
            observer.Dispose();
            Check(ExactHookBroker.TryVerifyLevelStartOriginalBody(module, metadata, declaringClass, startRva),
                "The permanent exact branch remains verifiable after logical observer disposal.");
            RejectChangedByte(address, Verify, "An altered installed branch borrowed its old preimage.");
            Reject(Verify, "A failed live branch proof was revived by restoring the entry byte.");
            Check(Hash(path) == fingerprint, "The test changed the game image on disk.");
            Console.WriteLine(JsonSerializer.Serialize(new { mode, passed = true, fingerprint, startRva, checks = _checks, gameExecuted = false }));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Console.WriteLine(JsonSerializer.Serialize(new { mode, passed = false, checks = _checks, error = error.Message }));
            return 1;
        }
    }

    private static void RejectChangedByte(IntPtr address, Action verify, string reason)
    {
        var original = Marshal.ReadByte(address);
        var protection = LowerImageGuardProtection(address);
        LowerImageGuardWriteByte(address, (byte)(original ^ 1), protection);
        try { Reject(verify, reason); }
        finally { LowerImageGuardWriteByte(address, original, protection); }
    }
}
