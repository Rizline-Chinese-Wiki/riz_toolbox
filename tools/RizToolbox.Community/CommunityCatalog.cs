using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

namespace RizToolbox.Community;

public sealed record CommunityItem(string File, string Sha256, string? Id, string Name, string? Version,
    string[] Dependencies, string[] Issues, string[] GameReferences)
{
    // Being discoverable says nothing about a mod's behaviour or the presence of engine bindings.
    public string State => Id is null ? "未识别" : Issues.Length != 0 ? "存在问题" :
        GameReferences.Length != 0 ? "需要类型绑定" : "仅识别";
}

public sealed record CommunityReport(string Engine, CommunityItem[] Items)
{
    public int Recognized => Items.Count(i => i.Id != null);
    public int WithIssues => Items.Count(i => i.Issues.Length != 0);
    public int RequiresInterop => Items.Count(i => i.GameReferences.Length != 0);
}

public static class CommunityCatalog
{
    public const string Version = "6.0.0-be.789";
    // BepInEx 6.0.0-be.789+6cea286 Win x64. Offline metadata inspection does not call
    // Initialize, instantiate plugins, load arbitrary references, or take a game entry point.
    private static IReadOnlyDictionary<string,string> ReaderFiles => RizToolbox.Loader.Be789Files.ReaderFiles;

    /// <summary>Take a verified snapshot of the optional runtime for a Creator-only process.
    /// Do not inspect installed plugins or copy the user's settings and game files.</summary>
    public static IReadOnlyDictionary<string,byte[]> ReadObserverRuntime(string bepDirectory)
    {
        var root = new DirectoryInfo(Path.GetFullPath(bepDirectory));
        if (!root.Name.Equals("BepInEx", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected a be.789 BepInEx directory.");
        for (var parent = root; parent != null; parent = parent.Parent) Ordinary(parent);
        var core = new DirectoryInfo(Path.Combine(root.FullName, "core"));
        Ordinary(core);
        var result = new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach (var (name, digest) in RizToolbox.Loader.Be789Files.RuntimeFiles)
            result.Add(name + ".dll", ReadVerified(core.FullName, name, digest));
        return result;
    }

    private static byte[] ReadVerified(string folder, string name, string digest)
    {
        var info = new FileInfo(Path.Combine(folder, name + ".dll"));
        Ordinary(info);
        if (info.Length is <= 0 or > 4*1024*1024) throw new InvalidDataException("异常的 be.789 文件 " + info.Name);
        var bytes = File.ReadAllBytes(info.FullName);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != digest)
            throw new InvalidDataException("此文件不属于已验证的 be.789 版本 " + info.Name);
        return bytes;
    }

    public static CommunityReport Inspect(string bepDirectory)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(bepDirectory));
        if (!Directory.Exists(root) || !Path.GetFileName(root).Equals("BepInEx", StringComparison.OrdinalIgnoreCase))
            throw new DirectoryNotFoundException("请选择游戏的 BepInEx 目录。");
        for (var d = new DirectoryInfo(root); d != null; d=d.Parent) Ordinary(d);
        string core = Path.Combine(root, "core");
        Ordinary(new DirectoryInfo(core));
        var reader = new ReaderContext(core);
        try
        {
            // Keep the installed core, its static configuration and Cecil type identities out
            // of the normal Player or Creator context. Only bytes cross this boundary.
            var source = typeof(CommunityCatalog).Assembly.Location;
            if (string.IsNullOrEmpty(source)) throw new InvalidOperationException("未找到离线检查组件。");
            var assembly = reader.LoadFromAssemblyPath(source);
            var entry = assembly.GetType(typeof(Inventory).FullName!, throwOnError:true)!
                .GetMethod(nameof(Inventory.Read), BindingFlags.Public | BindingFlags.Static)!
                .CreateDelegate<Func<string,IReadOnlyDictionary<string,byte[]>,byte[]>>();
            return JsonSerializer.Deserialize<CommunityReport>(entry(root,reader.Files))
                ?? throw new InvalidDataException("扫描结果为空。");
        }
        finally { reader.Unload(); }
    }

    internal static void Ordinary(FileSystemInfo file)
    {
        if (!file.Exists || file.LinkTarget != null || (file.Attributes & FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("缺少文件或包含链接 " + file.Name);
    }

    // Never resolve BepInEx code or native libraries from a community plugin directory.
    private sealed class ReaderContext : AssemblyLoadContext
    {
        private readonly Dictionary<string,byte[]> _core = new(StringComparer.Ordinal);
        internal IReadOnlyDictionary<string,byte[]> Files => _core;
        internal ReaderContext(string folder) : base("RizToolbox.OfflineCatalog", isCollectible:true)
        {
            foreach (var (name, digest) in ReaderFiles)
                _core.Add(name, ReadVerified(folder, name, digest));
        }

        protected override Assembly? Load(AssemblyName identity)
        {
            var name=identity.Name!;
            if (_core.TryGetValue(name,out var bytes))
            {
                using var input=new MemoryStream(bytes,writable:false);
                return LoadFromStream(input);
            }
            if (name.StartsWith("System.",StringComparison.Ordinal) || name is "System" or "netstandard" or "mscorlib")
                return null;
            throw new FileNotFoundException("检查器不加载额外组件 " + name);
        }
        protected override IntPtr LoadUnmanagedDll(string name) =>
            throw new DllNotFoundException("离线检查器不加载本机库。");
    }
}
