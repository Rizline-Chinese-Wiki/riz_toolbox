using RizToolbox.Sdk;

namespace BackgroundPlay;

public sealed class Plugin : IRizPlugin
{
    public PluginManifest Manifest { get; } = new("riz.background-play", new(0, 4, 0), new(1, 8, 0), new(2, 0, 0),
        RequiredCapabilities: new[] { BackgroundPlayCapability.Id, GameLifecycleCapabilityIds.Lifecycle });

    public void Enable(IPluginContext context)
    {
        var lookup = context.GetService<IBackgroundPlayService>(BackgroundPlayCapability.Id);
        var service = lookup.Service ?? throw new InvalidOperationException(lookup.Error?.Message);
        var result = service.EnableForScope();
        if (!result.Success) throw new InvalidOperationException(result.Error!.Message);
        context.Log.Log(LogLevel.Info, "Background play armed for the next focus loss during a chart.");
    }

    public void Disable() { }
}
