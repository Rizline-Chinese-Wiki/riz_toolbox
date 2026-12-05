using System.Runtime.InteropServices;
using System.Security.Cryptography;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Core;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

internal static partial class ClockCodeProfileChecks
{
    internal static int RunMappedSteamClockBroker(string image, string dobby, string helper, string mode)
    {
        image = Path.GetFullPath(image);
        if (!image.StartsWith("D:\\riz-build-cache-next\\", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(image) != "GameAssembly.dll")
            throw new ArgumentException("The mapped broker check needs an isolated GameAssembly.dll evidence copy.");

        var module = LoadLibraryEx(image, IntPtr.Zero, 1); // No imports, DllMain or game calls.
        Ensure(module != IntPtr.Zero, "Could not map the new game image.");
        Ensure(GameplayClockCodeProfile.VerifyPristineReadOnly(module) == 27110683, "Expected the new Steam image.");
        using var api = new FakeNative();
        api.ConfigureGameplay();
        api.ConfigureMappedReadClock(module, newBuild: true);
        using var main = new MainThreadDispatcher();
        var provider = new ReadBackendProvider();
        GameplayNativeBackend CreateBackend() => new(api.GameplayApi, main, provider,
            gameAssemblyFingerprint: GameplayClockCodeProfile.Steam27110683Fingerprint);
        using var backend = CreateBackend();
        using var originalRead = backend.Capture();
        CheckMappedClockUnits(originalRead);

        var target = api.CreateMappedClockHookTarget();
        var broker = new ExactHookBroker(dobby, main, new TestLog());
        using var faulted = new ManualResetEventSlim();
        using var lease = BindMappedSteamClock(broker, target, module, helper, _ => faulted.Set());
        // The broker retains this mapped image for the life of the test process.
        Reject(() => GameplayClockCodeProfile.VerifyPristineReadOnly(module));
        Ensure(lease.OriginalAddress != IntPtr.Zero && lease.DobbyOriginalAddress != IntPtr.Zero
            && lease.OriginalBodyLength == 626 && lease.PatchedByteCount > 0,
            "The actual original and the installed patch are required.");

        var copied = (NativePlaybackGetTimeHookLease)typeof(object)
            .GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(lease, null)!;
        provider.Hook = copied;
        ExpectRaw(originalRead, "nowTime", "private registration");
        provider.Hook = lease;
        CheckMappedClockUnits(originalRead); // a late real receipt can adopt the existing clock profile

        using var initialized = CreateBackend();
        using var attachedRead = initialized.Capture();
        CheckMappedClockUnits(attachedRead);

        if (mode == "normal")
        {
            provider.Hook = null;
            ExpectRaw(originalRead, "nowTime", "no longer supplies");
            provider.Hook = lease;
            CheckMappedClockUnits(originalRead);

            var binding = new NativePlaybackBinding("steam-mapped-clock", 1, 1, 1, 11, 12, 13, 14, 15, 16,
                target.MethodInfo.ToInt64());
            var baseline = new NativePlaybackClock(binding, 100, 4, 1, 120);
            var publication = new NativePlaybackClockPublication(lease, baseline.Capture(), IntPtr.Add(module, 0x40134D),
                () => CheckMappedClockUnits(attachedRead));
            var clock = new NativePlaybackClock(binding, 100, 4, 1, 120, publication);
            using (var change = clock.PreparePausedRate(binding, 2))
            {
                change.Commit();
                Ensure(change.Confirm() && lease.ReadHealth().Revision == 2, "Native rate policy did not read back.");
                change.Restore();
                Ensure(change.ConfirmRestored() && lease.ReadHealth().Revision == 3, "Native rate policy restore did not read back.");
            }

            provider.Hook = copied;
            ExpectRaw(originalRead, "nowTime", "replaced its registered GetTime");
            provider.Hook = lease;
            ExpectRaw(originalRead, "nowTime", "replaced its registered GetTime");
            CheckMappedClockUnits(attachedRead);
            Ensure(lease.ReadHealth().OriginalCalls == 0, "A stock game method was executed.");
            lease.Dispose();
            ExpectRaw(attachedRead, "nowTime", "withdrawn");
        }
        else
        {
            var address = mode switch
            {
                "head" => target.Address,
                "tail" => IntPtr.Add(target.Address, 600),
                "original" => lease.DobbyOriginalAddress,
                "consumer" => IntPtr.Add(module, 0x401349),
                _ => throw new ArgumentException("Unknown mapped broker check.")
            };
            var baseline = Marshal.ReadByte(address);
            try
            {
                Write(address, (byte)(baseline ^ 1));
                using var scope = attachedRead.BeginClockRead();
                Ensure(attachedRead.ReadClock("nowTime").Unit == GameplayClockUnit.RawGameUnits,
                    "Changed mapped bytes supplied verified clock units.");
            }
            finally { Write(address, baseline); }
            Ensure(faulted.Wait(2000), "The broker did not notify its fault owner.");
            ExpectRaw(originalRead, "nowTime", "withdrawn");
            ExpectRaw(attachedRead, "nowTime", "withdrawn");
        }
        Ensure(api.ClockConverterCalls == 0 && api.GameplayCommandCalls == 0 && api.GameplayPitchWrites == 0,
            "The new read path entered a game command or writer.");
        Console.WriteLine($"Steam 27110683 {mode} mapped broker checks passed. Game methods and DllMain were not called.");
        return 0;
    }

    private static NativePlaybackGetTimeHookLease BindMappedSteamClock(ExactHookBroker broker, VerifiedHookTarget target,
        IntPtr module, string helper, Action<NativePlaybackSingleReturnFault> fault)
        => broker.BindPlaybackGetTime(target, module, GameplayClockCodeProfile.Steam27110683Fingerprint, 626,
            "baaa810d6f73e1c6c31535bf5f7a9d7af6eae87245f5f5952c1a4578c5383b1f", helper,
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(helper))).ToLowerInvariant(),
            () => throw new InvalidOperationException("Clock fixture may not execute any game method."), fault);

    private static void CheckMappedClockUnits(GameplayCapture capture)
    {
        using var read = capture.BeginClockRead();
        var chart = capture.ReadClock("nowTime");
        Ensure(chart.Unit == GameplayClockUnit.ChartCoordinates && capture.ReadClock("nowRealTime").Unit == GameplayClockUnit.Seconds,
            "The verified read did not retain the current chart and progress units.");
        Ensure(capture.ReadMapping(chart)?.BuildFingerprint == GameplayClockCodeProfile.Steam27110683Fingerprint,
            "The verified consumer did not return the pinned build.");
    }
}
