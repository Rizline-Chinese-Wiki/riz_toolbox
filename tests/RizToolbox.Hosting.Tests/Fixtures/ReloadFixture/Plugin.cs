using RizToolbox.Sdk;

namespace ReloadFixture;

public sealed class Plugin : IRizPlugin
{
    public PluginManifest Manifest => new("fixture.reload", new(1, 0, 0), new(1, 8, 0));
    private bool _enabledOnce;
    public void Enable(IPluginContext context)
    {
        context.MainThread.VerifyAccess();
        if (_enabledOnce) throw new InvalidOperationException("Reload returned the original instance.");
        _enabledOnce = true;
        context.Events.Subscribe<FrameUpdate>(_ => { });
    }
    public void Disable() { }
}
