using System.IO.Compression;
using System.Text.Json;
using RizToolbox.Adapter.AudioContent;
using static RizToolbox.Installation.Files;

namespace RizToolbox.Installation;

public sealed record PackageItem(string Path, string Sha256);
public sealed record PlayerMod(string Id, string Title, string Description, bool Enabled);
public sealed record PlayerManifest(int SchemaVersion, int TargetSteamBuildId, string Version, string SdkVersion,
    string GameAssemblySha256, string BepInExSha256, string Variant, PlayerMod[] Mods, PackageItem[] Files);

public sealed class PlayerBundle : IDisposable
{
    private readonly ZipArchive _zip;
    public PlayerManifest Manifest { get; }
    public string Fingerprint { get; }
    internal const string Loader = "BepInEx/plugins/RizToolbox/RizToolbox.Loader.dll";
    internal const string Sdk = "BepInEx/plugins/RizToolbox/RizToolbox.Sdk.dll";
    public PlayerBundle(Stream source)
    {
        _zip = new ZipArchive(source, ZipArchiveMode.Read);
        try
        {
            var index = _zip.GetEntry("player.json");
            if (index == null || index.Length > 4 * 1024 * 1024) throw new InvalidDataException("缺少 Player 文件清单。");
            using (var s = index.Open()) Fingerprint = Hash(s);
            using (var s = index.Open()) Manifest = JsonSerializer.Deserialize<PlayerManifest>(s, Json)
                ?? throw new InvalidDataException("Player 清单为空。");
            using var profile = typeof(PlayerBundle).Assembly.GetManifestResourceStream("game-profile.json")!;
            using var json = JsonDocument.Parse(profile);
            Require(Manifest.SchemaVersion == 1 && Manifest.TargetSteamBuildId == 27110683 &&
                Manifest.Version == "0.4.0" && Manifest.SdkVersion == RizToolbox.Sdk.SdkInfo.Version.ToString() &&
                Manifest.GameAssemblySha256 == json.RootElement.GetProperty("gameAssemblySha256").GetString() &&
                IsHash(Manifest.BepInExSha256) && Manifest.Variant is "Runtime" or "LOCAL", "不支持的 Player 版本。");
            Require(Manifest.Files.Length is > 0 and < 10000 && _zip.Entries.Count == Manifest.Files.Length + 1,
                "Player 文件数量不一致。");
            var names = new HashSet<string>(Comparison);
            long total = 0;
            foreach (var item in Manifest.Files)
            {
                var name = Name(item.Path);
                Require(name == item.Path && OwnedPath(name) && names.Add(name) && IsHash(item.Sha256),
                    "Player 清单中存在重复或无效文件 " + name);
                var entry = Entry(name);
                Require(entry.Length <= 512L * 1024 * 1024 && (total += entry.Length) <= 2048L * 1024 * 1024,
                    "Player 文件大小超出限制。");
            }
            Require(new[] { "winhttp.dll", ".doorstop_version", "doorstop_config.ini", "dotnet/coreclr.dll",
                Loader, Sdk, "BepInEx/core/dobby.dll" }.All(names.Contains), "Player 运行时不完整。");
            var local = Manifest.Variant == "LOCAL";
            foreach (string required in new[] { "RizToolbox.EngineBootstrap.dll", "RizToolbox.EngineNodeKernel.dll",
                         LocalPlayerOptIn.PathInPlayer })
                Require(local == names.Contains(required), "本地游玩启动组件不匹配 " + required);
            if (local)
            {
                const string runtime = "BepInEx/plugins/RizToolbox/";
                Require(!names.Contains(runtime + "RizToolbox.EngineNodeKernel.dll") &&
                    new[] { "RizToolbox.JudgeContext.dll", "RizToolbox.Adapter.dll", "RizToolbox.Runtime.dll",
                        "profiles/steam-27110683.json" }.All(path => names.Contains(runtime + path)),
                    "本地游玩运行时不完整或混入了旧的启动组件。");
                using var request = Entry(LocalPlayerOptIn.PathInPlayer).Open();
                Require(LocalPlayerOptIn.Matches(request), "本地游玩版本声明不匹配。");
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var mod in Manifest.Mods)
                Require(ids.Add(mod.Id) && Name(mod.Id) == mod.Id && !mod.Id.Contains('/') &&
                    names.Contains(Data + "mods/" + mod.Id + "/plugin.json"), "模组清单不匹配 " + mod.Id);
            foreach (var name in names.Where(s => s.StartsWith(Data + "mods/", StringComparison.Ordinal)))
                Require(ids.Contains(name.Split('/')[3]), "存在未声明的模组文件 " + name);
        }
        catch { _zip.Dispose(); throw; }
    }

    private ZipArchiveEntry Entry(string name) => _zip.GetEntry("data/" + name)
        ?? throw new InvalidDataException("缺少文件 " + name);

    internal void Extract(PackageItem item, string stage)
    {
        using (var data = Entry(item.Path).Open())
        using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            data.CopyTo(output);
        Require(Hash(stage) == item.Sha256, "文件校验失败 " + item.Path);
    }

    public void Verify()
    {
        foreach (var item in Manifest.Files)
        {
            using var stream = Entry(item.Path).Open();
            Require(Hash(stream) == item.Sha256, "文件校验失败 " + item.Path);
        }
    }

    public void Dispose() => _zip.Dispose();
}
