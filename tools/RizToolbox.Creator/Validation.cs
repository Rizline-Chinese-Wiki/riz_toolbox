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
            guide.GetProperty("sdkVersion").GetString() == SdkInfo.Version.ToString() &&
            guide.GetProperty("packageSha256").GetString() == hash && guide.GetProperty("schemaVersion").GetInt32() == 2,
            "Creator, SDK and capability index differ. Extract one complete Creator package.");
        var known = guide.GetProperty("capabilities").EnumerateArray().Where(c =>
            c.TryGetProperty("service", out var service) && !string.IsNullOrEmpty(service.GetString())).Select(c =>
            c.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);
        Require(known.Count > 0, "Empty SDK catalog.");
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
        foreach (var id in m.RequiredCapabilities!)
            Require(sdk.Contains(id), $"Required capability '{id}' is not provided by this SDK.");
        foreach (var id in m.OptionalCapabilities!)
            if (!sdk.Contains(id)) Console.WriteLine($"Optional capability {id} is not in this SDK.");
        if (game != null) CheckDependencies(m, game);
        else foreach (var dep in m.Dependencies!) Console.WriteLine($"Needs {dep.Id} >= {dep.MinVersion} (use --game to verify).");
        Console.WriteLine($"{m.Id} {m.Version} | SDK {SdkInfo.Version} | {m.RequiredCapabilities!.Count} required, {m.OptionalCapabilities!.Count} optional");
        return info;
    }

    private static void CheckDependencies(PluginManifest m, string game)
    {
        var mods = Data(game, "mods");
        var installed = new Dictionary<string,PluginManifest>(StringComparer.Ordinal);
        if (Directory.Exists(mods))
        {
            foreach (var directory in Directory.EnumerateDirectories(mods))
            {
                var path = Ordinary(Path.Combine(directory, "plugin.json"));
                if (!File.Exists(path)) continue;
                var existing = PluginPackageLoader.ReadManifest(path).Manifest;
                Require(installed.TryAdd(existing.Id, existing), "Duplicate installed ID: " + existing.Id);
                if (existing.Id == m.Id)
                    Require(Path.GetFileName(directory) == m.Id, $"ID {m.Id} also belongs to {directory}.");
            }
        }
        foreach (var dep in m.Dependencies!)
            Require(installed.TryGetValue(dep.Id, out var found) && found.Version >= dep.MinVersion &&
                (dep.MaxVersionExclusive is null || found.Version < dep.MaxVersionExclusive),
                $"Missing or incompatible required mod {dep.Id}.");
        static bool Conflicts(PluginManifest owner, PluginManifest candidate) => owner.Conflicts!.Any(x =>
            x.Id == candidate.Id && (x.MinVersion is null || candidate.Version >= x.MinVersion) &&
            (x.MaxVersionExclusive is null || candidate.Version < x.MaxVersionExclusive));
        foreach (var other in installed.Values)
            if (other.Id != m.Id)
                Require(!Conflicts(other, m) && !Conflicts(m, other),
                    $"Declared conflict between {m.Id} and {other.Id}.");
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
}
