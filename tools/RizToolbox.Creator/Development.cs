using System.Diagnostics;
using System.Text.Json;
using RizToolbox.Hosting;

namespace RizToolbox.Creator;

internal static partial class Program
{
    private static string NewInstallPath(string game, string id)
    {
        Installation.PlayerInstaller.EnsureDeveloperTarget(game, id);
        var location = Data(game, "mods/" + id);
        Require(!Directory.Exists(location) && !File.Exists(location), $"Already installed: {id}. For an opted-in mod, use riz dev.");
        return location;
    }

    internal static void Install(string source, PluginPackageMetadata info, string game)
    {
        var id = info.Manifest.Id;
        // Compilation can be slow. Hold the same lock as Player only while publishing,
        // and repeat the pre-build ownership check after acquiring it.
        using var gate = Installation.PlayerInstaller.AcquireDeveloperInstallLock(game);
        var location = NewInstallPath(game, id);
        var stage = Data(game, "stage-" + Guid.NewGuid().ToString("N") + "/" + id);
        var root = Path.GetDirectoryName(stage)!;
        var image = PluginPackageLoader.InspectDirectory(source);
        Require(image.Metadata.Manifest.Id == id, "The build changed its mod ID.");
        Directory.CreateDirectory(stage);
        try
        {
            foreach (var (relative, hash) in image.Fingerprints)
            {
                var path = Ordinary(Path.Combine(source, relative));
                var copy = Path.Combine(stage, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(path, copy);
                Require(Hash(copy).Equals(hash, StringComparison.OrdinalIgnoreCase), $"Build changed during deployment: {relative}");
            }
            var actual = PluginPackageLoader.InspectDirectory(stage);
            Require(actual.Fingerprints.Count == image.Fingerprints.Count, "Staged files changed.");
            CheckDependencies(actual.Metadata.Manifest, game);
            Directory.CreateDirectory(Data(game, "mods"));
            Directory.Move(stage, location);
            Console.WriteLine($"Installed {id} into {location}. Restart the game for first discovery.");
        }
        finally
        {
            // Only the randomly created staging directory, never the installed package.
            if (Directory.Exists(root) && Ordinary(root) == root) Directory.Delete(root, true);
        }
    }

    private static (string Session, bool Enabled, bool Disabled) Status(string game, string id)
    {
        var path = Data(game, "status.json");
        Require(File.Exists(path), "No host session. Start the installed Player in Developer mode from Steam before running riz dev.");
        var status = Document(path);
        var runtime = status.GetProperty("runtime");
        Require(!status.GetProperty("stopped").GetBoolean() &&
            runtime.GetProperty("Mode").GetString() == "Developer" &&
            runtime.GetProperty("IsValid").GetBoolean() &&
            runtime.GetProperty("AllowOptionalWrites").GetBoolean() &&
            !runtime.GetProperty("EnableProofPlugins").GetBoolean(), "Start a Developer session without proof plugins.");
        var session = status.GetProperty("diagnostics").GetProperty("SessionId").GetString();
        Require(!string.IsNullOrWhiteSpace(session), "Missing host session.");
        var pid = status.GetProperty("processResources").GetProperty("processId").GetInt32();
        using var process = Process.GetProcessById(pid);
        Require(string.Equals(process.MainModule?.FileName, Path.Combine(game, "Rizline.exe"), StringComparison.OrdinalIgnoreCase),
            "The snapshot belongs to another process. Start this Player from Steam.");
        var entries = status.GetProperty("plugins").EnumerateArray().Where(r => r.GetProperty("Id").GetString() == id).ToArray();
        Require(entries.Length == 1, "The current host has not discovered this mod. Restart after installation.");
        var active = entries[0].GetProperty("State").GetInt32() == 2;
        Require(entries[0].GetProperty("DesiredEnabled").GetBoolean() == active,
            "The requested and active states differ. Resolve dependencies before reloading.");
        return (session!, active, entries[0].GetProperty("State").GetInt32() == 0);
    }

    private static void Develop(string project, string game, PluginPackageMetadata initial, bool once, bool stageOnly)
    {
        Require(initial.Reloadable, "Set reloadable to true before the first install. Only single-DLL mods can reload.");
        var id = initial.Manifest.Id;
        Installation.PlayerInstaller.EnsureDeveloperTarget(game, id);
        var start = Status(game, id);
        Require(!stageOnly || start.Disabled, "Disable this mod in the Developer panel before staging.");
        var session = start.Session;
        var installed = Data(game, "mods/" + id);
        var entry = initial.EntryAssembly;
        var current = Ordinary(Path.Combine(installed, entry));
        var target = PluginPackageLoader.InspectDirectory(installed);
        Require(target.Metadata.Reloadable && target.Metadata.Manifest.Id == id, "Game package is not reloadable.");
        string expected = Hash(current);
        var manifest = Hash(Ordinary(Path.Combine(installed, "plugin.json")));
        WatchBuilds([new(project, initial, manifest)], once, images =>
        {
            var next = images[0].Entry;
            var nextHash = images[0].Digest;
            Require(Hash(Ordinary(current)) == expected && Hash(Ordinary(Path.Combine(installed, "plugin.json"))) == manifest,
                "The installed files changed outside this session.");
            if (nextHash == expected) { Console.WriteLine("No DLL change."); return; }

            var state = Status(game, id);
            Require(state.Session == session, "The game restarted. Start a new development session.");
            Require(!stageOnly || state.Disabled, "The mod is no longer disabled.");
            Require(Hash(Ordinary(Path.Combine(installed, "plugin.json"))) == manifest,
                "The installed manifest changed during the build.");
            Reload(game, id, session, state.Enabled, current, expected, next, nextHash, stageOnly:stageOnly);
            expected = nextHash;
        });
    }

    private sealed record SourceProject(string Folder, PluginPackageMetadata Info, string ManifestHash);
    private sealed record BuiltImage(string Entry, string Digest);

    private static string CurrentRecording(string game)
    {
        var path = Data(game, "status.json");
        Require(File.Exists(path), "Start Player and enter the main menu before using --follow.");
        var status = Document(path);
        var runtime = status.GetProperty("runtime");
        Require(!status.GetProperty("stopped").GetBoolean() && runtime.GetProperty("IsValid").GetBoolean() &&
            runtime.GetProperty("Mode").GetString() is "Standard" or "Developer" && !runtime.GetProperty("EnableProofPlugins").GetBoolean(),
            "Use --follow with an active Player session without proof plugins.");
        // Ignore absolute paths in the status file. Stay under this Player's diagnostics root.
        string? id = status.GetProperty("diagnostics").GetProperty("SessionId").GetString();
        Require(id is { Length: > 0 and <= 128 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'),
            "Invalid diagnostic session ID.");
        return Data(game, "diagnostics/" + id);
    }

    private static void WatchOffline(string project, string? companion, bool preview, bool once, string? setting, string? replay,
        bool follow = false)
    {
        var sdk = CheckSdk();
        SourceProject Open(string folder)
        {
            var file = Ordinary(Path.Combine(folder, "plugin.json"));
            Require(!File.Exists(Path.Combine(folder, "song.json")) && !File.Exists(Path.Combine(folder, "theme.json")),
                "Offline development watches a managed mod. Use check and pack for content.");
            Require(!Document(file).TryGetProperty("runtime", out _), "Preview requires an ordinary SDK project.");
            var hash = Hash(file);
            var info = CheckMod(folder, sdk, null);
            Require(info.Reloadable, "Offline watching requires a single-DLL project with reloadable set to true.");
            return new(folder, info, hash);
        }
        var projects = new List<SourceProject> { Open(project) };
        if (companion != null)
        {
            var other = Ordinary(companion);
            static bool Inside(string folder, string parent) =>
                (folder + Path.DirectorySeparatorChar).StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            Require(!Inside(project, other) && !Inside(other, project), "Use two separate SDK project folders.");
            var second = Open(other);
            Require(!string.Equals(second.Info.Manifest.Id, projects[0].Info.Manifest.Id, StringComparison.OrdinalIgnoreCase),
                "The two preview projects must have different mod IDs.");
            projects.Add(second);
        }
        if (setting != null)
        {
            var entries = setting.Split(',', 17);
            Require(entries.Length <= 16, "Preview accepts at most 16 settings.");
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                var parts = entry.Split(['/', '=']);
                Require(parts is [_, { Length: > 0 and <= 40 }, { Length: > 0 and <= 40 }] &&
                    entry == $"{parts[0]}/{parts[1]}={parts[2]}" && projects.Any(item => item.Info.Manifest.Id == parts[0]) &&
                    parts.Skip(1).All(part => part.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')),
                    "Expected --setting mod.id/key=value for each comma-separated preview setting.");
                Require(keys.Add($"{parts[0]}/{parts[1]}"), "Duplicate preview setting.");
            }
        }
        string[]? previous = null;
        Console.WriteLine(follow ? "Following Player events. Only run trusted projects. No sandbox or installation." : preview
            ? "Offline preview runs trusted mod code in a separate process with your permissions. No game or sandbox."
            : "Offline watch. No installation, game connection or live reload.");
        WatchBuilds(projects, once, images =>
        {
            var hashes = images.Select(image => image.Digest).ToArray();
            if (previous != null && hashes.SequenceEqual(previous)) { Console.WriteLine("No DLL change."); return; }
            for (int i = 0; i < images.Count; i++)
                Console.WriteLine($"Compiled {projects[i].Info.Manifest.Id} | SHA-256 {hashes[i]}");
            if (preview)
            {
                var args = new List<string> { Tool("tools/observer-host/RizToolbox.Creator.ObserverHost.dll") };
                for (int i = 0; i < images.Count; i++)
                    args.AddRange([i == 0 ? "--preview" : "--with", Path.GetDirectoryName(images[i].Entry)!,
                        hashes[i], projects[i].ManifestHash]);
                if (setting != null) args.AddRange(["--setting", setting]);
                if (replay != null) args.AddRange([follow ? "--follow" : "--replay", replay]);
                try
                {
                    Run("dotnet", args.ToArray());
                }
                catch (IOException ex) when (!once)
                {
                    Console.Error.WriteLine("Preview failed. Edit and save to try again. " + ex.Message);
                    previous = null;
                    return;
                }
            }
            previous = hashes;
        });
    }

    // Live and offline development build the same isolated two-file payload. Only the
    // live caller above can change an installation. Never retry a failed host action.
    private static void WatchBuilds(IReadOnlyList<SourceProject> projects, bool once, Action<IReadOnlyList<BuiltImage>> accept)
    {
        long sourceRevision = 0;
        void CheckManifests()
        {
            foreach (var input in projects)
                Require(Hash(Ordinary(Path.Combine(input.Folder, "plugin.json"))) == input.ManifestHash,
                    $"Manifest changed. Restart the watcher. Reinstall and restart the game for live development. ({input.Info.Manifest.Id})");
        }
        static bool Ignored(string part) => part.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
            part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
            part.Equals(".vs", StringComparison.OrdinalIgnoreCase);
        static bool SourceFile(string path) =>
            Path.GetExtension(path).ToLowerInvariant() is ".cs" or ".csproj" or ".props" or ".targets" ||
            Path.GetFileName(path).Equals("plugin.json", StringComparison.OrdinalIgnoreCase);
        static string SourceStamp(string project)
        {
            // Skip the restored NuGet feed and build output before descending.
            // A directory junction must never turn this into a scan outside the project.
            var pending = new Stack<DirectoryInfo>();
            var files = new List<string>();
            pending.Push(new DirectoryInfo(project));
            while (pending.TryPop(out var folder))
            {
                foreach (var item in folder.EnumerateFileSystemInfos())
                {
                    if (Ignored(item.Name)) continue;
                    if (item is DirectoryInfo child)
                    {
                        if ((child.Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(child);
                    }
                    else if (SourceFile(item.Name))
                        files.Add(Path.GetRelativePath(project, item.FullName) + ":" + Hash(Ordinary(item.FullName)));
                }
            }
            files.Sort(StringComparer.Ordinal);
            return string.Join("\n", files);
        }
        bool Compile()
        {
            var revision = Interlocked.Read(ref sourceRevision);
            var stamps = projects.Select(input => SourceStamp(input.Folder)).ToArray();
            CheckManifests();
            var images = new List<BuiltImage>(projects.Count);
            try
            {
                foreach (var input in projects)
                {
                    string payload;
                    try { payload = Build(input.Folder, true, null).Payload; }
                    catch (Exception ex) when (!once)
                    {
                        Console.Error.WriteLine("Build failed. No DLL was deployed. " + ex.Message);
                        return false;
                    }
                    var built = PluginPackageLoader.InspectDirectory(payload);
                    var entry = input.Info.EntryAssembly;
                    Require(built.Metadata.Reloadable && built.Metadata.Manifest.Id == input.Info.Manifest.Id &&
                        built.Fingerprints.Count == 2 && built.Fingerprints.ContainsKey(entry) &&
                        Hash(Path.Combine(payload, "plugin.json")) == input.ManifestHash,
                        "Changed mod contract or extra files. Install and restart.");
                    var next = Path.Combine(payload, entry);
                    images.Add(new(next, Hash(next)));
                }
                CheckManifests();
                // Notifications can arrive late. Also compare the inputs before
                // handing a build to the irreversible part of the reload.
                if (!stamps.SequenceEqual(projects.Select(input => SourceStamp(input.Folder))) ||
                    revision != Interlocked.Read(ref sourceRevision))
                {
                    Console.WriteLine("Source changed during compilation. Skipped outdated DLL.");
                    return true;
                }
                accept(images);
            }
            finally
            {
                // Build validated the random stage and both files. Leave unrelated files alone.
                foreach (var image in images)
                {
                    var payload = Path.GetDirectoryName(image.Entry)!;
                    File.Delete(image.Entry);
                    File.Delete(Path.Combine(payload, "plugin.json"));
                    Directory.Delete(payload);
                    Directory.Delete(Path.GetDirectoryName(payload)!);
                }
            }
            return false;
        }
        if (once)
        {
            // A build target may itself keep editing the source on every build.
            if (Compile() && Compile())
                throw new IOException("Source keeps changing. Save the project and run the command again.");
            return;
        }

        using var requests = new AutoResetEvent(false);
        bool Relevant(string project, string path)
        {
            var parts = Path.GetRelativePath(project, path).Split(Path.DirectorySeparatorChar);
            if (parts.Any(Ignored)) return false;
            // Moving a directory can add or remove an entire source tree with just one event.
            return SourceFile(path) || !Path.HasExtension(path) || Directory.Exists(path);
        }
        bool stopped = false;
        void Signal()
        {
            lock (requests)
            {
                if (stopped) return;
                Interlocked.Increment(ref sourceRevision);
                requests.Set();
            }
        }
        var watchers = new List<FileSystemWatcher>();
        try
        {
            foreach (var input in projects)
            {
                var changes = new FileSystemWatcher(input.Folder)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                watchers.Add(changes);
                void Change(object sender, FileSystemEventArgs args) { if (Relevant(input.Folder, args.FullPath)) Signal(); }
                changes.Created += Change;
                changes.Deleted += Change;
                changes.Changed += Change;
                changes.Renamed += (_, e) => { if (Relevant(input.Folder, e.FullPath) || Relevant(input.Folder, e.OldFullPath)) Signal(); };
                changes.Error += (_, _) => Signal();
                changes.EnableRaisingEvents = true;
            }
            while (true)
            {
                if (!Compile())
                {
                    Console.WriteLine("Watching source changes. Ctrl+C stops this session.");
                    requests.WaitOne();
                }
                // On a superseded build, consume the save that already triggered
                // the retry. A changed stamp alone must wake us up as well.
                while (requests.WaitOne(350)) { }
            }
        }
        finally
        {
            // A filesystem notification may have been queued just before disposal.
            lock (requests) stopped = true;
            foreach (var watcher in watchers) watcher.Dispose();
        }
    }

    internal static void Reload(string game, string id, string session, bool enabled, string current,
        string expected, string next, string nextHash, Action<string>? send = null, bool stageOnly = false)
    {
        Require(!stageOnly || !enabled, "Disable the mod before staging.");
        Installation.PlayerInstaller.EnsureDeveloperTarget(game, id);
        var backupRoot = Data(game, "creator-backups/" + id);
        Directory.CreateDirectory(backupRoot);
        var temp = Path.Combine(backupRoot, Guid.NewGuid().ToString("N") + ".tmp");
        var backup = Ordinary(Path.Combine(backupRoot, expected + ".dll"));
        void Command(string action)
        {
            if (send != null) send(action);
            else Script("Reload-RizMod", "-GameDirectory", game, "-PluginId", id,
                "-SessionId", session, "-Action", action);
        }

        bool disabled = false, replaced = false, accepted = false;
        File.Copy(next, temp);
        try
        {
            Require(Hash(temp) == nextHash, "Staged code changed.");
            if (!File.Exists(backup)) File.Copy(current, backup);
            Require(Hash(backup) == expected, "The previous DLL backup does not match.");
            if (enabled) { Command("disable"); disabled = true; }
            Require(Hash(current) == expected, "Installed code changed before reload.");
            File.Replace(temp, current, null);
            replaced = true;
            if (stageOnly)
            {
                Console.WriteLine($"Updated {id} on disk. SHA-256 {nextHash.ToUpperInvariant()}. Previous DLL: {backup}");
                Console.WriteLine("Current instance unchanged. Confirm reload in F10. Cancel leaves the new file on disk for next startup.");
                return;
            }
            Command("reload");
            accepted = true;
            if (enabled) Command("enable");
            Console.WriteLine($"Reloaded {id}. Previous DLL: {backup}");
        }
        catch (Exception error)
        {
            if (accepted)
                throw new IOException($"Host accepted the new DLL. Check activation before retrying. {error.Message}");
            if (replaced && error is not ExplicitRejection)
                throw new IOException($"Reload outcome unknown. Stopped without retrying. Previous DLL: {backup}. {error.Message}");
            if (replaced)
            {
                Require(Hash(current) == nextHash, "Installed code changed. Rollback would overwrite another edit.");
                File.Copy(backup, temp);
                File.Replace(temp, current, null);
            }
            if (disabled) Command("enable");
            throw;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal sealed class ExplicitRejection() : IOException("The host refused this reload. Check the Developer log.") { }
}
