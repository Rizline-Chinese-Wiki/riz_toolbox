using System.Text.Json;
using System.Text.Json.Serialization;
using RizToolbox.Installation;
using RizToolbox.Sdk;

namespace RizToolbox.Creator;

internal static partial class Program
{
    private static int DoctorPackage(string input, bool json, string? observerRuntime)
    {
        string source;
        OfflineItem? archive = null;
        ModInspection? mod;
        try
        {
            source = Ordinary(input);
            if (observerRuntime != null)
            {
                ObserverArchive(source, observerRuntime, run: null, json);
                return 0;
            }
            if (Directory.Exists(source))
                mod = PlayerInstaller.InspectModDirectory(source);
            else
            {
                Require(File.Exists(source) && Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase),
                    "请选择模组目录或已有的 ZIP 文件。");
                archive = PlayerInstaller.InspectArchive(source, out mod);
            }
        }
        catch (Exception error) when (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { schemaVersion = 1, status = "rejected", error = error.Message }));
            return 1;
        }

        var metadata = mod?.Metadata;
        var m = metadata?.Manifest;
        var report = new
        {
            schemaVersion = 1,
            status = "checked",
            scope = "offline",
            installedDependenciesChecked = false,
            pluginCodeExecuted = false,
            kind = mod != null ? "mod" : archive!.IsTheme ? "theme" : "song",
            sourceKind = archive == null ? "folder" : "zip",
            packagePath = source,
            archiveSha256 = archive?.Sha256,
            target = SdkCapabilityGuide.Target,
            sdkVersion = SdkInfo.Version,
            id = m?.Id ?? archive!.Id,
            title = archive?.Title,
            version = m?.Version,
            minSdk = m?.MinSdk,
            maxSdkExclusive = m?.MaxSdkExclusive,
            entryAssembly = metadata?.EntryAssembly,
            entryType = metadata?.EntryType,
            reloadable = metadata?.Reloadable,
            requiredCapabilities = m?.RequiredCapabilities,
            optionalCapabilities = m?.OptionalCapabilities,
            capabilityNotes = mod?.CapabilityNotes,
            dependencies = m?.Dependencies,
            optionalDependencies = m?.OptionalDependencies,
            conflicts = m?.Conflicts,
            loadAfter = m?.LoadAfter,
            files = mod?.Fingerprints.OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => new { path = x.Key, sha256 = x.Value })
        };
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
            }));
            return 0;
        }

        Console.WriteLine(m == null ? $"{report.kind}   {report.id}   {report.title}" : $"mod   {m.Id}   v{m.Version}");
        Console.WriteLine($"离线检查通过   {report.target}   SDK {report.sdkVersion}");
        if (archive != null) Console.WriteLine($"ZIP SHA-256   {archive.Sha256}");
        if (m != null)
        {
            Console.WriteLine($"入口声明   {metadata!.EntryType}   {metadata.EntryAssembly}");
            Console.WriteLine($"必需能力   {string.Join(", ", m.RequiredCapabilities!)}");
            Console.WriteLine($"可选能力   {string.Join(", ", m.OptionalCapabilities!)}");
            foreach (var dependency in m.Dependencies!)
                Console.WriteLine($"需要模组   {dependency.Id} >= {dependency.MinVersion}" +
                    (dependency.MaxVersionExclusive == null ? "" : $" 且 < {dependency.MaxVersionExclusive}"));
            foreach (var note in mod!.CapabilityNotes) Console.WriteLine(note);
            foreach (var file in report.files!) Console.WriteLine($"{file.sha256}   {file.path}");
        }
        Console.WriteLine("未执行模组代码。已安装的依赖、冲突和游戏环境由 Player 在导入时核对。");
        return 0;
    }
}
