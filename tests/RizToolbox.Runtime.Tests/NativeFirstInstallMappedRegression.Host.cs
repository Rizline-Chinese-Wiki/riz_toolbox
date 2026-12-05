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
        if (!originalBuild)
            TickCheck(Rejected<UnsupportedSignatureException>(() => producer.RequirePlaybackGroupAdoptionEvidence()),
                "The new host profile also admitted the old advanced playback profile.");

        var ticks = 0;
        var bridge = new RuntimeBridge("Assembly-CSharp.dll", "", "GameManager", "Update",
            (_, _) => ticks++, new MappedHostLogger());
        bridge.Start();
        TickCheck(bridge.IsReady && ticks == 0, "RuntimeBridge did not adopt the mapped producer: " + bridge.StartupFailureDetail);
        TickCheck(Hash(gamePath) == gameHash && Hash(helperPath) == helperHash && Hash(dobbyPath) == DobbyFingerprint,
            "A mapped host fixture changed an input file.");
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            buildId = originalBuild ? 25977441 : 27110683,
            nativeWrites = packet.Listener.Common.WritesStarted,
            managedTransportAttached = bridge.IsReady,
            differentBuildRejected = true,
            unityTicks = ticks
        }));
        GC.KeepAlive(bridge);
        return 0;
    }

    private sealed class MappedHostLogger : ILogger
    {
        public void Log(LogLevel level, string message, Exception? exception = null) { }
    }
}
