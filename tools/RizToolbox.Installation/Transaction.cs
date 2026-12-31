using static RizToolbox.Installation.Files;

namespace RizToolbox.Installation;

internal sealed record Change(string Path, string? Before, string? After);
internal sealed record Pending(string Id, Change[] Changes);

// Staging and rollback live on the same volume. Recovery requires only the
// before/after hashes and saved originals, even if the old package is gone.
internal sealed class Transaction : IDisposable
{
    internal const string Journal = WorkRoot + "pending.json";
    private readonly string _root;
    private readonly string _id = Guid.NewGuid().ToString("N");
    private readonly Dictionary<string,Change> _changes = new(Comparison);
    private readonly Action<int>? _afterWrite;
    private string Work => WorkRoot + "work/" + _id + "/";
    internal Transaction(string root, Action<int>? afterWrite = null) => (_root, _afterWrite) = (Root(root), afterWrite);

    private static bool Allowed(string path) => OwnedPath(path) || Loader.Be789Files.Known(path) || PlayerInstaller.IsCatalogRecord(path) || ThemePackage.IsThemeFile(path) || path is Owner or Activation or Legacy or DeveloperReceipt
        || path.StartsWith(Backup + "data/", StringComparison.Ordinal)
        || path.StartsWith(WorkRoot + "repairs/", StringComparison.Ordinal);
    internal string Stage(string path)
    {
        path = Name(path);
        Require(Allowed(path), "文件超出安装范围 " + path);
        var stage = Under(_root, Work + "new/" + path);
        Directory.CreateDirectory(Path.GetDirectoryName(stage)!);
        return stage;
    }

    internal void Set(string path, string? before, string? after)
    {
        path = Name(path);
        Require(Allowed(path) && (before == null || IsHash(before)) && (after == null || IsHash(after)),
            "无效的文件变更 " + path);
        if (before == after) return;
        Require(_changes.TryAdd(path, new(path, before, after)), "重复目标 " + path);
    }

    private static void Check(string file, string? expected) =>
        Require(Hash(file) == expected, "文件刚被其他程序修改，已停止写入 " + file);

    private const string RuntimeFolder = "dotnet";
    private static bool IsRuntime(Change file) =>
        file.Path.StartsWith(RuntimeFolder + "/", StringComparison.Ordinal);

    // A first install stages the complete, flat runtime beside the game. Publish
    // it in one same-volume rename. Keep the journal and verification per file
    // so a failed install can be recovered by the same code as an upgrade.
    private bool TryPublishNewRuntime(Change[] operations)
    {
        var destination = Under(_root, RuntimeFolder);
        if (Directory.Exists(destination) || File.Exists(destination)) return false;

        var files = operations.Where(IsRuntime).ToArray();
        if (files.Length < 2 || files.Any(x => x.Before != null || x.After == null)) return false;
        var staged = Under(_root, Work + "new/" + RuntimeFolder);
        if (!ExactContents(staged)) return false;

        Directory.Move(staged, destination);
        Require(ExactContents(Under(_root, RuntimeFolder)), "运行时目录在安装期间发生变化");
        return true;

        bool ExactContents(string folder)
        {
            var expected = files.Select(x => x.Path).ToHashSet(StringComparer.Ordinal);
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
                    !expected.Remove(RuntimeFolder + "/" + entry.Name)) return false;
            }
            return expected.Count == 0;
        }
    }

    private void ApplyFile(Change op, string target)
    {
        Check(target, op.Before);
        if (op.After is null) File.Delete(target);
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(Stage(op.Path), target, op.Before != null);
        }
    }

    internal void Commit()
    {
        var journal = Under(_root, Journal);
        Require(!File.Exists(journal), "有未恢复的安装事务。");
        if (_changes.Count == 0) return;
        var operations = _changes.Values.OrderBy(x => x.Path == Owner ? 3 : x.Path == "winhttp.dll" ? 2 :
            x.Path.StartsWith(Backup, StringComparison.Ordinal) && x.After != null ? 0 : 1).ToArray();
        foreach (var change in operations)
        {
            var target = Under(_root, change.Path);
            Check(target, change.Before);
            if (change.After != null) Check(Stage(change.Path), change.After);
            if (change.Before == null) continue;
            var backup = Under(_root, Work + "old/" + change.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            File.Copy(target, backup);
            Check(backup, change.Before);
        }
        Save(journal, new Pending(_id, operations));
        try
        {
            int n = 0;
            bool? runtimePublished = null;
            foreach (var op in operations)
            {
                var target = Under(_root, op.Path);
                var runtime = IsRuntime(op);
                if (runtime) runtimePublished ??= TryPublishNewRuntime(operations);
                if (!runtime || runtimePublished != true) ApplyFile(op, target);
                Check(target, op.After);
                _afterWrite?.Invoke(++n);
            }
            File.Delete(journal);
        }
        catch (Exception error)
        {
            try { Recover(_root); }
            catch (Exception rollback) { throw new AggregateException("回滚未完成，备份已保留。", error, rollback); }
            throw;
        }
    }

    internal static void Recover(string root)
    {
        var path = Under(root, Journal);
        if (!File.Exists(path)) return;
        var pending = Read<Pending>(path);
        Require(Guid.TryParseExact(pending.Id, "N", out _) && pending.Changes.Length is > 0 and <= 30000, "安装事务已损坏。");
        var seen = new HashSet<string>(Comparison);
        var work = WorkRoot + "work/" + pending.Id + "/";
        // Same-volume moves consume the staged file. If it coexists with a matching
        // target, another writer may have supplied either copy. Preserve both.
        void CheckStageConsumed(Change change)
        {
            if (change.After != null)
                Require(!Path.Exists(Under(root, work + "new/" + change.Path)),
                    "目标和暂存文件同时存在，无法确认写入归属，已保留备份 " + change.Path);
        }
        foreach (var change in pending.Changes)
        {
            Require(Allowed(Name(change.Path)) && seen.Add(Name(change.Path)) &&
                (change.Before == null || IsHash(change.Before)) && (change.After == null || IsHash(change.After)),
                "事务中有无效路径或摘要。");
            var hash = Hash(Under(root, change.Path));
            Require(hash == change.Before || hash == change.After, "安装中断后文件被修改，已保留备份 " + change.Path);
            if (hash != change.Before) CheckStageConsumed(change);
            if (hash != change.Before && change.Before != null)
                Check(Under(root, work + "old/" + change.Path), change.Before);
        }
        foreach (var op in pending.Changes.Reverse())
        {
            var target = Under(root, op.Path);
            if (Hash(target) == op.Before) continue;
            Check(target, op.After);
            CheckStageConsumed(op);
            if (op.Before == null) File.Delete(target);
            else
            {
                var temp = Under(root, work + "rollback/" + op.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
                File.Copy(Under(root, work + "old/" + op.Path), temp, true);
                Check(temp, op.Before);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(temp, target, true);
            }
            Check(target, op.Before);
        }
        File.Delete(path);
        ClearWork(root, pending.Id);
    }

    public void Dispose()
    {
        if (!File.Exists(Under(_root, Journal))) ClearWork(_root, _id);
    }
}
