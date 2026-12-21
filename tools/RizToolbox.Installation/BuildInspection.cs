using static RizToolbox.Installation.Files;
using Layout = RizToolbox.Loader.Be789Files;

namespace RizToolbox.Installation;

public sealed record PlayerBuildInfo(string Variant, string Fingerprint,
    IReadOnlyDictionary<string, string> Runtime, bool ObserversInstalled);

public sealed partial class PlayerInstaller
{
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
