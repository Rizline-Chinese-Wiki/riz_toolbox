using System.Diagnostics;
using System.Text.Json;
using RizToolbox.Hosting;

namespace RizToolbox.Creator;

internal static partial class Program
{
    internal static void Install(string source, PluginPackageMetadata info, string game)
    {
        var id = info.Manifest.Id;
        var location = Data(game, "mods/" + id);
        Require(!Directory.Exists(location) && !File.Exists(location), $"Already installed: {id}. For an opted-in mod, use riz dev.");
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
        WatchBuilds(project, initial, manifest, once, (next, nextHash) =>
        {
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

    private static void WatchOffline(string project, PluginPackageMetadata initial, bool preview, bool once)
    {
        Require(initial.Reloadable, "Offline watching requires a single-DLL project with reloadable set to true.");
        string? previous = null;
        Console.WriteLine(preview
            ? "Offline preview runs trusted mod code in a separate process with your permissions. No game or sandbox."
            : "Offline watch. No installation, game connection or live reload.");
        var manifest = Hash(Ordinary(Path.Combine(project, "plugin.json")));
        WatchBuilds(project, initial, manifest, once, (entry, hash) =>
        {
            if (previous == hash) { Console.WriteLine("No DLL change."); return; }
            Console.WriteLine($"Compiled {initial.Manifest.Id} | SHA-256 {hash}");
            if (preview)
            {
                try
                {
                    Run("dotnet", Tool("tools/observer-host/RizToolbox.Creator.ObserverHost.dll"),
                        "--preview", Path.GetDirectoryName(entry)!, hash, manifest);
                }
                catch (IOException ex) when (!once)
                {
                    Console.Error.WriteLine("Preview failed. Edit and save to try again. " + ex.Message);
                    previous = null;
                    return;
                }
            }
            previous = hash;
        });
    }

    // Live and offline development build the same isolated two-file payload. Only the
    // live caller above can change an installation. Never retry a failed host action.
    private static void WatchBuilds(string project, PluginPackageMetadata initial, string manifest, bool once,
        Action<string, string> accept)
    {
        var entry = initial.EntryAssembly;
        var id = initial.Manifest.Id;
        long sourceRevision = 0;
        void CheckManifest() => Require(Hash(Ordinary(Path.Combine(project, "plugin.json"))) == manifest,
            "Manifest changed. Restart the watcher. Reinstall and restart the game for live development.");
        static bool Ignored(string part) => part.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
            part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
            part.Equals(".vs", StringComparison.OrdinalIgnoreCase);
        static bool SourceFile(string path) =>
            Path.GetExtension(path).ToLowerInvariant() is ".cs" or ".csproj" or ".props" or ".targets" ||
            Path.GetFileName(path).Equals("plugin.json", StringComparison.OrdinalIgnoreCase);
        string SourceStamp()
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
            var stamp = SourceStamp();
            CheckManifest();
            string payload;
            try { payload = Build(project, true, null).Payload; }
            catch (Exception ex) when (!once)
            {
                Console.Error.WriteLine("Build failed. No DLL was deployed. " + ex.Message);
                return false;
            }
            var built = PluginPackageLoader.InspectDirectory(payload);
            Require(built.Metadata.Reloadable && built.Metadata.Manifest.Id == id && built.Fingerprints.Count == 2 &&
                built.Fingerprints.ContainsKey(entry) && Hash(Path.Combine(payload, "plugin.json")) == manifest,
                "Changed mod contract or extra files. Install and restart.");
            var next = Path.Combine(payload, entry);
            try
            {
                var hash = Hash(next);
                CheckManifest();
                // Notifications can arrive late. Also compare the inputs before
                // handing a build to the irreversible part of the reload.
                if (revision != Interlocked.Read(ref sourceRevision) || stamp != SourceStamp())
                {
                    Console.WriteLine("Source changed during compilation. Skipped outdated DLL.");
                    return true;
                }
                accept(next, hash);
            }
            finally
            {
                // Build validated the random stage and both files. Leave unrelated files alone.
                File.Delete(next);
                File.Delete(Path.Combine(payload, "plugin.json"));
                Directory.Delete(payload);
                Directory.Delete(Path.GetDirectoryName(payload)!);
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
        using var changes = new FileSystemWatcher(project)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
        };
        bool Relevant(string path)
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
        void Change(object sender, FileSystemEventArgs args) { if (Relevant(args.FullPath)) Signal(); }
        changes.Created += Change;
        changes.Deleted += Change;
        changes.Changed += Change;
        changes.Renamed += (_, e) => { if (Relevant(e.FullPath) || Relevant(e.OldFullPath)) Signal(); };
        changes.Error += (_, _) => Signal();
        changes.EnableRaisingEvents = true;
        try
        {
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
