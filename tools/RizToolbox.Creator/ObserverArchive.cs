using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using RizToolbox.Installation;
using RizToolbox.Community;
using RizToolbox.Sdk;

namespace RizToolbox.Creator;

internal static partial class Program
{
    // doctor and dev consume the same bounded ZIP snapshot. A null run means
    // inspection only, with no MSBuild, vendor initialization or plugin execution.
    private static void ObserverArchive(string source, string from, Dictionary<string, string>? run, bool json = false)
    {
        Require(File.Exists(source) && Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase),
            "Use --from with a be.789 development ZIP.");
        var sdk = CheckSdk();
        var (digest, files) = PlayerInstaller.ReadDevelopmentArchive(source);
        var temp = Directory.CreateTempSubdirectory("riz-be789-");
        try
        {
            var session = Directory.CreateDirectory(Path.Combine(Ordinary(temp.FullName), "session")).FullName;
            var manifest = Path.Combine(session, "plugin.json");
            var key = files.Keys.SingleOrDefault(k => k.EndsWith("/plugin.json", StringComparison.Ordinal));
            Require(key != null && files[key].Length <= 65536, "Expected one plugin.json up to 64 KiB.");
            WriteNew(manifest, files[key!]);
            var meta = ReadObserver(manifest);
            var root = meta.Id + "/";
            Require(key == root + "plugin.json" && files.Count == meta.Native.Length + 2,
                "The ZIP root must match the observer ID and contain only declared files.");
            var entry = files.Keys.SingleOrDefault(k => k.StartsWith(root, StringComparison.Ordinal) &&
                Regex.IsMatch(k[root.Length..], @"^Be789\.[A-Za-z_][A-Za-z_0-9]{0,62}\.dll\z"));
            Require(entry != null, "Expected a single Be789.<project>.dll at the root of the observer.");
            var assembly = entry![root.Length..];
            var bytes = files[entry];
            using (var image = new PEReader(new MemoryStream(bytes, writable: false)))
            {
                var metadata = image.GetMetadataReader();
                Require(metadata.IsAssembly && metadata.GetString(metadata.GetAssemblyDefinition().Name) + ".dll" == assembly,
                    "Observer assembly name differs from its file name.");
            }

            foreach (var item in meta.Native)
            {
                var relative = ObserverNative.Folder + "/" + item.FileName;
                Require(files.TryGetValue(root + relative, out var data), "Missing declared library: " + relative);
                Directory.CreateDirectory(Path.Combine(session, ObserverNative.Folder));
                WriteNew(Path.Combine(session, relative), data!);
                using var verified = item.Open(session);
            }
            if (run != null) CheckObserverConsent(meta, run);

            CopyRuntime(CommunityCatalog.ReadObserverRuntime(Ordinary(from)), session);
            var plugins = Directory.CreateDirectory(Path.Combine(session, "BepInEx", "plugins", "Community"));
            var staged = Path.Combine(plugins.FullName, assembly);
            WriteNew(staged, bytes);
            var hash = VerifyObserver(session, meta, staged);
            Require(hash == Digest(bytes) && Hash(manifest) == Digest(files[key!]), "Observer changed while staging.");

            if (run == null)
            {
                var report = new
                {
                    schemaVersion = 1, status = "checked", scope = "offline", kind = "be789", sourceKind = "zip",
                    pluginCodeExecuted = false, playerInstallable = false, installedDependenciesChecked = false,
                    packagePath = source, archiveSha256 = digest, target = SdkCapabilityGuide.Target,
                    sdkVersion = SdkInfo.Version, runtime = Be789, id = meta.Id, version = meta.Version,
                    entryAssembly = assembly, dependencies = meta.Dependencies, reloadable = false, scorePolicy = "isolated",
                    requiresNativeConsent = meta.Native.Length != 0,
                    files = files.OrderBy(f => f.Key, StringComparer.Ordinal)
                        .Select(f => new { path = f.Key, sha256 = Digest(f.Value) })
                };
                if (json) Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                else
                {
                    Console.WriteLine($"be.789   {meta.Id}   v{meta.Version}   {report.target}   SDK {report.sdkVersion}");
                    Console.WriteLine($"ZIP SHA-256   {digest}");
                    foreach (var id in meta.Dependencies) Console.WriteLine("随包依赖   " + id);
                    foreach (var file in report.files) Console.WriteLine($"{file.sha256}   {file.path}");
                    if (report.requiresNativeConsent) Console.WriteLine("包含原生库。只对可信包使用 --allow-native。");
                    Console.WriteLine("只供 Creator 离线试跑，不能导入 Player。检查未执行插件代码。");
                }
                return;
            }

            Console.WriteLine($"be.789   {meta.Id}   v{meta.Version}   ZIP SHA-256   {digest}");
            RunObserver(session, meta, assembly, hash, Digest(files[key!]), run, sdk, workspace: null);
        }
        finally
        {
            // The trusted child may have created files. Never follow a link on cleanup.
            _ = Files.Walk(Files.Root(temp.FullName)).Count();
            temp.Delete(recursive: true);
        }

        static string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

        static void WriteNew(string path, byte[] data)
        {
            using var output = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(data);
        }
    }
}
