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
            foreach (var op in operations)
            {
                var target = Under(_root, op.Path);
                Check(target, op.Before);
                if (op.After is null) File.Delete(target);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Move(Stage(op.Path), target, op.Before != null);
                }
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
        foreach (var change in pending.Changes)
        {
            Require(Allowed(Name(change.Path)) && seen.Add(Name(change.Path)) &&
                (change.Before == null || IsHash(change.Before)) && (change.After == null || IsHash(change.After)),
                "事务中有无效路径或摘要。");
            var hash = Hash(Under(root, change.Path));
            Require(hash == change.Before || hash == change.After, "安装中断后文件被修改，已保留备份 " + change.Path);
            if (hash != change.Before && change.Before != null)
                Check(Under(root, work + "old/" + change.Path), change.Before);
        }
        foreach (var op in pending.Changes.Reverse())
        {
            var target = Under(root, op.Path);
            if (Hash(target) == op.Before) continue;
            Check(target, op.After);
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
