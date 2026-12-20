using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using static RizToolbox.Installation.Files;
using Layout = RizToolbox.Loader.Be789Files;

namespace RizToolbox.Installation;

public sealed partial class PlayerInstaller
{
    /// <summary>Installs the three read-only examples embedded in this Player. The
    /// optional source is an existing, extracted be.789 BepInEx directory, never a plugin.</summary>
    public static void SetBe789Observers(string game, bool enable, string? source = null)
        => SetBe789Observers(game, enable, source, null);

    internal static void SetBe789Observers(string game, bool enable, string? source, Action<int>? afterWrite)
    {
        var root = Root(game);
        using var gate = Enter(root);
        Transaction.Recover(root);
        var owner = ReadOwnership(root) ?? throw new InvalidOperationException("请先安装 Player。");
        using var tx = new Transaction(root, afterWrite);
        if (!enable)
        {
            PlanObserverRemoval(root, tx);
            tx.Commit();
            return;
        }
        Require(File.Exists(Under(root, DeveloperReceipt)), "请先执行 riz dev --panel on 启用 Developer 环境。");
        _ = CheckedPanel(root);
        foreach (var path in new[] { PlayerBundle.Loader, PlayerBundle.Sdk })
            Require(owner.Files.Any(x => x.Path == path && x.Sha256 == Hash(Under(root, path))),
                "Player 运行时已更改，请先修复 " + path);
        PlanObservers(root, tx, Root(source ?? Under(root, "BepInEx")));
        tx.Commit();
    }

    private static void PlanObservers(string root, Transaction tx, string source)
    {
        Layout.CheckLayout(root);
        var image = ObserverImages(Under(root, PlayerBundle.Loader));
        if (File.Exists(Under(root, Layout.Receipt)))
        {
            CheckObserverFiles(root, image);
            return;
        }
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in Layout.Paths)
        {
            Require(!File.Exists(Under(root, path)), "已有同名文件，不能接管 " + path);
            var name = Path.GetFileName(path);
            string staged = tx.Stage(path);
            if (image.Plugins.TryGetValue(name, out var bytes))
                File.WriteAllBytes(staged, bytes);
            else
            {
                var from = Under(source, "core/" + name);
                Require(File.Exists(from) && new FileInfo(from).Length is > 0 and <= 4 * MiB,
                    "请用 --from 指定解压后的 be.789 BepInEx 目录。缺少有效文件 " + name);
                File.Copy(from, staged);
                Require(Hash(staged) == Layout.RuntimeFiles[Path.GetFileNameWithoutExtension(name)].ToLowerInvariant(),
                    "BepInEx 组件与 be.789 不符 " + name);
            }
            string hash = Hash(staged)!;
            files.Add(path, hash);
            tx.Set(path, null, hash);
        }
        Save(tx.Stage(Layout.Receipt), new Layout.Marker(1, image.Runtime, files));
        tx.Set(Layout.Receipt, null, Hash(tx.Stage(Layout.Receipt)));
    }

    private sealed record ObserverImage(Guid Runtime, Dictionary<string, byte[]> Plugins);

    // Read PE resources without loading or executing an installed assembly in Player.
    private static ObserverImage ObserverImages(string path)
    {
        using var input = File.OpenRead(path);
        using var pe = new PEReader(input);
        var metadata = pe.GetMetadataReader();
        var section = pe.PEHeaders.CorHeader?.ResourcesDirectory ??
            throw new InvalidDataException("当前 Player 不含观察插件。");
        var resources = pe.GetSectionData(section.RelativeVirtualAddress);
        var plugins = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        bool foundBridge = false;
        foreach (var handle in metadata.ManifestResources)
        {
            var resource = metadata.GetManifestResource(handle);
            string id = metadata.GetString(resource.Name);
            if (!id.StartsWith(Layout.Resource, StringComparison.Ordinal)) continue;
            string name = id[Layout.Resource.Length..];
            Require(resource.Implementation.IsNil && resource.Offset >= 0 &&
                resource.Offset <= section.Size - 4, "观察插件资源索引无效。");
            int at = checked((int)resource.Offset);
            var data = resources.GetReader(at, section.Size - at);
            int count = data.ReadInt32();
            Require(count is > 0 and <= 512 * 1024 && count <= data.RemainingBytes, "观察插件资源过大或不完整。");
            if (name == Layout.Bridge) foundBridge = true;
            else if (Layout.Samples.Contains(name, StringComparer.Ordinal))
                plugins.Add(name, data.ReadBytes(count));
        }
        Require(foundBridge && plugins.Count == Layout.Samples.Length, "请升级到包含三项 be.789 观察插件的 Player。");
        return new(metadata.GetGuid(metadata.GetModuleDefinition().Mvid), plugins);
    }

    private static Layout.Marker CheckObserverFiles(string root, ObserverImage image)
    {
        var receipt = Under(root, Layout.Receipt);
        Require(new FileInfo(receipt).Length <= 16384, "观察插件记录过大。");
        var owner = Read<Layout.Marker>(receipt);
        Require(owner is { Schema: 1, Files: not null } && owner.Runtime == image.Runtime &&
            owner.Files.Count == Layout.Paths.Count(), "观察插件归属记录无效。");
        foreach (var path in Layout.Paths)
        {
            string name = Path.GetFileName(path);
            string expected = image.Plugins.TryGetValue(name, out var bytes) ? Hash(new MemoryStream(bytes)) :
                Layout.RuntimeFiles[Path.GetFileNameWithoutExtension(name)].ToLowerInvariant();
            Require(owner.Files!.GetValueOrDefault(path) == expected && Hash(Under(root, path)) == expected,
                "观察组件已被修改，原文件已保留 " + name);
        }
        return owner;
    }

    private static void PlanObserverRemoval(string root, Transaction tx)
    {
        var old = Hash(Under(root, Layout.Receipt));
        if (old == null) return;
        var owner = CheckObserverFiles(root, ObserverImages(Under(root, PlayerBundle.Loader)));
        tx.Set(Layout.Receipt, old, null);
        foreach (var file in owner.Files) tx.Set(file.Key, file.Value, null);
    }
}
