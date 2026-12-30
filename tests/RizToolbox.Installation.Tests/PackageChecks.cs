using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using RizToolbox.Core;
using RizToolbox.Installation;
using RizToolbox.Sdk;
using static RizToolbox.Installation.Files;

internal static class PackageChecks
{
    private sealed class Client(string id) : IRizPlugin
    {
        public PluginManifest Manifest { get; } = new(id,new(1,0),new(1,8),
            RequiredCapabilities:new[] { PackageCapabilityIds.Catalog });
        public IPackageCatalogService Service = null!;
        public void Enable(IPluginContext context) => Service = new ModContext(context).Packages;
        public void Disable() { }
    }

    private sealed class TestLog : ILogger
    {
        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (exception != null) Console.Error.WriteLine(message + " " + exception.Message);
        }
    }

    public static void Run(string root, PlayerInstaller installer, string payload, Action<bool,string> check)
    {
        var log = new TestLog();
        using var main = new MainThreadDispatcher();
        var registry = new CapabilityRegistry(new("test","test","test","test"));
        using var host = new PluginHost(registry,main,new EventHub(log),log);
        string home = Under(root,Data.TrimEnd('/'));
        var catalog = new LocalPackageCatalog(home);
        registry.RegisterScoped<IPackageCatalogService>(PackageCapabilityIds.Catalog,catalog.ForPlugin);
        var editor = new Client("editor");
        var other = new Client("other");
        foreach (var mod in new[]{editor,other})
            check(host.Register(mod).Success && host.Enable(mod.Manifest.Id).Success,"public SDK package client " + mod.Manifest.Id);
        var sdk = editor.Service;
        static T Wait<T>(Task<OperationResult<T>> task)
        {
            var outcome = task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            if (!outcome.Success) throw new InvalidOperationException(outcome.Error!.Message);
            return outcome.Value!;
        }
        static bool Fails(Action step)
        {
            try { step(); return false; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return true; }
        }
        PackageCatalogSnapshot Query() => Wait(sdk.QueryAsync());
        string inbox = Path.Combine(home,"Inbox");
        string MakeZip(string name, string version, string id="test.external",
            string[]? required = null, string[]? optional = null, string? folder = null)
        {
            // Real Creator DLL and a single-source manifest like a third-party RizMod.
            string path = Path.Combine(folder ?? inbox,name);
            var data = JsonNode.Parse(File.ReadAllText(Path.Combine(payload,"plugin.json")))!.AsObject();
            data["id"]=id;
            data["version"]=version;
            if (required != null) data["requiredCapabilities"] = JsonSerializer.SerializeToNode(required);
            if (optional != null) data["optionalCapabilities"] = JsonSerializer.SerializeToNode(optional);
            using var zip = ZipFile.Open(path,ZipArchiveMode.Create);
            using (var output = zip.CreateEntry(id+"/plugin.json").Open()) JsonSerializer.Serialize(output,data);
            var entry = data["entryAssembly"]!.GetValue<string>();
            zip.CreateEntryFromFile(Path.Combine(payload,entry),id+"/"+entry);
            return path;
        }
        var outside = Path.GetDirectoryName(root)!;
        var external = MakeZip("external 1.2.zip","1.2.0",folder:outside);
        var initialActivation = Hash(Under(root,Activation));
        var firstInstall = installer.ReviewArchiveFiles(root,external);
        check(firstInstall.Previous == null && firstInstall.Archive.Sha256 == Hash(external) &&
            !Directory.Exists(Path.Combine(home,"mods","test.external")) && Hash(Under(root,Activation))==initialActivation,
            "an outside ZIP preview does not install code or change activation");
        check(!Directory.Exists(inbox) && Query() is { Archives.Count:0, ManagedMods.Count:0, Pending.Count:0 } && Directory.Exists(inbox),
            "catalog is lazy, first request creates the local inbox");
        check(sdk.QueryAsync(new CancellationToken(true)).Result.Error?.Code==ErrorCode.Cancelled, "catalog cancelled");
        check(sdk.RequestAsync(PackageChange.Import, new("../bad.zip",1,1)).Result.Error?.Code==ErrorCode.InvalidArgument &&
            sdk.RequestAsync(PackageChange.Update,null).Result.Error?.Code==ErrorCode.InvalidArgument, "invalid names and partial updates denied");
        var legacy = PlayerInstaller.PreviewImport(root,external);
        string original = MakeZip("original.zip","1.0.0");
        MakeZip("second.zip","1.1.0");
        var otherZip = MakeZip("other.zip","2.0.0","test.other");
        File.WriteAllText(Path.Combine(inbox,"empty.zip"),"");
        File.WriteAllText(Path.Combine(inbox,"ignore.txt"),"x");
        check(Query() is { Archives.Count:3, Skipped:1 }, "inbox isolates bad and unrelated files");
        var file = Query().Archives.Single(x=>x.Name=="original.zip");
        check(sdk.RequestAsync(PackageChange.Import,file with { Bytes=1 }).Result.Error?.Code==ErrorCode.TargetExpired,
            "stale menu row rejected");
        var pending = Wait(sdk.RequestAsync(PackageChange.Import,file));
        check(Fails(()=>installer.ReviewArchiveFiles(root,original)), "direct import cannot bypass a pending import of the same ZIP");
        check(pending.ArchiveSha256==Hash(original) && installer.Catalog(root).Pending.Single()==pending &&
            !Directory.Exists(Path.Combine(home,"mods","test.external")), "proposal contains ZIP digest without installing it");
        check(sdk.RequestAsync(PackageChange.Import,file).Result.Error?.Code==ErrorCode.Conflict &&
            other.Service.WithdrawAsync(pending).Result.Error?.Code==ErrorCode.InvalidArgument, "duplicate and foreign withdrawal rejected");
        check(Wait(sdk.WithdrawAsync(pending))==pending && !Query().Pending.Any() &&
            sdk.WithdrawAsync(pending).Result.Error?.Code==ErrorCode.TargetExpired, "withdrawal is exact and one-shot");
        pending = Wait(sdk.RequestAsync(PackageChange.Import,file));
        var review = installer.ReviewFiles(root,pending);
        var old = File.ReadAllBytes(original);
        var changed = old.ToArray();
        changed[^2] ^= 1;
        File.WriteAllBytes(original,changed);
        File.SetLastWriteTimeUtc(original,new DateTime(file.ModifiedUtcTicks,DateTimeKind.Utc));
        check(Fails(()=>installer.ApplyReview(root,review)) && Query().Pending.Count==1,"same-size ZIP changed after review");
        File.WriteAllBytes(original,old);
        File.SetLastWriteTimeUtc(original,new DateTime(file.ModifiedUtcTicks,DateTimeKind.Utc));
        var path = installer.ApplyReview(root,review);
        var before = Query().ManagedMods.Single();
        check(Fails(() => PlayerInstaller.EnsureDeveloperTarget(root, before.Id)),
            "Creator cannot invalidate an imported ZIP receipt");
        check(before.Id=="test.external" && before.Version==new Version(1,0,0) && !Query().Pending.Any() &&
            Fails(()=>installer.ApplyReview(root,review)), "review installs exactly once and records ownership");
        check(Fails(()=>installer.ApplyArchiveFiles(root,firstInstall)) && Fails(()=>PlayerInstaller.PreviewImport(root,external)) &&
            Fails(()=>installer.ImportFiles(root,legacy)) && Query().ManagedMods.Single()==before,
            "neither a first-install confirmation nor ordinary import may turn into an update");
        check(Fails(()=>installer.ReviewArchiveFiles(root,original)), "direct update rejects the installed version");
        PackageRequest Update(string name) => Wait(sdk.RequestAsync(PackageChange.Update,
            Query().Archives.Single(x=>x.Name==name),before));
        foreach (string name in new[]{"original.zip","other.zip"})
        {
            var bad = Update(name);
            check(Fails(()=>installer.ReviewFiles(root,bad)), "refuse same version and wrong mod " + name);
            Wait(sdk.WithdrawAsync(bad));
        }
        var activation = new PluginActivationStore(Under(root,Activation));
        check(activation.Save(activation.Inspect().Value!.Select(x=>x.Id==before.Id ?
            new PluginActivationIntent(before.Id,false,true) : x)).Success,"player disables mod before update");
        var fromFirstVersion = installer.ReviewArchiveFiles(root,external);
        var next = Update("second.zip");
        check(fromFirstVersion.Previous==before && Fails(()=>installer.ReviewArchiveFiles(root,external)) &&
            Fails(()=>installer.ApplyArchiveFiles(root,fromFirstVersion)) && Query().Pending.Single()==next,
            "a pending update for this ID blocks direct review and confirmation");
        var update = installer.ReviewFiles(root,next);
        var originalManifest = Hash(Path.Combine(path,"plugin.json"));
        string pendingFile = Path.Combine(home,"package-requests",next.Id.ToString("N")+".json");
        string pendingJson = File.ReadAllText(pendingFile);
        File.WriteAllText(pendingFile, pendingJson.Replace("second.zip","../bad.zip"));
        check(Fails(()=>installer.ApplyReview(root,update)) && !Query().Pending.Any() &&
            Query().Skipped==2, "invalid request path does not reach the installer");
        File.WriteAllText(pendingFile,pendingJson);
        var foreign = Path.Combine(path,"foreign.bin");
        File.WriteAllText(foreign,"keep");
        check(Fails(()=>installer.ApplyReview(root,update)) && File.ReadAllText(foreign)=="keep","foreign file blocks replacement");
        File.Delete(foreign);
        string consumer = Under(root,Data+"mods/dependent/plugin.json");
        Directory.CreateDirectory(Path.GetDirectoryName(consumer)!);
        File.WriteAllText(consumer,"""
          {"id":"dependent","version":"1.0.0","entryAssembly":"Consumer.dll","entryType":"Example.Mod","minSdk":"1.8.0",
           "dependencies":[{"id":"test.external","minVersion":"1.0.0","maxVersionExclusive":"1.1.0"}],"requiredCapabilities":[]}
          """);
        check(Fails(()=>installer.ApplyReview(root,update)), "declared reverse version dependency protected");
        File.Delete(consumer);
        check(Fails(()=>installer.ApplyReview(root,update,n=>{if(n==2)throw new IOException("interrupted");})) &&
            Query().ManagedMods.Single()==before && Query().Pending.Single()==next &&
            Hash(Path.Combine(path,"plugin.json"))==originalManifest,"interrupted update rolls back files, receipt and request");
        installer.ApplyReview(root,update);
        var after = Query().ManagedMods.Single();
        check(after.Version==new Version(1,1,0) && after.ReceiptSha256!=before.ReceiptSha256 &&
            activation.Inspect().Value!.Single(x=>x.Id==after.Id).ExplicitlyDisabled &&
            sdk.RequestAsync(PackageChange.Remove,null,before).Result.Error?.Code==ErrorCode.TargetExpired,
            "upgrade preserves explicit disable and invalidates old ownership");

        ManagedModPackage DirectUpgrade(ManagedModPackage installed)
        {
            // 1.2 is still newer than 1.1, but consent was for replacing 1.0.
            check(Fails(()=>installer.ApplyArchiveFiles(root,fromFirstVersion)) &&
                Fails(()=>installer.ReviewArchiveFiles(root,original)) && Query().ManagedMods.Single()==installed,
                "changed ownership invalidates a direct review and downgrades remain blocked");
            var otherInstall = installer.ReviewArchiveFiles(root,otherZip);
            installer.ApplyArchiveFiles(root,otherInstall);
            var otherMod = Query().ManagedMods.Single(x=>x.Id=="test.other");
            var unrelated = Wait(sdk.RequestAsync(PackageChange.Remove,null,otherMod));
            var manifest = Path.Combine(path,"plugin.json");
            var priorManifest = Hash(manifest);
            var intents = Hash(Under(root,Activation));
            bool Unchanged()
            {
                var snapshot = Query();
                return snapshot.ManagedMods.Contains(installed) && snapshot.Pending.Single()==unrelated &&
                    Hash(manifest)==priorManifest && Hash(Under(root,Activation))==intents;
            }
            var direct = installer.ReviewArchiveFiles(root,external);
            check(direct.Previous==installed && direct.Archive.Id==installed.Id && direct.Archive.ModVersion==new Version(1,2,0) &&
                direct.Archive.Sha256==Hash(external) && Unchanged(), "direct upgrade preview is read-only");

            var bytes = File.ReadAllBytes(external);
            using (var zip = ZipFile.Open(external,ZipArchiveMode.Update))
                zip.Entries[0].LastWriteTime = new DateTimeOffset(2000,1,1,0,0,0,TimeSpan.Zero);
            check(installer.ReviewArchiveFiles(root,external).Archive.Sha256!=direct.Archive.Sha256 &&
                Fails(()=>installer.ApplyArchiveFiles(root,direct)) && Unchanged(), "same ID and version cannot replace the approved ZIP");
            File.WriteAllBytes(external,bytes);
            var receipt = Path.Combine(home,"package-receipts",installed.Id+".json");
            var saved = File.ReadAllBytes(receipt);
            File.AppendAllText(receipt,"\n"); // The same valid ID and version with a different receipt digest.
            check(installer.ReviewArchiveFiles(root,external).Previous is { } changedOwner &&
                changedOwner.Version==installed.Version && changedOwner.ReceiptSha256!=installed.ReceiptSha256 &&
                Fails(()=>installer.ApplyArchiveFiles(root,direct)), "direct confirmation is bound to the exact previous receipt");
            File.WriteAllBytes(receipt,saved);
            File.WriteAllText(foreign,"keep");
            check(Fails(()=>installer.ApplyArchiveFiles(root,direct)) && File.ReadAllText(foreign)=="keep" && Unchanged(),
                "direct update rechecks installed files");
            File.Delete(foreign);
            bool interrupted = false;
            check(Fails(()=>installer.ApplyArchiveFiles(root,direct,n=>
                { if (n==2) { interrupted=true; throw new IOException("interrupted"); } })) && interrupted && Unchanged(),
                "interrupted direct update restores code, receipt and activation without consuming unrelated work");
            check(installer.ApplyArchiveFiles(root,direct)==path, "outside ZIP updates the existing directory");
            var upgraded = Query().ManagedMods.Single(x=>x.Id==installed.Id);
            check(upgraded.Version==new Version(1,2,0) && upgraded.ReceiptSha256!=installed.ReceiptSha256 &&
                Hash(manifest)!=priorManifest && Hash(Under(root,Activation))==intents &&
                activation.Inspect().Value!.Single(x=>x.Id==installed.Id) is { DesiredEnabled:false, ExplicitlyDisabled:true } &&
                Query().Pending.Single()==unrelated && Hash(external)==direct.Archive.Sha256,
                "direct upgrade preserves the manual stop, source ZIP and unrelated removal");
            installer.ApplyReview(root,installer.ReviewFiles(root,unrelated));
            return upgraded;
        }
        after = DirectUpgrade(after);
        var removal = Wait(sdk.RequestAsync(PackageChange.Remove,null,after));
        var remove = installer.ReviewFiles(root,removal);
        File.WriteAllText(consumer,"""
          {"id":"dependent","version":"1.0.0","entryAssembly":"Consumer.dll","entryType":"Example.Mod","minSdk":"1.8.0",
           "dependencies":[{"id":"test.external","minVersion":"1.0.0"}],"requiredCapabilities":[]}
          """);
        check(Fails(()=>installer.ApplyReview(root,remove)), "new dependent prevents a previously reviewed removal");
        File.Delete(consumer);
        string storage = Under(root,Data+"plugin-storage/storage/plugin-test.external/data/song.json");
        Directory.CreateDirectory(Path.GetDirectoryName(storage)!);
        File.WriteAllText(storage,"saved");
        check(Fails(()=>installer.ApplyReview(root,remove,n=>{if(n==3)throw new IOException("interrupted");})) &&
            Query().Pending.Single()==removal && Query().ManagedMods.Single()==after &&
            File.Exists(Path.Combine(path,"plugin.json")), "interrupted uninstall restores mod, receipt and request");
        installer.ApplyReview(root,remove);
        check(Query() is { ManagedMods.Count:0, Pending.Count:0 } && !Directory.Exists(path) &&
            !activation.Inspect().Value!.Any(x=>x.Id==after.Id) && File.ReadAllText(storage)=="saved" &&
            File.Exists(original),"remove retires only owned code, not storage or source ZIPs");
        var unknown = MakeZip("unknown.zip","1.0.0","test.unknown", ["riz.not-in-sdk"]);
        var reserved = MakeZip("reserved.zip","1.0.0","test.reserved", [CapabilityIds.Practice]);
        check(Fails(()=>PlayerInstaller.PreviewImport(root,unknown)) && Fails(()=>PlayerInstaller.InspectArchive(reserved)),
            "unknown framework requirements and reserved capabilities cannot be installed");
        var optional = MakeZip("optional.zip","1.0.0","test.optional", [GameCapabilityIds.Scenes],
            ["riz.not-in-sdk", CapabilityIds.Practice, DeveloperCapabilityIds.Inspect,
                GameplayCapabilityIds.Controls, AudioContentCapabilityIds.LocalCatalogSelection]);
        var preview = PlayerInstaller.PreviewImport(root,optional);
        check(new[] { "riz.not-in-sdk", CapabilityIds.Practice, "仅限开发模式", "成绩", "独立结算" }
            .All(text=>preview.CapabilityNotes.Any(line=>line.Contains(text))), "missing optionals and gameplay effects are explained");
        var dev = MakeZip("dev.zip","1.0.0","test.author",[DeveloperCapabilityIds.Inspect]);
        var request = Wait(sdk.RequestAsync(PackageChange.Import, Query().Archives.Single(x=>x.Name=="dev.zip")));
        check(Fails(()=>installer.ReviewFiles(root,request)) && Fails(()=>PlayerInstaller.PreviewImport(root,dev)),
            "Standard blocks Developer-only imports before approval");
        string config = Under(root, Data+"runtime.json");
        string initial = File.ReadAllText(config);
        File.WriteAllText(config,"{\"mode\":\"Developer\",\"enableProofPlugins\":true}");
        check(Fails(()=>PlayerInstaller.PreviewImport(root,dev)), "proof session has no Developer diagnostics");
        File.WriteAllText(config,"{\"mode\":\"Developer\"}");
        var approved = installer.ReviewFiles(root,request);
        check(approved.Archive!.CapabilityNotes.Any(x=>x.Contains(DeveloperCapabilityIds.Inspect)),
            "Developer preview includes the required host mode");
        File.WriteAllText(config,initial);
        check(Fails(()=>installer.ApplyReview(root,approved)) && Fails(()=>installer.ImportFiles(root,approved.Archive!)) &&
            !Directory.Exists(Under(root,Data+"mods/test.author")) && Query().Pending.Contains(request),
            "recheck mode on both import paths without writing code");
        Wait(sdk.WithdrawAsync(request));
        installer.ImportFiles(root,preview);
        check(Query().ManagedMods.Single().Id=="test.optional", "optional gaps do not block import");
        check(host.Disable("editor").Success && sdk.QueryAsync().Result.Error?.Code==ErrorCode.ScopeExpired,
            "catalog view expires with client");
    }
}
