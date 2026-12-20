using BepInEx;
using BepInEx.Unity.IL2CPP;
using RizToolbox.Compatibility.BepInEx;

namespace RizToolbox.Be789;

[BepInPlugin("riz.observer.settings", "RizToolbox observer preferences", "1.0.0")]
public sealed class Settings : BasePlugin
{
    public bool ShowScore { get; private set; }

    public override void Load()
    {
        ShowScore = Config.Bind("Report", "ShowScore", false,
            "Include a score in the local developer log only for a result linked to an observed start.").Value;
        RizEvents.Report($"Settings loaded, ShowScore={ShowScore}.");
    }
}
