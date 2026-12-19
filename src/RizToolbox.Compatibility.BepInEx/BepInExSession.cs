using System.Security.Cryptography;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using RizToolbox.Sdk;

namespace RizToolbox.Compatibility.BepInEx;

/// <summary>Optional, process-lifetime bridge. Only the host can supply the approved plugin root.
/// Does not initialize a second Doorstop or install the IL2CPP chainloader's startup detour.</summary>
internal sealed class BepInExSession : IDisposable
{
    private static int _entered;
    private readonly IDisposable _run;
    private readonly IDisposable _scene;
    internal IReadOnlyList<string> Loaded { get; }
    internal IReadOnlyList<string> Errors { get; }

    private BepInExSession(IL2CPPChainloader loader, IEventBus events)
    {
        Loaded = Array.AsReadOnly(loader.Plugins.Keys.ToArray());
        Errors = Array.AsReadOnly(loader.DependencyErrors.ToArray());
        _scene = events.Subscribe<GameSceneChanged>(RizEvents.Notify);
        try { _run = events.Subscribe<RunStarted>(RizEvents.Notify); }
        catch { _scene.Dispose(); throw; }
    }

    // The original host must already own the main thread and the runtime entry.
    // Loading ordinary BasePlugin assemblies does not by itself prepare Unity type bindings.
    internal static BepInExSession LoadApproved(string executable, string bepDirectory, string approvedDirectory,
        IEventBus events, IMainThreadDispatcher main, ILogger log)
    {
        main.VerifyAccess();
        if (!OperatingSystem.IsWindows() || System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.X64)
            throw new PlatformNotSupportedException("The IL2CPP compatibility provider requires Windows x64.");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(bepDirectory));
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(approvedDirectory));
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable) ||
            !Directory.Exists(path) ||
            !string.Equals(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(executable))!, "BepInEx"), root, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.Combine(root, "plugins", "Community"), path, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A verified executable and an approved plugin subtree are required.");
        // The regular plugins/RizToolbox installation must not be scanned by the foreign loader.
        for (var current = new DirectoryInfo(path); current is not null; current = current.Parent)
            RejectLink(current);
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(path));
        while (pending.TryPop(out var folder))
            foreach (var item in folder.EnumerateFileSystemInfos())
            {
                RejectLink(item);
                if (item is DirectoryInfo child) pending.Push(child);
            }
        Check(typeof(BasePlugin).Assembly.Location, "82B34446C073B50F0C7AE9A3007FE61DAF1114C12DAA94084764A4B10EE16AE7");
        Check(typeof(Paths).Assembly.Location, "26D79570FC2A491ED18F9D4557AE6CAA34882591219D55E3D236A5F04E7107F2");
        if (Interlocked.Exchange(ref _entered, 1) != 0 || !string.IsNullOrEmpty(Paths.BepInExRootPath))
            throw new InvalidOperationException("A BepInEx session already owns this process. Restart to change it.");

        // Set the roots before touching BepInEx configuration or plugin constructors.
        // LoadPlugins executes BepInEx discovery, ordering, config and BasePlugin.Load.
        // Never call IL2CPPChainloader.Initialize, which owns an independent runtime-invoke detour.
        Paths.SetExecutablePath(executable, root, Path.Combine(root, "interop"));
        if (IL2CPPChainloader.Instance is not null)
            throw new InvalidOperationException("An IL2CPP chainloader is already active.");
        var loader = new IL2CPPChainloader();
        IL2CPPChainloader.Instance = loader;
        RizEvents.Begin(log);
        try
        {
            loader.LoadPlugins(path);
            return new BepInExSession(loader, events);
        }
        catch { RizEvents.Close(); throw; }
    }

    private static void RejectLink(FileSystemInfo item)
    {
        if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked files or directories cannot enter the approved plugin tree.");
    }

    private static void Check(string path, string expected)
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        if (Convert.ToHexString(sha.ComputeHash(stream)) != expected)
            throw new NotSupportedException("Only the pinned BepInEx 6 IL2CPP be.789 build is supported.");
    }

    private bool _disposed;
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _run.Dispose(); }
        finally { try { _scene.Dispose(); } finally { RizEvents.Close(); } }
        // Never clear Instance or release native libraries. Foreign plugins may still
        // hold delegates. Only process exit ends their lifetime.
    }
}

/// <summary>Optional copied events for BepInEx BasePlugins. No mutable host service is exported.</summary>
public static class RizEvents
{
    public static event Action<GameSceneChanged>? SceneChanged;
    public static event Action<RunStarted>? RunStarted;
    private static ILogger? _log;
    internal static void Begin(ILogger log) => _log = log;
    internal static void Notify(GameSceneChanged value) => Publish(SceneChanged, value);
    internal static void Notify(RunStarted value) => Publish(RunStarted, value);
    private static void Publish<T>(Action<T>? handlers, T value)
    {
        if (handlers is null || _log is null) return;
        foreach (Action<T> handler in handlers.GetInvocationList())
            try { handler(value); }
            catch (Exception error) { _log?.Log(LogLevel.Error, "BepInEx event callback failed.", error); }
    }
    internal static void Close()
    {
        _log = null;
        SceneChanged = null;
        RunStarted = null;
    }
}
