using System.Text.Json.Nodes;
using RizToolbox.Core;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

internal static class OfficialCliPackageChecks
{
    private const string Control = "probe.r14.official-control";
    private const string Play = "probe.stock-official-play";
    private static readonly (string Id, string Assembly, string EntryType)[] Expected =
    {
        (Control, "LiveN2.StockPlaybackProbe.dll", "LiveN2.StockPlaybackProbe"),
        (Play, "OfficialPlayProbe.dll", "RizToolbox.Diagnostics.OfficialPlayProbe")
    };

    internal static int Run(string packageDirectory)
    {
        try
        {
            var log = new SilentLogger();
            var discovery = PluginPackageLoader.DiscoverDirectory(Path.GetFullPath(packageDirectory), log);
            Require(discovery.Diagnostics.Count == 0 && discovery.Packages.Count == Expected.Length,
                "Expected exactly two discoverable official CLI packages. " + Describe(discovery.Diagnostics));
            foreach (var (id, assembly, entryType) in Expected)
            {
                var candidate = discovery.Packages.Single(package => package.Metadata.Manifest.Id == id);
                Require(Path.GetFileName(candidate.DirectoryPath) == id && candidate.Metadata.EntryAssembly == assembly
                    && candidate.Metadata.EntryType == entryType && candidate.Fingerprints.Count == 2
                    && candidate.Fingerprints.ContainsKey("plugin.json") && candidate.Fingerprints.ContainsKey(assembly),
                    $"Unexpected final package layout or entry metadata for {id}.");
            }

            using var loaded = PluginPackageLoader.LoadDiscovered(discovery, log);
            Require(loaded.Diagnostics.Count == 0 && loaded.Packages.Count == Expected.Length,
                "The Host loader rejected a final CLI package. " + Describe(loaded.Diagnostics));
            using var scratch = new TempRoot();
            var capabilities = new CapabilityRegistry(new("offline", "offline", "Windows x64", "official-cli-package-check"), log);
            using var host = new PluginHost(capabilities, new MainThreadDispatcher(), new EventHub(log), log,
                dataRoot: Path.Combine(scratch.Path, "host-data"));
            foreach (var package in loaded.Packages)
            {
                var manifest = package.Plugin.Manifest;
                Require(PackageManifestReader.Equivalent(manifest, package.Metadata.Manifest),
                    $"The actual {package.Metadata.EntryType} manifest differs from the packaged declaration.");
                var registration = host.Register(package.Plugin);
                Require(registration.Success, $"The Host refused to register {manifest.Id}. {registration.Error?.Message}");
                Console.WriteLine($"PASS packaged {manifest.Id} {manifest.Version} loaded and registered with its declared manifest.");
            }
            Require(host.Statuses.Count == Expected.Length && host.Statuses.All(status => status.State == PluginState.Disabled),
                "The offline Host must register both optional probes without starting gameplay services.");

            CheckVersionMismatch(loaded, scratch.Path, log);
            Console.WriteLine("PASS version mismatch is diagnosed by the Host loader and the neighboring Play probe still loads.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static void CheckVersionMismatch(PluginLoadResult good, string scratch, ILogger log)
    {
        var alteredRoot = Path.Combine(scratch, "version-mismatch");
        foreach (var package in good.Packages)
        {
            var copy = Directory.CreateDirectory(Path.Combine(alteredRoot, package.Metadata.Manifest.Id)).FullName;
            foreach (var file in Directory.GetFiles(package.DirectoryPath))
                File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
        }
        var controlManifest = Path.Combine(alteredRoot, Control, "plugin.json");
        var metadata = JsonNode.Parse(File.ReadAllText(controlManifest))!.AsObject();
        var version = good.Packages.Single(package => package.Metadata.Manifest.Id == Control).Metadata.Manifest.Version;
        metadata["version"] = new Version(version.Major, version.Minor, checked(version.Build + 1)).ToString();
        File.WriteAllText(controlManifest, metadata.ToJsonString());

        var discovery = PluginPackageLoader.DiscoverDirectory(alteredRoot, log);
        Require(discovery.Diagnostics.Count == 0 && discovery.Packages.Count == Expected.Length,
            "The syntactically valid version mismatch must reach entry loading. " + Describe(discovery.Diagnostics));
        using var loaded = PluginPackageLoader.LoadDiscovered(discovery, log);
        Require(loaded.Diagnostics.Count == 1 && loaded.Diagnostics[0].Code == "manifest-mismatch"
            && Path.GetFileName(loaded.Diagnostics[0].PackagePath) == Control
            && loaded.Packages.Count == 1 && loaded.Packages[0].Plugin.Manifest.Id == Play,
            "The loader did not reject just the mismatched control probe. " + Describe(loaded.Diagnostics));
    }

    private static string Describe(IReadOnlyList<PluginPackageDiagnostic> diagnostics)
        => string.Join("; ", diagnostics.Select(item => $"{Path.GetFileName(item.PackagePath)} [{item.Code}] {item.Message}"));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
