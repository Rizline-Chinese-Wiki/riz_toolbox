using RizToolbox.Sdk;

namespace RizToolbox.Examples;

public sealed class LocalCatalogBrowserPlugin : IRizPlugin
{
    public PluginManifest Manifest => new("tools.local-catalog", new(0, 4, 0), new(1, 8, 0),
        MaxSdkExclusive: new(2, 0, 0), RequiredCapabilities: new[]
        {
            AudioContentCapabilityIds.LocalCatalog,
            AudioContentCapabilityIds.LocalCatalogSelection,
            UiInputCapabilityIds.Windows
        }) { OptionalCapabilities = new[] { StorageCapabilityIds.Storage, InterPluginCapabilityIds.Services } };

    public void Enable(IPluginContext context) => LocalCatalogRuntimeProbe.StartBrowser(context, observeResults: true);

    public void Disable() { }
}
