using System.IO.Compression;
using System.Text.Json;
using RizToolbox.Adapter;
using RizToolbox.BasicPlugins;
using RizToolbox.SongPack;
using static RizToolbox.Installation.Files;

namespace RizToolbox.Installation;

/// <summary>Plain theme.json and its named PNGs, with the same validation on both sides of the ZIP.</summary>
public sealed class ThemePackage
{
    internal readonly ThemeContent Content;
    private readonly Dictionary<string,byte[]> _files;
    public string Id => Content.Id;
    public string Title => Content.Name;
    public int ImageCount => _files.Count - 1;
    private const int MiB = 1024*1024;

    private ThemePackage(Dictionary<string,byte[]> files)
    {
        Require(files.TryGetValue("theme.json", out var raw), "缺少 theme.json。");
        Content = ThemeContent.Parse(raw!);
        var names = Content.Images.Select(x => x.Png).Distinct(StringComparer.Ordinal).ToArray();
        Require(files.Count == names.Length+1 && names.All(files.ContainsKey), "请仅包含 theme.json 和其中声明的 PNG。");
        long pixels=0;
        foreach(var name in names)
        {
            var png = PngDecoder.Decode(files[name], 2048, 2048*2048, 64L*MiB, MiB);
            pixels += (long)png.Width*png.Height;
            Require(pixels <= 8L*MiB,"主题图片合计超过 8,388,608 像素。");
        }
        _files = files;
    }

    private static void ReadFile(Dictionary<string,byte[]> files,string name,Stream source,long length,uint? crc)
    {
        Require(name == "theme.json" || name.EndsWith(".png", StringComparison.Ordinal), "主题包只接受清单和 PNG。");
        Require(length > 0 && length <= (name=="theme.json" ? ThemeContent.MaximumBytes : MiB) &&
            files.Count < 9 && !files.ContainsKey(name), "主题文件过大、过多或重复。");
        var bytes = new byte[(int)length];
        source.ReadExactly(bytes);
        Require(source.ReadByte()==-1 && (crc is null || PngDecoder.Crc32(bytes)==crc), "主题文件校验失败。");
        files.Add(name,bytes);
    }

    internal static ThemePackage Read(ZipArchive zip)
    {
        Require(zip.Entries.Count is >=1 and <=9,"主题只接受最多八张 PNG。");
        var files = new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach (var item in zip.Entries)
        {
            int kind = (item.ExternalAttributes >> 16) & 0xf000;
            Require(item.Name == item.FullName && Name(item.Name) == item.Name &&
                kind is 0 or 0x8000 && (item.ExternalAttributes & (int)(FileAttributes.ReparsePoint|FileAttributes.Directory))==0,
                "主题不接受目录、链接或跨目录路径。");
            using var stream = item.Open();
            ReadFile(files,item.Name,stream,item.Length,item.Crc32);
        }
        return new(files);
    }

    public static ThemePackage FromFolder(string folder)
    {
        folder = Root(folder);
        SongOutput.CheckPath(folder);
        var files = new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            Require(item is FileInfo && (item.Attributes & FileAttributes.ReparsePoint)==0,"主题源目录只接受普通文件。");
            using var stream = File.OpenRead(Under(folder,item.Name));
            ReadFile(files,item.Name,stream,stream.Length,null);
        }
        return new(files);
    }

    public string Pack(string archive)
        => SongOutput.ArchiveFiles(archive,_files.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>(x.Key,x.Value)));

    internal const string Storage = Data + "plugin-storage/storage/plugin-basic.theme/";
    internal const string Folder = Storage + "data/";
    internal static bool IsThemeFile(string name) =>
        name == Folder + ThemeContent.IndexFile ||
        (name.StartsWith(Folder+"Themes/",StringComparison.Ordinal) &&
         System.Text.RegularExpressions.Regex.IsMatch(name[(Folder+"Themes/").Length..],
             @"\A[a-z0-9][a-z0-9-]{0,47}/[a-z0-9][a-z0-9-]{0,47}\.png\z"));

    internal string Stage(string root,Transaction tx)
    {
        var path = Folder+ThemeContent.IndexFile;
        string index = Under(root,path);
        var prior = Hash(index);
        var items = Array.Empty<ThemeContent>();
        if (prior is not null)
        {
            Require(new FileInfo(index).Length <= ThemeLibrary.MaximumBytes, "主题索引超过上限。");
            items = ThemeLibrary.Read(File.ReadAllBytes(index)).Items;
        }
        // Recovery removes staged files but may leave an empty asset directory.
        var previousFolder=Under(root,Folder+"Themes/"+Id);
        Require(!items.Any(item=>item.Id==Id) && !File.Exists(previousFolder) &&
            (!Directory.Exists(previousFolder) || !Directory.EnumerateFileSystemEntries(previousFolder).Any()),
            "已有同 ID 主题或同名资源，未覆盖 " + Id);
        var library = new ThemeLibrary(Id, [..items,Content]).Encode();
        string storage = Under(root,Storage.TrimEnd('/'));
        long used = Directory.Exists(storage) ? Walk(storage).Sum(f=>new FileInfo(f).Length) : 0;
        Require(used - (prior is null ? 0 : new FileInfo(index).Length) + library.Length +
            _files.Where(f=>f.Key!="theme.json").Sum(f=>(long)f.Value.Length) <= 16L*MiB,"主题存储空间不足。");
        foreach (var (file, data) in _files.Where(f=>f.Key!="theme.json"))
        {
            string asset = Folder+Content.ImagePath(file);
            string stage = tx.Stage(asset);
            File.WriteAllBytes(stage,data);
            tx.Set(asset,null,Hash(stage));
        }
        var newIndex = tx.Stage(path);
        File.WriteAllBytes(newIndex,library);
        tx.Set(path,prior,Hash(newIndex));
        return index;
    }
}

public sealed partial class PlayerInstaller
{
    // Creator has no bundled runtime. Only a verified, installed theme host
    // may receive a theme. Both import routes use this transaction.
    public static string InstallTheme(string game, ThemePackage theme)
    {
        string root=Root(game);
        using var gate=Enter(root);
        using var profile=typeof(PlayerBundle).Assembly.GetManifestResourceStream("game-profile.json")!;
        using var json=JsonDocument.Parse(profile);
        Require(File.Exists(Under(root,"Rizline.exe")) &&
            Hash(Under(root,"GameAssembly.dll"))==json.RootElement.GetProperty("gameAssemblySha256").GetString(),
            "请使用 Steam 27110683。");
        return ImportTheme(root,theme);
    }

    private static string ImportTheme(string root, ThemePackage theme, RizToolbox.Sdk.PackageRequest? request = null)
    {
        Require(!File.Exists(Under(root,Transaction.Journal)), "请先恢复安装事务。");
        var owner=ReadOwnership(root) ?? throw new InvalidDataException("请先安装 Player。");
        const string host=Mods+"basic.theme/";
        foreach (var path in new[]{host+"plugin.json",host+"RizToolbox.BasicPlugins.dll"})
            Require(owner.Files.Any(x=>x.Path==path && Hash(Under(root,path))==x.Sha256), "请先修复自定义主题模组。");
        var manifest = Read<JsonElement>(Under(root,host+"plugin.json"));
        Require(manifest.GetProperty("id").GetString()=="basic.theme" &&
            manifest.TryGetProperty("optionalCapabilities",out var caps) &&
            caps.EnumerateArray().Any(c=>c.GetString()=="riz.plugin-storage"), "请先升级到支持主题包的 Player。");
        using var tx = new Transaction(root);
        var pathToIndex = theme.Stage(root,tx);
        if (request != null) PlanComplete(root, tx, request);
        PlanActivationChanges(root,tx,states=>states["basic.theme"]=new("basic.theme",true));
        tx.Commit();
        return pathToIndex;
    }
}
