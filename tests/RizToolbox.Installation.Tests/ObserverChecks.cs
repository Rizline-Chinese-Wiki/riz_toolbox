using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using RizToolbox.Core;
using RizToolbox.Hosting;
using RizToolbox.Installation;
using RizToolbox.Sdk;
using static RizToolbox.Installation.Files;
using Layout = RizToolbox.Loader.Be789Files;

internal static class ObserverChecks
{
    internal static void Upgrade(string root, PlayerInstaller previous, PlayerInstaller current, string vendor,
        string panel, Action<bool,string> check)
    {
        string At(string name) => Under(root, name);
        previous.ApplyFiles(root, null, false, false);
        PlayerInstaller.SetDeveloperPanel(root, panel);
        PlayerInstaller.SetBe789Observers(root, true, vendor);
        var saved = PlayerInstaller.InspectBuild(root);
        var original = Hash(At(Layout.Receipt));
        var config = At(Layout.DirectoryName + "config/retained.cfg");
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllText(config, "original settings");
        bool interrupted = false;
        try
        {
            current.ApplyFiles(root, null, false, false, n =>
            {
                if (n == 2) throw new IOException("interrupt observer upgrade");
            });
        }
        catch (IOException ex) when (ex.Message == "interrupt observer upgrade") { interrupted = true; }
        check(interrupted && Hash(At(Layout.Receipt)) == original && PlayerInstaller.InspectBuild(root).ObserversInstalled,
            "interrupted upgrade restores the previous Loader and its observers");
        current.ApplyFiles(root, null, false, false);
        var installed = PlayerInstaller.InspectBuild(root);
        check(saved.Runtime[PlayerBundle.Loader] != installed.Runtime[PlayerBundle.Loader] &&
            !installed.ObserversInstalled && Layout.Paths.All(path => !File.Exists(At(path))) &&
            File.Exists(At(DeveloperReceipt)) && File.ReadAllText(config) == "original settings",
            "changed Loader retires only the old observers and keeps the Developer panel and config");
        PlayerInstaller.SetBe789Observers(root, true, vendor);
        check(original != Hash(At(Layout.Receipt)) && PlayerInstaller.InspectBuild(root).ObserversInstalled,
            "fresh observer receipt matches the upgraded Loader without manual edits");
        PlayerInstaller.SetDeveloperPanel(root, null);
    }

    internal static void Run(string root, PlayerInstaller installer, string source, string panel, string sdk,
        Action<bool,string> check)
    {
        string At(string path) => Under(root, path);
        const string config = Layout.DirectoryName + "config/riz.observer.settings.cfg";
        var marker = At(Layout.Receipt);
        var sample = At(Layout.DirectoryName + Layout.Plugins + Layout.Samples[0]);
        var foreign = At("BepInEx/plugins/Community/Unrelated.dll");
        void Set(bool on, int interrupt = 0) => PlayerInstaller.SetBe789Observers(root, on, source,
            n => { if (n == interrupt) throw new IOException("test interruption"); });
        static bool Blocked(Action command)
        {
            try { command(); return false; }
            catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException) { return true; }
        }
        void Child(string scenario)
        {
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var arg in new[] { Assembly.GetExecutingAssembly().Location, "--observer-child", root, sdk, scenario })
                start.ArgumentList.Add(arg);
            using var child = Process.Start(start)!;
            var output = child.StandardOutput.ReadToEndAsync();
            var error = child.StandardError.ReadToEndAsync();
            if (!child.WaitForExit(60000))
            {
                child.Kill();
                child.WaitForExit();
                throw new TimeoutException("Observer host timeout.");
            }
            if (child.ExitCode != 0) Console.WriteLine(output.Result + error.Result);
            else Console.WriteLine(output.Result.Split('\n',StringSplitOptions.RemoveEmptyEntries).Last());
            check(child.ExitCode == 0, "isolated observer process " + scenario + " exit=" + child.ExitCode);
        }

        File.WriteAllText(At("ObserverHost.exe"),"inert path for BepInEx.Paths");
        Directory.CreateDirectory(Path.GetDirectoryName(foreign)!);
        File.WriteAllText(foreign,"unrelated, never load");
        check(Blocked(() => Set(true)) && !File.Exists(marker), "requires a Developer installation");
        PlayerInstaller.SetDeveloperPanel(root,panel);
        var startup = Hash(At("doorstop_config.ini"));
        Child("off");
        check(Blocked(() => PlayerInstaller.SetBe789Observers(root,true,Path.Combine(root,"BepInEx"))) &&
              !File.Exists(marker), "no vendor download or unverified fallback");
        foreach (var stop in new[] { 1, Layout.Paths.Count(), Layout.Paths.Count() + 1 })
            check(Blocked(() => Set(true,stop)) && !File.Exists(marker) && Layout.Paths.All(p => !File.Exists(At(p))),
                "interrupted observer deployment rolled back at " + stop);
        Set(true);
        Set(true);
        check(Layout.Paths.All(p => File.Exists(At(p))) && startup == Hash(At("doorstop_config.ini")),
            "one startup path after repeated opt-in");
        var record = Read<Layout.Marker>(marker);
        check(!Directory.EnumerateFiles(At("BepInEx/plugins/RizToolbox"),"BepInEx.*.dll").Any() &&
            record.Files.Count==Layout.RuntimeFiles.Count+3 && !File.Exists(At("BepInEx/core/BepInEx.Core.dll")),
            "Player host and regular BepInEx locations stay separate");
        var before = File.ReadAllBytes(sample);
        var original = File.ReadAllBytes(marker);
        File.AppendAllText(sample,"different");
        record.Files[Layout.DirectoryName + Layout.Plugins + Layout.Samples[0]] = Hash(sample)!;
        Save(marker,record);
        Child("tampered");
        check(Blocked(() => Set(false)) && Hash(sample) == record.Files[Layout.DirectoryName + Layout.Plugins + Layout.Samples[0]],
            "even a modified receipt cannot retire a foreign binary");
        File.WriteAllBytes(sample,before);
        File.WriteAllBytes(marker,original);
        var extra = At(Layout.DirectoryName + Layout.Plugins + "extra.dll");
        File.WriteAllText(extra,"not a plugin");
        Child("extra");
        File.Delete(extra);
        var core = At(Layout.DirectoryName + "core/BepInEx.Core.dll");
        var saved = File.ReadAllBytes(core);
        File.AppendAllText(core,"different");
        var changed = Read<Layout.Marker>(marker);
        changed.Files[Layout.DirectoryName + "core/BepInEx.Core.dll"] = Hash(core)!;
        Save(marker,changed);
        Child("vendor");
        File.WriteAllBytes(core,saved);
        File.WriteAllBytes(marker,original);
        Save(marker,changed with { Runtime=Guid.NewGuid(), Files=Read<Layout.Marker>(marker).Files });
        var stale = Hash(marker);
        check(Blocked(() => PlayerInstaller.InspectBuild(root)) && stale == Hash(marker),
            "read-only build check reports the wrong Loader without rewriting its receipt");
        Child("different-runtime");
        File.WriteAllBytes(marker,original);
        Child("default");
        check(!File.Exists(At(Layout.DirectoryName+"cache/chainloader_typeloader.dat")),
            "observer discovery does not depend on a writable plugin cache");
        var cfg = At(config);
        check(File.Exists(cfg),"be.789 wrote its own observer configuration");
        File.WriteAllText(cfg,"[Report]\nShowScore = true\n");
        Child("configured");
        var written = Hash(cfg);
        check(Blocked(() => Set(false,2)) && File.Exists(marker) && Layout.Paths.All(p=>File.Exists(At(p))),
            "interrupted removal restores receipt and files");
        Set(false);
        Set(false);
        check(!File.Exists(marker) && Layout.Paths.All(p => !File.Exists(At(p))) && written == Hash(cfg) &&
            File.ReadAllText(foreign) == "unrelated, never load","off preserves config and external plugins");
        Set(true);
        PlayerInstaller.SetDeveloperPanel(root,null);
        check(!File.Exists(marker) && !File.Exists(sample) && startup == Hash(At("doorstop_config.ini")),
            "panel removal also retires observers");
        PlayerInstaller.SetDeveloperPanel(root,panel);
        Set(true);
        installer.Uninstall(root);
        check(!File.Exists(marker) && Layout.Paths.All(p=>!File.Exists(At(p))) && written == Hash(cfg) && File.Exists(foreign),
            "Player removal retires observers only");
    }

    internal static void RunChild(string root, string sdk, string scenario)
    {
        string At(string path) => Under(root,path);
        bool loaded = scenario is "default" or "configured";
        var log = new Capture();
        var events = new EventHub(log);
        using var dispatcher = new MainThreadDispatcher();
        var caps = new CapabilityRegistry(new("test","2022.3.62f2","win-x64","fixture",false),log);
        using var packages = PluginPackageLoader.LoadDirectory(Path.GetFullPath(sdk),log);
        using var host = new PluginHost(caps,dispatcher,events,log,Path.Combine(root,"data"));
        var plugin = packages.Packages.Single().Plugin;
        Require(host.Register(plugin).Success && host.Enable("fixture.riz.sdk").Success,"SDK activation");
        var loader = AssemblyLoadContext.Default.LoadFromAssemblyPath(At(PlayerBundle.Loader));
        Require(!loader.GetReferencedAssemblies().Any(a => a.Name?.Contains("BepInEx")==true),
            "Loader has a hard BepInEx reference");
        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        var entry = loader.GetType("RizToolbox.Loader.Be789Observers",true)!.GetMethod("Start",flags)!;
        var parse = loader.GetType("RizToolbox.Loader.RuntimeConfiguration",true)!.GetMethod("Parse",flags)!;
        IDisposable? Open(string json, out string? status)
        {
            object?[] arguments = [At("ObserverHost.exe"),parse.Invoke(null,[json,null]),events,dispatcher,log,null];
            var result = (IDisposable?)entry.Invoke(null,arguments);
            status = arguments[5] as string;
            return result;
        }
        static bool HasBep() => AssemblyLoadContext.Default.Assemblies.Any(a=>a.GetName().Name=="BepInEx.Core");
        foreach (string disabled in new[]{"{}", "bad", """{"mode":"Developer","enableProofPlugins":true}"""})
            Require(Open(disabled,out var hidden)==null && hidden==null && !HasBep(),"inactive mode touched be.789");
        var mode = File.ReadAllText(At(Data+"runtime.json"));
        using var session = Open(mode,out var message);
        Require(loaded == (session != null) && loaded == HasBep() && (message==null)==(scenario=="off"),
            "unexpected host result " + scenario + " " + message + " " + string.Join(" | ",log.Lines));
        if (loaded)
        {
            Require(Open(mode,out _)==null,"duplicate startup was accepted");
            var active = AssemblyLoadContext.Default.Assemblies.ToArray();
            var pluginDirectory = Path.TrimEndingDirectorySeparator(At(Layout.DirectoryName+Layout.Plugins.TrimEnd('/')));
            Require(active.Count(a=>a.GetName().Name!.StartsWith("RizToolbox.Be789.",StringComparison.Ordinal))==3 &&
                active.Where(a=>a.GetName().Name!.StartsWith("RizToolbox.Be789.",StringComparison.Ordinal))
                    .All(a=>Path.GetDirectoryName(a.Location)==pluginDirectory), "observer resolution escaped checked folder");
        }
        var expected = scenario == "configured" ? " score=921456" : "";
        for (int i=0;i<20;i++)
        {
            events.Publish(new GameSceneChanged("LevelList","Level"){SceneGeneration=i});
            events.Publish(new RunStarted("run-"+i,"test"));
            events.Publish(new RunFinished("run-"+i,"test",921456,1,12,0,0,0,false,false){AssociatedWithObservedStart=true});
        }
        events.Publish(new RunFinished(null,null,789,1,1,0,0,0,false,false));
        Require((int)plugin.GetType().GetProperty("Count")!.GetValue(plugin)! == 40,"SDK callback count");
        if (loaded)
        {
            Require(log.Lines.Count(x=>x.StartsWith("[be.789] Started "))==20 &&
                log.Lines.Count(x=>x.StartsWith("[be.789] Scene "))==20 &&
                log.Lines.Count(x=>x.StartsWith("[be.789] Finished "))==20 &&
                log.Lines.Contains("[be.789] Finished run-19"+expected) &&
                log.Lines.Contains("[be.789] Result without an observed start.") &&
                log.Lines.All(x=>!x.Contains("score=789")),"observer reports "+string.Join(" | ",log.Lines.Take(7)));
        }
        else Require(!log.Lines.Any(x=>x.StartsWith("[be.789] Started ")),"unapproved observer");
        session?.Dispose();
        var count = log.Lines.Count;
        events.Publish(new RunStarted("after",null));
        Require(log.Lines.Count==count && (int)plugin.GetType().GetProperty("Count")!.GetValue(plugin)! == 41,
            "observer cleanup left a handler or disabled SDK");
        Console.WriteLine($"PASS {scenario} observers={loaded} SDK=41 runs=20 gameExecuted=false");
    }

    private sealed class Capture : ILogger
    {
        internal readonly List<string> Lines=new();
        public void Log(LogLevel level,string message,Exception? exception=null)
        {
            Lines.Add(message);
            if (exception != null && level>=LogLevel.Warning) Console.WriteLine(exception);
        }
    }
}
