using System.IO.Compression;
using System.Text;
using System.Text.Json;
using RizToolbox.Core;
using RizToolbox.Installation;
using static RizToolbox.Installation.Files;

if (args is ["--observer-child", var sampleGame, var independentSdk, var scenario])
{
    ObserverChecks.RunChild(sampleGame, independentSdk, scenario);
    return;
}

const string chain = "BepInEx/core/BepInEx.Unity.IL2CPP.dll";
const string mod = "demo.mod";
const string code = "BepInEx/RizToolbox/mods/demo.mod/Entry.dll";
var directory = Directory.CreateTempSubdirectory("riz-installer-tests-");
int checks = 0;

void Assert(bool ok, string label)
{
    Require(ok, label);
    Console.WriteLine($"PASS {label}");
    checks++;
}
static string CreateThemeSource(string root,byte[] json,byte[] png)
{
    var path=Directory.CreateDirectory(Path.Combine(root,"source-theme")).FullName;
    File.WriteAllBytes(Path.Combine(path,"theme.json"),json);
    File.WriteAllBytes(Path.Combine(path,"sky.png"),png);
    return path;
}
static bool Reject(Action command)
{
    try { command(); return false; }
    catch (Exception e) when (e is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException)
        { return true; }
}
static void Put(string root, string relative, string contents)
{
    var path = Under(root, relative);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, contents);
}
static string? Get(string root, string file) =>
    File.Exists(Under(root, file)) ? File.ReadAllText(Under(root, file)) : null;
static string Digest(string text) => Hash(new MemoryStream(Encoding.UTF8.GetBytes(text)));

static PlayerBundle Fixture(string revision, bool altered = false, string variant = "Runtime", bool marker = false)
{
    var payload = new Dictionary<string,string>
    {
        ["winhttp.dll"]="player",
        [".doorstop_version"]="version",
        ["doorstop_config.ini"]="target_assembly = " + PlayerBundle.Loader,
        [PlayerBundle.Loader]="loader " + revision,
        [PlayerBundle.Sdk]="sdk",
        ["dotnet/coreclr.dll"]="managed runtime",
        ["BepInEx/core/dobby.dll"]="helper",
        [Data+"settings.json"]="{}",
        [Data+"runtime.json"]="{\"mode\":\"Standard\"}",
        [Data+"mods/demo.mod/plugin.json"]="""
            {"id":"demo.mod","version":"1.0.0","entryAssembly":"Entry.dll","entryType":"Demo.Plugin","minSdk":"1.8.0","dependencies":[],"requiredCapabilities":[]}
            """,
        [code]="demo " + revision
    };
    if (marker) payload["BepInEx/RizToolbox/local-play.json"] = "{}";
    if (revision=="1") payload["dotnet/old.dll"]="obsolete";
    var manifest = new PlayerManifest(1,27110683,"0.4.0","1.8.0",
        "426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba", Digest("789"),variant,
        [new(mod,"Demo","Test",true)],payload.Select(e => new PackageItem(e.Key,Digest(e.Value))).ToArray());
    var bytes = new MemoryStream();
    using (var zip = new ZipArchive(bytes,ZipArchiveMode.Create,true))
    {
        using (var file = zip.CreateEntry("player.json").Open()) JsonSerializer.Serialize(file,manifest,Json);
        foreach (var (name,content) in payload)
        {
            using var file = zip.CreateEntry("data/" + name).Open();
            file.Write(Encoding.UTF8.GetBytes(altered && name==code ? "tampered" : content));
        }
    }
    bytes.Position = 0;
    return new PlayerBundle(bytes);
}

try
{
    if (args is ["--be789", var player, var vendor, var panel, var independent, ..] && args.Length is 5 or 6)
    {
        var fast = Directory.Exists(player);
        using var package = fast ? Fixture("1") : new PlayerBundle(File.OpenRead(player));
        var folder = directory.CreateSubdirectory("observer game").FullName;
        var installer = new PlayerInstaller(package);
        if (args.Length == 6)
        {
            Require(!fast, "An upgrade requires two packaged Players.");
            using var previous = new PlayerBundle(File.OpenRead(args[5]));
            ObserverChecks.Upgrade(folder, new PlayerInstaller(previous), installer, vendor, panel, Assert);
        }
        installer.ApplyFiles(folder, null, false, false);
        if (fast)
        {
            // Targeted pre-packaging run. The ZIP path below uses the unmodified Player.
            var owner = Read<Ownership>(Under(folder,Owner));
            foreach (var name in new[] { PlayerBundle.Loader, PlayerBundle.Sdk })
            {
                var file = Under(folder,name);
                File.Copy(Path.Combine(player,Path.GetFileName(name)),file,true);
                var index = Array.FindIndex(owner.Files,x => x.Path == name);
                owner.Files[index] = new(name,Hash(file)!);
            }
            Save(Under(folder,Owner),owner);
        }
        ObserverChecks.Run(folder, installer, vendor, panel, independent, Assert);
        Console.WriteLine($"{checks} be.789 installer and host checks passed. source={(fast ? "targeted" : "player-zip")}");
        return;
    }
    Assert(Reject(() => Fixture("1", variant:"LOCAL").Dispose()), "LOCAL needs a verified startup payload");
    Assert(Reject(() => Fixture("1", marker:true).Dispose()), "regular Player cannot ship a LOCAL request");
    using var first = Fixture("1");
    using var second = Fixture("2");
    var one = new PlayerInstaller(first);
    var two = new PlayerInstaller(second);
    var root = directory.CreateSubdirectory("portable game").FullName;
    var steam = directory.CreateSubdirectory("Steam").FullName;
    var library = directory.CreateSubdirectory("Second game library").FullName;
    var gamePath = "steamapps/common/Rizline";
    Put(steam,"steamapps/libraryfolders.vdf","\"libraryfolders\"\n{\n \"1\"\n {\n\t\"path\"\t\t\"" +
        library.Replace("\\","\\\\") + "\"\n }\n}");
    Put(library,gamePath+"/Rizline.exe","game marker");
    Assert(SteamLibrary.Locate([steam])==null,"skip incomplete Steam library");
    Put(library,gamePath+"/GameAssembly.dll","game marker");
    Assert(SteamLibrary.Locate([steam])==Under(library,gamePath),"discover a game in another Steam library");
    var badZip = Under(root,"bad.zip");
    using (var zip = ZipFile.Open(badZip,ZipArchiveMode.Create))
    {
        zip.CreateEntry("x/plugin.json");
        zip.CreateEntry("x/../evil.dll");
    }
    Assert(Reject(()=>PlayerInstaller.InspectArchive(badZip)) && Get(root,"evil.dll")==null,"offline import rejects traversal");
    foreach (var unsafePath in new[] { "../any", "C:/test", "mods\\..\\extra", "mod/CON.txt", "mod/suffix.", "mod/file:stream", "x//y" })
        Assert(Reject(()=>Under(root, unsafePath)), "reject " + unsafePath);
    Assert(Reject(()=>one.Apply(root)) && !File.Exists(Under(root,Owner)), "unsupported game writes no payload");
    using (var damaged = Fixture("1", true))
        Assert(Reject(()=>new PlayerInstaller(damaged).ApplyFiles(root,null,false,false)) &&
            !File.Exists(Under(root,"winhttp.dll")), "corrupt payload refused before writing");
    Assert(Reject(()=>one.ApplyFiles(root,null,false,false,n=>{if(n==5)throw new IOException("fault");})) &&
        !File.Exists(Under(root,Owner)) && !File.Exists(Under(root,PlayerBundle.Loader)) &&
        !File.Exists(Under(root,Transaction.Journal)), "clean install rollback");
    one.ApplyFiles(root,null,false,false);
    var before = Hash(Under(root, Owner));
    // The portable fixture has no game binaries. Exercise the same receipt review
    // here and run the public maintenance entry point with real host files below.
    InstallStatus Review(PlayerInstaller player) =>
        player.ReviewInstallation(player.Inspect(root), Read<Ownership>(Under(root, Owner)));
    Assert(one.Inspect(root).Choices[mod] && Get(root,code)=="demo 1", "fresh default and owned files");
    Put(root,Data+"runtime.json","settings by user");
    var inspected = PlayerInstaller.InspectBuild(root);
    Assert(inspected.Variant=="Runtime" && inspected.Fingerprint==first.Fingerprint && !inspected.ObserversInstalled &&
        inspected.Runtime[PlayerBundle.Loader]==Digest("loader 1") && !inspected.Runtime.ContainsKey(code) &&
        Get(root,Data+"runtime.json")=="settings by user" && Hash(Under(root,Owner))==before,
        "read-only build check preserves configuration and separates mods");
    Put(root,Transaction.Journal,"pending");
    Assert(Reject(()=>PlayerInstaller.InspectBuild(root)) &&
        one.InspectForMaintenance(root) is { NeedsRecovery:true, RepairFiles.Count:0 } &&
        Get(root,Transaction.Journal)=="pending",
        "build check cannot recover a pending transaction");
    File.Delete(Under(root,Transaction.Journal));
    Assert(Reject(() => PlayerInstaller.EnsureDeveloperTarget(root, "demo.mod")) &&
        Reject(() => PlayerInstaller.EnsureDeveloperTarget(root, "riz.developer-panel")) &&
        !Reject(() => PlayerInstaller.EnsureDeveloperTarget(root, "author.external")),
        "Creator updates only unowned external packages");
    Put(root,Data+"mods/third.party/extra.bin","do not touch");
    Put(root,Data+"plugin-storage/tracks/hi/song.json","my song");
    Assert(Review(one) is { MaintenanceBlock:null, RepairFiles.Count:0 } &&
        Review(two) is { MaintenanceBlock:null, RepairFiles.Count:0 } &&
        Hash(Under(root,Owner))==before && Get(root,Data+"runtime.json")=="settings by user",
        "upgrade preview accepts older DLLs and leaves user configuration and content alone");
    var blocked = one.ReviewInstallation(one.Inspect(root),Read<Ownership>(Under(root,Owner)) with { Variant="LOCAL" });
    Assert(blocked.MaintenanceBlock?.Contains("本地游玩版")==true && blocked.RepairFiles.Count==0,
        "a browse-only installer identifies LOCAL before offering an update");
    var store = new PluginActivationStore(Under(root,Activation));
    Require(store.Save([new(mod,false,true),new("third.party",true)]).Success,"fixture state");
    Assert(Reject(()=>two.ApplyFiles(root,null,false,false,n=>{if(n==2)throw new IOException("fault");})) &&
        Get(root,code)=="demo 1" && Hash(Under(root,Owner))==before,"upgrade rollback restores originals");
    two.ApplyFiles(root,null,false,false);
    var info = two.Inspect(root);
    Assert(!info.Choices[mod] && info.Choices["third.party"] && Get(root,code)=="demo 2" && Get(root,"dotnet/old.dll")==null,
        "upgrade keeps activation and removes obsolete owned files");
    File.Delete(Under(root,PlayerBundle.Sdk));
    Assert(Reject(()=>PlayerInstaller.InspectBuild(root)) && !File.Exists(Under(root,PlayerBundle.Sdk)),
        "build check reports a missing SDK without repairing it");
    Put(root,code,"edited");
    var repairPreview = Review(two);
    Assert(repairPreview is { MaintenanceBlock:null, RepairFiles.Count:2 } &&
        repairPreview.RepairFiles.Contains(new RepairFile(PlayerBundle.Sdk,true)) &&
        repairPreview.RepairFiles.Contains(new RepairFile(code,false)) &&
        Get(root,code)=="edited" && Get(root,PlayerBundle.Sdk)==null && !File.Exists(Under(root,Transaction.Journal)),
        "maintenance distinguishes a missing runtime from an edited bundled mod without writing either");
    Assert(Reject(()=>two.ApplyFiles(root,null,false,false)) && Get(root,code)=="edited","no silent replacement");
    var repaired = two.ApplyFiles(root,null,false,true);
    Assert(Get(root,PlayerBundle.Sdk)=="sdk" && Get(root,code)=="demo 2" &&
        Get(repaired.BackupPath!,code)=="edited" && Review(two) is { MaintenanceBlock:null, RepairFiles.Count:0 },
        "repair keeps changed files and clears the maintenance warning");
    two.Uninstall(root);
    Assert(Get(root,Owner)==null && Get(root,"winhttp.dll")==null && Get(root,Data+"runtime.json")=="settings by user" &&
        Get(root,Data+"mods/third.party/extra.bin")=="do not touch" && Get(root,Data+"plugin-storage/tracks/hi/song.json")=="my song",
        "remove keeps settings, third-party mods and songs");
    two.ApplyFiles(root,new Dictionary<string,bool>{{mod,true}},false,false);
    Assert(two.Inspect(root).Choices[mod] && two.Inspect(root).Choices["third.party"],"explicit activation changes only bundled mods");
    two.Uninstall(root);

    var choicesRoot = directory.CreateSubdirectory("legacy choices").FullName;
    const string old = """{"enabled":{"demo.mod":false}}""";
    Put(choicesRoot, Activation, old);
    Assert(!one.Inspect(choicesRoot).Choices[mod] && Get(choicesRoot,Activation)==old &&
        Directory.GetFiles(Under(choicesRoot,Data.TrimEnd('/'))).Length==1, "inspection never rewrites legacy choices");
    Assert(Reject(()=>one.ApplyFiles(choicesRoot,null,false,false,n=>{if(n==12)throw new IOException("fault");})) &&
        Get(choicesRoot,Activation)==old, "failed migration restores original choices");
    one.ApplyFiles(choicesRoot,null,false,false);
    Assert(!one.Inspect(choicesRoot).Choices[mod] && Get(choicesRoot,Activation)!=old, "migration commits together with installation");
    Put(choicesRoot,Activation,"invalid JSON");
    Assert(one.Inspect(choicesRoot).ActivationError != null && Reject(()=>two.ApplyFiles(choicesRoot,null,false,false)),
        "invalid choices do not get silently replaced");
    one.Uninstall(choicesRoot);
    Assert(Get(choicesRoot,Activation)=="invalid JSON","bad configuration does not prevent safe removal");

    var legacy = directory.CreateSubdirectory("old installation").FullName;
    Put(legacy,chain,"unknown");
    Put(legacy,"winhttp.dll","old proxy");
    const string originalIni = "# original BepInEx\n[General]\nenabled = true\ntarget_assembly = " + chain;
    Put(legacy,"doorstop_config.ini",originalIni);
    Put(legacy,"dotnet/coreclr.dll","old runtime");
    Put(legacy,"BepInEx/config/preexisting.cfg","settings");
    Put(legacy,"BepInEx/plugins/preexisting.dll","plugin");
    Assert(Reject(()=>one.ApplyFiles(legacy,null,true,false)) && Get(legacy,"winhttp.dll")=="old proxy",
        "unknown BepInEx remains in place");
    Put(legacy,chain,"789");
    foreach (var invalid in new[] { originalIni + "\ntarget_assembly=another.dll", originalIni.Replace("true","false"),
        originalIni.Replace("[General]","[Other]"), originalIni.Replace("target_assembly","target_asse mbly") })
    {
        Put(legacy,"doorstop_config.ini",invalid);
        Assert(!one.Inspect(legacy).CanMigrate && Reject(()=>one.ApplyFiles(legacy,null,true,false)) &&
            Get(legacy,"doorstop_config.ini")==invalid, "ambiguous or disabled Doorstop is preserved");
    }
    Put(legacy,"doorstop_config.ini",originalIni);
    Assert(one.Inspect(legacy).CanMigrate, "active be.789 migration available");
    Assert(Reject(()=>one.ApplyFiles(legacy,null,false,false)),"migration requires explicit opt-in");
    one.ApplyFiles(legacy,null,true,false);
    Assert(one.Inspect(legacy).PreservedBepInEx, "previous plugins available for inspection after migration");
    two.ApplyFiles(legacy,null,false,false);
    Assert(Get(legacy,Backup+"data/winhttp.dll")=="old proxy" && Get(legacy,"winhttp.dll")=="player",
        "original backup survives Player upgrade");
    Put(legacy,Backup+"data/winhttp.dll","damaged");
    Assert(Reject(()=>two.Uninstall(legacy)) && Get(legacy,"winhttp.dll")=="player",
        "incomplete backup refuses destructive restore");
    Put(legacy,Backup+"data/winhttp.dll","old proxy");
    two.Uninstall(legacy);
    Assert(Get(legacy,"winhttp.dll")=="old proxy" && Get(legacy,"dotnet/coreclr.dll")=="old runtime" &&
        Get(legacy,"doorstop_config.ini")==originalIni && Get(legacy,"BepInEx/config/preexisting.cfg")=="settings" &&
        Get(legacy,"BepInEx/plugins/preexisting.dll")=="plugin" && Get(legacy,Legacy)==null,"original environment and configuration restored");

    var failed = directory.CreateSubdirectory("interrupted").FullName;
    var key=Guid.NewGuid().ToString("N");
    Put(failed,"winhttp.dll","after");
    Put(failed,WorkRoot+"work/"+key+"/old/winhttp.dll","before");
    Save(Under(failed,Transaction.Journal),new Pending(key,[new("winhttp.dll",Digest("before"),Digest("after"))]));
    one.Recover(failed);
    Assert(Get(failed,"winhttp.dll")=="before" && Get(failed,Transaction.Journal)==null,"resume interrupted write without package");
    Save(Under(failed,Transaction.Journal),new Pending(key,[new("winhttp.dll",Digest("before"),Digest("after"))]));
    Put(failed,"winhttp.dll","external");
    Assert(Reject(()=>one.Recover(failed)) && Get(failed,"winhttp.dll")=="external" &&
        Get(failed,Transaction.Journal)!=null,"third-party write during recovery retained");

    if (args.Length == 2 && args[0] == "--creator-catalog-package")
    {
        var catalogRoot = directory.CreateSubdirectory("managed packages").FullName;
        one.ApplyFiles(catalogRoot,null,false,false);
        PackageChecks.Run(catalogRoot,one,args[1],Assert);
    }
    else if (args.Length == 2 && args[0] == "--creator-developer-package")
    {
        string rootDev = Directory.CreateDirectory(Path.Combine(directory.FullName, "panel-test")).FullName;
        const string panelId = "riz.developer-panel";
        const string dll = Data + "mods/" + panelId + "/DeveloperPanel.dll";
        const string runtime = Data + "runtime.json";
        void SetPanel(bool enabled, int stop = 0) =>
            PlayerInstaller.SetDeveloperPanel(rootDev, enabled ? args[1] : null,
                n => { if (n == stop) throw new IOException("interrupted developer change"); });
        one.ApplyFiles(rootDev,null,false,false);
        var activation = new PluginActivationStore(Under(rootDev,Activation));
        PluginActivationIntent? Choice(string id) => activation.Inspect().Value!.SingleOrDefault(x => x.Id == id);
        var factory = Get(rootDev,runtime);
        var choicesBeforePanel = Get(rootDev,Activation);
        for (int stop=1; stop<=5; ++stop)
        {
            Assert(Reject(() => SetPanel(true, stop)) &&
                Get(rootDev,Activation)==choicesBeforePanel && Get(rootDev,runtime)==factory &&
                Get(rootDev,DeveloperReceipt)==null && !File.Exists(Under(rootDev,dll)),
                $"interrupted developer activation restores all files after write {stop}");
        }
        foreach (var invalid in new[] { """{"mode":"Developer","enableProofPlugins":true}""",
            """{"mode":"Standard","mode":"Developer"}""", """{"logLevel":"Debug"}""" })
        {
            Put(rootDev,runtime,invalid);
            Assert(Reject(()=>SetPanel(true)) && Get(rootDev,runtime)==invalid &&
                !File.Exists(Under(rootDev,dll)), "invalid or proof runtime was not replaced");
        }
        string custom = "{\r\n  \"mode\": \"Standard\", \"logLevel\": \"Warning\"\r\n}";
        Put(rootDev,runtime,custom);
        Assert(activation.Save([new(mod,true),new(panelId,false,true)]).Success,"custom activation setup");
        SetPanel(true);
        var applied = Get(rootDev,runtime);
        Assert(applied!.Contains("Developer") && applied.Contains("Warning") &&
            Choice(panelId)?.DesiredEnabled==true && Get(rootDev,DeveloperReceipt)!=null, "panel activated with user's log preference");
        SetPanel(true);
        Assert(activation.Save([new(mod,false,true), new(panelId,true)]).Success, "unrelated activation changed");
        Put(rootDev,runtime,"{}");
        Assert(Reject(()=>SetPanel(false)) && Get(rootDev,runtime)=="{}" && File.Exists(Under(rootDev,dll)),
            "external configuration edit preserved");
        Put(rootDev,runtime,applied);
        var originalPanel = File.ReadAllBytes(Under(rootDev,dll));
        Put(rootDev,dll,"external file");
        Assert(Reject(()=>SetPanel(false)) && Reject(()=>SetPanel(true)) && Get(rootDev,dll)=="external file",
            "foreign DLL blocks replacement and removal");
        File.WriteAllBytes(Under(rootDev,dll),originalPanel);
        Assert(Reject(()=>SetPanel(false,3)) && Get(rootDev,runtime)==applied &&
            Choice(panelId)?.DesiredEnabled==true && File.Exists(Under(rootDev,dll)), "interrupted removal keeps the installed panel");
        SetPanel(false);
        SetPanel(false);
        Assert(Get(rootDev,runtime)==custom && Choice(mod)?.ExplicitlyDisabled==true &&
            Choice(panelId)?.ExplicitlyDisabled==true && !File.Exists(Under(rootDev,dll)) &&
            Get(rootDev,DeveloperReceipt)==null, "repeated off restores original bytes and only panel activation");
        Put(rootDev,dll,"foreign");
        Assert(Reject(()=>SetPanel(true)) && Get(rootDev,dll)=="foreign", "foreign mod is preserved");
        File.Delete(Under(rootDev,dll));
        Put(rootDev,runtime,factory!);
        SetPanel(true);
        two.ApplyFiles(rootDev,null,false,false);
        two.Uninstall(rootDev);
        Assert(Get(rootDev,runtime)==null && Get(rootDev,DeveloperReceipt)==null &&
            !File.Exists(Under(rootDev,dll)), "upgrading and removing Player with an active panel retires factory settings");
        one.ApplyFiles(rootDev,null,false,false);
        Put(rootDev,runtime,custom);
        SetPanel(true);
        one.Uninstall(rootDev);
        Assert(Get(rootDev,runtime)==custom && !File.Exists(Under(rootDev,dll)) &&
            Get(rootDev,DeveloperReceipt)==null, "uninstall restores a prior custom configuration");
    }
    else if (args.Length >= 1)
    {
        using var real = new PlayerBundle(File.OpenRead(args[0]));
        real.Verify();
        var target = directory.CreateSubdirectory("Player").FullName;
        var installer = new PlayerInstaller(real);
        if (args.Length >= 2 && args[1] != "-")
        {
            File.Copy(args[1],Under(target,"GameAssembly.dll"));
            Put(target,"Rizline.exe","inert test marker");
            if (real.Manifest.Variant=="LOCAL")
            {
                var input = Path.GetDirectoryName(Path.GetFullPath(args[1]))!;
                Assert(!installer.Inspect(target).Supported && Reject(()=>installer.Apply(target)) &&
                    !File.Exists(Under(target,"winhttp.dll")), "LOCAL refuses a different host before writing");
                // Copy only the two additional PE inputs into this temporary test root.
                // No executable in this directory is ever started.
                File.Copy(Under(input,"Rizline.exe"),Under(target,"Rizline.exe"),true);
                Assert(!installer.Inspect(target).Supported, "LOCAL needs the matching Unity player");
                File.Copy(Under(input,"UnityPlayer.dll"),Under(target,"UnityPlayer.dll"));
                if (args.Length >= 7)
                {
                    const string oldKernel = "BepInEx/plugins/RizToolbox/RizToolbox.EngineNodeKernel.dll";
                    using var basicBundle = new PlayerBundle(File.OpenRead(args[6]));
                    var basicInstaller = new PlayerInstaller(basicBundle);
                    basicInstaller.Apply(target);
                    var previous = File.ReadAllBytes(Under(target,oldKernel));
                    Put(target,oldKernel,"foreign");
                    Assert(installer.InspectForMaintenance(target).MaintenanceBlock != null &&
                        Reject(()=>installer.Apply(target)) && Get(target,oldKernel)=="foreign" &&
                        !File.Exists(Under(target,"RizToolbox.EngineBootstrap.dll")),
                        "LOCAL upgrade rejects modified kernel and leaves both roots alone");
                    File.WriteAllBytes(Under(target,oldKernel),previous);
                    Assert(installer.InspectForMaintenance(target) is { MaintenanceBlock:null, RepairFiles.Count:0 },
                        "intact Runtime to LOCAL upgrade is not flagged as file damage");
                    var beforeUpgrade = Get(target,Activation);
                    Assert(Reject(()=>installer.ApplyFiles(target,null,false,false,n=>
                    {
                        if (n==3) throw new IOException("offline interrupted LOCAL migration");
                    })), "simulate interrupted migration to LOCAL");
                    installer.Recover(target);
                    Assert(basicBundle.Manifest.Files.All(i => Hash(Under(target,i.Path))==i.Sha256) &&
                        Get(target,Activation)==beforeUpgrade && !File.Exists(Under(target,"RizToolbox.EngineBootstrap.dll")),
                        "interrupted LOCAL migration returns the complete original Player");
                }
            }
            installer.Apply(target);
        }
        else installer.ApplyFiles(target,null,false,false);
        Assert(real.Manifest.Files.All(i=>Hash(Under(target,i.Path))==i.Sha256),"installed Player matches every packaged byte");
        if (args.Length >= 2 && args[1] != "-")
        {
            // Use the actual Player payload, but only damage the disposable installation.
            var bundled = real.Manifest.Files.First(f => f.Path.StartsWith(Data + "mods/", StringComparison.Ordinal)
                && f.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).Path;
            var activationBefore = Get(target, Activation);
            var receiptBefore = Hash(Under(target, Owner));
            File.Delete(Under(target, PlayerBundle.Sdk));
            Put(target, bundled, "locally edited copy");
            var maintenance = installer.InspectForMaintenance(target);
            Assert(maintenance is { Installed:true, Supported:true, MaintenanceBlock:null, RepairFiles.Count:2 } &&
                maintenance.RepairFiles.Contains(new RepairFile(PlayerBundle.Sdk, true)) &&
                maintenance.RepairFiles.Contains(new RepairFile(bundled, false)) &&
                Reject(() => installer.Apply(target)) && Hash(Under(target, Owner)) == receiptBefore &&
                !File.Exists(Under(target, PlayerBundle.Sdk)) && Get(target, bundled) == "locally edited copy",
                "public maintenance preview and ordinary update leave the damaged installation unchanged");
            var fixedPlayer = installer.Apply(target, repair:true);
            Assert(fixedPlayer.Updated == 2 && Get(fixedPlayer.BackupPath!, bundled) == "locally edited copy" &&
                Get(target, Activation) == activationBefore &&
                installer.InspectForMaintenance(target) is { MaintenanceBlock:null, RepairFiles.Count:0 } &&
                real.Manifest.Files.All(f => Hash(Under(target, f.Path)) == f.Sha256),
                "public repair backs up the replaced mod, restores the SDK and keeps all Player selections");
        }
        if (real.Manifest.Variant=="LOCAL")
        {
            Assert(RizToolbox.Adapter.AudioContent.LocalPlayerOptIn.FromPlayer(target,true) &&
                !RizToolbox.Adapter.AudioContent.LocalPlayerOptIn.FromPlayer(target,false) &&
                File.Exists(Under(target,"RizToolbox.EngineBootstrap.dll")) &&
                File.Exists(Under(target,"RizToolbox.EngineNodeKernel.dll")) &&
                !File.Exists(Under(target,"BepInEx/plugins/RizToolbox/RizToolbox.EngineNodeKernel.dll")),
                "installed Player includes the exact LOCAL request and bootstrap pair");
            if (args.Length >= 7)
            {
                using var regular = new PlayerBundle(File.OpenRead(args[6]));
                var ordinary = new PlayerInstaller(regular);
                Assert(regular.Manifest.Variant=="Runtime" && ordinary.InspectForMaintenance(target).MaintenanceBlock != null &&
                    Reject(() => ordinary.Apply(target)) &&
                    real.Manifest.Files.All(i=>Hash(Under(target,i.Path))==i.Sha256),
                    "ordinary repair cannot silently downgrade a LOCAL Player");
            }
        }
        var packaged = real.Manifest.Mods.Select(m => RizToolbox.Hosting.PluginPackageLoader.InspectDirectory(
            Under(target, Data+"mods/"+m.Id)).Metadata.Manifest.Id).ToArray();
        Assert(packaged.SequenceEqual(real.Manifest.Mods.Select(m=>m.Id)) &&
            real.Manifest.Mods.All(m=>installer.Inspect(target).Choices[m.Id]==m.Enabled),
            "stock mod identities and activation match");
        if (args.Length >= 4)
        {
            var archive = PlayerInstaller.InspectArchive(args[2]);
            var song = PlayerInstaller.InspectArchive(args[3]);
            Assert(archive.IsMod && !song.IsMod, "Creator mod and song identification");
            string Import(OfflineItem i) => args[1] == "-" ? installer.ImportFiles(target,i) : installer.Import(target,i);
            Assert(Reject(()=>Import(archive with { Sha256 = new string('0',64) })),
                "changed archive is refused before import");
            var third = Import(archive);
            Assert(File.Exists(Path.Combine(third,"plugin.json")) && installer.Inspect(target).Choices[archive.Id],
                "offline SDK mod imported and enabled");
            Assert(Reject(()=>Import(archive)), "duplicate mod ID cannot replace an installed mod");
            var track = Import(song);
            var copy = Import(song);
            Assert(File.Exists(Path.Combine(track,"song.json")) && copy==track+"-2" &&
                File.Exists(Path.Combine(copy,"song.json")), "keep both LOCAL charts");
            using (var zip = ZipFile.OpenRead(song.Archive))
            {
                bool MatchesImportedSong(string path)
                {
                    var entries = zip.Entries.Where(e => e.Name.Length != 0).ToArray();
                    if (Directory.GetFiles(path).Length != entries.Length) return false;
                    foreach (var entry in entries)
                    {
                        using var input = entry.Open();
                        var expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input));
                        if (!expected.Equals(Hash(Path.Combine(path, entry.Name)), StringComparison.OrdinalIgnoreCase))
                            return false;
                    }
                    return true;
                }
                Assert(MatchesImportedSong(track) && MatchesImportedSong(copy),
                    "Player preserves every difficulty, audio, cover and manifest across duplicate imports");
            }
            string ThemeArchive(string name,params (string Path,byte[] Data)[] payload)
            {
                var path=Path.Combine(directory.FullName,name+".zip");
                using var zip=ZipFile.Open(path,ZipArchiveMode.Create);
                foreach(var row in payload)
                {
                    using var file=zip.CreateEntry(row.Path).Open();
                    file.Write(row.Data);
                }
                return path;
            }
            var color=Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"id\":\"winter\",\"targetSteamBuildId\":27110683,\"name\":\"冬\",\"color\":\"#4168CD99\",\"menuButtons\":true}");
            var theme=PlayerInstaller.InspectArchive(ThemeArchive("winter",("theme.json",color)));
            Assert(theme.IsTheme && !theme.IsMod && theme.Id=="winter" && theme.Title=="冬","recognize a data-only theme");
            Assert(Reject(()=>PlayerInstaller.InspectArchive(ThemeArchive("extra-code",("theme.json",color),("bad.dll",color)))) &&
                   Reject(()=>PlayerInstaller.InspectArchive(ThemeArchive("two-manifests",("theme.json",color),("theme.json",color)))) &&
                   Reject(()=>PlayerInstaller.InspectArchive(ThemeArchive("traversal",("theme.json",color),("../other.png",color)))),
                "reject executable, duplicate and traversal theme entries");
            Assert(Reject(()=>Import(theme with{Sha256=new string('0',64)})) && !installer.Inspect(target).Choices["basic.theme"],
                "changed theme cannot enable its host");
            var index=Import(theme);
            var firstTheme=Hash(index);
            Assert(File.Exists(index) && installer.Inspect(target).Choices["basic.theme"] &&
                JsonDocument.Parse(File.ReadAllText(index)).RootElement.GetProperty("selected").GetString()=="winter",
                "theme and explicit host activation commit together");
            Assert(Reject(()=>Import(theme)) && Hash(index)==firstTheme,"duplicate theme ID preserves the active library");
            var skin=Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"id\":\"sky\",\"name\":\"冬\",\"targetSteamBuildId\":27110683,\"background\":{\"scene\":\"MainMenu\",\"name\":\"Background\",\"png\":\"sky.png\"}}");
            Assert(Reject(()=>PlayerInstaller.InspectArchive(ThemeArchive("bad-image",("theme.json",skin),("sky.png",color)))) &&
                Hash(index)==firstTheme,"invalid PNG cannot affect the active theme");
            var png=File.ReadAllBytes(Path.Combine(track,"cover.png"));
            var picture=PlayerInstaller.InspectArchive(ThemeArchive("sky",("theme.json",skin),("sky.png",png)));
            var image=Path.Combine(Path.GetDirectoryName(index)!,"sky","sky.png");
            using (var tx = new Transaction(target,count=>{if(count==2)throw new IOException("injected theme interruption");}))
            {
                var prepared=ThemePackage.FromFolder(CreateThemeSource(directory.FullName,skin,png));
                prepared.Stage(target,tx);
                Assert(Reject(tx.Commit) && Hash(index)==firstTheme && !File.Exists(image),
                    "a failed theme transaction restores the original choice and files");
            }
            Import(picture);
            using var activeThemes=JsonDocument.Parse(File.ReadAllText(index));
            Assert(File.ReadAllBytes(image).SequenceEqual(png) &&
                activeThemes.RootElement.GetProperty("selected").GetString()=="sky" &&
                activeThemes.RootElement.GetProperty("items").GetArrayLength()==2,"same title with distinct IDs preserves both themes");
            if (args[1]!="-" && args.Length>=6)
            {
                CatalogFlow.CheckPlayer(installer, target, song, copy, Assert);
                string cli=args[5];
                string project=Path.Combine(directory.FullName,"creator-sample");
                int RunCreator(params string[] arguments)
                {
                    var info=new System.Diagnostics.ProcessStartInfo("dotnet"){ UseShellExecute=false, CreateNoWindow=true };
                    info.ArgumentList.Add(cli);
                    foreach(var arg in arguments) info.ArgumentList.Add(arg);
                    using var child=System.Diagnostics.Process.Start(info) ?? throw new InvalidOperationException("Creator startup failed.");
                    child.WaitForExit();
                    return child.ExitCode;
                }
                var devProject = Path.Combine(directory.FullName, "TimingStudio");
                const string devId = "studio.dev-timing";
                string devMod = Under(target,Data+"mods/"+devId+"/TimingStudio.dll");
                string devManifest = Under(target,Data+"mods/"+devId+"/plugin.json");
                Assert(RunCreator("new",devProject,"--template","timing","--id",devId)==0 &&
                    RunCreator("install",devProject,"--game",target)==0 && File.Exists(devMod) &&
                    Hash(devManifest)==Hash(Path.Combine(devProject,"plugin.json")) &&
                    !Reject(()=>PlayerInstaller.EnsureDeveloperTarget(target,devId)),
                    "Creator installs a reloadable SDK project separately from Player-owned mods");
                var devHash = Hash(devMod);
                Assert(RunCreator("dev",devProject,"--game",target,"--once")!=0 &&
                    RunCreator("dev",devProject,"--game",target,"--stage")!=0 &&
                    Hash(devMod)==devHash && !Directory.Exists(Under(target,Data+"creator-backups/"+devId)),
                    "No live host means no reload, staged DLL or backup");
                Assert(RunCreator("install",devProject,"--game",target)!=0 && Hash(devMod)==devHash,
                    "Creator refuses to overwrite an installed development build");
                Assert(RunCreator("new",project,"--template","theme")==0 &&
                    RunCreator("install",project,"--game",target)==0 &&
                    JsonDocument.Parse(File.ReadAllBytes(index)).RootElement.GetProperty("selected").GetString()=="creator-sample",
                    "Creator CLI installs through the Player transaction in an isolated root");
                string sourceSong = Path.Combine(directory.FullName, "creator-three");
                string installedSong = Path.Combine(Path.GetDirectoryName(track)!, "creator-three");
                Assert(RunCreator("new", sourceSong, "--template", "song", "--charts", "easy,hard,insane") == 0 &&
                    RunCreator("install", sourceSong, "--game", target) == 0 &&
                    File.Exists(Path.Combine(installedSong, "insane.json")),
                    "Creator installs three difficulties in one LOCAL folder");
                var authored = Hash(Path.Combine(installedSong, "song.wav"));
                Assert(RunCreator("install", sourceSong, "--game", target) != 0 &&
                    RunCreator("install", sourceSong, "--game", target, "--keep-both") == 0 &&
                    Directory.GetFiles(sourceSong).All(input =>
                        Hash(input) == Hash(Path.Combine(installedSong + "-2", Path.GetFileName(input)))) &&
                    Hash(Path.Combine(installedSong, "song.wav")) == authored,
                    "Creator refuses duplicate installation unless both complete songs can be retained");
                var settingsBefore=Get(target,Data+"runtime.json");
                Assert(RunCreator("dev","--game",target,"--panel","on")==0 &&
                    Get(target,Data+"runtime.json")!.Contains("Developer") &&
                    File.Exists(Under(target,Data+"mods/riz.developer-panel/DeveloperPanel.dll")) &&
                    installer.Inspect(target).Choices["riz.developer-panel"], "Creator CLI arms the panel on the installed Player");
                var observerReceipt=Under(target, RizToolbox.Loader.Be789Files.Receipt);
                Assert(RunCreator("dev","--game",target,"--bepinex","on","--from",Path.Combine(args[4],"BepInEx"))==0 &&
                    File.Exists(observerReceipt), "Creator CLI installs only the verified be.789 observers");
                var marked = Hash(observerReceipt);
                Assert(RunCreator("doctor","--game",target)==0 && marked==Hash(observerReceipt),
                    "Creator doctor verifies the installed Player and observer receipt without changing it");
                Assert(RunCreator("dev","--game",target,"--panel","off","--bepinex","off")!=0 &&
                    File.Exists(observerReceipt) && File.Exists(Under(target,DeveloperReceipt)), "Creator rejects combined switches");
                Assert(RunCreator("dev","--game",target,"--bepinex","off")==0 &&
                    !File.Exists(observerReceipt) && File.Exists(Under(target,DeveloperReceipt)),
                    "Creator CLI removes observers separately from the panel");
                Assert(RunCreator("dev","--panel","off","--game",target)==0 &&
                    Get(target,Data+"runtime.json")==settingsBefore &&
                    !File.Exists(Under(target,Data+"mods/riz.developer-panel/DeveloperPanel.dll")) &&
                    !File.Exists(Under(target,DeveloperReceipt)), "Creator CLI drops the panel and restores mode");
                var afterCli=Hash(index);
                Assert(RunCreator("install",project,"--game",target)!=0 && Hash(index)==afterCli,
                    "Creator install refuses to overwrite the same theme ID");
            }
            installer.Uninstall(target);
            Assert(File.Exists(index) && File.Exists(image),"uninstall preserves user themes");
            Assert(File.Exists(Path.Combine(third,"plugin.json")) && File.Exists(Path.Combine(copy,"song.json")),
                "removal preserves imported content");
        }
        else installer.Uninstall(target);
        Assert(!File.Exists(Under(target,"winhttp.dll")),"remove the packaged Player");
        if (real.Manifest.Variant=="LOCAL")
            Assert(!File.Exists(Under(target,"RizToolbox.EngineBootstrap.dll")) &&
                !File.Exists(Under(target,"RizToolbox.EngineNodeKernel.dll")) &&
                !File.Exists(Under(target,Data+"local-play.json")) &&
                (args[1]=="-" || installer.Inspect(target).Supported), "LOCAL uninstall preserves all three host inputs");
        if (args.Length >= 5)
        {
            // Original be.789 files in a disposable directory. Nothing is executed.
            string original = Path.GetFullPath(args[4]);
            var snapshot = new Dictionary<string,string?>();
            foreach (var path in new[] { "doorstop_config.ini", "winhttp.dll", ".doorstop_version", chain,
                        "BepInEx/core/dobby.dll", "dotnet/coreclr.dll" })
            {
                var dest = Under(target,path);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(Under(original,path),dest);
                snapshot.Add(path,Hash(dest));
            }
            Put(target,"BepInEx/plugins/Old/Preserved.dll","not executed");
            Put(target,"BepInEx/config/Old.cfg","old settings");
            Assert(installer.Inspect(target).CanMigrate,"official be.789 startup configuration recognized");
            if (args[1]=="-") installer.ApplyFiles(target,null,true,false);
            else installer.Apply(target,migrate:true);
            Assert(installer.Inspect(target).PreservedBepInEx &&
                Get(target,"doorstop_config.ini")!.Contains("RizToolbox.Loader.dll") &&
                Get(target,"BepInEx/plugins/Old/Preserved.dll")=="not executed" &&
                Get(target,"BepInEx/config/Old.cfg")=="old settings","one entry after migration, old files intact");
            installer.Uninstall(target);
            Assert(snapshot.All(p=>Hash(Under(target,p.Key))==p.Value) &&
                !File.Exists(Under(target,PlayerBundle.Loader)) && installer.Inspect(target).CanMigrate,
                "original be.789 files restored byte for byte");
        }
    }
    Console.WriteLine($"{checks} installation checks passed.");
}
finally
{
    if (directory.Parent?.FullName==Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
        directory.Name.StartsWith("riz-installer-tests-",StringComparison.Ordinal)) directory.Delete(true);
}
