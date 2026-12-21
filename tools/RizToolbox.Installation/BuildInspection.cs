using static RizToolbox.Installation.Files;
using Layout = RizToolbox.Loader.Be789Files;

namespace RizToolbox.Installation;

public sealed record PlayerBuildInfo(string Variant, string Fingerprint,
    IReadOnlyDictionary<string, string> Runtime, bool ObserversInstalled);

public sealed partial class PlayerInstaller
{
    // Compare with the installed receipt first. A new release may legitimately
    // change every DLL. Existing settings and user-installed mods are not repairs.
    internal InstallStatus ReviewInstallation(InstallStatus status, Ownership owner)
    {
        var owned = owner.Files.ToDictionary(x => Name(x.Path), x => x.Sha256, Comparison);
        var block = UpgradeBlock(status.Directory, owner, owned);
        if (block != null) return status with { MaintenanceBlock = block };
        var repairs = new List<RepairFile>();
        foreach (var item in Manifest.Files)
        {
            var file = Under(status.Directory, item.Path);
            if (Directory.Exists(file))
                return status with { MaintenanceBlock = "安装文件的位置被文件夹占用，请先移走该文件夹 " + item.Path };
            if (!File.Exists(file))
            {
                if (owned.ContainsKey(item.Path) || status.Fingerprint == _bundle.Fingerprint)
                    repairs.Add(new(item.Path, Missing: true));
                continue;
            }
            if (IsConfig(item.Path)) continue;
            if (!owned.TryGetValue(item.Path, out var prior))
                return status with { MaintenanceBlock = "目标文件不属于本次安装，请先备份并移走 " + item.Path };
            var actual = Hash(file);
            if (actual != prior && actual != item.Sha256) repairs.Add(new(item.Path, Missing: false));
        }
        return status with { RepairFiles = repairs.AsReadOnly() };
    }

    // Apply checks again under the installation lock. A UI scan never grants permission to write.
    private string? UpgradeBlock(string root, Ownership? owner, Dictionary<string, string> owned)
    {
        if (Manifest.Variant != "LOCAL")
            return owner?.Variant == "LOCAL" || owned.ContainsKey("RizToolbox.EngineBootstrap.dll")
                ? "已安装本地游玩版。请用本地游玩版更新或修复。切换到仅浏览版前，请先卸载。"
                : null;
        const string oldKernel = "BepInEx/plugins/RizToolbox/RizToolbox.EngineNodeKernel.dll";
        var path = Under(root, oldKernel);
        if (Path.Exists(path) && (!owned.TryGetValue(oldKernel, out var expected) ||
            Directory.Exists(path) || Hash(path) != expected))
            return "旧版启动组件被修改或来源未知，请用原安装器修复后再升级。";
        return null;
    }

    // Diagnostics must work while the game is open. Never acquire the installer
    // lock, recover a transaction, load game code, or rewrite a stale receipt.
    public static PlayerBuildInfo InspectBuild(string game)
    {
        var root = Root(game);
        var receipt = Under(root, Owner);
        var journal = Under(root, Transaction.Journal);
        Require(!File.Exists(journal), "Player 安装事务尚未完成，请先在安装器中恢复。");
        var before = Hash(receipt);
        var owner = ReadOwnership(root) ?? throw new InvalidOperationException("找不到 Player 安装记录。");
        Require(owner.Variant is "Runtime" or "LOCAL" && owner.Fingerprint is { } id && IsHash(id),
            "Player 缺少构建指纹，请使用安装器修复。");
        var runtime = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in owner.Files)
        {
            if (IsConfig(file.Path) || file.Path.StartsWith(Data + "mods/", StringComparison.Ordinal)) continue;
            Require(Hash(Under(root, file.Path)) == file.Sha256, "Player 运行时文件已变更或缺失，请修复 " + file.Path);
            runtime.Add(file.Path, file.Sha256);
        }
        Require(runtime.ContainsKey(PlayerBundle.Loader) && runtime.ContainsKey(PlayerBundle.Sdk),
            "Player 缺少 Loader 或 SDK 的安装记录。");
        bool observers = File.Exists(Under(root, Layout.Receipt));
        if (observers)
        {
            Layout.CheckLayout(root);
            _ = CheckedPanel(root);
            _ = CheckObserverFiles(root, ObserverImages(Under(root, PlayerBundle.Loader)));
        }
        Require(!File.Exists(journal) && before == Hash(receipt), "检查期间安装发生变化，请稍后重试。");
        return new(owner.Variant!, owner.Fingerprint!, runtime, observers);
    }
}
