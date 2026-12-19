using System.Runtime.Loader;
using RizToolbox.Community;

if (args.Length!=3) throw new ArgumentException("Pass pinned core, built plugins and a fresh output folder.");
var root=Directory.CreateDirectory(Path.Combine(args[2],"BepInEx")).FullName;
var core=Directory.CreateDirectory(Path.Combine(root,"core")).FullName;
var plugins=Directory.CreateDirectory(Path.Combine(root,"plugins")).FullName;
var checks=0;
void Expect(bool ok,string message)
{
    if (!ok) throw new Exception(message);
    checks++;
    Console.WriteLine("PASS " + message);
}
foreach (var name in new[]{"BepInEx.Core.dll","BepInEx.Unity.IL2CPP.dll","Il2CppInterop.Runtime.dll","Il2CppInterop.Common.dll","Mono.Cecil.dll","SemanticVersioning.dll"})
    File.Copy(Path.Combine(args[0],name),Path.Combine(core,name));
void Add(string name) => File.Copy(Path.Combine(args[1],name,name+".dll"),Path.Combine(plugins,name+".dll"));
CommunityReport Read() => CommunityCatalog.Inspect(root);
Expect(Read().Items.Length==0,"empty plugin folder");
Add("Dependency");
var dependency=Read().Items.Single();
Expect(dependency.Id=="fixture.riz.dependent" && dependency.Issues.Single().Contains("fixture.riz.config"),"missing provider");
Add("Config");
Add("Events");
var report=Read();
Expect(report.Recognized==3 && report.WithIssues==0,"three be.789 entries");
Expect(report.Items.Single(i=>i.Id=="fixture.riz.config").Version=="1.1.0","real configuration plugin version");
var host=Directory.CreateDirectory(Path.Combine(plugins,"RizToolbox")).FullName;
File.WriteAllText(Path.Combine(host,"ignore.dll"),"skip host");
File.Copy(Path.Combine(args[1],"Review","Review.dll"),Path.Combine(plugins,"Review.dll"));
var directory=Directory.CreateDirectory(Path.Combine(plugins,"subfolder")).FullName;
File.WriteAllText(Path.Combine(directory,"invalid.dll"),"bad file");
var mixed=Read();
Expect(mixed.Recognized==9 && mixed.Items.Length==10 && mixed.Items.Single(i=>i.Id==null).File=="subfolder/invalid.dll",
    "skip host, isolate invalid file, discover multiple entries");
string Issues(string id) => string.Join(",",mixed.Items.Single(i=>i.Id=="review."+id).Issues);
Expect(Issues("mismatch").Contains("版本不符"),"required version range");
Expect(Issues("conflict").Contains("冲突"),"explicit conflict");
Expect(Issues("optional").Length==0,"missing optional dependency");
Expect(mixed.RequiresInterop==6 && mixed.Items.Single(i=>i.Id=="review.optional").State=="需要类型绑定" &&
    mixed.Items.Single(i=>i.Id=="fixture.riz.config").GameReferences.Length==0,"game-type references flagged per assembly");
Expect(Issues("process").Contains("Rizline.exe"),"process mismatch");
Expect(Issues("cycle-a").Contains("循环") && Issues("cycle-b").Contains("循环"),"unresolvable dependencies");
File.Copy(Path.Combine(plugins,"Config.dll"),Path.Combine(directory,"Other.dll"));
var duplicate=Read();
Expect(duplicate.Items.Count(i=>i.Id=="fixture.riz.config" && i.Issues.Contains("重复的插件 ID"))==2 &&
    duplicate.Items.Single(i=>i.Id=="fixture.riz.dependent").Issues.Any(s=>s.Contains("重复")),"duplicate IDs and their consumers");
Expect(!AppDomain.CurrentDomain.GetAssemblies().Any(a=>a.GetName().Name is "Events" or "Review" or "Config" or "Dependency"),
    "plugin code never loaded");
Expect(!AssemblyLoadContext.Default.Assemblies.Any(a=>a.GetName().Name?.StartsWith("BepInEx")==true),
    "no game loader in application context");
Expect(!Directory.Exists(Path.Combine(root,"config")) && !Directory.Exists(Path.Combine(root,"cache")),
    "no BepInEx config or cache writes");
Expect(duplicate.Items.All(i => i.Sha256.Length == 64) && duplicate.Items[0].File == "Config.dll",
    "stable identities and hashes");
Expect(Read().Items.Select(i=>(i.File,i.Id,i.Sha256,i.State)).SequenceEqual(
    duplicate.Items.Select(i=>(i.File,i.Id,i.Sha256,i.State))), "repeatable inspection");
if (File.Exists(Path.Combine(args[2],"report.json"))) throw new IOException("Choose a new inspection output directory.");
File.WriteAllText(Path.Combine(args[2],"report.json"),System.Text.Json.JsonSerializer.Serialize(duplicate));
// Test a changed core in a separate directory. The intact fixture is reused by the single-file smoke test.
var altered=Directory.CreateDirectory(Path.Combine(args[2],"modified","BepInEx","core"));
File.WriteAllText(Path.Combine(altered.FullName,"BepInEx.Core.dll"),"wrong version");
try { _=CommunityCatalog.Inspect(altered.Parent!.FullName); throw new Exception("modified runtime accepted"); }
catch (InvalidDataException) { Expect(true,"changed core rejected before reader initialization"); }
Console.WriteLine($"PASS community catalog checks={checks}");
