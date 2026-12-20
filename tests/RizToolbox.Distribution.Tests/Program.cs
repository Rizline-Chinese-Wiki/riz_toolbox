using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text.Json;
using System.Xml.Linq;
using RizToolbox.Core;
using RizToolbox.Core.Services;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

if (args.Length != 3) { Console.Error.WriteLine("Usage: Distribution.Tests <sdk.nupkg> <generated-project-root> <mods-root>"); return 2; }
string package=Path.GetFullPath(args[0]), projects=Path.GetFullPath(args[1]), mods=Path.GetFullPath(args[2]);
var tests = new (string Name, Action Run)[] {
    ("SDK package contains one reference DLL and no runtime assets", PackageLayout),
    ("shipped SDK guide matches public runtime IDs and interfaces, including background play", ContractIndex),
    ("NuGet identity contract version and license match the host SDK", PackageMetadata),
    ("reference DLL is metadata-only and keeps SDK 1.x assembly identity", ReferenceIdentity),
    ("both generated plugins restore only compile assets from the SDK", RestoreAssets),
    ("template output copies no SDK or host binary", OutputOwnership),
    ("generated plugin binaries reference SDK and no implementation projects", PluginReferences),
    ("two generated packages load through formal loader with distinct contexts", PackageLoading),
    ("template plugins read the selected chart and receive the same host scene event", HostCallbacks),
    ("disabling one template removes only its subscriptions", HostDisable),
    ("capability withdrawal stops templates and restoration reactivates cleanly", CapabilityRecovery),
    ("independent package services preserve declared and future error fields through the host proxy", PackagedErrors),
    ("independent package service views reject worker and expired scopes without provider calls", PackagedScopeErrors),
    ("provider generations withdraw and recover with a single notification and no stale calls", PackagedProviderRecovery),
    ("both independent packages receive structured rejection for their private contracts", PackagedContractErrors),
    ("a packaged provider fault stops its owner and preserves the other package", PackagedFaultIsolation)
};
int failures=0;
foreach(var test in tests)try{test.Run();Console.WriteLine("PASS "+test.Name);}catch(Exception e){failures++;Console.Error.WriteLine("FAIL "+test.Name+": "+e);}
Console.WriteLine($"SDK distribution checks: {tests.Length-failures}/{tests.Length} passed.");
if(failures==0)
    File.WriteAllText(Path.Combine(projects,"checks.json"),JsonSerializer.Serialize(new { checksPassed=tests.Length }));
return failures==0?0:1;
void Check(bool value,string message){if(!value)throw new InvalidDataException(message);}
ZipArchive Open()=>ZipFile.OpenRead(package);
void PackageLayout()
{
    using var zip=Open();var names=zip.Entries.Select(e=>e.FullName).ToArray();
    Check(names.Contains("ref/net6.0/RizToolbox.Sdk.dll")&&names.Contains("ref/net6.0/RizToolbox.Sdk.xml")&&names.Contains("README.md"),"Reference assets or author readme missing.");
    Check(names.Count(x=>x.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))==1&&!names.Any(x=>x.StartsWith("lib/")||x.StartsWith("runtimes/")||x.StartsWith("build/")),"Runtime/host assets leaked into SDK reference package.");
}
void PackageMetadata()
{
    using var zip=Open();using var input=zip.GetEntry("RizToolbox.Sdk.nuspec")!.Open();var xml=XDocument.Load(input);var ns=xml.Root!.Name.Namespace;var metadata=xml.Root.Element(ns+"metadata")!;
    Check((string?)metadata.Element(ns+"id")=="RizToolbox.Sdk"&&(string?)metadata.Element(ns+"version")==SdkInfo.Version.ToString(),"NuGet contract version/identity differs from SDK.");
    Check((string?)metadata.Element(ns+"license")=="MIT"&&!metadata.Descendants(ns+"dependency").Any(),"License or dependency ownership is incorrect.");
    using var readme = new StreamReader(zip.GetEntry("README.md")!.Open());
    Check(readme.ReadToEnd().Contains($"Version=\"{SdkInfo.Version}\"", StringComparison.Ordinal),
        "The packed SDK instructions name a different contract version.");
}
void ContractIndex()
{
    var sdk = typeof(IRizPlugin).Assembly;
    using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(package)!, "sdk-contracts.json")));
    var root = doc.RootElement;
    Check(root.GetProperty("schemaVersion").GetInt32() == 2 &&
        root.GetProperty("sdkVersion").GetString() == SdkInfo.Version.ToString() &&
        root.GetProperty("assemblyIdentity").GetString() == sdk.GetName().FullName &&
        root.GetProperty("runtimeAvailabilityMustBeQueried").GetBoolean(), "Incorrect guide identity or runtime claim.");
    using var input = File.OpenRead(package);
    Check(root.GetProperty("packageSha256").GetString() == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input)).ToLowerInvariant(),
        "Guide was generated from another SDK package.");
    var exported = sdk.GetExportedTypes();
    var declared = exported.SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(f => f.IsLiteral && f.FieldType == typeof(string) && f.GetRawConstantValue() is string s && s.StartsWith("riz.", StringComparison.Ordinal))
        .ToDictionary(f => (string)f.GetRawConstantValue()!, f => f.DeclaringType!.FullName + "." + f.Name, StringComparer.Ordinal);
    var interfaces = exported.Where(t => t.IsInterface).ToDictionary(t => t.FullName!, StringComparer.Ordinal);
    var listed = root.GetProperty("publicInterfaces").EnumerateArray().Select(t => t.GetString()!).ToArray();
    Check(listed.Length == interfaces.Count && new HashSet<string>(listed).SetEquals(interfaces.Keys), "The guide omitted a public interface.");
    var rows = root.GetProperty("capabilities").EnumerateArray().ToDictionary(row => row.GetProperty("id").GetString()!, StringComparer.Ordinal);
    Check(rows.Count == declared.Count && rows[BackgroundPlayCapability.Id].GetProperty("service").GetString() == typeof(IBackgroundPlayService).FullName,
        "Incomplete capability list or missing background-play service.");
    Check(root.GetProperty("guideSha256").GetString() == SdkCapabilityGuide.Sha256 &&
        root.GetProperty("target").GetString() == SdkCapabilityGuide.Target && SdkCapabilityGuide.Target == "steam-27110683" &&
        SdkCapabilityGuide.Entries.Count == declared.Count && SdkCapabilityGuide.Find("riz.unknown") is null,
        "The embedded runtime guide is not the one used for the documentation.");
    Check(SdkCapabilityGuide.Find(CapabilityIds.Practice) is { Mode:CapabilityMode.Reserved, Access:CapabilityAccess.None } &&
        SdkCapabilityGuide.Find(DeveloperCapabilityIds.Inspect)?.Mode == CapabilityMode.Developer &&
        SdkCapabilityGuide.Find(GameplayCapabilityIds.Controls)?.Score == CapabilityScoreEffect.Conditional,
        "Wrong availability or score type.");
    foreach (var (id, symbol) in declared)
    {
        var row = rows[id];
        var entry = SdkCapabilityGuide.Find(id)!;
        var access = row.GetProperty("access").EnumerateArray().Aggregate(CapabilityAccess.None,
            (acc, item) => acc | Enum.Parse<CapabilityAccess>(item.GetString()!));
        Check(entry.Id == id && entry.Service == row.GetProperty("service").GetString() &&
            entry.Area == row.GetProperty("area").GetString() && entry.Limit == row.GetProperty("limit").GetString() &&
            entry.Usage == row.GetProperty("usage").GetString() && entry.Access == access &&
            entry.Mode.ToString() == row.GetProperty("mode").GetString() &&
            entry.Score.ToString() == row.GetProperty("score").GetString() &&
            entry.Source == row.GetProperty("source").GetString() && entry.Provider == row.GetProperty("provider").GetString() &&
            entry.Scenes == row.GetProperty("scenes").GetString() && entry.Recovery == row.GetProperty("recovery").GetString() &&
            row.GetProperty("verification").GetString()=="Declared", "Inconsistent static guide row for " + id);
        Check(row.GetProperty("declaration").GetString() == symbol &&
            new[] { "area", "usage", "limit" }.All(k => !string.IsNullOrWhiteSpace(row.GetProperty(k).GetString())), "Invalid guide row for " + id);
        var service = row.GetProperty("service").GetString();
        var members = row.GetProperty("members").EnumerateArray().Select(m => m.GetString()!).OrderBy(m => m, StringComparer.Ordinal);
        if (id == CapabilityIds.Practice) { Check(service is null && !members.Any(), "Practice has no provider."); continue; }
        var type = interfaces[service!];
        Check(entry.ContextMember == row.GetProperty("contextMember").GetString(), "Wrong context member for " + id);
        if (entry.ContextMember is { } member)
        {
            Check(row.GetProperty("modExample").GetString() == "ctx." + member, "Unusable example for " + id);
            var trace = new LookupTrace();
            object value = new ModContext(trace);
            Check(trace.Calls == 0, "Eager lookup in ModContext.");
            try
            {
                foreach (var part in member.Split('.'))
                    value = value.GetType().GetProperty(part)!.GetValue(value)!;
                if (value is ModSettings settings) settings.Describe();
            }
            catch (TargetInvocationException error) when (error.InnerException is LookupTrace.Lookup) { }
            catch (LookupTrace.Lookup) { }
            Check(trace.Calls == 1 && trace.Id == id && trace.Contract == type,
                $"ctx.{member} used {trace.Id} ({trace.Contract}) instead of {id} ({type}).");
        }
        else Check(row.GetProperty("modExample").GetString()!.StartsWith("ctx.Optional<",StringComparison.Ordinal),
            "Operation-specific service needs an explicit lookup.");
        var expected = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName || m.Name.StartsWith("get_", StringComparison.Ordinal))
            .Select(m => m.IsSpecialName ? m.Name[4..] : m.Name + "(" + string.Join(", ", m.GetParameters().Select(p => p.Name)) + ")")
            .OrderBy(m => m, StringComparer.Ordinal);
        Check(expected.SequenceEqual(members), "Guide member list differs for " + id);
    }
}

void ReferenceIdentity()
{
    using var zip=Open();using var input=zip.GetEntry("ref/net6.0/RizToolbox.Sdk.dll")!.Open();using var memory=new MemoryStream();input.CopyTo(memory);memory.Position=0;
    using var pe=new PEReader(memory);var reader=pe.GetMetadataReader();var assembly=reader.GetAssemblyDefinition();
    Check(reader.GetString(assembly.Name)=="RizToolbox.Sdk"&&assembly.Version==new Version(1,0,0,0),"Binary SDK identity changed.");
    bool reference=assembly.GetCustomAttributes().Any(handle=>{var attribute=reader.GetCustomAttribute(handle);if(attribute.Constructor.Kind!=HandleKind.MemberReference)return false;var member=reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor);if(member.Parent.Kind!=HandleKind.TypeReference)return false;var type=reader.GetTypeReference((TypeReferenceHandle)member.Parent);return reader.GetString(type.Name)=="ReferenceAssemblyAttribute"&&reader.GetString(type.Namespace)=="System.Runtime.CompilerServices";});
    Check(reference,"Packed DLL is executable implementation rather than a compiler reference.");
}
IEnumerable<(string Name,string Id)> Entries()=>new[]{("AuthorOne","author.one"),("AuthorTwo","author.two")};
void RestoreAssets()
{
    foreach(var entry in Entries())
    {
        using var document=JsonDocument.Parse(File.ReadAllText(Path.Combine(projects,entry.Name,"obj/project.assets.json")));
        var target=document.RootElement.GetProperty("targets").EnumerateObject().Single().Value.GetProperty($"RizToolbox.Sdk/{SdkInfo.Version}");
        Check(target.GetProperty("compile").TryGetProperty("ref/net6.0/RizToolbox.Sdk.dll",out _),"Consumer did not select compiler reference.");
        Check(!target.TryGetProperty("runtime",out var runtime)||!runtime.EnumerateObject().Any(),"Consumer restored SDK runtime assets.");
    }
}
void OutputOwnership()
{
    foreach(var entry in Entries())
    {
        var files=Directory.GetFiles(Path.Combine(projects,entry.Name,"bin/Release/net6.0"),"*.dll").Select(Path.GetFileName).ToArray();
        Check(files.SequenceEqual(new[]{entry.Name+".dll"}),"Template output includes a host or private runtime DLL.");
        Check(Directory.GetFiles(Path.Combine(mods,entry.Id),"*.dll").Select(Path.GetFileName).SequenceEqual(new[]{entry.Name+".dll"}),"Packaged template contains SDK/host copies.");
    }
}
void PluginReferences()
{
    foreach(var entry in Entries())
    {
        using var pe=new PEReader(File.OpenRead(Path.Combine(mods,entry.Id,entry.Name+".dll")));var reader=pe.GetMetadataReader();
        var references=reader.AssemblyReferences.Select(reader.GetAssemblyReference).ToArray();
        Check(references.Any(r=>reader.GetString(r.Name)=="RizToolbox.Sdk"&&r.Version==new Version(1,0,0,0)),"Template did not compile against stable SDK identity.");
        Check(!references.Any(r=>reader.GetString(r.Name).StartsWith("RizToolbox.")&&reader.GetString(r.Name)!="RizToolbox.Sdk"),"Template references an implementation project.");
    }
}
void PackageLoading()
{
    using var packages=PluginPackageLoader.LoadDirectory(mods,new RecordingLog());Check(packages.Diagnostics.Count==0&&packages.Plugins.Count==2,"Formal loader rejected generated template: "+string.Join(";",packages.Diagnostics.Select(x=>x.Message)));
    Check(packages.Plugins.Select(x=>x.Manifest.Id).OrderBy(x=>x).SequenceEqual(Entries().Select(x=>x.Id)),"Template ID substitution differs from manifest.");
    var contexts=packages.Plugins.Select(p=>AssemblyLoadContext.GetLoadContext(p.GetType().Assembly)).ToArray();
    Check(contexts[0]!=contexts[1]&&contexts.All(x=>x!=AssemblyLoadContext.Default),"Generated packages share a load context.");
    Check(packages.Plugins.All(x=>typeof(IRizPlugin).IsAssignableFrom(x.GetType())),"Host and template SDK identities differ.");
    Check(packages.Plugins.All(x => x.Manifest.MinSdk == SdkInfo.Version && x.Manifest.MaxSdkExclusive == new Version(2, 0, 0)),
        "Generated manifests do not declare the current SDK compatibility range.");
}
void HostCallbacks()
{
    using var f = new HostFixture(mods);
    f.Capabilities.Register<IOfficialChartSelectionService>(UiInputCapabilityIds.OfficialChartSelection, new OfficialChart());
    f.Start();
    Check(f.Log.Messages.Count(x => x.EndsWith(": selected official chart fixture.chart with Play focus unknown", StringComparison.Ordinal)) == 2,
        "Both independently compiled packages did not read the selected chart through the SDK.");
    f.Events.Publish(new GameSceneChanged("menu", "Level"));
    Check(f.Log.Messages.Count(x => x.Contains("scene menu -> Level")) == 2, "Both templates did not receive the scene event exactly once.");
}
void HostDisable(){using var f=new HostFixture(mods);f.Start();Check(f.Host.Disable("author.one").Success,"Disable failed.");f.Events.Publish(new GameSceneChanged("before","after"));Check(f.Log.Messages.Count(x=>x.Contains("author.one: scene before -> after"))==0&&f.Log.Messages.Count(x=>x.Contains("author.two: scene before -> after"))==1,"Disabled template retained a callback or removed its neighbor.");}
void CapabilityRecovery()
{
    using var f=new HostFixture(mods);f.Start();f.Capabilities.SetUnavailable(GameCapabilityIds.Scenes,"fixture withdrawal");
    Check(f.Host.Statuses.All(x=>x.State!=PluginState.Enabled),"Dependent templates stayed enabled after provider withdrawal.");
    f.Capabilities.Register<IGameStateService>(GameCapabilityIds.Scenes,new Scenes());
    Check(f.Host.Statuses.All(x=>x.State==PluginState.Enabled),"Requested templates did not recover with provider.");f.Events.Publish(new GameSceneChanged("old","new"));
    Check(f.Log.Messages.Count(x=>x.Contains("scene old -> new"))==2,"Recovery duplicated or lost subscriptions.");
}
void PackagedErrors()
{
    using var f=new HostFixture(mods);f.Start();
    foreach(var entry in Entries())
    {
        var peer=entry.Id=="author.one"?"author.two":"author.one";
        var services=f.PluginServices(entry.Id);var id=peer+".errors";
        var missing=services.Lookup<IPluginDataService>(new("absent.service",new(1,0)));
        Check(!missing.Available&&missing.Error is {Code:ErrorCode.ServiceUnavailable,CapabilityId:InterPluginCapabilityIds.Services,TargetId:"absent.service",Retryable:true},"Missing provider lost structured context.");
        var incompatible=services.Lookup<IPluginDataService>(new(id,new(2,0)));
        Check(!incompatible.Available&&incompatible.Error?.Code==ErrorCode.ServiceUnavailable&&incompatible.Error.TargetId==id&&!incompatible.Error.Retryable,"An incompatible provider was accepted or misclassified.");
        var lookup=services.Lookup<IPluginDataService>(new(id,new(1,0),new(2,0)));
        Check(lookup.Available&&lookup.Service is not null,"Independent shared service unavailable: "+lookup.Error?.Message);
        var known=lookup.Service!.Invoke(new("known"));
        Check(!known.Success&&known.Value is null&&known.Error==new OperationError(ErrorCode.Conflict,"TargetMissing: a translated explanation","test.structured","note/7",true),"The proxy flattened a declared error or classified its text.");
        var future=lookup.Service.Invoke(new("future"));
        Check(!future.Success&&future.Value is null&&future.Error==new OperationError((ErrorCode)987654,"A future failure","test.future","track/9",true)&&future.Error.KnownCode==ErrorCode.Unknown,"A future error became success or lost its numeric code.");
        Check(f.ProviderCalls(peer)==2,"A lookup unexpectedly entered the provider.");
    }
    Check(f.Host.Statuses.All(x=>x.State==PluginState.Enabled),"A declared operation failure faulted a package.");
    f.Events.Publish(new GameSceneChanged("errors","still-live"));
    Check(f.Log.Messages.Count(x=>x.Contains("scene errors -> still-live"))==2,"Returning failures damaged independent callbacks.");
}
void PackagedScopeErrors()
{
    using var f=new HostFixture(mods);f.Start();var services=f.PluginServices("author.one");
    var query=new ServiceQuery("author.two.errors",new(1,0));
    var rejected=Task.Run(()=>services.Lookup<IPluginDataService>(query)).GetAwaiter().GetResult();
    Check(!rejected.Available&&rejected.Service is null&&rejected.Error is {Code:ErrorCode.WrongThread,CapabilityId:InterPluginCapabilityIds.Services,TargetId:"author.two.errors"},"Worker service lookup threw or omitted its structured context.");
    Check(f.ProviderCalls("author.two")==0,"Worker lookup entered an independent provider.");
    Check(f.Host.Disable("author.one").Success,"Independent consumer did not stop.");
    var stale=services.Lookup<IPluginDataService>(query);
    Check(!stale.Available&&stale.Service is null&&stale.Error is {Code:ErrorCode.ScopeExpired,CapabilityId:InterPluginCapabilityIds.Services,TargetId:"author.two.errors"},"Expired service view threw or survived its scope.");
    Check(f.ProviderCalls("author.two")==0&&f.Host.Statuses.Single(x=>x.Id=="author.two").State==PluginState.Enabled,"Rejecting a stale consumer damaged the provider.");
    Check(f.Host.Enable("author.one").Success,"Consumer reactivation failed.");
    Check(f.PluginServices("author.one").Lookup<IPluginDataService>(query).Service!.Invoke(new("fresh")).Success,"Fresh service view did not recover.");
    Check(services.Lookup<IPluginDataService>(query).Error?.Code==ErrorCode.ScopeExpired&&f.ProviderCalls("author.two")==1,"Reactivation revived the old scope.");
}
void PackagedProviderRecovery()
{
    using var f = new HostFixture(mods);
    f.Start();
    var consumer = f.PluginServices("author.one");
    var query = new ServiceQuery("author.two.errors", new(1, 0), new(2, 0));
    var observed = new List<ServiceAvailability>();
    using var watch = consumer.Watch(query, observed.Add);
    var previous = consumer.Lookup<IPluginDataService>(query);
    Check(observed.Count == 1 && observed[0].Available && previous.Available &&
        observed[0].Service == previous.Descriptor, "Missing initial service observation.");
    for (int round = 1; round <= 20; round++)
    {
        Check(f.Host.Disable("author.two").Success, "Provider did not disable.");
        Check(observed.Count == round * 2 && !observed[^1].Available &&
            observed[^1].Error is { Code: ErrorCode.ServiceUnavailable, Retryable: true } &&
            !consumer.Lookup<IPluginDataService>(query).Available, "Missing or repeated provider withdrawal.");
        Check(f.Host.Enable("author.two").Success, "Provider did not re-enable.");
        var current = consumer.Lookup<IPluginDataService>(query);
        Check(observed.Count == round * 2 + 1 && observed[^1].Available &&
            current.Available && current.Descriptor!.Generation > previous.Descriptor!.Generation &&
            current.Descriptor == observed[^1].Service, "Consumer missed the new provider generation.");
        var calls = f.ProviderCalls("author.two");
        bool rejected = false;
        try { previous.Service!.Invoke(new("stale")); }
        catch (InvalidOperationException error) when (error.Message.Contains("ServiceUnavailable", StringComparison.Ordinal))
        { rejected = true; }
        Check(rejected && f.ProviderCalls("author.two") == calls, "A retired proxy reached a provider.");
        Check(current.Service!.Invoke(new("fresh")).Success && f.ProviderCalls("author.two") == calls + 1,
            "A recovered call was lost or duplicated.");
        previous = current;
    }
    Check(f.Host.Disable("author.one").Success && f.Host.Disable("author.two").Success &&
        f.Host.Enable("author.two").Success && observed.Count == 41, "Retired watcher received a callback.");
}

void PackagedContractErrors()
{
    using var f=new HostFixture(mods);f.Start();
    foreach(var entry in Entries())
    {
        var error=f.ProbeValue<OperationError>(entry.Id,"PrivateContractFailure");
        Check(error.Code==ErrorCode.ContractIdentityMismatch&&error.CapabilityId==InterPluginCapabilityIds.Services&&error.TargetId==entry.Id+".private"&&!error.Retryable,"A private package interface lost its exact identity rejection.");
        Check(!f.PluginServices(entry.Id).Lookup<IPluginDataService>(new(entry.Id+".private",new(1,0))).Available,"A rejected private provider was registered.");
    }
    Check(f.Host.Statuses.All(x=>x.State==PluginState.Enabled),"A rejected contract faulted its package.");
}
void PackagedFaultIsolation()
{
    using var f=new HostFixture(mods);f.Start();var consumer=f.PluginServices("author.two");
    var bad=consumer.Lookup<IPluginDataService>(new("author.one.errors",new(1,0))).Service!;
    Exception? fault=null;try{bad.Invoke(new("fault"));}catch(Exception error){fault=error;}
    Check(fault is not null&&f.ProviderCalls("author.one")==1,"A real provider fault was suppressed or retried.");
    Check(f.Host.Statuses.Single(x=>x.Id=="author.one").State==PluginState.Faulted&&f.Host.Statuses.Single(x=>x.Id=="author.two").State==PluginState.Enabled,"A provider fault was attributed to the wrong package.");
    var withdrawn=consumer.Lookup<IPluginDataService>(new("author.one.errors",new(1,0)));
    Check(!withdrawn.Available&&withdrawn.Error is {Code:ErrorCode.ServiceUnavailable,TargetId:"author.one.errors",Retryable:true},"Faulted provider retained its published service.");
    Check(consumer.Lookup<IPluginDataService>(new("author.two.errors",new(1,0))).Service!.Invoke(new("alive")).Success,"An unrelated provider stopped after the fault.");
    f.Events.Publish(new GameSceneChanged("fault","isolated"));
    Check(f.Log.Messages.Count(x=>x.Contains("author.one: scene fault -> isolated"))==0&&f.Log.Messages.Count(x=>x.Contains("author.two: scene fault -> isolated"))==1,"Fault cleanup removed the wrong package callbacks.");
}
sealed class OfficialChart : IOfficialChartSelectionService
{
    public Result<OfficialChartSelectionSnapshot> ReadCurrent()
        => Result<OfficialChartSelectionSnapshot>.Ok(new("fixture.chart", 1, 2, 3, PlayButton: null));
}
sealed class Scenes:IGameStateService {public OperationResult<GameStateSnapshot> GetSnapshot()=>OperationResult<GameStateSnapshot>.Ok(new("MainMenu",null,null,false));}
sealed class RecordingLog:ILogger {public List<string> Messages{get;}=new();public void Log(LogLevel level,string message,Exception? exception=null)=>Messages.Add(message);}
sealed class HostFixture:IDisposable
{
    public RecordingLog Log{get;}=new();public MainThreadDispatcher Main{get;}=new();public EventHub Events{get;}public CapabilityRegistry Capabilities{get;}=new(new("test","test","test","test"));public PluginHost Host{get;}public InterPluginServiceRegistry Services{get;}private readonly PluginLoadResult _packages;
    public HostFixture(string mods){Events=new(Log);Capabilities.Register<IGameStateService>(GameCapabilityIds.Scenes,new Scenes());Services=new(Main,Log);Capabilities.RegisterScoped<IPluginServices>(InterPluginCapabilityIds.Services,context=>Services.ForPlugin(context));Host=new(Capabilities,Main,Events,Log);Services.ProviderFaulted+=(id,error)=>Host.ReportPluginFault(id,error);_packages=PluginPackageLoader.LoadDirectory(mods,Log);if(_packages.Diagnostics.Count!=0)throw new InvalidDataException("Template package load failed.");foreach(var p in _packages.Plugins)if(!Host.Register(p).Success)throw new InvalidDataException("Template registration failed.");}
    public T ProbeValue<T>(string id,string property){var plugin=_packages.Plugins.Single(x=>x.Manifest.Id==id);var probe=plugin.GetType().Assembly.GetType(plugin.GetType().Namespace+".DistributionProbe",throwOnError:true)!;return (T)probe.GetProperty(property,BindingFlags.Public|BindingFlags.Static)!.GetValue(null)!;}
    public IPluginServices PluginServices(string id)=>ProbeValue<IPluginServices>(id,"Services");
    public int ProviderCalls(string id)=>ProbeValue<int>(id,"ProviderCalls");
    public void Start(){foreach(var p in _packages.Plugins)if(!Host.Enable(p.Manifest.Id).Success)throw new InvalidDataException("Template activation failed.");}
    public void Dispose(){Host.Dispose();Services.Dispose();_packages.Dispose();Main.Dispose();}
}

// Stop at the first provider boundary. No game objects or mocks of the target
// service are needed to check the exact ID and generic service type.
sealed class LookupTrace : IPluginContext
{
    public sealed class Lookup : Exception { }
    public int Calls;
    public Type? Contract;
    public string? Id;
    public string PluginId => "test.lookup";
    public ILogger Log => throw new NotSupportedException();
    public IMainThreadDispatcher MainThread => throw new NotSupportedException();
    public IEventBus Events => throw new NotSupportedException();
    public GameBuildDescriptor GameBuild => throw new NotSupportedException();
    public CapabilityDescriptor GetCapability(string id) => throw new NotSupportedException();
    public T Own<T>(T resource) where T : IDisposable => throw new NotSupportedException();
    public ServiceLookup<T> GetService<T>(string id) where T : class
    {
        ++Calls;
        Id = id;
        Contract = typeof(T);
        throw new Lookup();
    }
}
