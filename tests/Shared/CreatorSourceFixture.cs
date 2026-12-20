using RizToolbox.Hosting;
using RizToolbox.Sdk;

// Linked sources exercise the sample against fixture services in-process.
// Use the shipped declaration just as the independent Creator ZIP checks do.
internal sealed class CreatorSourceFixture : IRizPlugin
{
    private readonly RizMod _entry;
    public PluginManifest Manifest { get; }

    internal CreatorSourceFixture(RizMod entry)
    {
        _entry = entry;
        var path = Path.Combine(AppContext.BaseDirectory, "Creator", entry.GetType().Namespace!, "plugin.json");
        var metadata = PluginPackageLoader.ReadManifest(path);
        if (metadata.EntryType != entry.GetType().FullName) throw new InvalidOperationException(metadata.EntryType);
        Manifest = metadata.Manifest;
    }

    public void Enable(IPluginContext context) => _entry.OnEnable(new ModContext(context));
    public void Disable() => _entry.OnDisable();
}
