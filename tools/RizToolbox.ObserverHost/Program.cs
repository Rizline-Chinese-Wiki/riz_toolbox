using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using RizToolbox.Compatibility.BepInEx;
using RizToolbox.Core;
using RizToolbox.Hosting;
using RizToolbox.Loader;
using RizToolbox.Sdk;

namespace RizToolbox.Creator.ObserverHost;

// Author-only process. The project is trusted code. Never initialize Unity,
// Doorstop, native interop or a second chainloader in the Player process.
internal static partial class Program
{
    private static int Main(string[] args)
    {
        using var stop = args is [.., "--follow", _] ? new CancellationTokenSource() : null;
        void Cancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; stop!.Cancel(); }
        if (stop != null) Console.CancelKeyPress += Cancel;
        try
        {
            RecordedSession? replay = null;
            if (args is [.., "--replay" or "--follow", var directory])
            {
                replay = stop == null ? RecordedSession.Read(directory) : RecordedSession.Follow(directory, stop.Token);
                args = args[..^2];
            }
            // This path does not load BepInEx, Unity, Doorstop or game assemblies.
            string? setting = null;
            if (args is ["--preview", .., "--setting", var value])
            {
                setting = value;
                args = args[..^2];
            }
            if (args is ["--preview", var folder, var dllHash, var manifestHash])
                return Preview([new(folder, dllHash, manifestHash)], setting, replay);
            if (args is ["--preview", var a, var dllA, var manifestA, "--with", var b, var dllB, var manifestB])
                return Preview([new(a, dllA, manifestA), new(b, dllB, manifestB)], setting, replay);
            if (args is ["--preview", ..]) throw new ArgumentException("Invalid preview arguments.");
            bool native = args.Length is 6 or 7 && args[^4] == "--allow-native";
            if (!native && args.Length is not (2 or 3)) throw new ArgumentException("Use riz dev <project> --offline --from <BepInEx>.");
            string root = Path.GetFullPath(args[0]);
            var executable = Path.Combine(root, "CreatorHost.exe");
            const string marker = "RizToolbox offline probe";
            if (Path.GetFileName(root) != "session" || !File.Exists(executable) ||
                new FileInfo(executable).Length != marker.Length || File.ReadAllText(executable) != marker)
                throw new InvalidDataException("A fresh Creator session is required.");
            var core = Path.Combine(root, "BepInEx", "core");
            var files = new Dictionary<string,string>(StringComparer.Ordinal);
            var leases = new List<FileStream>();
            try
            {
                foreach (var (name, expected) in Be789Files.RuntimeFiles)
                {
                    string path = Path.Combine(core, name + ".dll");
                    Be789Files.Ordinary(new FileInfo(path));
                    var stream = File.OpenRead(path);
                    leases.Add(stream);
                    if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(expected,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"Wrong be.789 component: {name}");
                    files.Add(name,path);
                }
                AssemblyLoadContext.Default.Resolving += (context, assembly) =>
                    files.TryGetValue(assembly.Name ?? "", out var file) ? context.LoadFromAssemblyPath(file) : null;
                if (native)
                    NativeSession.Register(root, args[1], args[^3], args[^2], args[^1], leases);
                return Run(root, args.Length is 3 or 7 ? args[2] : null, null,
                    (events, main, log) => LoadObservers(root, executable, args[1], events, main, log), replay: replay);
            }
            finally
            {
                if (native) AppContext.SetData(NativeSession.ResolverKey, null);
                foreach (var stream in leases) stream.Dispose();
            }
        }
        catch (OperationCanceledException) when (stop?.IsCancellationRequested == true) { return 0; }
        catch (Exception error)
        {
            Console.Error.WriteLine("ObserverHost: " + error.GetBaseException().Message);
            return 1;
        }
        finally { if (stop != null) Console.CancelKeyPress -= Cancel; }
    }

    // Defer all references to the vendor assemblies until the resolver is ready.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IDisposable LoadObservers(string root, string executable, string author,
        EventHub events, MainThreadDispatcher main, ConsoleLog log)
    {
        var bep = Path.Combine(root, "BepInEx");
        var session = BepInExSession.LoadApproved(executable, bep,
            Path.Combine(bep, "plugins", "Community"), events, main, log);
        var expected = new HashSet<string>(StringComparer.Ordinal) {
            "riz.observer.settings", "riz.observer.sessions", "riz.observer.summary", author
        };
        if (session.Errors.Count != 0 || session.Loaded.Count != 4 || !expected.SetEquals(session.Loaded))
        {
            session.Dispose();
            throw new InvalidOperationException("Expected the three packaged observers and " + author +
                ". Loaded: " + string.Join(", ", session.Loaded) + ". " + string.Join(" / ",session.Errors));
        }
        Console.WriteLine("Loaded be.789: " + string.Join(", ", session.Loaded));
        return session;
    }

    private static int Run(string root, string? companion, PluginDiscoveryResult? previewPackage,
        Func<EventHub, MainThreadDispatcher, ConsoleLog, IDisposable>? loadObservers, string? setting = null, RecordedSession? replay = null)
    {
        var log = new ConsoleLog();
        var events = new EventHub(log);
        using var main = new MainThreadDispatcher();
        var state = replay?.Initial() ?? new Snapshots();
        var caps = new CapabilityRegistry(new("Creator offline", "2022.3.62f2", "win-x64", "fixture", false), log);
        foreach (var id in new[] { GameCapabilityIds.Scenes, GameCapabilityIds.Runs,
                     AdapterOperationCapabilityIds.SceneRead, AdapterOperationCapabilityIds.SceneObserve,
                     AdapterOperationCapabilityIds.RunRead, AdapterOperationCapabilityIds.RunObserve })
            caps.Register<IGameStateService>(id, state);
        using var preview = previewPackage == null ? null : new ResultPreview(caps, main, log, state, previewPackage.Packages.Count > 1);
        using var packages = previewPackage != null ? PluginPackageLoader.LoadDiscovered(previewPackage, log) :
            companion == null ? PluginLoadResult.Empty : PluginPackageLoader.LoadDirectory(Path.Combine(root,"mods"), log);
        using var host = new PluginHost(caps, main, events, log, Path.Combine(root,"sdk-data"));
        preview?.RegisterSettings(caps, host);
        if (previewPackage != null || companion != null)
        {
            if (packages.Diagnostics.Count != 0 || packages.Packages.Count != (previewPackage?.Packages.Count ?? 1) ||
                companion != null && packages.Plugins.Single().Manifest.Id != companion)
                throw new InvalidDataException("Expected all independently built SDK projects.");
            foreach (var plugin in packages.Plugins)
            {
                var registration = host.Register(plugin);
                if (!registration.Success) throw new InvalidOperationException(registration.Error!.Message);
            }
            // Resolve dependencies and conflicts using the same host as Player.
            host.EnableAll();
            foreach (var status in host.Statuses)
            {
                if (status.State != PluginState.Enabled)
                    throw new InvalidOperationException($"{status.Id}: {status.LastError}" + (preview == null
                        ? " Offline mode provides scene and run snapshots only."
                        : " Preview provides scene and run snapshots, mod settings, HUD, pause and result text only."));
                Console.WriteLine("Loaded SDK mod: " + status.Id);
            }
        }
        preview?.ShowSettings(setting);
        using var session = loadObservers?.Invoke(events, main, log);
        if (replay != null) replay.Play(state, events, preview);
        else PlayExamples(state, events, preview);
        if (preview != null)
        {
            if (host.Statuses.Any(status => status.State != PluginState.Enabled))
                throw new InvalidOperationException("An SDK mod stopped during preview.");
            host.Dispose(); // Reverse activation order, before evaluating cleanup errors.
            preview.CheckReleased();
        }
        else if (companion != null && !host.Disable(companion).Success)
            throw new InvalidOperationException("The SDK mod failed or did not stop cleanly.");
        session?.Dispose();
        if (log.Errors > 0)
            throw new InvalidOperationException(preview == null ? $"Observer callbacks failed ({log.Errors})." :
                $"SDK preview callbacks failed ({log.Errors}).");
        Console.WriteLine(replay == null
            ? "Completed 2 synthetic runs. No game or Unity runtime started."
            : replay.IsLive
                ? $"Observed {replay.Count} events, {replay.Starts} starts and {replay.Results} results. Observer stopped."
                : $"Replayed {replay.Count} events, {replay.Starts} starts and {replay.Results} results. No game or Unity runtime started.");
        return 0;
    }

    private static void PlayExamples(Snapshots state, EventHub events, ResultPreview? preview)
    {
        long revision = 0, scene = 0;
        void Move(string next)
        {
            var previous = state.Current.Scene;
            state.Current = new(next, null, null, false)
                { SessionId = state.Session, Revision = ++revision, SceneGeneration = ++scene };
            events.Publish(new GameSceneChanged(previous, next)
                { SessionId = state.Session, Revision = revision, SceneGeneration = scene });
        }
        for (int n = 1; n <= 2; n++)
        {
            string run = "offline-" + n;
            // Keep the observer fixture's original scene sequence. The SDK preview
            // exercises the Player's HUD filter, which accepts the Level scene.
            Move(preview == null ? "InLevel" : "Level");
            state.Current = new(state.Current.Scene, run, "creator-easy", true)
            {
                SessionId = state.Session, Revision = ++revision, SceneGeneration = scene, Paused = false,
                Live = preview == null ? null : ResultPreview.Sample(n, resumed: false)
            };
            events.Publish(new RunStarted(run, "creator-easy")
                { SessionId = state.Session, Revision = revision, SceneGeneration = scene });
            if (preview != null)
            {
                preview.ShowHud(run, "HUD");
                state.Current = state.Current with { IsPlaying = false, Revision = ++revision, Paused = true };
                preview.ShowHud(run, "pause");
                state.Current = state.Current with
                {
                    IsPlaying = true, Revision = ++revision, Paused = false,
                    Live = ResultPreview.Sample(n, resumed: true)
                };
                preview.ShowHud(run, "resumed");
            }
            state.Current = state.Current with { IsPlaying = false, Revision = ++revision, Paused = null, Live = null };
            preview?.LeaveLevel();
            var result = new RunFinished(run, "creator-easy", n * 400000, n * .4, 10, 8, 0, 2, false, false)
                { SessionId = state.Session, Revision = revision, SceneGeneration = scene,
                  Timing = preview != null && n == 1 ? new ResultTiming(3, 1) : null,
                  AssociatedWithObservedStart = true, EndReason = RunEndReason.Completed };
            events.Publish(result);
            if (preview != null)
            {
                Move("LevelOver");
                preview.Show(result);
            }
            Move("LevelList");
        }
    }

    private sealed class Snapshots : IGameStateService
    {
        internal string Session { get; }
        internal GameStateSnapshot Current;
        internal Snapshots(string? session = null, string initialScene = "LevelList")
        {
            Session = session ?? Guid.NewGuid().ToString("N");
            Current = new(initialScene, null, null, false) { SessionId = Session };
        }
        public OperationResult<GameStateSnapshot> GetSnapshot() => OperationResult<GameStateSnapshot>.Ok(Current);
    }

    private sealed class ConsoleLog : ILogger
    {
        internal int Errors { get; private set; }
        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (level == LogLevel.Error || exception != null) Errors++;
            Console.WriteLine($"[{level}] {message} {exception?.GetBaseException().Message}".TrimEnd());
        }
    }
}
