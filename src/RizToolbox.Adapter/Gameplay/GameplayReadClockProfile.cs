using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

internal interface IGameplayClockReadProfile
{
    IntPtr InformationClass { get; }
    IntPtr ProgressClass { get; }
    IntPtr ChartClass { get; }
    string BuildFingerprint { get; }
    string UnitEvidence { get; }
}

/// <summary>Field and method identity for the new build's read-only clock snapshot.</summary>
internal sealed class GameplayReadClockProfile : IGameplayClockReadProfile
{
    private readonly NativeRuntime _api;
    private readonly IntPtr _module, _controller, _controllerBase, _player;
    private readonly GameplayClockCodeProfile.ReadCode _code;
    private NativePlaybackGetTimeHookLease? _getTimeHook;

    public IntPtr InformationClass { get; }
    public IntPtr ProgressClass { get; }
    public IntPtr ChartClass { get; }
    public string BuildFingerprint => GameplayClockCodeProfile.Steam27110683Fingerprint;
    public string UnitEvidence => "Steam build 27110683: ProgressControl.Update writes chart coordinates to nowTime "
        + "and progress seconds to nowRealTime/nowSyncedTime. Getter and field layouts match the mapped image.";

    internal GameplayReadClockProfile(NativeRuntime api, IntPtr information, IntPtr controller,
        NativePlaybackGetTimeHookLease? hook = null)
    {
        _api = api;
        _module = GameplayClockNativeProfile.RequireMappedModule();
        _code = GameplayClockCodeProfile.ReadCode.Open(_module);
        if (_code.Build != 27110683)
            throw new UnsupportedSignatureException("The runtime clock snapshot requires the exact Steam 27110683 image.");

        InformationClass = information;
        _controller = controller;
        _controllerBase = api.Class("Assembly-CSharp.dll", "", "InLevelController");
        ProgressClass = api.Class("Assembly-CSharp.dll", "InLevel", "ProgressControl");
        ChartClass = api.Class("Assembly-CSharp.dll", "InLevel", "Chart");
        _player = api.Class("Assembly-CSharp.dll", "Pigeon.MUGToolkit.Core", "MUGMusicPlayer");
        if (hook is not null) AttachGetTimeHook(hook);
    }

    internal void AttachGetTimeHook(NativePlaybackGetTimeHookLease hook)
    {
        if (_getTimeHook is not null)
            throw new UnsupportedSignatureException("The read clock profile already has a registered GetTime owner.");
        var method = VerifyMetadata();
        _code.VerifyGetTimeOriginal(hook, method);
        _code.VerifyCurrent(hook, method);
        _getTimeHook = hook;
    }

    internal void VerifyCurrent() => _code.VerifyCurrent(_getTimeHook, VerifyMetadata());

    private IntPtr VerifyMetadata()
    {
        _api.RequireInstanceFieldLayout(_controllerBase, "LevelInformation", "InLevel.LevelInformation", 0x28);
        if (_api.Field(_controller, "LevelInformation") != _api.Field(_controllerBase, "LevelInformation"))
            throw new UnsupportedSignatureException("The controller does not inherit the exact LevelInformation clock field.");
        GameplayClockNativeProfile.VerifyFieldLayouts(_api, InformationClass, ProgressClass, ChartClass);
        _api.RequireInstanceFieldLayout(ProgressClass, "<MusicPlayer>k__BackingField", "Pigeon.MUGToolkit.Core.MUGMusicPlayer", 0x38);

        Require(ProgressClass, "Update", "System.Void", _code.UpdateRva);
        Require(ProgressClass, "RealTimeToChartTime", "System.Single", _code.RealToChartRva, "System.Double");
        Require(ProgressClass, "ChartTimeToRealTime", "System.Single", _code.ChartToRealRva, "System.Double");
        Require(ChartClass, "get_ChartDelay", "System.Single", _code.ChartDelayRva);
        return Require(_player, "GetTime", "System.Single", _code.GetTimeRva);

        IntPtr Require(IntPtr cls, string name, string returns, int rva, params string[] parameters)
            => GameplayClockNativeProfile.RequireClockMethod(_api, _module, cls, name, parameters, returns, rva);
    }

    internal void VerifyReceivers(IntPtr controller, IntPtr information, IntPtr progress)
    {
        if (_api.ObjectClass(controller) != _controller
            || _api.ObjectClass(information) != InformationClass
            || _api.ObjectClass(progress) != ProgressClass)
            throw new UnsupportedSignatureException("The clock sample does not have the exact controller, information and progress classes.");
    }
}
