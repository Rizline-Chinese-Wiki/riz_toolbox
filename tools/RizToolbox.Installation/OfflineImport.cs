using System.IO.Compression;
using System.Text.Json;
using RizToolbox.Adapter;
using RizToolbox.Hosting;
using RizToolbox.Core;
using RizToolbox.Sdk;
using RizToolbox.SongPack;
using static RizToolbox.Installation.Files;

namespace RizToolbox.Installation;

public sealed record OfflineItem(string Archive, string Sha256, string Id, string Title, bool IsMod, string[] Dependencies)
{
    public bool IsTheme { get; init; }
    public Version? ModVersion { get; init; }
    public string[] CapabilityNotes { get; init; } = [];
}

/// <summary>A ZIP selected in Player. Only an exact previous import receipt authorizes replacement.</summary>
public sealed record DirectArchiveReview(OfflineItem Archive, ManagedModPackage? Previous);

/// <summary>Read-only package data that survives removal of the temporary ZIP staging directory.</summary>
public sealed record ModInspection(PluginPackageMetadata Metadata,
    IReadOnlyDictionary<string, string> Fingerprints, string[] CapabilityNotes);

public sealed partial class PlayerInstaller
{
    private const string Mods = Data + "mods/";
    private const int MiB = 1024 * 1024;

    // The UI displays this exact archive hash before allowing executable content to be imported.
    public static OfflineItem InspectArchive(string archive) => InspectArchive(archive, null, false);

    public static OfflineItem InspectArchive(string archive, out ModInspection? mod)
        => InspectArchive(archive, null, false, out mod);

    public static ModInspection InspectModDirectory(string folder) => InspectModDirectory(folder, null);

    private static ModInspection InspectModDirectory(string folder, string? root)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var package = PluginPackageLoader.InspectDirectory(folder);
        var manifest = package.Metadata.Manifest;
        Require(manifest.Id == Path.GetFileName(folder), "模组目录名必须与 plugin.json 的 ID 一致。");
        return new(package.Metadata, package.Fingerprints, CheckModCapabilities(manifest, root));
    }

    /// <summary>Preflight in the selected installation, without loading any mod code.
    /// Import rechecks the package and its requirements under the installer lock.</summary>
    public static OfflineItem PreviewImport(string game, string archive)
        => InspectArchive(archive, Root(game), false);

    public DirectArchiveReview ReviewArchive(string game, string archive)
    {
        var root = Root(game);
        using var gate = Enter(root);
        CheckPlayer(root);
        return ReviewArchiveFiles(root, archive);
    }

    internal DirectArchiveReview ReviewArchiveFiles(string root, string archive)
    {
        var item = InspectArchive(archive, root, update: true);
        if (!item.IsMod) return new(item, null);

        RequireExternalMod(item.Id);
        var catalog = Provider(root).Read(default);
        Require(!catalog.Pending.Any(p => p.Target?.Id == item.Id || p.ArchiveSha256 == item.Sha256),
            "此模组已有待办，请先处理或撤销待办。");
        var previous = catalog.ManagedMods.SingleOrDefault(m => m.Id == item.Id);
        if (previous is null)
        {
            Require(!Path.Exists(Under(root, Receipts + item.Id + ".json")), "模组归属记录无效，请先检查安装目录。");
            RequireNewMod(Under(root, Mods + item.Id), item.Id);
        }
        else
        {
            Require(item.ModVersion != null && item.ModVersion > previous.Version, "请选择更高版本的模组 ZIP。");
            CheckManaged(root, previous, item.ModVersion);
        }
        return new(item, previous);
    }

    public string ApplyArchive(string game, DirectArchiveReview review)
    {
        var root = Root(game);
        using var gate = Enter(root);
        CheckPlayer(root);
        return ApplyArchiveFiles(root, review);
    }

    internal string ApplyArchiveFiles(string root, DirectArchiveReview review, Action<int>? afterWrite = null)
    {
        var expected = review.Archive;
        var current = ReviewArchiveFiles(root, expected.Archive);
        var item = current.Archive;
        Require(review.Previous == current.Previous && expected.Sha256 == item.Sha256 && expected.Id == item.Id &&
            expected.Title == item.Title && expected.ModVersion == item.ModVersion && expected.IsMod == item.IsMod &&
            expected.IsTheme == item.IsTheme && item.Dependencies.SequenceEqual(expected.Dependencies) &&
            item.CapabilityNotes.SequenceEqual(expected.CapabilityNotes), "确认内容或已安装版本已变化，请重新查看。");
        // This selection has no in-game request to consume.
        return ImportFiles(root, item, null, afterWrite, current.Previous);
    }

    private static OfflineItem InspectArchive(string archive, string? root, bool update)
        => InspectArchive(archive, root, update, out _);

    private static OfflineItem InspectArchive(string archive, string? root, bool update, out ModInspection? mod)
    {
        mod = null;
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
            Require(LocalLibrary.SongManifest.ValidName(songId),
                "song.json 位于 ZIP 根目录，当前文件名无法用作曲目 ID。请将压缩包改名为 my-song.zip 这样的名称后重试。");
            return new(archive, hash, songId, $"{song.Manifest.Title} · {song.Manifest.Artist}", false, []);
        }
        var temp = Directory.CreateTempSubdirectory("riz-mod-check-");
        try
        {
            var folder = UnpackMod(zip, Root(temp.FullName));
            mod = InspectModDirectory(folder, root);
            var m = mod.Metadata.Manifest;
            if (root != null)
                ModInstallPolicy.Check(m, Under(root, Mods.TrimEnd('/')),
                    path => Under(root, Path.GetRelativePath(root, path)), allowUpdate:update);
            return new(archive, hash, m.Id, $"{m.Id}   v{m.Version}", true,
                m.Dependencies!.Select(x => $"{x.Id} ≥ {x.MinVersion}").ToArray()) { ModVersion = m.Version, CapabilityNotes = mod.CapabilityNotes };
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

    private static string UnpackMod(ZipArchive zip, string root)
    {
        var id = ReadModFiles(zip, (name, bytes) =>
        {
            if (name[(name.IndexOf('/') + 1)..].Equals("plugin.json", StringComparison.OrdinalIgnoreCase) && bytes.Length <= 65536)
                CheckPlayerManifest(bytes);
            var target = Under(root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(bytes);
        });
        return Under(root, id);
    }

    // Creator can inspect a development ZIP without importing it into a Player.
    // Hash and read the same open file. Never let an entry supply a destination path.
    internal static (string Sha256, Dictionary<string, byte[]> Files) ReadDevelopmentArchive(string archive)
    {
        using var input = OpenArchive(archive);
        var hash = Hash(input);
        input.Position = 0;
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        Require(zip.Entries.Count is >= 2 and <= 10 && zip.Entries.All(e => !e.FullName.EndsWith('/')),
            "Expected one observer manifest, one entry DLL and up to eight native libraries.");
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        ReadModFiles(zip, files.Add);
        return (hash, files);
    }

    // Both consumers require the same single root, plain entries, size limits and CRCs.
    private static string ReadModFiles(ZipArchive zip, Action<string, byte[]> accept)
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
            using var stream = e.Open();
            var bytes = new byte[(int)e.Length];
            stream.ReadExactly(bytes);
            Require(stream.ReadByte() == -1 && PngDecoder.Crc32(bytes) == e.Crc32, "模组 ZIP 校验失败 " + name);
            accept(name, bytes);
        }
        Require(names.Contains(id + "/plugin.json"), "模组中缺少 plugin.json。");
        return id!;
    }

    // Give authors the correct entry point. All ordinary and malformed
    // manifests still go through the existing strict package reader.
    private static void CheckPlayerManifest(byte[] bytes)
    {
        try
        {
            using var manifest = JsonDocument.Parse(bytes);
            var root = manifest.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("runtime", out var runtime) &&
                runtime.ValueKind == JsonValueKind.String && runtime.GetString() == "bepinex-il2cpp-6.0.0-be.789")
                throw new InvalidDataException("这是 Creator 的 be.789 离线开发包。玩家请向作者索取普通模组 ZIP。作者可用 riz doctor --package <ZIP> --from <BepInEx> 检查，确认可信后用 riz dev <ZIP> --offline --from <BepInEx> 试跑。");
        }
        catch (JsonException) { /* Preserve the package reader's diagnostics. */ }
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

    private void RequireExternalMod(string id) =>
        Require(!Manifest.Mods.Any(x => x.Id == id) && id != PanelId, "随包模组和开发面板使用专用安装入口。");

    private static void RequireNewMod(string target, string id) =>
        Require(!File.Exists(target) && (!Directory.Exists(target) || !Directory.EnumerateFileSystemEntries(target).Any()),
            "已有同 ID 的模组，未覆盖 " + id);

    internal string ImportFiles(string root, OfflineItem item, PackageRequest? request = null, Action<int>? afterWrite = null)
        => ImportFiles(root, item, request, afterWrite, request?.Change == PackageChange.Update ? request.Target : null);

    private string ImportFiles(string root, OfflineItem item, PackageRequest? request, Action<int>? afterWrite,
        ManagedModPackage? updateTarget)
    {
        using var input = OpenArchive(item.Archive);
        Require(Hash(input) == item.Sha256, "确认后 ZIP 已经变化，请重新选择。");
        if (item.IsTheme)
        {
            input.Position=0;
            using var themeZip = new ZipArchive(input,ZipArchiveMode.Read,leaveOpen:true);
            var theme=ThemePackage.Read(themeZip);
            Require(!item.IsMod && theme.Id==item.Id,"主题标识不匹配。");
            return ImportTheme(root,theme, request);
        }
        if (!item.IsMod)
        {
            var song = SongArchive.Read(item.Archive, out var id);
            Require(id == item.Id, "谱面标识已变化。");
            var track = SongOutput.Deploy(song, root, id, keepBoth: true).Path;
            if (request != null) ClearSongRequest(root, request);
            return track;
        }

        input.Position = 0;
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        using var tx = new Transaction(root, afterWrite);
        var staging = Path.GetDirectoryName(tx.Stage(Mods + "incoming"))!;
        var path = UnpackMod(zip, staging);
        var mod = InspectModDirectory(path, root);
        var m = mod.Metadata.Manifest;
        Require(m.Id == item.Id, "模组标识不匹配。");
        var target = Under(root, Mods + m.Id);
        RequireExternalMod(m.Id);
        var previous = updateTarget == null ? null : CheckManaged(root, updateTarget, m.Version);
        if (previous != null)
            Require(previous.Id == m.Id && m.Version > previous.Version, "只允许用同 ID 的更高版本更新模组。");
        else RequireNewMod(target, m.Id);
        ModInstallPolicy.Check(m, Under(root, Mods.TrimEnd('/')),
            path => Under(root, Path.GetRelativePath(root, path)), allowUpdate: previous != null);
        var receipt = new ManagedReceipt(1, m.Id, m.Version, mod.Fingerprints.Select(pair =>
            new PackageItem(Name(pair.Key), pair.Value.ToLowerInvariant())).ToArray());
        PlanMod(root, tx, previous, updateTarget, receipt);
        if (previous == null) PlanActivation(root, tx, null, importedId: m.Id);
        if (request != null) PlanComplete(root, tx, request);
        tx.Commit();
        if (previous != null) RetireFolders(root, previous);
        return target;
    }
}
