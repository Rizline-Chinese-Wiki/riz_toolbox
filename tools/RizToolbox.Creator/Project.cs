using System.Text.RegularExpressions;
using RizToolbox.Hosting;

namespace RizToolbox.Creator;

internal static partial class Program
{
    private static void Create(string path, Dictionary<string,string> options)
    {
        var template = options.GetValueOrDefault("--template");
        var id = options.GetValueOrDefault("--id");
        if (template == null && !Console.IsInputRedirected)
        {
            Console.Write("Template [1 Fast/Late, 2 mod, 3 song folder, 4 song provider, 5 theme, 6 be.789 observer, 7 be.789 native observer, 8 HUD and pause] (1): ");
            template = Console.ReadLine() switch
            {
                "2" => "mod", "3" => "song", "4" => "provider", "5" => "theme", "6" => "be789", "7" => "be789-native", "1" or "" or null => "timing",
                "8" => "hud",
                _ => throw new ArgumentException("Select a template from 1 to 8.")
            };
        }
        template ??= "timing";
        Require(template == "song" || !options.Keys.Any(k => k is "--charts" or "--audio"),
            "Use --charts and --audio with --template song.");
        Require(!File.Exists(path) && (!Directory.Exists(path) || !Directory.EnumerateFileSystemEntries(path).Any()),
            "Choose an empty folder. Your files were not changed.");
        var name = Path.GetFileName(path);
        if (template == "theme")
        {
            id ??= name.ToLowerInvariant();
            Require(Regex.IsMatch(id, @"^[a-z0-9][a-z0-9-]{0,47}\z") &&
                !Regex.IsMatch(id, @"^(con|aux|prn|nul|com[0-9]|lpt[0-9])\z"),
                "Use a simple theme ID such as mint-sky.");
            Directory.CreateDirectory(path);
            var data = new { schemaVersion=1, targetSteamBuildId=27110683, id, name=id, color="#3BCFC9", menuButtons=true };
            using var stream=File.Open(Path.Combine(path,"theme.json"),FileMode.CreateNew,FileAccess.Write,FileShare.None);
            System.Text.Json.JsonSerializer.Serialize(stream,data,new System.Text.Json.JsonSerializerOptions { WriteIndented=true });
        }
        else if (template == "song")
        {
            Require(id == null, "The song ID comes from the folder name.");
            Require(Regex.IsMatch(name, @"^[a-z0-9][a-z0-9-]{0,47}\z") &&
                !Regex.IsMatch(name, @"^(con|aux|prn|nul|com[0-9]|lpt[0-9])\z"),
                "Use a simple song ID such as my-song.");
            CreateSong(path, options.GetValueOrDefault("--charts"), options.GetValueOrDefault("--audio"));
        }
        else
        {
            Require(Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z_0-9]{0,62}\z"), "Use a C# project name such as TimingDemo.");
            id ??= "local." + name.Replace('_','-').Trim('-').ToLowerInvariant();
            Require(id.Length <= 128 && Regex.IsMatch(id, @"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+\z"),
                "Specify --id followed by a dotted ID such as studio.timing.");
            if (template is "be789" or "be789-native")
            {
                NewObserver(path, name, id, template == "be789-native");
                return;
            }
            if (template is "timing" or "hud" or "mod") PluginPackageLoader.CheckReloadableId(id);
            if (template is "timing" or "hud")
            {
                var (sample, sampleId) = template == "hud" ? ("LiveInfo", "sample.live-info")
                    : ("TimingReport", "sample.timing-report");
                Directory.CreateDirectory(path);
                foreach (var file in new[] { "plugin.json", "Plugin.cs", sample + ".csproj" })
                {
                    var data = File.ReadAllText(Tool($"samples/{sample}/{file}"))
                        .Replace(sampleId, id, StringComparison.Ordinal)
                        .Replace(sample, name, StringComparison.Ordinal);
                    using var stream = new StreamWriter(File.Open(Path.Combine(path, file.Replace(sample, name)),
                        FileMode.CreateNew, FileAccess.Write, FileShare.None));
                    stream.Write(data);
                }
            }
            else
            {
                Require(template is "mod" or "provider", Usage);
                Script("New-RizMod", "-Project", path, "-Id", id, "-Template", template == "provider" ? "riz-song" : "riz-plugin", "-CreateOnly");
            }
        }
        Console.WriteLine($"Created {path}\nNext: .\\riz.cmd check \"{path}\"");
    }

    private static void Theme(string cmd, string source, Dictionary<string,string> options, string? game)
    {
        Require(cmd != "dev" && !options.Keys.Any(k => k is "--keep-both" or "--audio" or "--mono"),
            "Use check, build, pack or install with a theme folder.");
        var theme = Installation.ThemePackage.FromFolder(source);
        Console.WriteLine($"Theme {theme.Id} | {theme.Title} | {theme.ImageCount} PNG");
        if (cmd == "pack")
        {
            var output = Ordinary(options.GetValueOrDefault("--output") ?? Path.GetDirectoryName(source)!);
            var file=Ordinary(Path.Combine(output,theme.Id+".zip"));
            Require(!file.StartsWith(source+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),
                "Choose an output folder outside the theme.");
            Console.WriteLine(theme.Pack(file));
        }
        if (cmd == "install") Console.WriteLine(Installation.PlayerInstaller.InstallTheme(game!,theme));
    }

    private static void Song(string cmd, string source, Dictionary<string,string> options, string? game)
    {
        Require(cmd != "dev", "A song is data. Reimport the checked song instead of reloading code.");
        var args = new List<string> { Tool("tools/song-pack/RizToolbox.SongPack.dll"), "--source", source };
        var mono = options.ContainsKey("--mono");
        var convert = SongAudio(source, options.GetValueOrDefault("--audio"), mono);
        if (convert != null) args.AddRange(["--audio", convert]);
        if (mono) args.AddRange(["--mono","true"]);
        if (cmd == "build" && options.TryGetValue("--output", out var preview))
            args.AddRange(["--folder", Ordinary(Path.Combine(preview, Path.GetFileName(source)))]);
        if (cmd == "pack")
        {
            var output = Ordinary(options.GetValueOrDefault("--output") ?? Path.GetDirectoryName(source)!);
            Directory.CreateDirectory(output);
            args.AddRange(["--archive", Ordinary(Path.Combine(output, Path.GetFileName(source) + ".zip"))]);
        }
        if (cmd == "install")
        {
            args.AddRange(["--game", game!]);
            if (options.ContainsKey("--keep-both")) args.AddRange(["--keep-both","true"]);
        }
        Run("dotnet", args.ToArray());
    }

    private static (string Payload,string? Archive) Build(string source, bool buildOnly, string? output)
    {
        var resultPath = Path.Combine(Path.GetTempPath(), "riz-" + Guid.NewGuid().ToString("N") + ".json");
        var args = new List<string> { "-Project", source, "-Receipt", resultPath };
        if (buildOnly) args.Add("-BuildOnly");
        if (output != null) args.AddRange(["-OutputDirectory", output]);
        try
        {
            Script("New-RizMod", args.ToArray());
            var result = Document(resultPath);
            var payload = Ordinary(result.GetProperty("Payload").GetString()!);
            var stage = Path.GetDirectoryName(payload)!;
            Require(string.Equals(Path.GetDirectoryName(stage), Path.Combine(source, "obj", "riz-stage"),
                StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(Path.GetFileName(stage), "N", out _),
                "Build output is outside the project stage.");
            var built = PluginPackageLoader.InspectDirectory(payload);
            Require(built.Metadata.Manifest.Id == Path.GetFileName(payload) &&
                Hash(Path.Combine(source, "plugin.json")) == Hash(Path.Combine(payload,"plugin.json")), "Build manifest changed.");
            return (payload, result.GetProperty("Archive").GetString());
        }
        finally { if (File.Exists(resultPath)) File.Delete(resultPath); }
    }
}
