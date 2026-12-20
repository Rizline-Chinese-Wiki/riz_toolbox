using static RizToolbox.Installation.Files;

namespace RizToolbox.Installation;

public sealed partial class PlayerInstaller
{
    private static bool Shared(string path) =>
        path is "doorstop_config.ini" or ".doorstop_version" or "winhttp.dll" or "BepInEx/core/dobby.dll"
            || path.StartsWith("dotnet/", StringComparison.Ordinal);

    private static Dictionary<string,string> ReadPrevious(string root)
    {
        var receipt = Read<Originals>(Under(root, Legacy));
        Require(Comparison.Equals(receipt.Root, root) && receipt.Files.Length is > 0 and < 10000,
            "BepInEx 备份归属不符。");
        var files = new Dictionary<string,string>(Comparison);
        foreach (var item in receipt.Files)
        {
            var name = Name(item.Path);
            Require(Shared(name) && files.TryAdd(name, item.Sha256) &&
                IsHash(item.Sha256) && Hash(Under(root, Backup + "data/" + name)) == item.Sha256,
                "BepInEx 备份缺失或已修改 " + name);
        }
        Require(files.ContainsKey("winhttp.dll") && files.ContainsKey("doorstop_config.ini"),
            "BepInEx 启动文件备份不完整。");
        return files;
    }

    public InstallReport Uninstall(string game)
    {
        string root = Root(game);
        using var gate = Enter(root);
        Transaction.Recover(root);
        var path = Under(root, Owner);
        var hash = Hash(path);
        var receipt = ReadOwnership(root) ?? throw new InvalidOperationException("当前目录没有 Player 安装记录。");
        Require(receipt.RestorePrevious == File.Exists(Under(root, Legacy)),
            "BepInEx 备份与安装记录不匹配，原文件已保留。");
        var restore = receipt.RestorePrevious ? ReadPrevious(root) : new Dictionary<string,string>(Comparison);
        var preserved = new List<string>();
        var files = receipt.Files.ToDictionary(i => Name(i.Path), i => i.Sha256, Comparison);
        int removed = 0;
        using var tx = new Transaction(root);
        var panel = File.Exists(Under(root, DeveloperReceipt));
        if (panel) PlanPanelRemoval(root, tx, files);
        else PlanObserverRemoval(root, tx);
        foreach (var name in files.Keys.Union(restore.Keys, Comparison))
        {
            var current = Hash(Under(root, name));
            if (current != null && current != files.GetValueOrDefault(name))
            {
                Require(!restore.ContainsKey(name) && name is not ("winhttp.dll" or "doorstop_config.ini"),
                    "有不属于当前安装的启动文件，已保留环境与备份 " + name);
                preserved.Add(name);
                continue;
            }
            if (restore.TryGetValue(name, out var original))
            {
                var previous = Backup + "data/" + name;
                File.Copy(Under(root, previous), tx.Stage(name));
                tx.Set(name, current, original);
                tx.Set(previous, original, null);
            }
            else if (current != null)
            {
                tx.Set(name, current, null);
                removed++;
            }
        }
        if (receipt.RestorePrevious) tx.Set(Legacy, Hash(Under(root, Legacy)), null);
        tx.Set(Owner, hash, null);
        tx.Commit();
        if (panel) RemoveEmptyPanelFolder(root);
        // Keep activation, user charts, plugin storage and unknown files. Retire only
        // empty directories from installed packages so discovery cannot see ghosts.
        foreach (var name in files.Keys.OrderByDescending(k => k.Length))
        {
            var dir = Path.GetDirectoryName(Under(root, name))!;
            while (!Comparison.Equals(root, dir) && Directory.Exists(dir))
            {
                try
                {
                    if (Directory.EnumerateFileSystemEntries(dir).Any()) break;
                    Directory.Delete(dir, false);
                    dir = Path.GetDirectoryName(dir)!;
                }
                catch (IOException) { break; }
                catch (UnauthorizedAccessException) { break; }
            }
        }
        return new(restore.Count, removed, preserved.AsReadOnly(), null);
    }
}
