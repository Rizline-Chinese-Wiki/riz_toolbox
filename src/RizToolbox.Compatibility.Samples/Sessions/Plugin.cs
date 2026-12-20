using BepInEx;
using BepInEx.Unity.IL2CPP;
using RizToolbox.Compatibility.BepInEx;

namespace RizToolbox.Be789;

[BepInPlugin("riz.observer.sessions", "RizToolbox session events", "1.0.0")]
public sealed class Sessions : BasePlugin
{
    public override void Load()
    {
        RizEvents.SceneChanged += scene => RizEvents.Report($"Scene {scene.SceneGeneration} {scene.Scene}");
        RizEvents.RunStarted += run => RizEvents.Report($"Started {run.RunId}");
    }
}
