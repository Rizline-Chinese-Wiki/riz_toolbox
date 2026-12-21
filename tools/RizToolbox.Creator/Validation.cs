using System.Text.Json;
using System.IO.Compression;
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
        string? temporary = null;
        try
        {
            var folder = source;
            string kind;
            if (File.Exists(source))
            {
                Require(Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase),
                    "Package input must be an extracted package folder or a .zip archive.");
                temporary = ExtractPackageArchive(source);
                folder = FindPackageFolder(temporary);
                kind = "zip";
            }
            else
            {
                Require(Directory.Exists(source), "Package folder or .zip archive was not found.");
                kind = "folder";
            }

            var package = PluginPackageLoader.InspectDirectory(folder);
            var manifest = package.Metadata.Manifest;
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
                entryAssembly = package.Metadata.EntryAssembly,
                entryType = package.Metadata.EntryType,
                reloadable = package.Metadata.Reloadable,
                requiredCapabilities = manifest.RequiredCapabilities ?? Array.Empty<string>(),
                optionalCapabilities = manifest.OptionalCapabilities ?? Array.Empty<string>(),
                dependencies = manifest.Dependencies ?? Array.Empty<PluginDependency>(),
                optionalDependencies = manifest.OptionalDependencies ?? Array.Empty<PluginDependency>(),
                conflicts = manifest.Conflicts ?? Array.Empty<PluginConflict>(),
                loadAfter = manifest.LoadAfter ?? Array.Empty<string>(),
                files = package.Fingerprints.OrderBy(x => x.Key, StringComparer.Ordinal)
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
                Console.WriteLine($"Entry {package.Metadata.EntryType}  {package.Metadata.EntryAssembly}");
                Console.WriteLine($"Required capabilities {manifest.RequiredCapabilities?.Count ?? 0}  optional {manifest.OptionalCapabilities?.Count ?? 0}");
                Console.WriteLine($"Dependencies {manifest.Dependencies?.Count ?? 0}  files {package.Fingerprints.Count}  reloadable {package.Metadata.Reloadable}");
                Console.WriteLine("No plugin code was loaded or executed.");
            }
            Require(sdkCompatible,
                $"Package requires SDK {manifest.MinSdk}{(manifest.MaxSdkExclusive is null ? " or newer" : $" and before {manifest.MaxSdkExclusive}")}; Creator provides {SdkInfo.Version}.");
        }
        finally
        {
            if (temporary is not null && Directory.Exists(temporary))
                Directory.Delete(temporary, recursive: true);
        }
    }

    private static string FindPackageFolder(string root)
    {
        var manifests = Directory.EnumerateFiles(root, "plugin.json", SearchOption.AllDirectories).ToArray();
        Require(manifests.Length == 1, "A package archive must contain exactly one plugin.json.");
        return Path.GetDirectoryName(manifests[0])!;
    }

    private static string ExtractPackageArchive(string archivePath)
    {
        var root = Directory.CreateTempSubdirectory("riz-package-").FullName;
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            Require(archive.Entries.Count <= 256, "Package archive contains too many entries.");
            long total = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                var segments = name.Split('/');
                var directoryEntry = name.EndsWith('/');
                var pathSegments = directoryEntry ? segments[..^1] : segments;
                Require(name.Length != 0 && !name.StartsWith('/') && !Path.IsPathRooted(name) &&
                    pathSegments.Length != 0 && pathSegments.All(x => x is not "" and not "." and not ".." && !x.Contains(':')),
                    "Package archive contains an unsafe path.");
                var destination = Path.GetFullPath(Path.Combine(root, Path.Combine(segments)));
                var prefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
                Require(destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase),
                    "Package archive contains a path outside its staging directory.");
                Require(seen.Add(destination), "Package archive contains duplicate paths.");
                if (directoryEntry)
                {
                    Directory.CreateDirectory(destination);
                    continue;
                }
                total += entry.Length;
                Require(total <= 256L * 1024 * 1024, "Package archive is too large to inspect safely.");
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                using var input = entry.Open();
                using var output = File.Create(destination);
                input.CopyTo(output);
            }
            return root;
        }
        catch
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            throw;
        }
    }
}
