using System.Text.Json;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

namespace RizToolbox.Creator;

internal static partial class Program
{
    private static string Data(string game, string relative) => Ordinary(Path.Combine(game, "BepInEx", "RizToolbox", relative));

    private static HashSet<string> CheckSdk()
    {
        var manifest = Document(Tool("sdk/sdk-manifest.json"));
        var guide = Document(Tool("sdk/sdk-contracts.json"));
        var name = $"RizToolbox.Sdk.{SdkInfo.Version}.nupkg";
        var hash = Hash(Tool("sdk/" + name));
        Require(manifest.GetProperty("package").GetString() == name &&
            manifest.GetProperty("sha256").GetString() == hash &&
            guide.GetProperty("guideSha256").GetString() == SdkCapabilityGuide.Sha256 &&
            guide.GetProperty("target").GetString() == SdkCapabilityGuide.Target &&
            guide.GetProperty("sdkVersion").GetString() == SdkInfo.Version.ToString() &&
            guide.GetProperty("packageSha256").GetString() == hash && guide.GetProperty("schemaVersion").GetInt32() == 2,
            "Creator, SDK and capability index differ. Extract one complete Creator package.");
        var known = guide.GetProperty("capabilities").EnumerateArray().Where(c =>
            c.TryGetProperty("service", out var service) && !string.IsNullOrEmpty(service.GetString())).Select(c =>
            c.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);
        Require(known.SetEquals(SdkCapabilityGuide.Entries.Where(x => x.Service != null).Select(x => x.Id)),
            "The Creator capability index differs from the installed SDK.");
        return known;
    }

    private static PluginPackageMetadata CheckMod(string folder, HashSet<string> sdk, string? game)
    {
        var info = PluginPackageLoader.ReadManifest(Ordinary(Path.Combine(folder, "plugin.json")));
        var m = info.Manifest;
        var name = Path.GetFileName(folder);
        Require(File.Exists(Ordinary(Path.Combine(folder, name + ".csproj"))) &&
            info.EntryAssembly == name + ".dll" && info.EntryType == name + ".Plugin",
            "Expected a Creator project matching the folder name and plugin.json entry.");
        foreach (var note in Installation.PlayerInstaller.CheckModCapabilities(m, game))
            Console.WriteLine(note);
        foreach (var id in m.RequiredCapabilities!)
            Require(sdk.Contains(id), $"Required capability '{id}' is not provided by this SDK.");
        if (game != null) CheckDependencies(m, game);
        else foreach (var dep in m.Dependencies!) Console.WriteLine($"Needs {dep.Id} >= {dep.MinVersion} (use --game to verify).");
        Console.WriteLine($"{m.Id} {m.Version} | SDK {SdkInfo.Version} | {m.RequiredCapabilities!.Count} required, {m.OptionalCapabilities!.Count} optional");
        return info;
    }

    private static void CheckDependencies(PluginManifest m, string game)
    {
        var mods = Data(game, "mods");
        ModInstallPolicy.Check(m, mods, path => Ordinary(path), allowUpdate: true);
    }

    private static string VerifyGame(string game)
    {
        game = Ordinary(game);
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("game-profile.json")!;
        using var profile = JsonDocument.Parse(stream);
        var image = Ordinary(Path.Combine(game, "GameAssembly.dll"));
        Require(File.Exists(image) && Hash(image) == profile.RootElement.GetProperty("gameAssemblySha256").GetString(),
            "GameAssembly.dll does not match Steam 27110683.");
        var loader = Ordinary(Path.Combine(game, "BepInEx/plugins/RizToolbox/RizToolbox.Loader.dll"));
        Require(File.Exists(loader), "Install the matching Player before deploying a mod.");
        var sdk = Ordinary(Path.Combine(Path.GetDirectoryName(loader)!, "RizToolbox.Sdk.dll"));
        Require(File.Exists(sdk) && Hash(sdk) == Hash(Path.Combine(AppContext.BaseDirectory, "RizToolbox.Sdk.dll")),
            "Player and Creator have different SDK builds. Use both downloads from the same release.");
        return game;
    }

    private static void Doctor(string game)
    {
        Console.WriteLine($"Player | Steam 27110683 | {game}");
        var env = Data(game, "status.json");
        if (File.Exists(env)) Script("Get-RizCapabilities", "-GameDirectory", game, "-Overview");
        else Console.WriteLine("No host snapshot yet. Start Rizline from Steam to collect one.");
    }

    private static void DoctorPackage(string input, bool json)
    {
        var source = Ordinary(input);
        var packagePath = source;
        var folder = source;
        string kind;
        PluginPackageMetadata metadata;
        IReadOnlyDictionary<string, string> fingerprints;
        if (File.Exists(source))
        {
            Require(Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase),
                "Package input must be an extracted package folder or a .zip archive.");
            var archive = PluginPackageLoader.InspectArchive(source);
            metadata = archive.Metadata;
            fingerprints = archive.Fingerprints;
            kind = "zip";
        }
        else
        {
            Require(Directory.Exists(source), "Package folder or .zip archive was not found.");
            var package = PluginPackageLoader.InspectDirectory(folder);
            metadata = package.Metadata;
            fingerprints = package.Fingerprints;
            kind = "folder";
        }
        var manifest = metadata.Manifest;
        var sdkCompatible = manifest.MinSdk <= SdkInfo.Version &&
            (manifest.MaxSdkExclusive is null || SdkInfo.Version < manifest.MaxSdkExclusive);
        var report = new
        {
            schemaVersion = 1,
            kind = "riz-plugin-package",
            status = sdkCompatible ? "compatible" : "incompatible-sdk",
            sourceKind = kind,
            packagePath,
            targetSteamBuildId = 27110683,
            sdkVersion = SdkInfo.Version.ToString(),
            id = manifest.Id,
            version = manifest.Version.ToString(),
            minSdk = manifest.MinSdk.ToString(),
            maxSdkExclusive = manifest.MaxSdkExclusive?.ToString(),
            entryAssembly = metadata.EntryAssembly,
            entryType = metadata.EntryType,
            reloadable = metadata.Reloadable,
            requiredCapabilities = manifest.RequiredCapabilities ?? Array.Empty<string>(),
            optionalCapabilities = manifest.OptionalCapabilities ?? Array.Empty<string>(),
            dependencies = manifest.Dependencies ?? Array.Empty<PluginDependency>(),
            optionalDependencies = manifest.OptionalDependencies ?? Array.Empty<PluginDependency>(),
            conflicts = manifest.Conflicts ?? Array.Empty<PluginConflict>(),
            loadAfter = manifest.LoadAfter ?? Array.Empty<string>(),
            files = fingerprints.OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => new { path = x.Key, sha256 = x.Value }).ToArray()
        };
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }
        else
        {
            Console.WriteLine($"Package {manifest.Id} {manifest.Version}");
            Console.WriteLine($"SDK {SdkInfo.Version}  target Steam 27110683  status {report.status}");
            Console.WriteLine($"Entry {metadata.EntryType}  {metadata.EntryAssembly}");
            Console.WriteLine($"Required capabilities {manifest.RequiredCapabilities?.Count ?? 0}  optional {manifest.OptionalCapabilities?.Count ?? 0}");
            Console.WriteLine($"Dependencies {manifest.Dependencies?.Count ?? 0}  files {fingerprints.Count}  reloadable {metadata.Reloadable}");
            Console.WriteLine("No plugin code was loaded or executed.");
        }
        Require(sdkCompatible,
            $"Package requires SDK {manifest.MinSdk}{(manifest.MaxSdkExclusive is null ? " or newer" : $" and before {manifest.MaxSdkExclusive}")}; Creator provides {SdkInfo.Version}.");
    }
}
