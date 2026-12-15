using RizToolbox.BasicPlugins;
using RizToolbox.Sdk;

namespace SongBrowser;

// The kit includes the same SDK-only implementation as the Basic package.
// Give this project an independent identity and avoid two copies of the same UI.
public sealed class Plugin : IRizPlugin
{
    private readonly SongScoresPlugin _inner = new();
    public PluginManifest Manifest => _inner.Manifest with
    {
        Id = "sample.song-browser", Version = new(0, 1, 0), MinSdk = new(1, 8, 0),
        Conflicts = new[] { new PluginConflict(_inner.Manifest.Id) }
    };

    public void Enable(IPluginContext context) => _inner.Enable(context);
    public void Disable() => _inner.Disable();
}
