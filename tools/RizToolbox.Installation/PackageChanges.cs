using System.Text.RegularExpressions;
using RizToolbox.Core;
using RizToolbox.Hosting;
using RizToolbox.Sdk;
using static RizToolbox.Installation.Files;

namespace RizToolbox.Installation;

/// <summary>Separate discovery, review and approval. A request from the game is never
/// authorization to write files or execute an external mod.</summary>
public interface IPackageInstaller
{
    PackageCatalogSnapshot Catalog(string game, CancellationToken cancellation = default);
    PackageReview Review(string game, PackageRequest request);
    string ApplyConfirmed(string game, PackageReview review);
    void Dismiss(string game, PackageRequest request);
}

public sealed record PackageReview(PackageRequest Request, OfflineItem? Archive);

public sealed partial class PlayerInstaller : IPackageInstaller
{
    private sealed record ManagedReceipt(int Schema, string Id, Version Version, PackageItem[] Files);
    private const string Receipts = Data + LocalPackageCatalog.Receipts + "/";
    private const string Requests = Data + LocalPackageCatalog.Requests + "/";

    internal static bool IsCatalogRecord(string path) =>
        path.StartsWith(Receipts, StringComparison.Ordinal) &&
            Regex.IsMatch(path[Receipts.Length..], @"\A[a-z0-9][a-z0-9._-]{0,127}\.json\z") ||
        path.StartsWith(Requests, StringComparison.Ordinal) &&
            Regex.IsMatch(path[Requests.Length..], @"\A[0-9a-f]{32}\.json\z");

    /// <summary>Serialize first-time deployment with Player maintenance. Hot reload stays in the running host.</summary>
    public static IDisposable AcquireDeveloperInstallLock(string game) => Enter(Root(game));

    /// <summary>Creator can redeploy its own loose mod DLLs. Player and ZIP imports
    /// have file receipts which would be invalidated by an in-place replacement.</summary>
    public static void EnsureDeveloperTarget(string game, string id)
    {
        var root = Root(game);
        Require(!Path.Exists(Under(root, Transaction.Journal)), "安装事务尚未完成，请先用 Player 恢复。");
        var receipt = Receipts + id + ".json";
        Require(IsCatalogRecord(receipt) && !Comparison.Equals(id, PanelId), "开发面板与保留 ID 请通过原安装方式更新。");
        var path = Under(root, receipt);
        Require(!File.Exists(path) && !Directory.Exists(path), "此模组通过 ZIP 导入，请用 Player 更新，或使用独立的开发 ID。");
        string prefix = Mods + id + "/";
        Require(ReadOwnership(root)?.Files.Any(f => Name(f.Path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) != true,
            "此模组归 Player 管理，请使用独立的开发 ID。");
    }

    private static LocalPackageCatalog Provider(string root) => new(Under(root,Data.TrimEnd('/')));
    public PackageCatalogSnapshot Catalog(string game, CancellationToken cancellation = default)
        => Provider(Root(game)).Read(cancellation);

    private void CheckPlayer(string root)
    {
        var status = Inspect(root);
        Require(status.Installed && status.Supported && !status.NeedsRecovery && status.ActivationError == null &&
            status.Fingerprint == _bundle.Fingerprint, "请先安装、更新或恢复此版本 Player。");
    }

    public PackageReview Review(string game, PackageRequest request)
    {
        string root = Root(game);
        using var gate = Enter(root);
        CheckPlayer(root);
        return ReviewFiles(root, request);
    }

    internal PackageReview ReviewFiles(string root, PackageRequest request)
    {
        var provider = Provider(root);
        provider.RequestPath(request);
        OfflineItem? archive = null;
        if (request.Archive is { } file)
        {
            archive = InspectArchive(provider.ArchivePath(file), root, request.Change == PackageChange.Update);
            Require(archive.Sha256 == request.ArchiveSha256, "申请后 ZIP 已发生变化。请撤销本项，重新选择文件。");
        }
        if (request.Target is { } mod)
        {
            Version? version = null;
            if (request.Change == PackageChange.Update)
            {
                Require(archive is { IsMod:true } && archive.Id==mod.Id, "更新包的模组 ID 与所选模组不一致。");
                version = archive!.ModVersion;
                Require(version != null && version > mod.Version, "请选择更高版本的模组 ZIP。");
            }
            CheckManaged(root,mod,version);
        }
        return new(request, archive);
    }

    public string ApplyConfirmed(string game, PackageReview review)
    {
        string root = Root(game);
        using var gate = Enter(root);
        CheckPlayer(root);
        return ApplyReview(root, review);
    }

    internal string ApplyReview(string root, PackageReview review, Action<int>? afterWrite = null)
    {
        var request = review.Request;
        var checkedItem = ReviewFiles(root,request);
        Require(review.Archive?.Sha256 == checkedItem.Archive?.Sha256 && review.Archive?.Id == checkedItem.Archive?.Id &&
            review.Archive?.IsMod == checkedItem.Archive?.IsMod && review.Archive?.IsTheme == checkedItem.Archive?.IsTheme,
            "确认内容已变化，请重新查看。");
        if (checkedItem.Archive is { } file) return ImportFiles(root,file,request,afterWrite);

        var old = CheckManaged(root,request.Target!,null);
        using var tx = new Transaction(root,afterWrite);
        PlanMod(root,tx,old,request.Target,null);
        PlanActivationChanges(root,tx,states=>states.Remove(old.Id));
        PlanComplete(root,tx,request);
        tx.Commit();
        RetireFolders(root,old);
        return old.Id;
    }

    public void Dismiss(string game, PackageRequest request)
    {
        var root = Root(game);
        using var gate = Enter(root);
        CheckPlayer(root);
        using var tx = new Transaction(root);
        PlanComplete(root,tx,request);
        tx.Commit();
    }

    private static void PlanComplete(string root, Transaction tx, PackageRequest request)
    {
        var path = Provider(root).RequestPath(request);
        tx.Set(Requests + Path.GetFileName(path),Hash(path),null);
    }

    // SongOutput already publishes a verified directory in one rename. Retire its request
    // only after that operation succeeds. A failed cleanup must never repeat the import.
    private static void ClearSongRequest(string root, PackageRequest request)
    {
        try
        {
            using var tx = new Transaction(root);
            PlanComplete(root,tx,request);
            tx.Commit();
        }
        catch (Exception e)
        {
            throw new IOException("曲目已经导入，待办未能清除。请撤销该待办，避免重复导入。",e);
        }
    }

    private ManagedReceipt CheckManaged(string root, ManagedModPackage target, Version? replacement)
    {
        Require(IsCatalogRecord(Receipts + target.Id + ".json") && target.Id != PanelId &&
            !Manifest.Mods.Any(m => m.Id==target.Id), "此模组不是由安装器导入的外部模组。");
        var path = Under(root,Receipts + target.Id + ".json");
        Require(IsHash(target.ReceiptSha256) && Hash(path)==target.ReceiptSha256, "模组归属记录已变化。");
        var previous = Read<ManagedReceipt>(path);
        Require(previous.Schema==1 && previous.Id==target.Id && previous.Version==target.Version &&
            previous.Files is { Length: >=2 and <=512 }, "模组归属记录不匹配。");
        var folder = Under(root,Mods + target.Id);
        var known = previous.Files.Select(x=>Name(x.Path)).ToHashSet(Comparison);
        Require(Directory.Exists(folder) && known.Count==previous.Files.Length && known.Contains("plugin.json") &&
            known.SetEquals(Walk(folder).Select(path=>Name(Path.GetRelativePath(folder,path))).Take(known.Count+1)) &&
            previous.Files.All(x=> IsHash(x.Sha256) && Hash(Under(folder,x.Path))==x.Sha256),
            "模组文件已在外部修改或增删，未执行操作。");
        var disk = PluginPackageLoader.ReadManifest(Under(folder,"plugin.json")).Manifest;
        Require(disk.Id==target.Id && disk.Version==target.Version,"模组版本与归属记录不一致。");
        foreach (var dir in Directory.EnumerateDirectories(Under(root,Mods.TrimEnd('/'))))
        {
            var file = Under(root,Mods + Path.GetFileName(dir) + "/plugin.json");
            if (!File.Exists(file)) continue;
            var other = PluginPackageLoader.ReadManifest(file).Manifest;
            if (other.Id==target.Id)
            {
                Require(Comparison.Equals(dir,folder), "多个模组使用了同一个 ID。");
                continue;
            }
            foreach (var dependency in other.Dependencies!.Where(d=>d.Id==target.Id))
                Require(replacement != null && replacement>=dependency.MinVersion &&
                    (dependency.MaxVersionExclusive==null || replacement<dependency.MaxVersionExclusive),
                    other.Id + " 依赖当前模组，请先处理依赖关系。");
        }
        return previous;
    }

    private static void PlanMod(string root, Transaction tx, ManagedReceipt? previous,
        ManagedModPackage? target, ManagedReceipt? next)
    {
        var id = next?.Id ?? previous!.Id;
        string receipt = Receipts + id + ".json";
        Require(IsCatalogRecord(receipt) && Hash(Under(root,receipt)) == target?.ReceiptSha256,
            "模组归属记录有冲突，未修改文件。");
        var oldFiles = (previous?.Files ?? []).ToDictionary(i=>i.Path,i=>i.Sha256,Comparison);
        foreach (var item in next?.Files ?? [])
        {
            oldFiles.Remove(item.Path,out var prior);
            tx.Set(Mods+id+"/"+item.Path,prior,item.Sha256);
        }
        foreach (var old in oldFiles) tx.Set(Mods+id+"/"+old.Key,old.Value,null);
        if (next != null) Save(tx.Stage(receipt),next);
        tx.Set(receipt,target?.ReceiptSha256,next == null ? null : Hash(tx.Stage(receipt)));
    }

    private static void RetireFolders(string root, ManagedReceipt previous)
    {
        var folder = Under(root,Mods + previous.Id);
        foreach (var file in previous.Files.OrderByDescending(x=>x.Path.Length))
        {
            string? cursor = Path.GetDirectoryName(Under(folder,file.Path));
            while (cursor != null && Directory.Exists(cursor))
            {
                try
                {
                    if (Directory.EnumerateFileSystemEntries(cursor).Any()) break;
                    Directory.Delete(cursor,false);
                    if (Comparison.Equals(cursor,folder)) break;
                    cursor = Path.GetDirectoryName(cursor);
                }
                catch (IOException) { break; }
                catch (UnauthorizedAccessException) { break; }
            }
        }
    }
}
