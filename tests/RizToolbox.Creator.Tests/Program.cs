using System.Security.Cryptography;
using Cli = RizToolbox.Creator.Program;
using RizToolbox.Hosting;

// No game, executable substitution or plugin activation. Only the mailbox outcomes are simulated.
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

    if (args is [var folder])
    {
        var game = sandbox.CreateSubdirectory("isolated install").FullName;
        var metadata = PluginPackageLoader.InspectDirectory(folder).Metadata;
        Cli.Install(folder, metadata, game);
        var mods = Path.Combine(game, "BepInEx", "RizToolbox", "mods");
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
