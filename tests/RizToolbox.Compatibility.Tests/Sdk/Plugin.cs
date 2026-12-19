using RizToolbox.Sdk;
public sealed class SdkPlugin : IRizPlugin
{
    public PluginManifest Manifest => new("fixture.riz.sdk", new(1, 0, 0), new(1, 8, 0));
    public int Count { get; private set; }
    public string? Last { get; private set; }
    public void Enable(IPluginContext context)
    {
        context.Events.Subscribe<RunStarted>(run => { Last = run.RunId; Count++; });
        context.Events.Subscribe<GameSceneChanged>(_ => Count++);
    }
    public void Disable() { }
}
