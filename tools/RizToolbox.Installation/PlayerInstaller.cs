using System.Diagnostics;
using System.Text.Json;
using RizToolbox.Core;
using static RizToolbox.Installation.Files;

namespace RizToolbox.Installation;

public sealed record InstallStatus(string Directory, bool Supported, bool Installed, bool NeedsRecovery,
    bool HasBepInEx, bool CanMigrate, bool Running, string? Fingerprint, IReadOnlyDictionary<string, bool> Choices,
    string? ActivationError = null, bool PreservedBepInEx = false)
{
    public string? MaintenanceBlock { get; init; }
    public IReadOnlyList<RepairFile> RepairFiles { get; init; } = Array.Empty<RepairFile>();
}
public sealed record RepairFile(string Path, bool Missing);
public sealed record InstallReport(int Updated, int Removed, IReadOnlyList<string> Preserved, string? BackupPath);
internal sealed record Ownership(string Owner, string GameRoot, DateTime InstalledAt, PackageItem[] Files,
    object[] Pending, string? Fingerprint = null, string? Variant = null, bool RestorePrevious = false);
internal sealed record Originals(string Root, PackageItem[] Files);

/// <summary>One installation path for Player and its offline tests. No shell, downloads or game invocation.</summary>
public sealed partial class PlayerInstaller
{
    private const string Chain = "BepInEx/core/BepInEx.Unity.IL2CPP.dll";
    private readonly PlayerBundle _bundle;
    private PlayerManifest Manifest => _bundle.Manifest;
    public PlayerInstaller(PlayerBundle bundle) => _bundle = bundle;

    private static bool GameRunning(string root)
    {
        foreach (var process in Process.GetProcessesByName("Rizline"))
        {
            using (process)
            {
                try
                {
                    if (string.Equals(process.MainModule?.FileName, Path.Combine(root, "Rizline.exe"),
                        StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch (InvalidOperationException) { if (!process.HasExited) return true; }
                catch (System.ComponentModel.Win32Exception) { return true; }
            }
        }
        return false;
    }

    public InstallStatus Inspect(string game) => Inspect(game, verifyFiles: false);

    /// <summary>Read-only preflight for the installer. Do not run a full file scan for each status query.</summary>
    public InstallStatus InspectForMaintenance(string game) => Inspect(game, verifyFiles: true);

    private InstallStatus Inspect(string game, bool verifyFiles)
    {
        string root = Root(game);
        bool pending = File.Exists(Under(root, Transaction.Journal));
        var receipt = Under(root, Owner);
        var before = verifyFiles && !pending ? Hash(receipt) : null;
        var ownership = pending ? null : ReadOwnership(root);
        var installed = ownership != null;
        var previous = !installed && File.Exists(Under(root, Chain));
        var compatible = File.Exists(Under(root, "Rizline.exe")) &&
            Hash(Under(root, "GameAssembly.dll")) == Manifest.GameAssemblySha256;
        // Match every host image used by verify-engine-transport-production-package.py.
        // They are read-only installation inputs and never part of the Player payload.
        if (compatible && Manifest.Variant == "LOCAL")
            compatible = Hash(Under(root, "Rizline.exe")) == "f9c37f1078619d02c62a7a5815ca48179666efb2dfe7e6e698bfff7858c26e5e" &&
                Hash(Under(root, "UnityPlayer.dll")) == "43fb0aea1b80c74963dae88ec7fc1c3c1993d893ce94d12972000fcc9b653ad1";
        var choices = Manifest.Mods.ToDictionary(m => m.Id, m => m.Enabled, StringComparer.Ordinal);
        string? activationError = null;
        if (!pending && File.Exists(Under(root, Activation)))
        {
            var load = new PluginActivationStore(Under(root, Activation)).Inspect();
            if (!load.Success) activationError = "模组开关配置损坏，已保留 activation.json。请先修复或移走该文件。";
            else foreach (var item in load.Value!) choices[item.Id] = item.DesiredEnabled;
        }
        var status = new InstallStatus(root, compatible, installed, pending, previous, previous && SupportsBackup(root),
            GameRunning(root), ownership?.Fingerprint, choices, activationError, ownership?.RestorePrevious == true);
        if (!verifyFiles || ownership == null || pending || status.Running || !compatible) return status;
        var reviewed = ReviewInstallation(status, ownership);
        Require(!File.Exists(Under(root, Transaction.Journal)) && before == Hash(receipt),
            "检查期间安装发生变化，请重新检测。");
        return reviewed;
    }

    private bool SupportsBackup(string root)
    {
        var ini = Under(root, "doorstop_config.ini");
        if (Hash(Under(root, Chain)) != Manifest.BepInExSha256 || !File.Exists(Under(root, "winhttp.dll")) ||
            !File.Exists(ini) || new FileInfo(ini).Length > 128 * 1024) return false;
        // A matching line elsewhere in the file does not establish ownership of startup.
        var general = false;
        var seen = false;
        bool? enabled = null;
        string? target = null;
        foreach (var raw in File.ReadLines(ini))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';') continue;
            if (line[0] == '[')
            {
                general = line.Equals("[General]", StringComparison.OrdinalIgnoreCase);
                if (general && seen) return false;
                seen |= general;
                continue;
            }
            var pair = line.Split('=', 2, StringSplitOptions.TrimEntries);
            if (pair[0].Equals("target_assembly", StringComparison.OrdinalIgnoreCase))
            {
                if (!general || target != null || pair.Length != 2) return false;
                target = pair[1].Replace('\\', '/');
            }
            if (general && pair[0].Equals("enabled", StringComparison.OrdinalIgnoreCase))
            {
                if (enabled.HasValue || pair.Length != 2 || !bool.TryParse(pair[1], out var flag)) return false;
                enabled = flag;
            }
        }
        return enabled == true && string.Equals(target, Chain, StringComparison.OrdinalIgnoreCase);
    }

    private static Ownership? ReadOwnership(string root)
    {
        string path = Under(root, Owner);
        if (!File.Exists(path)) return null;
        var record = Read<Ownership>(path);
        Require(record.Owner == "riz_toolbox" && Comparison.Equals(root, record.GameRoot) &&
            record.Pending is { Length: 0 } && record.Files is { Length: > 0 and < 10000 } &&
            !Read<JsonElement>(path).TryGetProperty("transaction", out _), "旧安装事务尚未完成或安装记录无效，请先用原安装器恢复。");
        var seen = new HashSet<string>(Comparison);
        foreach (var item in record.Files)
            Require(OwnedPath(Name(item.Path)) && IsHash(item.Sha256) && seen.Add(Name(item.Path)),
                "安装记录中有重复或未知文件 " + item.Path);
        Require(seen.Contains(PlayerBundle.Loader) && seen.Contains("winhttp.dll"), "缺少完整的运行时归属记录。");
        return record;
    }

    private static FileStream Enter(string root)
    {
        Require(!GameRunning(root), "请先退出律动轨迹，再执行安装或恢复。");
        return new FileStream(Under(root, ".riz_toolbox.install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public void Recover(string game)
    {
        var root = Root(game);
        using var gate = Enter(root);
        Transaction.Recover(root);
    }

    public InstallReport Apply(string game, IReadOnlyDictionary<string, bool>? choices = null,
        bool migrate = false, bool repair = false)
    {
        var status = Inspect(game);
        Require(status.Supported, "当前游戏文件与 Steam 27110683 不匹配，未安装。");
        using var gate = Enter(status.Directory);
        Transaction.Recover(status.Directory);
        return ApplyFiles(status.Directory, choices, migrate, repair);
    }

    internal InstallReport ApplyFiles(string root, IReadOnlyDictionary<string,bool>? choices, bool migrate, bool repair,
        Action<int>? afterWrite = null)
    {
        _bundle.Verify();
        var receipt = Under(root, Owner);
        var before = Hash(receipt);
        var current = ReadOwnership(root);
        Require((current?.RestorePrevious == true) == File.Exists(Under(root, Legacy)),
            "BepInEx 备份与安装记录不匹配，原文件已保留。");
        var owned = current?.Files.ToDictionary(f => Name(f.Path), f => f.Sha256, Comparison) ?? new(Comparison);
        var preserved = new List<string>();
        var payload = Manifest.Files.ToDictionary(i => i.Path, Comparison);
        var next = new List<PackageItem>();
        var originals = new List<PackageItem>();
        var repairs = WorkRoot + "repairs/" + Guid.NewGuid().ToString("N") + "/";
        string? backupPath = null;
        int updated = 0, removed = 0;
        bool migrating = current == null && File.Exists(Under(root, Chain));
        if (current == null)
        {
            Require(!migrating || migrate && SupportsBackup(root), "检测到 BepInEx。仅支持明确选择备份并迁移的 be.789 环境。");
            if (!migrating)
            {
                foreach (var dir in new[] { "BepInEx/core", "BepInEx/plugins", "dotnet" })
                {
                    var absolute = Under(root, dir);
                    Require(!Directory.Exists(absolute) || !Walk(absolute).Any(), "发现未归属的运行时目录 " + dir);
                }
            }
        }
        if (current?.RestorePrevious == true) _ = ReadPrevious(root);
        foreach (var file in new[] { "MelonLoader", "version.dll", "dinput8.dll", "doorstop_libs",
                     "RizToolbox.EngineBootstrap.dll", "RizToolbox.EngineNodeKernel.dll" })
            Require(owned.ContainsKey(file) || !Path.Exists(Under(root,file)), "检测到其他加载器 " + file);
        if (UpgradeBlock(root, current, owned) is { } block) throw new InvalidDataException(block);

        using var tx = new Transaction(root, afterWrite);
        // Embedded observer identities are scoped to the exact loader build.
        if (current != null && owned.GetValueOrDefault(PlayerBundle.Loader) != payload[PlayerBundle.Loader].Sha256)
            PlanObserverRemoval(root, tx);
        // A temporary Developer mode does not transfer ownership of the original
        // runtime.json to the user when the Player is upgraded in between.
        string? panelOriginal = File.Exists(Under(root, DeveloperReceipt)) ?
            OriginalHash(CheckedPanel(root).Original) : null;
        foreach (var item in Manifest.Files)
        {
            var file = Under(root, item.Path);
            var existing = Hash(file);
            if (existing != null && IsConfig(item.Path))
            {
                if (owned.TryGetValue(item.Path, out var known) &&
                    (known == existing || item.Path == RuntimePath && known == panelOriginal)) next.Add(new(item.Path, known));
                else preserved.Add(item.Path);
                continue;
            }
            if (existing != null && !owned.ContainsKey(item.Path))
            {
                Require(migrating && Shared(item.Path), "目标存在且不属于当前安装，未覆盖 " + item.Path);
                var saved = Backup + "data/" + item.Path;
                File.Copy(file, tx.Stage(saved));
                tx.Set(saved, null, existing);
                originals.Add(new(item.Path, existing));
                backupPath = Under(root, Backup.TrimEnd('/'));
            }
            else if (existing != null && existing != owned[item.Path] && existing != item.Sha256)
            {
                Require(repair, "已安装的文件有修改。选择修复可先备份再恢复 " + item.Path);
                var saved = repairs + item.Path;
                File.Copy(file, tx.Stage(saved));
                tx.Set(saved, null, existing);
                backupPath = Under(root, repairs.TrimEnd('/'));
            }
            next.Add(item);
            if (existing == item.Sha256) continue;
            _bundle.Extract(item, tx.Stage(item.Path));
            tx.Set(item.Path, existing, item.Sha256);
            updated++;
        }
        foreach (var (path, hash) in owned)
        {
            if (payload.ContainsKey(path)) continue;
            var existing = Hash(Under(root, path));
            if (existing == null) continue;
            if (existing != hash) { preserved.Add(path); continue; }
            tx.Set(path, existing, null);
            removed++;
        }
        if (migrating)
        {
            Save(tx.Stage(Legacy), new Originals(root, originals.ToArray()));
            tx.Set(Legacy, null, Hash(tx.Stage(Legacy)));
        }
        PlanActivation(root, tx, choices);
        var record = new Ownership("riz_toolbox", root, DateTime.UtcNow, next.ToArray(), [], _bundle.Fingerprint,
            Manifest.Variant, current?.RestorePrevious == true || migrating);
        Save(tx.Stage(Owner), record);
        tx.Set(Owner, before, Hash(tx.Stage(Owner)));
        tx.Commit();
        return new(updated, removed, preserved.AsReadOnly(), backupPath);
    }

    private void PlanActivation(string root, Transaction tx, IReadOnlyDictionary<string,bool>? choices,
        string? importedId = null)
        => PlanActivationChanges(root, tx, states =>
        {
            if (importedId != null)
                states[importedId] = new(importedId, true);
            else foreach (var mod in Manifest.Mods)
            {
                if (choices == null || !choices.TryGetValue(mod.Id, out var enabled))
                {
                    if (states.ContainsKey(mod.Id)) continue;
                    enabled = mod.Enabled;
                }
                states[mod.Id] = new(mod.Id, enabled, !enabled);
            }
        });

    private static void PlanActivationChanges(string root, Transaction tx,
        Action<Dictionary<string,PluginActivationIntent>> change)
    {
        var activation = Under(root, Activation);
        var hash = Hash(activation);
        var loaded = new PluginActivationStore(activation).Inspect();
        if (!loaded.Success) throw new InvalidDataException(loaded.Error!.Message);
        var states = loaded.Value!.ToDictionary(x => x.Id, StringComparer.Ordinal);
        change(states);
        var stage = tx.Stage(Activation);
        var saved = new PluginActivationStore(stage).Save(states.Values);
        if (!saved.Success) throw new InvalidDataException(saved.Error!.Message);
        tx.Set(Activation, hash, Hash(stage));
    }
}
