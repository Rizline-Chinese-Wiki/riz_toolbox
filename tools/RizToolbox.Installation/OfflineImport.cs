using System.IO.Compression;
using RizToolbox.Adapter;
using RizToolbox.Hosting;
using RizToolbox.Sdk;
using RizToolbox.SongPack;
using static RizToolbox.Installation.Files;

namespace RizToolbox.Installation;

public sealed record OfflineItem(string Archive, string Sha256, string Id, string Title, bool IsMod, string[] Dependencies)
{
    public bool IsTheme { get; init; }
}

public sealed partial class PlayerInstaller
{
    private const string Mods = Data + "mods/";
    private const int MiB = 1024 * 1024;

    // The UI displays this exact archive hash before allowing executable content to be imported.
    public static OfflineItem InspectArchive(string archive)
    {
        archive = Path.GetFullPath(archive);
        using var input = OpenArchive(archive);
        var hash = Hash(input);
        input.Position = 0;
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Any(e=>e.FullName.Equals("theme.json",StringComparison.OrdinalIgnoreCase)))
        {
            var theme=ThemePackage.Read(zip);
            return new(archive, hash, theme.Id, theme.Title, false, ["自定义主题"]) { IsTheme=true };
        }
        if (!zip.Entries.Any(e => e.Name.Equals("plugin.json", StringComparison.OrdinalIgnoreCase)))
        {
            var song = SongArchive.Read(archive, out string songId);
            return new(archive, hash, songId, $"{song.Manifest.Title} · {song.Manifest.Artist}", false, []);
        }
        var temp = Directory.CreateTempSubdirectory("riz-mod-check-");
        try
        {
            var folder = UnpackMod(zip, Root(temp.FullName));
            var m = PluginPackageLoader.InspectDirectory(folder).Metadata.Manifest;
            Require(m.Id == Path.GetFileName(folder), "模组目录名必须与 plugin.json 的 ID 一致。");
            return new(archive, hash, m.Id, $"{m.Id}   v{m.Version}", true,
                m.Dependencies!.Select(x => $"{x.Id} ≥ {x.MinVersion}").ToArray());
        }
        finally
        {
            _ = Walk(temp.FullName).Count();
            temp.Delete(true);
        }
    }

    private static FileStream OpenArchive(string archive)
    {
        SongOutput.CheckPath(archive);
        var stream = File.OpenRead(archive);
        if (stream.Length is > 0 and <= 64L * MiB) return stream;
        stream.Dispose();
        throw new InvalidDataException("请选择不超过 64 MiB 的单曲、主题或模组 ZIP。");
    }

    // Creator writes a single <id>/ directory with plain files. Limit actual decompressed
    // lengths and check every entry, even those the managed loader does not need to read.
    private static string UnpackMod(ZipArchive zip, string root)
    {
        Require(zip.Entries.Count is >= 2 and <= 512, "模组文件数量超出限制。");
        var names = new HashSet<string>(Comparison);
        string? id = null;
        long total = 0;
        foreach (var e in zip.Entries)
        {
            var leaf = e.FullName.TrimEnd('/');
            var name = Name(leaf);
            var parts = name.Split('/');
            id ??= parts[0];
            bool directory = e.FullName.EndsWith('/');
            int kind = (e.ExternalAttributes >> 16) & 0xf000;
            Require(name == leaf && parts[0] == id && (directory || parts.Length > 1) &&
                parts.Length <= 12 && names.Add(name) && e.FullName == (directory ? name + "/" : name) &&
                (kind == 0 || kind == (directory ? 0x4000 : 0x8000)) &&
                (e.ExternalAttributes & (int)FileAttributes.ReparsePoint) == 0 &&
                (directory ? e.Length == 0 : (e.ExternalAttributes & (int)FileAttributes.Directory) == 0),
                "只接受一个普通模组目录，禁止链接、重复文件和跨目录条目。");
            if (directory) continue;
            Require(e.Length is >= 0 and <= 32L * MiB && (total += e.Length) <= 64L * MiB,
                "模组解压大小超出限制。");
            var target = Under(root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var stream = e.Open();
            var bytes = new byte[(int)e.Length];
            stream.ReadExactly(bytes);
            Require(stream.ReadByte() == -1 && PngDecoder.Crc32(bytes) == e.Crc32, "模组 ZIP 校验失败 " + name);
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(bytes);
        }
        Require(names.Contains(id + "/plugin.json"), "模组中缺少 plugin.json。");
        return Under(root, id!);
    }

    public string Import(string game, OfflineItem item)
    {
        var root = Root(game);
        using var gate = Enter(root);
        var status = Inspect(root);
        Require(status.Installed && status.Supported && !status.NeedsRecovery &&
            status.Fingerprint == _bundle.Fingerprint, "请先安装或更新到此 Player，再导入内容。");
        return ImportFiles(root, item);
    }

    internal string ImportFiles(string root, OfflineItem item)
    {
        using var input = OpenArchive(item.Archive);
        Require(Hash(input) == item.Sha256, "确认后 ZIP 已经变化，请重新选择。");
        if (item.IsTheme)
        {
            input.Position=0;
            using var themeZip = new ZipArchive(input,ZipArchiveMode.Read,leaveOpen:true);
            var theme=ThemePackage.Read(themeZip);
            Require(!item.IsMod && theme.Id==item.Id,"主题标识不匹配。");
            return ImportTheme(root,theme);
        }
        if (!item.IsMod)
        {
            var song = SongArchive.Read(item.Archive, out var id);
            Require(id == item.Id, "谱面标识已变化。");
            return SongOutput.Deploy(song, root, id, keepBoth: true).Path;
        }

        input.Position = 0;
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        using var tx = new Transaction(root);
        var staging = Path.GetDirectoryName(tx.Stage(Mods + "incoming"))!;
        var path = UnpackMod(zip, staging);
        var mod = PluginPackageLoader.InspectDirectory(path);
        var m = mod.Metadata.Manifest;
        Require(m.Id == Path.GetFileName(path) && m.Id == item.Id, "模组标识不匹配。");
        var target = Under(root, Mods + m.Id);
        Require(!Path.Exists(target) && !Manifest.Mods.Any(x => x.Id == m.Id),
            "已有同 ID 的模组，未覆盖 " + m.Id);
        ModInstallPolicy.Check(m, Under(root, Mods.TrimEnd('/')),
            path => Under(root, Path.GetRelativePath(root, path)), allowUpdate: false);
        foreach (var (relative, sha) in mod.Fingerprints)
            tx.Set(Mods + m.Id + "/" + relative, null, sha.ToLowerInvariant());
        PlanActivation(root, tx, null, importedId: m.Id);
        tx.Commit();
        return target;
    }
}
