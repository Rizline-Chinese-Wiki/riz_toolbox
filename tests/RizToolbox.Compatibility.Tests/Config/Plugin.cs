using BepInEx;
using BepInEx.Unity.IL2CPP;

[BepInPlugin("fixture.riz.config", "Configuration", "1.1.0")]
public sealed class ConfigPlugin : BasePlugin
{
    public int Value { get; private set; }
    public override void Load()
    {
        Value = Config.Bind("General", "Value", 7, "Config round trip").Value;
        Config.Save();
    }
}
