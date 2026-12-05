using System.Runtime.InteropServices;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

/// <summary>Static unit/consumer facts belong to this exact image, layout and executable method bodies.
/// This authorizes read-only conversion; it does not establish runtime calibration or a value-control ABI.</summary>
internal sealed class GameplayClockNativeProfile : ISeekChartNativeProfile, IGameplayClockReadProfile
{
    internal const string Fingerprint = "853d6530d694079cf1cd596b3362c5bcb647da211541a008d7463999bc5b1b79";
    private readonly IntPtr _module;
    internal IntPtr ModuleBase => _module;
    internal int ProgressUpdateReturnRva => _code.ProgressUpdateReturnRva;
    internal IntPtr GetTimeMethodInfo { get; }
    internal VerifiedHookTarget GetTimeHookTarget { get; }
    private readonly GameplayClockCodeProfile _code;
    internal IntPtr InformationClass { get; }
    internal IntPtr ProgressClass { get; }
    internal IntPtr ChartClass { get; }
    internal string UnitEvidence { get; }
    IntPtr IGameplayClockReadProfile.InformationClass => InformationClass;
    IntPtr IGameplayClockReadProfile.ProgressClass => ProgressClass;
    IntPtr IGameplayClockReadProfile.ChartClass => ChartClass;
    string IGameplayClockReadProfile.BuildFingerprint => _code.ImageSha256;
    string IGameplayClockReadProfile.UnitEvidence => UnitEvidence;

    IntPtr ISeekChartNativeProfile.ChartClass => ChartClass;
    IntPtr ISeekChartNativeProfile.ProgressClass => ProgressClass;
    void ISeekChartNativeProfile.VerifyCurrent()
    {
        VerifyModule();
        _code.VerifySeekChart();
        VerifyModule();
    }

    internal GameplayClockNativeProfile(NativeRuntime api, IntPtr information, NativePlaybackGetTimeHookLease? getTimeHook = null,
        NativePlaybackFilePreparation.PreparedFiles? preparedFiles = null)
    {
        _module = RequireMappedModule();
        _code = GameplayClockCodeProfile.ForMetadata(_module, preparedFiles);
        UnitEvidence = $"Pinned GameAssembly {_code.ImageSha256}. ProgressControl.Update writes progress seconds to nowRealTime/nowSyncedTime and maps nowTime through RealTimeToChartTime. Chart conversions use BPM/60 and bpmShift segments. Runtime calibration is unverified.";
        InformationClass = information;
        ProgressClass = api.Class("Assembly-CSharp.dll", "InLevel", "ProgressControl");
        ChartClass = api.Class("Assembly-CSharp.dll", "InLevel", "Chart");
        VerifyFieldLayouts(api, information, ProgressClass, ChartClass);
        RequireMethod(api, ProgressClass, "RealTimeToChartTime", new[] { "System.Double" }, "System.Single", _code.RealToChartRva);
        RequireMethod(api, ProgressClass, "ChartTimeToRealTime", new[] { "System.Double" }, "System.Single", _code.ChartToRealRva);
        RequireMethod(api, ProgressClass, "Update", Array.Empty<string>(), "System.Void", _code.UpdateRva);
        RequireMethod(api, ChartClass, "get_ChartDelay", Array.Empty<string>(), "System.Single", _code.ChartDelayRva);
        var player = api.Class("Assembly-CSharp.dll", "Pigeon.MUGToolkit.Core", "MUGMusicPlayer");
        GetTimeMethodInfo = RequireMethod(api, player, "GetTime", Array.Empty<string>(), "System.Single", _code.GetTimeEntryRva);
        GetTimeHookTarget = new("gameplay.music-player.GetTime", IntPtr.Add(_module, _code.GetTimeEntryRva),
            GetTimeMethodInfo, player, ExactHookAbi.InstanceSingleReturn0);
        if (getTimeHook is null) _code.VerifyCurrent();
        else _code.AttachGetTimeHook(getTimeHook, GetTimeMethodInfo);
        VerifyModule();
    }

    internal static void VerifyFieldLayouts(NativeRuntime api, IntPtr information, IntPtr progress, IntPtr chart)
    {
        foreach (var (field, offset) in new[] { ("nowTime", 0xb0), ("nowRealTime", 0xb4), ("nowSyncedTime", 0xb8) })
            api.RequireInstanceFieldLayout(information, field, "System.Single", offset);
        api.RequireInstanceFieldLayout(information, "progressControl", "InLevel.ProgressControl", 0x28);
        api.RequireInstanceFieldLayout(information, "chart", "InLevel.Chart", 0x88);
        api.RequireInstanceFieldLayout(progress, "levelInformation", "InLevel.LevelInformation", 0x20);
        api.RequireInstanceFieldLayout(progress, "prepareToPlay", "System.Boolean", 0x40);
        api.RequireInstanceFieldLayout(progress, "isPlaying", "System.Boolean", 0x42);
        api.RequireInstanceFieldLayout(progress, "_offset", "System.Double", 0x48);
        api.RequireInstanceFieldLayout(progress, "_nowTime", "System.Double", 0x50);
        api.RequireInstanceFieldLayout(progress, "timeReady", "System.Boolean", 0x65);
        api.RequireInstanceFieldLayout(chart, "chartDelayMs", "System.Int32", 0x14);
        api.RequireInstanceFieldLayout(chart, "bPM", "System.Single", 0x30);
        api.RequireInstanceFieldLayout(chart, "bpmShifts", "System.Collections.Generic.List<InLevel.KeyPoint>", 0x38);
    }

    private IntPtr RequireMethod(NativeRuntime api, IntPtr cls, string name, string[] parameters, string returns, int rva)
        => RequireClockMethod(api, _module, cls, name, parameters, returns, rva);

    internal static IntPtr RequireClockMethod(NativeRuntime api, IntPtr module, IntPtr cls, string name,
        string[] parameters, string returns, int rva)
    {
        var method = api.InspectDeclaredMethod(cls, name, parameters, returns, module);
        if (method.Entry?.Rva != rva || method.GenericMethod || method.InflatedMethod || (method.Flags & 0x10) != 0)
            throw new UnsupportedSignatureException("The exact clock method metadata/entry differs: " + name);
        return method.MethodInfo;
    }

    /// <summary>Only a broker-issued lease can account for the intentionally changed GetTime head.
    /// The full original body must match the pinned image. Withdrawal never falls back to the
    /// unhooked profile or revives an obsolete hook owner.</summary>
    internal void AttachGetTimeHook(NativePlaybackGetTimeHookLease lease)
    {
        VerifyModule();
        _code.AttachGetTimeHook(lease, GetTimeMethodInfo);
    }

    internal void AttachStockSourceGroup(PlaybackSourceGroupLease group, NativePlaybackStockCodeProfile stock,
        NativeRuntime.NativePlaybackStockTargets targets)
    {
        VerifyModule();
        stock.AttachSourceGroup(group, targets, _code, GetTimeMethodInfo);
    }

    internal void VerifyCurrent()
    {
        VerifyModule();
        _code.VerifyCurrent();
    }

    internal void VerifyWithSourceGroup(PlaybackSourceGroupLease group, NativePlaybackStockCodeProfile stock)
    {
        VerifyModule();
        stock.VerifyAttachedGroup(group, _code);
    }

    internal void VerifyOperation()
    {
        VerifyModule();
        _code.VerifyOperation();
        VerifyModule();
    }

    internal void VerifyOperation(NativePlaybackGetTimeHookLease expectedHook)
    {
        VerifyModule();
        _code.VerifyOperation(expectedHook);
        VerifyModule();
    }

    internal void VerifyReadOnlyBodies() => _code.VerifyReadOnlyBodies();

    private void VerifyModule()
    {
        if (GetModuleHandle("GameAssembly.dll") != _module) throw new UnsupportedSignatureException("The clock semantics module changed.");
    }

    internal static IntPtr RequireMappedModule()
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            throw new UnsupportedSignatureException("Clock semantics require the pinned Windows x64 image.");
        var module = GetModuleHandle("GameAssembly.dll");
        return module != IntPtr.Zero ? module : throw new UnsupportedSignatureException("The actual GameAssembly image is absent.");
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
}
