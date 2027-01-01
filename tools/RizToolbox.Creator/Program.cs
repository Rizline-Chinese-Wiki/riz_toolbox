using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RizToolbox.Community;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

namespace RizToolbox.Creator;

internal static partial class Program
{
    private const string Usage = """
        RizToolbox Creator  |  Steam 27110683
        riz new <folder> [--template timing|hud|mod|song|provider|theme|be789|be789-native] [--id my.mod]
        riz new <folder> --template song [--audio <file>] [--charts easy,hard,insane]
        riz check <folder> [--game <Rizline>]
        riz build <folder> [--output <parent> for a ready-to-play song folder]
        riz pack <folder> [--output <folder>]
        riz install <folder> --game <Rizline> [--keep-both]
        riz dev <folder> --offline    (watch and compile only)
        riz dev <folder> --offline --preview [--with <SDK-project>] [--setting mod.id/key=value] [--replay <session>] [--once]    (trusted SDK projects only)
        riz dev <folder> --game <Rizline> [--once | --stage]
            --stage backs up and replaces a disabled mod DLL on disk. Confirm live reload in F10.
        riz dev <SDK-project> --follow <Rizline> [--with <SDK-project>] [--setting mod.id/key=value]
        riz dev <be789-project|be789.zip> --follow <Rizline> --from <BepInEx> [--with <SDK-project>] [--allow-native]
            Read the active Player session in a separate process. No deployment. Use trusted code only.
        riz dev --panel on|off --game <Rizline>    (close the game first)
        riz dev --bepinex on|off --game <Rizline> [--from <BepInEx>]   (be.789 observers only)
        riz doctor [--game <Rizline>]
        riz doctor --package <mod-folder|zip> [--json]   (offline Player package checks)
        riz doctor --package <be789.zip> --from <BepInEx> [--json]   (inspect, never run)
        riz doctor --capability <id>     (offline usage, provider, limits and recovery)
        riz check|build|pack <be789-project> --from <BepInEx>
        riz dev <be789-project|be789.zip> --offline --from <BepInEx> [--with <SDK-project>] [--replay <session>] [--allow-native]   (trusted code only)
        riz doctor --bepinex <BepInEx>   (read-only JSON inventory, no game required)
        Songs use song.wav directly or convert music.ogg/.mp3/.flac/.wav with FFmpeg.
        Select one file via --audio <file>. Add --mono for downmixing. Set RIZ_GAME for doctor, install or dev.
        Only build trusted projects. check reads the package manifest without running the mod.
        """;

    private static readonly string Kit = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."));
    private static string Tool(string name) => Path.Combine(Kit, name);
    private static string Hash(string file)
    {
        using var data = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    }

    private static JsonElement Document(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length > 8 * 1024 * 1024) throw new InvalidDataException($"Unexpected document size: {path}");
        using var doc = JsonDocument.Parse(file);
        return doc.RootElement.Clone();
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }

    private static string Ordinary(string path)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        for (var p = path; p != null; p = Path.GetDirectoryName(p))
        {
            var file = new FileInfo(p);
            if (file.LinkTarget != null || ((File.Exists(p) || Directory.Exists(p)) &&
                (file.Attributes & FileAttributes.ReparsePoint) != 0))
                throw new IOException($"Linked path refused: {p}");
        }
        return path;
    }

    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            if (args.Length == 0 || args[0] is "help" or "-h" or "--help") { Console.WriteLine(Usage); return 0; }
            var cmd = args[0];
            var allowed = cmd switch
            {
                "new" => new[] { "--template", "--id", "--charts", "--audio" },
                "check" => ["--from", "--game", "--audio", "--mono"],
                "doctor" => ["--game", "--bepinex", "--capability", "--package", "--json", "--from"],
                "build" => ["--from", "--audio", "--mono", "--output"],
                "pack" => ["--from", "--output", "--audio", "--mono"],
                "install" => ["--game", "--keep-both", "--audio", "--mono"],
                "dev" => ["--game", "--offline", "--preview", "--once", "--stage", "--panel", "--bepinex", "--from", "--with", "--setting", "--allow-native", "--replay", "--follow"],
                _ => throw new ArgumentException(Usage)
            };
            string? folder = null;
            var options = new Dictionary<string,string>(StringComparer.Ordinal);
            for (int i = 1; i < args.Length; ++i)
            {
                var arg = args[i];
                if (!arg.StartsWith('-') && folder == null && cmd != "doctor") { folder = Ordinary(arg); continue; }
                Require(allowed.Contains(arg) && !options.ContainsKey(arg), $"Unexpected or duplicate argument {arg}.");
                if (arg is "--offline" or "--preview" or "--allow-native" or "--keep-both" or "--once" or "--stage" or "--mono" or "--json") { options.Add(arg, "true"); continue; }
                Require(++i < args.Length && !args[i].StartsWith('-') && !string.IsNullOrWhiteSpace(args[i]), $"Missing value for {arg}.");
                options.Add(arg, args[i]);
            }

            if (cmd == "doctor" && options.TryGetValue("--capability", out var capability))
            {
                Require(options.Count == 1, "Use --capability separately from --game or --bepinex.");
                CheckSdk();
                var entry = SdkCapabilityGuide.Find(capability)
                    ?? throw new InvalidDataException($"当前 SDK 没有声明 {capability}。请检查拼写或升级 Creator。");
                Console.WriteLine($"{entry.Id}   ·   SDK {SdkInfo.Version}   ·   {SdkCapabilityGuide.Target}");
                Console.WriteLine($"{entry.Usage}    {entry.Service ?? "未开放服务"}");
                if (entry.ContextMember is { } member) Console.WriteLine($"C#    ctx.{member}");
                Console.WriteLine($"入口    {entry.Source}    {entry.Provider}");
                Console.WriteLine($"条件    {entry.Scenes}    {entry.Mode}");
                Console.WriteLine($"操作    {entry.Access}    成绩影响    {entry.Score}");
                Console.WriteLine($"限制    {entry.Limit}");
                Console.WriteLine($"恢复    {entry.Recovery}");
                Console.WriteLine("以上为静态说明。当前游戏的可用状态请在 F10 能力页查看。");
                return 0;
            }

            if (cmd == "doctor" && options.TryGetValue("--bepinex", out var legacy))
            {
                Require(options.Count == 1, "Use --bepinex separately from --game.");
                // Allow inspecting the original BepInEx installation before a Player exists.
                // Do not implicitly select or change an environment via RIZ_GAME.
                var report = CommunityCatalog.Inspect(legacy);
                Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                return 0;
            }

            if (cmd == "doctor" && (options.ContainsKey("--package") || options.ContainsKey("--json") || options.ContainsKey("--from")))
            {
                Require(options.ContainsKey("--package") && options.Keys.All(k => k is "--package" or "--json" or "--from"),
                    "Use riz doctor --package <mod-folder|zip> [--from <BepInEx>] [--json].");
                return DoctorPackage(options["--package"], options.ContainsKey("--json"), options.GetValueOrDefault("--from"));
            }

            bool following = options.TryGetValue("--follow", out var player);
            if (following)
            {
                Require(folder != null && options.Keys.All(k => k is "--follow" or "--from" or "--with" or "--setting" or "--allow-native"),
                    "Use --follow <Rizline> separately from --offline, --replay, --game and installation options.");
                // Pin this run before compiling. Do not attach to another launch if the game exits.
                options["--follow"] = CurrentRecording(Ordinary(player!));
            }

            // An advanced project cannot fall through to ordinary SDK install or hot reload.
            // Detect it before reading RIZ_GAME. No game directory is needed for author tests.
            if (folder != null && File.Exists(folder) && Path.GetExtension(folder).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                Require(cmd == "dev" && (following || options.ContainsKey("--offline")) && options.ContainsKey("--from") &&
                    options.Keys.All(k => k is "--offline" or "--from" or "--with" or "--allow-native" or "--replay" or "--follow"),
                    "Use riz dev <be789.zip> --offline --from <BepInEx> for a trusted observer. Player installation and live reload are unavailable.");
                ObserverArchive(folder, options["--from"], options);
                return 0;
            }
            if (cmd != "new" && folder != null && File.Exists(Path.Combine(folder, "plugin.json")) &&
                Document(Ordinary(Path.Combine(folder, "plugin.json"))).TryGetProperty("runtime", out _))
            {
                Advanced(cmd, folder, options);
                return 0;
            }
            Require(!options.ContainsKey("--allow-native"), "Only offline be.789 projects accept --allow-native.");
            Require(!options.ContainsKey("--with") || options.ContainsKey("--preview") || following,
                "Use --with for an offline SDK preview or a be.789 development session.");
            Require(cmd == "dev" || !options.ContainsKey("--from"), "Only be.789 projects accept --from.");

            // Explicitly offline sessions never resolve RIZ_GAME, a host process or a mailbox.
            bool preview = options.ContainsKey("--preview") || following;
            var setting = options.GetValueOrDefault("--setting");
            var replay = options.GetValueOrDefault("--replay");
            Require(replay is null || preview, "Use --replay only with an offline observer or an SDK preview.");
            Require(setting is null || preview, "Use --setting only with --offline --preview.");
            if (following)
            {
                Require(!options.ContainsKey("--from"), "Only be.789 projects accept --from.");
                WatchOffline(folder!, options.GetValueOrDefault("--with"), true, true, setting, options["--follow"], follow: true);
                return 0;
            }
            Require(!preview || options.ContainsKey("--offline"), "Use --preview only with dev <project> --offline.");
            if (options.ContainsKey("--offline"))
            {
                Require(folder != null && (options.Count == 1 || preview &&
                    options.Keys.All(k => k is "--offline" or "--preview" or "--once" or "--with" or "--setting" or "--replay")),
                    "Use riz dev <project> --offline [--preview [--with <SDK-project>] [--setting mod.id/key=value] [--once]].");
                WatchOffline(folder!, options.GetValueOrDefault("--with"), preview, options.ContainsKey("--once"), setting, replay == null ? null : Ordinary(replay));
                return 0;
            }

            var stage = options.ContainsKey("--stage");
            if (stage)
                Require(folder != null && options.Keys.All(k => k is "--stage" or "--game"),
                    "Use riz dev <project> --stage --game <Rizline> without other options.");
            string? game = options.GetValueOrDefault("--game");
            if (cmd is "install" or "dev" or "doctor") game ??= Environment.GetEnvironmentVariable("RIZ_GAME");
            if (cmd is "install" or "dev") Require(!string.IsNullOrWhiteSpace(game), "Supply --game <Rizline> or set RIZ_GAME.");
            var sdk = CheckSdk();
            if (game != null) game = VerifyGame(game);
            if (cmd == "dev" && options.TryGetValue("--bepinex", out var observers))
            {
                string? from = options.GetValueOrDefault("--from");
                Require(folder == null && !options.ContainsKey("--once") && !options.ContainsKey("--panel") &&
                    (observers == "on" || observers == "off" && from == null),
                    "Use riz dev --bepinex on|off --game <Rizline>. Only on accepts --from <BepInEx>.");
                Installation.PlayerInstaller.SetBe789Observers(game!, observers == "on", from);
                Console.WriteLine(observers == "on" ?
                    "Three bundled be.789 observers installed for the next Developer session. See F10 and toolbox.log." :
                    "be.789 observers off. Configuration retained.");
                return 0;
            }
            Require(!options.ContainsKey("--from"), "Only dev --bepinex on accepts --from.");
            if (cmd == "dev" && options.TryGetValue("--panel", out var switchTo))
            {
                Require(folder == null && !options.ContainsKey("--once") && switchTo is "on" or "off",
                    "Use riz dev --panel on|off --game <Rizline> without a project or --once.");
                var payload = switchTo == "on" ? Build(Ordinary(Tool("samples/DeveloperPanel")), true, null).Payload : null;
                Installation.PlayerInstaller.SetDeveloperPanel(game!, payload);
                Console.WriteLine(payload != null
                    ? "Developer panel installed. Start Rizline, then press F10 or use the Developer tab in song settings."
                    : "Developer panel off. Previous runtime settings restored.");
                return 0;
            }
            if (cmd == "doctor")
            {
                Console.WriteLine($"SDK {SdkInfo.Version} verified | {sdk.Count} declared services");
                Run("dotnet", "--version");
                Run("pwsh", "-NoProfile", "-Command", "if ($PSVersionTable.PSVersion -lt [version]'7.2') { exit 1 }; $PSVersionTable.PSVersion.ToString()");
                if (game == null) Console.WriteLine("Pass --game <Rizline> to inspect Player and the latest session.");
                else Doctor(game);
                return 0;
            }
            if (folder == null) throw new ArgumentException(Usage);
            if (cmd == "new") { Create(folder, options); return 0; }
            bool song = File.Exists(Path.Combine(folder, "song.json"));
            bool mod = File.Exists(Path.Combine(folder, "plugin.json"));
            bool theme = File.Exists(Path.Combine(folder, "theme.json"));
            Require((song?1:0)+(mod?1:0)+(theme?1:0)==1, "Choose a project with exactly one song.json, plugin.json or theme.json.");
            Require(cmd != "build" || song || !options.ContainsKey("--output"), "Only song projects support build --output.");
            if (theme) { Theme(cmd,folder,options,game); return 0; }
            if (song) { Song(cmd, folder, options, game); return 0; }
            Require(!options.Keys.Any(k => k is "--keep-both" or "--audio" or "--mono"), "Audio and keep-both options apply to songs.");
            var metadata = CheckMod(folder, sdk, game);
            var identity = Hash(Path.Combine(folder, "plugin.json"));
            if (cmd == "check") return 0;
            if (cmd == "dev") { Develop(folder, game!, metadata, options.ContainsKey("--once") || stage, stage); return 0; }
            var output = options.TryGetValue("--output", out var directory) ? Ordinary(directory) : null;
            if (cmd == "install") NewInstallPath(game!, metadata.Manifest.Id);
            var built = Build(folder, cmd != "pack", output);
            Require(Hash(Path.Combine(built.Payload, "plugin.json")) == identity, "Project metadata changed during build.");
            if (cmd == "install") Install(built.Payload, metadata, game!);
            else Console.WriteLine(built.Archive ?? built.Payload);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("riz: " + error.Message); return 1; }
    }

    private static void Run(string exe, params string[] args)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException($"Could not start {exe}.");
        // Ctrl+C is delivered to both console processes. Let the observer drain
        // and release its plugins before this caller cleans the temporary tree.
        bool following = args is [.., "--follow", _];
        static void WaitForObserver(object? sender, ConsoleCancelEventArgs e) => e.Cancel = true;
        if (following) Console.CancelKeyPress += WaitForObserver;
        try { process.WaitForExit(); }
        finally { if (following) Console.CancelKeyPress -= WaitForObserver; }
        if (process.ExitCode == 23 && args.Contains(Tool("Reload-RizMod.ps1"))) throw new ExplicitRejection();
        if (process.ExitCode != 0) throw new IOException($"{exe} exited with code {process.ExitCode}.");
    }

    private static void Script(string name, params string[] args)
        => Run("pwsh", ["-NoProfile", "-NonInteractive", "-File", Tool(name + ".ps1"), .. args]);
}
