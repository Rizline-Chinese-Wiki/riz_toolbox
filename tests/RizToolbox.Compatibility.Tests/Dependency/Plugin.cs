using BepInEx;
using BepInEx.Unity.IL2CPP;

[BepInPlugin("fixture.riz.dependent", "Consumer", "1.0.0")]
[BepInDependency("fixture.riz.config", "1.1.0")]
public sealed class DependentPlugin : BasePlugin
{
    public bool Ready { get; private set; }
    public override void Load() =>
        Ready = IL2CPPChainloader.Instance.Plugins["fixture.riz.config"].Instance is BasePlugin;
}
