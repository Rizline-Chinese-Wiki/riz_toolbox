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
    private static readonly Dictionary<string,string> ReaderFiles = new(StringComparer.Ordinal)
    {
        ["BepInEx.Core"]="26D79570FC2A491ED18F9D4557AE6CAA34882591219D55E3D236A5F04E7107F2",
        ["BepInEx.Unity.IL2CPP"]="82B34446C073B50F0C7AE9A3007FE61DAF1114C12DAA94084764A4B10EE16AE7",
        ["Il2CppInterop.Runtime"]="65AB051A681C2C1E52DF7596FF738BE401AAE72CFF882FF18241CF54A3EA38A4",
        ["Il2CppInterop.Common"]="070E04F2276A8963A6D2A7EB52D43B644F3AE9AA3816C34541124D3862F1B37F",
        ["Mono.Cecil"]="769A59793D4B8885BBBFBC5AEE8F57A0D4E34D275C56C60C03994309B87F67E9",
        ["SemanticVersioning"]="A5B57607225A0EBDE049E93469F49E5B2D07A7D602A03864CE3A72CCF57103A2",
    };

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
            foreach (var (name,sha) in ReaderFiles)
            {
                var info = new FileInfo(Path.Combine(folder,name+".dll"));
                Ordinary(info);
                if (info.Length is <= 0 or > 4*1024*1024) throw new InvalidDataException("异常的 be.789 文件 " + info.Name);
                var data = File.ReadAllBytes(info.FullName);
                if (Convert.ToHexString(SHA256.HashData(data)) != sha)
                    throw new InvalidDataException("此文件不属于已验证的 be.789 版本 " + info.Name);
                _core.Add(name,data);
            }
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
