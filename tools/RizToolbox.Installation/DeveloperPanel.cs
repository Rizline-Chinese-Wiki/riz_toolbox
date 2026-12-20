using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RizToolbox.Core;
using RizToolbox.Hosting;
using RizToolbox.Loader;
using RizToolbox.Sdk;
using static RizToolbox.Installation.Files;

namespace RizToolbox.Installation;

public sealed partial class PlayerInstaller
{
    private const string PanelId = "riz.developer-panel";
    private const string PanelPath = Mods + PanelId + "/";
    private const string PanelDll = PanelPath + "DeveloperPanel.dll";
    private const string PanelManifest = PanelPath + "plugin.json";
    private const string RuntimePath = Data + "runtime.json";

    // No user-controlled relative paths in the receipt. Restore only the two panel files,
    // the original configuration bytes and this mod's activation choice.
    private sealed record PanelReceipt(int Schema, string Root, byte[]? Original, string Applied,
        string Assembly, string Manifest, PluginActivationIntent? Prior);

    /// <summary>Use a trusted Creator build as the payload. Null removes the panel.
    /// Does not start the game or grant validation plugins access.</summary>
    public static void SetDeveloperPanel(string game, string? payload)
        => SetDeveloperPanel(game, payload, null);

    internal static void SetDeveloperPanel(string game, string? payload, Action<int>? afterWrite)
    {
        var root = Root(game);
        using var gate = Enter(root);
        Transaction.Recover(root);
        var owner = ReadOwnership(root) ?? throw new InvalidOperationException("请先安装 Player。");
        using var tx = new Transaction(root, afterWrite);
        if (payload is null)
        {
            if (!File.Exists(Under(root, DeveloperReceipt))) return;
            PlanPanelRemoval(root, tx);
            tx.Commit();
            RemoveEmptyPanelFolder(root);
            return;
        }
        foreach (var path in new[] { PlayerBundle.Loader, PlayerBundle.Sdk })
            Require(owner.Files.Any(x => x.Path == path && x.Sha256 == Hash(Under(root, path))),
                "Player 运行时已被修改，请先修复 " + path);

        var receiptPath = Under(root, DeveloperReceipt);
        var receiptHash = Hash(receiptPath);
        var previous = receiptHash == null ? null : CheckedPanel(root);
        var panel = Under(root, Mods + PanelId);
        if (previous == null)
            Require(!File.Exists(panel) && (!Directory.Exists(panel) || !Directory.EnumerateFileSystemEntries(panel).Any()),
                "发现同名的外部模组，未覆盖 " + PanelId);

        var source = Root(payload);
        var files = new[] { "DeveloperPanel.dll", "plugin.json" };
        foreach (var name in files)
        {
            var file = Under(source, name);
            var size = new FileInfo(file).Length;
            Require(size is > 0 and <= 4 * MiB, "开发面板文件大小异常 " + name);
            File.Copy(file, tx.Stage(PanelPath + name));
        }
        var staged = PluginPackageLoader.InspectDirectory(Path.GetDirectoryName(tx.Stage(PanelDll))!);
        var metadata = staged.Metadata;
        Require(metadata.Manifest.Id == PanelId && metadata.EntryAssembly == "DeveloperPanel.dll" &&
            metadata.EntryType == "DeveloperPanel.Plugin" &&
            metadata.Manifest.RequiredCapabilities!.Contains(DeveloperCapabilityIds.Inspect),
            "Creator 开发面板清单不匹配。");
        ModInstallPolicy.Check(metadata.Manifest, Under(root, Mods.TrimEnd('/')),
            p => Under(root, Path.GetRelativePath(root,p)), allowUpdate: previous != null);
        var dll = Hash(tx.Stage(PanelDll))!;
        var manifest = Hash(tx.Stage(PanelManifest))!;
        tx.Set(PanelDll, previous?.Assembly, dll);
        tx.Set(PanelManifest, previous?.Manifest, manifest);

        var config = Under(root, RuntimePath);
        var original = previous == null ? OriginalRuntime(config) : previous.Original;
        var applied = DeveloperMode(original);
        var appliedHash = Hash(new MemoryStream(applied));
        File.WriteAllBytes(tx.Stage(RuntimePath), applied);
        tx.Set(RuntimePath, previous?.Applied ?? OriginalHash(original), appliedHash);
        PluginActivationIntent? prior = previous?.Prior;
        PlanActivationChanges(root, tx, states =>
        {
            if (previous == null) prior = states.GetValueOrDefault(PanelId);
            states[PanelId] = new(PanelId, true);
        });
        Save(tx.Stage(DeveloperReceipt), new PanelReceipt(1, root, original, appliedHash, dll, manifest, prior));
        tx.Set(DeveloperReceipt, receiptHash, Hash(tx.Stage(DeveloperReceipt)));
        tx.Commit();
    }

    private static string? OriginalHash(byte[]? original) =>
        original == null ? null : Hash(new MemoryStream(original));

    private static byte[]? OriginalRuntime(string path)
    {
        if (!File.Exists(path)) return null;
        using var reader = File.OpenRead(path);
        Require(reader.Length is > 0 and <= 16384, "运行配置大小异常，保留原文件。");
        byte[] bytes = new byte[reader.Length];
        reader.ReadExactly(bytes);
        return bytes;
    }

    private static byte[] DeveloperMode(byte[]? original)
    {
        using var reader = new StreamReader(new MemoryStream(original ?? "{}"u8.ToArray()));
        var json = reader.ReadToEnd();
        var mode = RuntimeConfiguration.Parse(json);
        Require(mode.IsValid && !mode.EnableProofPlugins, "运行配置无效或已开启验证模组，保留原配置。");
        if (original != null && mode.Mode == RuntimeMode.Developer) return original;
        var obj = JsonNode.Parse(json)!.AsObject();
        obj["mode"] = "Developer";
        var result = Encoding.UTF8.GetBytes(obj.ToJsonString());
        Require(result.Length <= 16384, "启用开发模式后的配置超过 16 KiB。");
        return result;
    }

    private static PanelReceipt CheckedPanel(string root)
    {
        var path = Under(root, DeveloperReceipt);
        Require(new FileInfo(path).Length <= 32768, "开发面板记录过大。");
        var saved = Read<PanelReceipt>(path);
        Require(saved.Schema == 1 && Comparison.Equals(saved.Root, root) &&
            saved.Original is null or { Length: > 0 and <= 16384 } &&
            (saved.Prior == null || saved.Prior.Id == PanelId) &&
            IsHash(saved.Applied) && IsHash(saved.Assembly) && IsHash(saved.Manifest) &&
            OriginalHash(DeveloperMode(saved.Original)) == saved.Applied, "开发面板恢复记录无效。");
        Require(Hash(Under(root, RuntimePath)) == saved.Applied &&
            Hash(Under(root, PanelDll)) == saved.Assembly && Hash(Under(root, PanelManifest)) == saved.Manifest,
            "开发面板或运行配置已被外部修改。请先保留改动并恢复安装后的文件，再重试。");
        return saved;
    }

    private static void PlanPanelRemoval(string root, Transaction tx, Dictionary<string,string>? uninstall = null)
    {
        var hash = Hash(Under(root, DeveloperReceipt));
        if (hash == null) return;
        var saved = CheckedPanel(root);
        PlanObserverRemoval(root, tx);
        // On full uninstall, also retire a factory config. A user's original config stays.
        bool factory = uninstall?.Remove(RuntimePath, out var expected) == true &&
            expected == OriginalHash(saved.Original);
        if (!factory && saved.Original is { } bytes) File.WriteAllBytes(tx.Stage(RuntimePath), bytes);
        tx.Set(RuntimePath, saved.Applied, factory ? null : OriginalHash(saved.Original));
        tx.Set(PanelDll, saved.Assembly, null);
        tx.Set(PanelManifest, saved.Manifest, null);
        PlanActivationChanges(root, tx, states =>
        {
            if (saved.Prior == null) states.Remove(PanelId);
            else states[PanelId] = saved.Prior;
        });
        tx.Set(DeveloperReceipt, hash, null);
    }

    private static void RemoveEmptyPanelFolder(string root)
    {
        try
        {
            var path = Under(root, Mods + PanelId);
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
                Directory.Delete(path, false);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
