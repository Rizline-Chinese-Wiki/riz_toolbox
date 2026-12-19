using BepInEx;
using BepInEx.Unity.IL2CPP;
using RizToolbox.Compatibility.BepInEx;

[BepInPlugin("fixture.riz.events", "Callbacks", "1.0.0")]
public sealed class EventPlugin : BasePlugin
{
    public int Count { get; private set; }
    public string? Last { get; private set; }
    public override void Load()
    {
        RizEvents.RunStarted += run => { Last = run.RunId; Count++; };
        RizEvents.SceneChanged += _ => throw new InvalidOperationException("controlled observer failure");
        RizEvents.SceneChanged += _ => Count++;
    }
}
