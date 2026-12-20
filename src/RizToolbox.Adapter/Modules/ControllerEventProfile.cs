using System.Runtime.InteropServices;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Modules;

/// <summary>The controller entries below have the same metadata and RVAs in both
/// supported images. No other callers or engine offsets are inferred from that.</summary>
internal static class ControllerEventProfile
{
    // Use the same declaring type, signature and image offsets for public
    // observation and the stricter lifecycle postconditions. Never infer an
    // accepted state transition from these calls alone.
    internal sealed record Method(string Type, string Name, int Rva, ExactHookAbi Abi = ExactHookAbi.InstanceVoid)
    {
        internal VerifiedHookTarget Resolve(NativeRuntime api, IntPtr module, string id, IntPtr declaringClass)
            => api.ResolveExactHook(id, module, declaringClass, Name, Abi == ExactHookAbi.InstanceEnum32SingleVoid
                ? new[] { "InLevelController.JudgeType", "System.Single" } : Array.Empty<string>(), Rva, Abi);
    }

    private const string Controller = "NormalModeInLevelController";
    internal static readonly Method Judge = new(Controller, "GetJudge", 0x3C0310, ExactHookAbi.InstanceEnum32SingleVoid);
    internal static readonly Method Pause = new(Controller, "Pause", 0x3A2410);
    internal static readonly Method Resume = new(Controller, "Resume", 0x3A2440);
    internal static readonly Method Retry = new(Controller, "Retry", 0x3C1310);
    internal static readonly Method Back = new("PauseUIControl", "Back", 0x3C3A50);
    internal static readonly Method Skip = new(Controller, "Skip", 0x3C17D0);

    internal static bool Supports(string fingerprint, string unityVersion) =>
        unityVersion == "2022.3.62f2" && fingerprint is
            NativeFirstInstallImageProfile.Steam25977441 or NativeFirstInstallImageProfile.Steam27110683;

    internal static bool Matches(AdapterBuildProfile profile)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            !Supports(profile.GameAssemblySha256, profile.UnityVersion)) return false;
        var module = GetModuleHandle("GameAssembly.dll");
        return module != IntPtr.Zero &&
            FileHash.ComputeSha256(NativePlaybackExecutableSeal.ModulePath(module)) == profile.GameAssemblySha256;
    }

    // Retry needs only these four fields. Back and Skip also require termination
    // and ownership. Keep each guard local to the operation it protects.
    internal static void RequirePause(NativeRuntime api, IntPtr controller, bool terminal)
    {
        var pause = api.Class("Assembly-CSharp.dll", "", "PauseUIControl");
        api.RequireInstanceFieldLayout(controller, "LevelInformation", "InLevel.LevelInformation", 0x28);
        api.RequireInstanceFieldLayout(controller, "pauseUIControl", "PauseUIControl", 0xb0);
        api.RequireInstanceFieldLayout(pause, "_pausing", "System.Boolean", 0xb4);
        api.RequireInstanceFieldLayout(pause, "_over", "System.Boolean", 0xc0);
        if (!terminal) return;
        api.RequireInstanceFieldLayout(pause, "normalModeInLevelController", "NormalModeInLevelController", 0x20);
        api.RequireInstanceFieldLayout(pause, "_terminated", "System.Boolean", 0xc1);
        api.RequireInstanceFieldLayout(controller, "_crashed", "System.Boolean", 0x50);
        api.RequireInstanceFieldLayout(controller, "_skip", "System.Boolean", 0x51);
        var info = api.Class("Assembly-CSharp.dll", "InLevel", "LevelInformation");
        api.RequireInstanceFieldLayout(info, "levelOver", "System.Boolean", 0xc0);
        api.RequireInstanceFieldLayout(info, "crashed", "System.Boolean", 0xc1);
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string name);
}
