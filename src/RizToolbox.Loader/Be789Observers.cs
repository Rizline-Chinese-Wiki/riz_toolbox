using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using RizToolbox.Sdk;

namespace RizToolbox.Loader;

/// <summary>Optional, explicitly installed, read-only be.789 observers. No fallback to
/// arbitrary files in the user's plugins folder or bindings from an older game.</summary>
internal static class Be789Observers
{
    internal static IDisposable? Start(string executable, RuntimeConfiguration mode, IEventBus events,
        IMainThreadDispatcher main, ILogger log, out string? status)
    {
        status = null;
        if (!mode.IsValid || mode.Mode != RuntimeMode.Developer || mode.EnableProofPlugins) return null;

        var game = Path.GetDirectoryName(executable)!;
        string marker = Path.Combine(game, Be789Files.Receipt);
        if (!File.Exists(marker)) return null;
        var handles = new List<FileStream>();
        try
        {
            main.VerifyAccess();
            Be789Files.CheckLayout(game);
            Be789Files.Ordinary(new FileInfo(marker));
            Be789Files.Ordinary(new FileInfo(marker).Directory!);
            var receipt = File.OpenRead(marker);
            handles.Add(receipt);
            if (receipt.Length is <= 0 or > 16384) throw new InvalidDataException("Invalid observer receipt size.");
            var owner = JsonSerializer.Deserialize<Be789Files.Marker>(receipt, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var host = typeof(Be789Observers).Assembly;
            if (owner is not { Schema: 1, Files: not null } || owner.Runtime != host.ManifestModule.ModuleVersionId ||
                owner.Files.Count != Be789Files.Paths.Count())
                throw new InvalidDataException("Observer installation belongs to another Player. Enable it again in Creator.");

            // Compare with the runtime's reviewed resources and fixed vendor hashes,
            // never just with the writable receipt. Keep files open through discovery.
            var vendor = new List<string>();
            var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                Path.GetFileNameWithoutExtension(Be789Files.Bridge)
            };
            using var sha = SHA256.Create();
            foreach (var path in Be789Files.Paths)
            {
                var full = Path.Combine(game, path);
                var file = File.OpenRead(full);
                handles.Add(file);
                if (file.Length is <= 0 or > 4 * 1024 * 1024) throw new InvalidDataException("Invalid size for " + path);
                var name = Path.GetFileNameWithoutExtension(path);
                identities.Add(name);
                var actual = Convert.ToHexString(sha.ComputeHash(file));
                if (!owner.Files.TryGetValue(path, out var installed) ||
                    !actual.Equals(installed, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Observer file changed " + path);
                if (Be789Files.RuntimeFiles.TryGetValue(name, out var known))
                {
                    if (actual != known) throw new InvalidDataException("Unexpected be.789 dependency " + name);
                    vendor.Add(full);
                }
                else
                {
                    using var original = Resource(name + ".dll");
                    if (actual != Convert.ToHexString(sha.ComputeHash(original)))
                        throw new InvalidDataException("Observer is not a bundled sample " + name);
                }
            }

            var context = AssemblyLoadContext.Default;
            if (context.Assemblies.Any(a => a.GetName().Name is { } id && identities.Contains(id)))
                throw new InvalidOperationException("BepInEx or another observer already owns this process. Restart required.");
            using var bridge = Resource(Be789Files.Bridge);
            foreach (var path in vendor) context.LoadFromAssemblyPath(path);
            var assembly = context.LoadFromStream(bridge);
            var entry = assembly.GetType("RizToolbox.Compatibility.BepInEx.BepInExSession", true)!
                .GetMethod("StartObservers", BindingFlags.NonPublic | BindingFlags.Static)!
                .CreateDelegate<Func<string, IEventBus, IMainThreadDispatcher, ILogger, IDisposable>>();
            var result = entry(executable, events, main, log);
            status = "be.789    3 / 3  只读观察插件已加载";
            // Logging errors must never strand an attached session outside host ownership.
            try { log.Log(LogLevel.Info, "[be.789] Settings, Sessions and Summary loaded under the existing host."); }
            catch { /* The session is already live and will be released at shutdown. */ }
            return result;
        }
        catch (Exception error)
        {
            status = "be.789    未加载，请检查 toolbox.log 并重启";
            try { log.Log(LogLevel.Warning, "[be.789] Optional observers unavailable. " + error.Message, error); }
            catch { /* A disabled optional feature must not stop the host. */ }
            return null;
        }
        finally
        {
            foreach (var file in handles) file.Dispose();
        }
    }

    private static Stream Resource(string file) => typeof(Be789Observers).Assembly
        .GetManifestResourceStream(Be789Files.Resource + file) ??
            throw new NotSupportedException("This Player was built without BepInEx observers.");
}
