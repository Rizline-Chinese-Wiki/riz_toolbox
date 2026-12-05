using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text.Json;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

internal static partial class NativeFirstInstallMappedRegression
{
    internal static int RunMappedHost(string gamePath, string dobbyPath)
    {
        gamePath = Path.GetFullPath(gamePath);
        dobbyPath = Path.GetFullPath(dobbyPath);
        var gameHash = Hash(gamePath);
        var imageProfile = NativeFirstInstallImageProfile.FromHash(gameHash);
        var originalBuild = ReferenceEquals(imageProfile, NativeFirstInstallImageProfile.Original);
        var mismatchedProfile = NativeFirstInstallImageProfile.FromHash(originalBuild
            ? NativeFirstInstallImageProfile.Steam27110683 : NativeFirstInstallImageProfile.Steam25977441);
        var helperPath = Path.Combine(AppContext.BaseDirectory, "RizToolbox.JudgeContext.dll");
        TickCheck(Hash(dobbyPath) == DobbyFingerprint, "Expected the pinned Dobby fixture.");
        TickCheck(GetModuleHandle("GameAssembly.dll") == IntPtr.Zero && GetModuleHandle(helperPath) == IntPtr.Zero,
            "The mapped test requires a fresh process.");
        var helperHash = Hash(helperPath);
        var helper = NativeLibrary.Load(helperPath);
        // Map the official executable sections and unwind table without calling
        // DllMain, initializing IL2CPP, or running a Unity scene.
        var module = LoadLibraryEx(gamePath, IntPtr.Zero, 1);
        TickCheck(module != IntPtr.Zero && module == GetModuleHandle("GameAssembly.dll"), "Could not map GameAssembly.");
        var initialize = NativeLibrary.GetExport(module, "il2cpp_init");
        var before = Export<BeforeNative>(helper, "RizFirstInstall_BeforeIl2CppInit");
        TickCheck(before(initialize, dobbyPath) == 1, "The mapped native producer did not publish Ready.");

        var producer = NativeFirstInstall.RequireReady();
        var packet = producer.OperationPublication;
        TickCheck(producer.Module == module && packet.Listener.Common.WritesStarted == 64,
            "The managed host did not retain the loaded 64-write producer.");
        TickCheck(!NativeOperationPublication.HasShape(packet, mismatchedProfile),
            "The other supported build accepted this producer's receipt.");
        var membership = producer.RequirePlaybackGroupAdoptionEvidence();
        var ranges = membership.ImageRanges();
        TickCheck(membership.Module == module && membership.Epoch == 1 && ranges.Length == 64
            && membership.ImageSha256 == gameHash && membership.ImageSha256 != mismatchedProfile.ImageSha256,
            "The managed playback member did not retain the exact loaded image and native receipt.");
        VerifyMappedMembershipBytes(membership, module, gamePath, imageProfile);
        membership.VerifyRuntimeOwnership();

        var ticks = 0;
        var bridge = new RuntimeBridge("Assembly-CSharp.dll", "", "GameManager", "Update",
            (_, _) => ticks++, new MappedHostLogger());
        bridge.Start();
        TickCheck(bridge.IsReady && ticks == 0, "RuntimeBridge did not adopt the mapped producer: " + bridge.StartupFailureDetail);
        membership.VerifyRuntimeOwnership();
        TickCheck(ReferenceEquals(membership, producer.RequirePlaybackGroupAdoptionEvidence()),
            "Attaching managed transport replaced the private playback member.");

        // Only edit the copy-on-write executable mapping after normal adoption.
        // Restoring the byte must not revive the now-untrusted publisher.
        var address = IntPtr.Add(module, imageProfile.UnityRva);
        var installed = Marshal.ReadByte(address);
        SetMappedByte(address, (byte)(installed ^ 1));
        try
        {
            TickCheck(Rejected<UnsupportedSignatureException>(membership.VerifyCurrent),
                "The playback member accepted a foreign edit in an installed range.");
        }
        finally
        {
            SetMappedByte(address, installed);
        }
        TickCheck(Rejected<UnsupportedSignatureException>(() => producer.RequirePlaybackGroupAdoptionEvidence()),
            "A restored foreign write revived an invalidated publisher.");
        TickCheck(Hash(gamePath) == gameHash && Hash(helperPath) == helperHash && Hash(dobbyPath) == DobbyFingerprint,
            "A mapped host fixture changed an input file.");
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            buildId = originalBuild ? 25977441 : 27110683,
            nativeWrites = packet.Listener.Common.WritesStarted,
            playbackMemberSha256 = membership.ImageSha256,
            attestedRanges = ranges.Length,
            playbackMemberEpoch = membership.Epoch,
            foreignEditRejected = true,
            publisherStillInvalidated = true,
            managedTransportAttached = bridge.IsReady,
            differentBuildRejected = true,
            unityTicks = ticks
        }));
        GC.KeepAlive(bridge);
        return 0;
    }

    private static void VerifyMappedMembershipBytes(NativeFirstInstall.PlaybackMembership membership,
        IntPtr module, string gamePath, NativeFirstInstallImageProfile profile)
    {
        var rva = profile.UnityRva;
        var length = profile.UnityEndRva - rva;
        using var file = File.OpenRead(gamePath);
        using var pe = new PEReader(file);
        var original = pe.GetSectionData(rva).GetContent(0, length).ToArray();
        var mapped = new byte[length];
        Marshal.Copy(IntPtr.Add(module, rva), mapped, 0, length);
        TickCheck(!mapped.AsSpan().SequenceEqual(original), "The fixture body had no installed native writes.");
        var wrongBaseline = (byte[])original.Clone();
        wrongBaseline[0] ^= 1;
        TickCheck(Rejected<UnsupportedSignatureException>(() => membership.ComposeIntoPinnedFile((uint)rva, wrongBaseline)),
            "A mismatched file baseline accepted a native write.");
        membership.ComposeIntoPinnedFile((uint)rva, original);
        TickCheck(mapped.AsSpan().SequenceEqual(original), "The private member did not compose the actual installed body.");
    }

    private static void SetMappedByte(IntPtr address, byte value)
    {
        if (!VirtualProtectMappedHost(address, 1, 0x40, out var old))
            throw new InvalidOperationException("Cannot change the isolated mapping protection.");
        try { Marshal.WriteByte(address, value); }
        finally
        {
            if (!VirtualProtectMappedHost(address, 1, old, out _))
                throw new InvalidOperationException("Cannot restore the isolated mapping protection.");
        }
    }

    [DllImport("kernel32", EntryPoint = "VirtualProtect")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool VirtualProtectMappedHost(IntPtr address, nuint size, uint protection, out uint old);

    private sealed class MappedHostLogger : ILogger
    {
        public void Log(LogLevel level, string message, Exception? exception = null) { }
    }
}
