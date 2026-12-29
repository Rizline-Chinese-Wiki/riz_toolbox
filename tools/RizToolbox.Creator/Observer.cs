using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using RizToolbox.Community;
using RizToolbox.Sdk;

namespace RizToolbox.Creator;

internal static partial class Program
{
    private const string Be789 = "bepinex-il2cpp-6.0.0-be.789";
    private const string ObserverTemplate = "advanced/be789/Observer";
    private const string ObserverAssemblyPrefix = "RizToolbox.Be789.";
    private static readonly Dictionary<string, string> StockObservers = new(StringComparer.Ordinal)
    {
        ["riz.observer.settings"] = "Settings",
        ["riz.observer.sessions"] = "Sessions",
        ["riz.observer.summary"] = "Summary"
    };

    private static void NewObserver(string path, string name, string id, bool native)
    {
        Require(!id.StartsWith("riz.observer.", StringComparison.Ordinal), "This ID is reserved by the bundled observers.");
        Directory.CreateDirectory(path);
        var template = native ? "advanced/be789/NativeScore" : ObserverTemplate;
        File.Copy(Tool(template + "/Plugin.cs"), Path.Combine(path, "Plugin.cs"));
        if (native)
            foreach (var file in new[] { "Build-Native.ps1", "RizScore.cpp" })
                File.Copy(Tool(template + "/" + file), Path.Combine(path, file));
        File.Copy(Tool(ObserverTemplate + "/Observer.csproj"), Path.Combine(path, name + ".csproj"));
        using var stream = File.Open(Path.Combine(path,"plugin.json"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, new
        {
            id, version = "1.0.0", runtime = Be789, targetSteamBuildId = 27110683,
            platform = "win-x64", sdk = SdkInfo.Version.ToString(),
            dependencies = new[] { "riz.observer.sessions" },
            nativeDependencies = native ? new[] { new { file = "RizScore.dll", sha256 = new string('0', 64) } } : [],
            reloadable = false, scorePolicy = "isolated"
        }, new JsonSerializerOptions { WriteIndented = true });
        Console.WriteLine($"Created {path}");
        if (native) Console.WriteLine($"First, review and run {Path.Combine(path, "Build-Native.ps1")} with x64 MSVC.");
        Console.WriteLine($"Next: riz dev \"{path}\" --offline --from <BepInEx>" + (native ? " --allow-native" : ""));
    }

    // The normal Player manifest reader deliberately rejects this distinct runtime.
    // Derive vendor attributes from this single document, never from a second ID in Plugin.cs.
    private sealed record Observer(string Id, string Version, string[] Dependencies, ObserverNative[] Native)
    {
        internal string Generate()
        {
            var lines = Dependencies.Select(id => $"[BepInDependency(\"{id}\")]");
            // Let authors reference a loaded dependency without repeating its ID or casting PluginInfo.
            // Each getter consults the chainloader only when used, after dependency activation.
            var instances = Dependencies.Select(id =>
            {
                var label = StockObservers[id];
                var type = "global::" + ObserverAssemblyPrefix + label;
                return $"    internal static {type} {label} => ({type})" +
                    $"global::BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins[\"{id}\"].Instance;";
            });
            var binding = Native.Length == 0 ? "" : """
                [global::System.Runtime.CompilerServices.ModuleInitializer]
                internal static void BindPrivateLibraries()
                {
                    var resolver = global::System.AppContext.GetData("RizToolbox.Creator.NativeResolver")
                        as global::System.Runtime.InteropServices.DllImportResolver
                        ?? throw new global::System.InvalidOperationException("Start this project with riz dev --offline --allow-native.");
                    global::System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(typeof(Plugin).Assembly, resolver);
                }
                """;
            return $"using BepInEx;\nnamespace Observer;\n[BepInPlugin(\"{Id}\", \"{Id}\", \"{Version}\")]\n" +
                   string.Join('\n',lines) + "\npublic sealed partial class Plugin {\n" + binding + "\n}\n" +
                   "internal static class RizObservers {\n" + string.Join('\n', instances) + "\n}\n";
        }
    }

    private static Observer ReadObserver(string manifest)
    {
        Require(new FileInfo(manifest).Length <= 65536, "plugin.json exceeds 64 KiB.");
        var data = Document(manifest);
        var fields = new HashSet<string>(StringComparer.Ordinal) {
            "id", "version", "runtime", "targetSteamBuildId", "platform", "sdk", "dependencies",
            "nativeDependencies", "reloadable", "scorePolicy"
        };
        foreach (var p in data.EnumerateObject()) Require(fields.Remove(p.Name), "Unknown or duplicate field: " + p.Name);
        Require(fields.Count == 0, "Missing fields: " + string.Join(", ",fields));
        Require(data.GetProperty("runtime").GetString() == Be789 &&
            data.GetProperty("targetSteamBuildId").GetInt32() == 27110683 &&
            data.GetProperty("platform").GetString() == "win-x64" &&
            data.GetProperty("sdk").GetString() == SdkInfo.Version.ToString(),
            "Only BepInEx 6 IL2CPP be.789, Windows x64, Steam 27110683 and this Creator SDK are supported.");
        Require(!data.GetProperty("reloadable").GetBoolean() && data.GetProperty("scorePolicy").GetString() == "isolated",
            "Offline observers require isolated scoring and a fresh process.");
        var native = ObserverNative.Parse(data.GetProperty("nativeDependencies"));
        static string ReadId(JsonElement field)
        {
            var value = field.GetString() ?? "";
            Require(value.Length <= 128 && Regex.IsMatch(value, @"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+\z"),
                "Expected a dotted observer ID.");
            return value;
        }
        var id = ReadId(data.GetProperty("id"));
        Require(!id.StartsWith("riz.observer.", StringComparison.Ordinal), "Reserved observer ID.");
        var version = data.GetProperty("version").GetString() ?? "";
        Require(Version.TryParse(version,out var parsed) && parsed.ToString() == version &&
            parsed.Build >= 0 && parsed.Revision == -1, "Expected a three-part version.");
        var dependencies = data.GetProperty("dependencies").EnumerateArray().Select(ReadId).ToArray();
        Require(dependencies.Length == dependencies.Distinct(StringComparer.Ordinal).Count() &&
            !dependencies.Contains(id) && dependencies.Length <= 128, "Invalid observer dependencies.");
        var missing = dependencies.Except(StockObservers.Keys, StringComparer.Ordinal).ToArray();
        Require(missing.Length == 0, "The offline host does not provide: " + string.Join(", ", missing));
        return new(id, version, dependencies, native);
    }

    private static void CheckObserverConsent(Observer meta, Dictionary<string, string> options)
    {
        Require(!options.ContainsKey("--allow-native") || meta.Native.Length != 0,
            "--allow-native is only for projects with declared native dependencies.");
        if (meta.Native.Length != 0)
        {
            Require(options.ContainsKey("--allow-native"),
                "Native code runs with your permissions. Inspect the source and hashes, then use --allow-native for this offline session only.");
            Require(OperatingSystem.IsWindows() && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
                System.Runtime.InteropServices.Architecture.X64, "Native development requires Windows x64.");
        }
    }

    private static void CopyRuntime(IReadOnlyDictionary<string, byte[]> runtime, string session, List<string>? files = null)
    {
        var core = Directory.CreateDirectory(Path.Combine(session, "BepInEx", "core"));
        foreach (var (file, bytes) in runtime)
        {
            using var stream = File.Open(Path.Combine(core.FullName, file), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            files?.Add(stream.Name);
            stream.Write(bytes);
        }
    }

    // Inspect the exact same four plugins for source builds and for received ZIPs.
    private static string VerifyObserver(string session, Observer meta, string staging)
    {
        var bep = Path.Combine(session, "BepInEx");
        var plugins = Path.GetDirectoryName(staging)!;
        var assembly = Path.GetFileName(staging);
        var host = Tool("tools/observer-host");
        foreach (var sample in StockObservers.Values)
        {
            var file = ObserverAssemblyPrefix + sample + ".dll";
            File.Copy(Path.Combine(host,file), Path.Combine(plugins,file));
        }
        var report = CommunityCatalog.Inspect(bep);
        // Match the actual staged dependency assemblies to the kit used to build the project.
        var toolHashes = Document(Tool("sdk/player-build.json")).GetProperty("tools");
        foreach (var (id, label) in StockObservers)
        {
            var file = ObserverAssemblyPrefix + label + ".dll";
            Require(toolHashes.TryGetProperty("observer-host/" + file, out var hash) &&
                report.Items.Any(item => item.Id == id && item.File == "Community/" + file &&
                    item.Sha256 == hash.GetString()),
                "Creator observer dependency mismatch. Extract the full Creator kit again: " + file);
        }
        var author = report.Items.FirstOrDefault(i => i.Id == meta.Id);
        Require(author != null && author.File == "Community/" + assembly && author.Sha256 == Hash(staging) &&
            author.Version == meta.Version && author.Dependencies.SequenceEqual(meta.Dependencies) &&
            report.Items.Length == 4 && report.WithIssues == 0 && report.RequiresInterop == 0,
            "Cannot load observer. Check identity, dependencies and unsupported Unity references. " +
            string.Join(" / ",report.Items.SelectMany(item => item.Issues.Concat(item.GameReferences))));
        // A custom project or received ZIP may have bypassed the template's compile-time references.
        using var plugin = File.OpenRead(staging);
        using (var image = new PEReader(plugin, PEStreamOptions.LeaveOpen))
        {
            var reader = image.GetMetadataReader();
            foreach (var handle in reader.AssemblyReferences)
            {
                var name = reader.GetString(reader.GetAssemblyReference(handle).Name);
                if (!name.StartsWith(ObserverAssemblyPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                Require(meta.Dependencies.Any(id => name == ObserverAssemblyPrefix + StockObservers[id]),
                    "Undeclared be.789 observer reference: " + name);
            }
        }
        plugin.Position = 0;
        ObserverNative.CheckImports(plugin, meta.Native);
        return author!.Sha256;
    }

    private static void RunObserver(string session, Observer meta, string assembly, string hash, string fingerprint,
        Dictionary<string, string> options, HashSet<string> sdk, string? workspace)
    {
        var bep = Path.Combine(session, "BepInEx");
        var host = Tool("tools/observer-host");
        using var plugin = File.OpenRead(Path.Combine(bep, "plugins", "Community", assembly));
        Require(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(plugin)).Equals(hash, StringComparison.OrdinalIgnoreCase),
            "Staged observer changed after inspection.");
        Console.WriteLine("Running trusted observer code outside the game. This is not a sandbox.");
        File.WriteAllText(Path.Combine(session,"CreatorHost.exe"), "RizToolbox offline probe");
        var launch = new List<string> { Path.Combine(host,"RizToolbox.Creator.ObserverHost.dll"), session, meta.Id };
        if (options.TryGetValue("--with", out var companion))
        {
            var source = Ordinary(companion);
            var sdkMod = CheckMod(source, sdk, null);
            Require(sdkMod.Manifest.Id != meta.Id, "Use distinct IDs for the two mods.");
            var payload = Build(source, true, null).Payload;
            var folder = Directory.CreateDirectory(Path.Combine(session,"mods",sdkMod.Manifest.Id));
            foreach (var file in Directory.EnumerateFiles(payload, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(folder.FullName, Path.GetRelativePath(payload, Ordinary(file)));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
            }
            launch.Add(sdkMod.Manifest.Id);
        }
        // Preserve settings only for source projects. An archive never shares
        // settings with a project or with another ZIP claiming the same ID.
        var config = workspace == null ? null : Path.Combine(workspace, "config", meta.Id + ".cfg");
        var sessionConfig = Path.Combine(bep, "config", meta.Id + ".cfg");
        var before = config == null ? null : ReadConfig(config);
        if (before != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(sessionConfig)!);
            using var file = File.Open(sessionConfig, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            file.Write(before);
        }
        if (meta.Native.Length != 0)
        {
            Console.WriteLine("Native code enabled in this child process. Stop and restart to change it.");
            launch.AddRange(["--allow-native", assembly, hash, fingerprint]);
        }
        if (options.TryGetValue("--replay", out var replay)) launch.AddRange(["--replay", Ordinary(replay)]);
        if (options.TryGetValue("--follow", out var recording)) launch.AddRange(["--follow", recording]);
        Run("dotnet", launch.ToArray());
        if (config != null && ReadConfig(sessionConfig) is { } saved)
        {
            SaveConfig(config, before, saved);
            Console.WriteLine("Observer settings: " + config);
        }
    }

    private static void Advanced(string cmd, string project, Dictionary<string,string> options)
    {
        Require(cmd is "build" or "check" or "pack" || cmd == "dev" && (options.ContainsKey("--offline") || options.ContainsKey("--follow")),
            "Use riz dev <project> --offline --from <BepInEx>. Player installation and live reload are unavailable for advanced observers.");
        Require(options.Keys.All(k => k == "--from" || k == "--output" && cmd == "pack" || (k is "--offline" or "--with" or "--allow-native" or "--replay" or "--follow") && cmd == "dev"),
            "Use --from with dev --offline [--with <SDK project>] [--replay <session>] [--allow-native] or pack [--output <folder>].");
        Require(!File.Exists(Path.Combine(project, "song.json")) && !File.Exists(Path.Combine(project,"theme.json")),
            "Only one project type is permitted.");
        var sdk = CheckSdk();
        var name = Path.GetFileName(project);
        var csproj = Ordinary(Path.Combine(project, name + ".csproj"));
        Require(Regex.IsMatch(name,@"^[A-Za-z_][A-Za-z_0-9]{0,62}\z") && File.Exists(csproj),
            "Expected an observer project matching the folder name.");
        var path = Ordinary(Path.Combine(project,"plugin.json"));
        var fingerprint = Hash(path);
        var meta = ReadObserver(path);
        if (cmd == "dev") CheckObserverConsent(meta, options);
        foreach (var dependency in meta.Native)
        {
            using var verified = dependency.Open(project);
            Console.WriteLine($"Private win-x64 DLL: {dependency.FileName} | {dependency.Sha256}");
        }
        Console.WriteLine($"{meta.Id} {meta.Version} | {Be789} | Steam 27110683 | offline only");
        if (!options.TryGetValue("--from",out var from))
        {
            Require(cmd == "check", "Use --from with the extracted be.789 BepInEx directory.");
            Console.WriteLine("Manifest only. Provide --from to verify be.789.");
            return;
        }
        var runtime = CommunityCatalog.ReadObserverRuntime(Ordinary(from));
        if (cmd == "check")
        {
            Console.WriteLine("Verified be.789 components. No plugin executed.");
            return;
        }

        // Use an isolated tree even if --from points at a real installation.
        // Copy only pinned libraries. Do not search its plugins, cache or configuration.
        var workspace = Ordinary(Path.Combine(project, "obj", "riz-be789"));
        var intermediate = Ordinary(Path.Combine(workspace, Guid.NewGuid().ToString("N")));
        var session = Path.Combine(intermediate, "session");
        var bep = Path.Combine(session, "BepInEx");
        var core = Path.Combine(bep, "core");
        var plugins = Path.Combine(bep, "plugins", "Community");
        Directory.CreateDirectory(plugins);
        var files = new List<string>();
        try
        {
            CopyRuntime(runtime, session, files);
            var metadata = Path.Combine(intermediate, "Plugin.g.cs");
            File.WriteAllText(metadata, meta.Generate());
            var output = Path.Combine(intermediate, "out");
            // Match New-RizMod: resolve the SDK from this kit, and let SDK 8
            // restore net6 reference packs on machines without a local fallback.
            var sdkPackage = $"RizToolbox.Sdk.{SdkInfo.Version}.nupkg";
            var sdkHash = Hash(Tool("sdk/" + sdkPackage));
            // Same per-user, per-SDK restore as New-RizMod.ps1. BepInEx files and
            // MSBuild intermediates still belong to this project alone.
            var cache = Environment.GetEnvironmentVariable("RIZ_CREATOR_CACHE");
            if (string.IsNullOrEmpty(cache))
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                Require(Path.IsPathFullyQualified(local), "Set RIZ_CREATOR_CACHE to an absolute path.");
                cache = Path.Combine(local, "RizToolbox", "Creator");
            }
            Require(Path.IsPathFullyQualified(cache), "RIZ_CREATOR_CACHE must be an absolute path.");
            var packages = Ordinary(Path.Combine(cache, "riz-feed-" + sdkHash[..12]));
            var properties = new List<string> { "-p:BepCore=" + core, "-p:CreatorRoot=" + Kit, "-p:CreatorMetadata=" + metadata };
            // Only fixed switches reach MSBuild. A dependency ID never becomes a path or property name.
            foreach (var (id, sample) in StockObservers)
                properties.Add($"-p:RizObserver{sample}={meta.Dependencies.Contains(id, StringComparer.Ordinal)}");
            Run("dotnet", ["restore", csproj, "--configfile", Tool("NuGet.Config"), "--packages", packages,
                "-p:NuGetAudit=false", "--nologo", "-v:q", .. properties]);
            var restored = Ordinary(Path.Combine(packages, "riztoolbox.sdk", SdkInfo.Version.ToString(),
                sdkPackage.ToLowerInvariant()));
            Require(File.Exists(restored) && Hash(restored) == sdkHash, "Restore selected another SDK.");
            Run("dotnet", ["build", csproj, "--no-restore", "-c", "Release", "-m:1", "--nologo",
                "-v:q", "-o", output, .. properties]);
            Require(Hash(path) == fingerprint, "Project declaration changed during build.");
            var assembly = $"Be789.{name}.dll";
            var dll = Ordinary(Path.Combine(output,assembly));
            var staging = Path.Combine(plugins,assembly);
            File.Copy(dll,staging);
            var authorHash = VerifyObserver(session, meta, staging);
            if (meta.Native.Length != 0 && cmd is ("build" or "dev"))
            {
                var root = cmd == "build" ? output : session;
                File.Copy(path, Path.Combine(root, "plugin.json"));
                var native = Directory.CreateDirectory(Path.Combine(root, ObserverNative.Folder));
                foreach (var item in meta.Native)
                {
                    using var input = item.Open(project);
                    using var copy = File.Open(Path.Combine(native.FullName, item.FileName), FileMode.CreateNew,
                        FileAccess.Write, FileShare.None);
                    if (cmd == "dev") files.Add(copy.Name);
                    input.CopyTo(copy);
                }
            }
            if (cmd == "build") { Console.WriteLine(dll); return; }
            if (cmd == "dev")
            {
                RunObserver(session, meta, assembly, authorHash, fingerprint, options, sdk, workspace);
                return;
            }

            var dest = Ordinary(options.GetValueOrDefault("--output") ?? Path.GetDirectoryName(project)!);
            Require(!dest.Equals(project,StringComparison.OrdinalIgnoreCase) &&
                !dest.StartsWith(project + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                "Choose a pack destination outside the project.");
            Directory.CreateDirectory(dest);
            var archive = Ordinary(Path.Combine(dest,$"{meta.Id}-{meta.Version}-be789.zip"));
            Require(new FileInfo(path).Length + new FileInfo(staging).Length +
                meta.Native.Sum(item => new FileInfo(Path.Combine(project, ObserverNative.Folder, item.FileName)).Length)
                <= 64L * 1024 * 1024, "Unpacked development files exceed 64 MiB.");
            using var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen:true))
            {
                zip.CreateEntryFromFile(path,meta.Id + "/plugin.json");
                zip.CreateEntryFromFile(staging,meta.Id + "/" + assembly);
                foreach (var item in meta.Native)
                {
                    using var input = item.Open(project);
                    using var entry = zip.CreateEntry($"{meta.Id}/{ObserverNative.Folder}/{item.FileName}").Open();
                    input.CopyTo(entry);
                }
            }
            Require(Hash(path) == fingerprint && Hash(staging) == authorHash, "Observer changed while packing.");
            Require(memory.Length <= 64L * 1024 * 1024, "Development ZIP exceeds 64 MiB.");
            using var target = File.Open(archive,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            memory.Position = 0;
            memory.CopyTo(target);
            Console.WriteLine($"be.789 development archive: {archive}");
        }
        finally
        {
            // Only temporary runtime and native copies. Leave build outputs and the supplied BepInEx intact.
            foreach (var copy in files) File.Delete(Ordinary(copy));
        }
    }

    private static byte[]? ReadConfig(string path)
    {
        Ordinary(path);
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        Require(stream.Length <= 1024*1024, "Observer configuration exceeds 1 MiB.");
        var data = new byte[(int)stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    // Persist just the author's own configuration after a successful process.
    // Never import live-game settings or overwrite a concurrent author edit.
    private static void SaveConfig(string path, byte[]? before, byte[] saved)
    {
        if (before != null && saved.AsSpan().SequenceEqual(before)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Ordinary(path))!);
        var temp = Ordinary(path + "." + Guid.NewGuid().ToString("N") + ".tmp");
        using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            stream.Write(saved);
        try
        {
            if (before == null) File.Move(temp, path);
            else
            {
                using var current = new FileStream(Ordinary(path),FileMode.Open,FileAccess.Read,FileShare.Read | FileShare.Delete);
                Require(current.Length == before.Length, "Observer settings changed while running. Kept your edits.");
                var actual = new byte[before.Length];
                current.ReadExactly(actual);
                Require(actual.AsSpan().SequenceEqual(before), "Observer settings changed while running. Kept your edits.");
                File.Replace(temp, path, null);
            }
        }
        finally { if (File.Exists(temp)) File.Delete(Ordinary(temp)); }
    }
}
