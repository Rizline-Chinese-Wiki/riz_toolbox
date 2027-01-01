using System.Security.Cryptography;
using Cli = RizToolbox.Creator.Program;
using RizToolbox.Hosting;

// No game, executable substitution or plugin activation. Use isolated files and simulated mailbox outcomes.
var sandbox = Directory.CreateTempSubdirectory("riz-creator-");
try
{
    void Expect(bool ok, string message) { if (!ok) throw new Exception(message); }
    string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    void Scenario(string name, bool active, string outcome, string actions, string final)
    {
        var game = sandbox.CreateSubdirectory(name).FullName;
        var before = Path.Combine(game, "old.dll");
        var after = Path.Combine(game, "next.dll");
        File.WriteAllText(before, "a");
        File.WriteAllText(after, "b");
        var old = Hash(before);
        var sent = new List<string>();
        bool failed = false;
        try
        {
            Cli.Reload(game, "test.dev", "fixture", active, before, old, after, Hash(after), action =>
            {
                sent.Add(action);
                if (action == "disable" && outcome == "disable-failed") throw new IOException();
                if (action == "enable" && outcome == "enable-failed") throw new IOException();
                if (action != "reload") return;
                Expect(File.ReadAllText(before) == "b", "New bytes not staged.");
                if (outcome == "external") File.WriteAllText(before, "another writer");
                if (outcome is "rejected" or "external") throw new Cli.ExplicitRejection();
                if (outcome == "unknown") throw new IOException("No matching receipt.");
            }, stageOnly: outcome == "stage");
        }
        catch (IOException) { failed = true; }
        catch (InvalidDataException) { failed = true; }
        Expect(failed == (outcome is not ("ok" or "stage")), "Wrong outcome: " + name);
        Expect(string.Join(",", sent) == actions, "Wrong actions: " + name);
        Expect(File.ReadAllText(before) == final, "Wrong bytes: " + name);
        var backup = Path.Combine(game, "BepInEx", "RizToolbox", "creator-backups", "test.dev", old + ".dll");
        Expect(File.ReadAllText(backup) == "a", "Missing backup");
        Expect(Directory.GetFiles(game, "*.tmp", SearchOption.AllDirectories).Length == 0, "Leaked temp file.");
        Console.WriteLine("PASS " + name);
    }

    Scenario("enabled", true, "ok", "disable,reload,enable", "b");
    Scenario("disk-only", false, "stage", "", "b");
    Scenario("disabled", false, "ok", "reload", "b");
    Scenario("refused", true, "rejected", "disable,reload,enable", "a");
    Scenario("timeout", true, "unknown", "disable,reload", "b");
    Scenario("disable-error", true, "disable-failed", "disable", "a");
    Scenario("enable-error", true, "enable-failed", "disable,reload,enable", "b");
    Scenario("external-change", true, "external", "disable,reload", "another writer");

    var startupRoot = sandbox.CreateSubdirectory("doctor");
    var startupFile = Path.Combine(startupRoot.CreateSubdirectory("BepInEx/RizToolbox").FullName, "runtime-startup.json");
    string Report(string json)
    {
        File.WriteAllText(startupFile, json);
        var report = Cli.StartupSummary(startupRoot.FullName).Summary;
        Expect(!report.Contains("private"), "Raw startup details were disclosed.");
        return report;
    }
    Expect(Cli.StartupSummary(startupRoot.FullName).Summary.Contains("暂无启动记录"), "Missing startup record.");
    const string receipt = """
        {"schemaVersion":1,"processId":42,"observedAtUtc":"2026-10-25T01:02:04+00:00","detail":"private",
         "timings":{"managedStartedAtUtc":"2026-10-25T01:02:03.125Z","processStartedAtUtc":"2026-10-25T01:02:03Z",
         "observedMs":180,"transportAttachedMs":170,"firstTickEnteredMs":40,"hostInitializationStartedMs":42,
         "hostInitializationCompletedMs":151,"firstTickReturnedMs":159}}
        """;
    var timing = Report(receipt);
    foreach (var part in new[] { "最近一次", "未确认是否来自当前版本", "PID 42", "2026-10-25 01:02:04.000 UTC",
        "托管入口 125 ms", "首回调 40 ms", "初始化 109 ms", "Tick 8 ms", "附着 170 ms" })
        Expect(timing.Contains(part), "Missing startup timing " + part);
    var invalidConfig = receipt.Replace("\"detail\":\"private\"", """
        "error":null,"hostState":"FirstTickReturned","optionalWritesAllowedByStartup":false,
        "runtime":{"IsValid":false,"AllowOptionalWrites":false,"ConfigurationError":{"Message":"private"},
        "SourcePath":"private","ConfigurationDetail":"private"}
        """);
    var degraded = Report(invalidConfig);
    Expect(degraded.Contains("运行配置无效，已关闭可选写入") && degraded.Contains("Tick 8 ms") &&
        !degraded.Contains("启动出现错误"), "A returned Tick hid the invalid configuration or implied a host failure.");
    Expect(Report(invalidConfig.Replace("timings", "absent")).Contains("运行配置无效"), "Legacy configuration failure was hidden.");
    Expect(!Report(receipt.Replace("\"detail\":\"private\"", """
        "runtime":{"IsValid":true},"optionalWritesAllowedByStartup":false
        """)).Contains("运行配置无效"), "A startup gate alone does not identify a configuration error.");
    var partial = Report(receipt.Replace("processStartedAtUtc", "absent").Replace("159", "null")
        .Replace("170", "0").Replace("\"detail\":\"private\"", "\"error\":{\"message\":\"private\"}"));
    Expect(partial.Contains("启动出现错误") && partial.Contains("托管入口 暂无数据") && partial.Contains("初始化 109 ms") &&
        partial.Contains("Tick 暂无数据") && partial.Contains("附着 0 ms"), "Lost partial or legacy timing.");
    Expect(Report(receipt.Replace("01:02:03Z", "01:02:05Z")).Contains("托管入口 暂无数据"), "Negative clock estimate.");
    var rollback = Report(receipt.Replace("01:02:04+00:00", "01:02:03+00:00"));
    Expect(rollback.Contains("托管入口 暂无数据") && rollback.Contains("Tick 8 ms"), "Invalid wall clock affected monotonic timings.");
    Expect(Report(receipt.Replace("timings", "absent")).Contains("无分段计时"), "Legacy startup without timings.");
    foreach (var invalid in new[] { "{private", "{}", receipt.Replace("Version\":1", "Version\":2"),
        receipt.Replace("+00:00", ""), receipt.Replace("processId\":42", "processId\":0"),
        receipt.Replace("170", "-1"), receipt.Replace("170", "181"), receipt.Replace("151", "41"),
        receipt.Replace("151", "null"), receipt.Replace("159", "\"private\"") })
        Expect(Report(invalid).Contains("无法读取"), "Invalid startup timing accepted.");
    Console.WriteLine("PASS optional startup timings, partial failures and independent transport attachment");

    var statusFile = Path.Combine(Path.GetDirectoryName(startupFile)!, "status.json");
    string? Overview() => Cli.HostOverviewNotice(startupRoot.FullName, Cli.StartupSummary(startupRoot.FullName).ProcessId);
    Expect(Overview() != null, "A missing snapshot requested the live overview.");
    File.WriteAllText(statusFile, """{"revision":3,"stopped":true,"stopReason":"private"}""");
    var stopped = Overview();
    Expect(stopped != null && stopped.Contains("宿主已停止") && !stopped.Contains("private"),
        "A stopped snapshot requested the live overview or disclosed the stop reason.");
    File.WriteAllText(startupFile, receipt);
    File.WriteAllText(statusFile, """{"stopped":false,"processResources":{"processId":41},"scene":"private"}""");
    var stale = Overview();
    Expect(stale != null && stale.Contains("进程") && !stale.Contains("private"), "A previous process was reported as live.");
    foreach (var status in new[] { "{}", """{"processResources":null}""", """{"processResources":{"processId":"42"}}""" })
    {
        File.WriteAllText(statusFile, status);
        Expect(Overview() != null, "An unidentifiable snapshot requested the live overview.");
    }
    File.WriteAllText(statusFile, """{"revision":4,"stopped":false,"processResources":{"processId":42}}""");
    Expect(Overview() == null, "A live snapshot lost its overview.");
    File.Delete(startupFile);
    Expect(Overview() != null, "A host without a matching startup record was reported as live.");
    Console.WriteLine("PASS offline doctor handles stopped host snapshots");
    Console.WriteLine("PASS doctor only shows the host overview for the matching startup process");

    if (args is [var folder])
    {
        var game = sandbox.CreateSubdirectory("isolated install").FullName;
        var metadata = PluginPackageLoader.InspectDirectory(folder).Metadata;
        var data = Path.Combine(game, "BepInEx", "RizToolbox");
        var mods = Path.Combine(data, "mods");
        using (File.Open(Path.Combine(game, ".riz_toolbox.install.lock"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            try { Cli.Install(folder, metadata, game); throw new Exception("Deployment ignored Player maintenance."); }
            catch (IOException) { }
        }
        Expect(!Directory.Exists(data), "An install blocked by maintenance created a staging directory.");

        // A missing payload does not free an ID still owned by a Player import.
        var receipts = Directory.CreateDirectory(Path.Combine(data, "package-receipts"));
        var orphanReceipt = Path.Combine(receipts.FullName, metadata.Manifest.Id + ".json");
        File.WriteAllText(orphanReceipt, "preserve");
        try { Cli.Install(folder, metadata, game); throw new Exception("Deployment claimed an imported ID."); }
        catch (InvalidDataException) { }
        Expect(!Directory.Exists(mods) && File.ReadAllText(orphanReceipt) == "preserve", "Changed an imported mod.");
        File.Delete(orphanReceipt);
        Cli.Install(folder, metadata, game);
        var installed = Directory.GetDirectories(mods).Single();
        Expect(PluginPackageLoader.InspectDirectory(installed).Metadata.Manifest.Id == metadata.Manifest.Id,
            "Unexpected installation.");
        var entry = Path.Combine(installed, metadata.EntryAssembly);
        var hash = Hash(entry);
        try { Cli.Install(folder, metadata, game); throw new Exception("Overwrote an installed mod."); }
        catch (InvalidDataException) { }
        Expect(hash == Hash(entry), "Changed installed file.");
        Console.WriteLine("PASS isolated Creator install and duplicate-ID protection");
    }
}
finally
{
    if (sandbox.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
        sandbox.Name.StartsWith("riz-creator-", StringComparison.Ordinal)) sandbox.Delete(true);
}
