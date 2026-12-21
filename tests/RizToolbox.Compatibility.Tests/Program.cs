using BepInEx.Unity.IL2CPP;
using RizToolbox.Compatibility.BepInEx;
using RizToolbox.Core;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

if (args.Length != 2 || args[1] is not ("shared" or "missing" or "wrong-root"))
    throw new ArgumentException("Pass a fresh test root and shared, missing or wrong-root.");
var root = Path.GetFullPath(args[0]);
var bep = Path.Combine(root, "BepInEx");
var approved = Path.Combine(bep, "plugins", "Community");
var checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
    checks++;
}
var log = new TestLog();
var events = new EventHub(log);
using var dispatcher = new MainThreadDispatcher();
var caps = new CapabilityRegistry(new("test", "2022.3.62f2", "win-x64", "fixture", false), log);
using var packages = PluginPackageLoader.LoadDirectory(Path.Combine(root, "mods"), log);
Check(packages.Packages.Count == 1 && packages.Diagnostics.Count == 0, "independent SDK package");
using var host = new PluginHost(caps, dispatcher, events, log, Path.Combine(root, "data"));
var sdk = packages.Packages.Single().Plugin;
Check(host.Register(sdk).Success && host.Enable("fixture.riz.sdk").Success, "SDK host activation");
string exe = Path.Combine(root, "TestHost.exe");
BepInExSession Open(string dir) => BepInExSession.LoadApproved(exe, bep, dir, events, dispatcher, log);
if (args[1] == "wrong-root")
{
    try { using var invalid = Open(Path.Combine(root, "mods")); throw new Exception("must refuse"); }
    catch (InvalidDataException) { Check(string.IsNullOrEmpty(BepInEx.Paths.BepInExRootPath), "invalid root refused before activation"); }
    try { using var wrong = Open(Path.Combine(bep, "plugins")); throw new Exception("host tree accepted"); }
    catch (InvalidDataException) { Check(string.IsNullOrEmpty(BepInEx.Paths.BepInExRootPath), "host tree excluded from discovery"); }
    Console.WriteLine($"PASS scenario={args[1]} checks={checks} gameExecuted=false nativeInterop=false");
    return;
}
var priorListeners = BepInEx.Logging.Logger.Listeners.ToArray();
using var session = Open(approved);
Check(BepInEx.Logging.Logger.Listeners.SequenceEqual(priorListeners), "startup listener removed after plugin discovery");
var chain = IL2CPPChainloader.Instance;
Console.WriteLine("Loaded " + string.Join(",", session.Loaded) + ". " + string.Join(", ", session.Errors));
var observed = chain.Plugins["fixture.riz.events"].Instance!;
static object? Field(object obj, string property) => obj.GetType().GetProperty(property)!.GetValue(obj);
if (args[1] == "missing")
{
    Check(session.Loaded.SequenceEqual(new[] { "fixture.riz.events" }) && session.Errors.Count > 0,
        "missing dependency skips only consumer");
    Check(log.Startup.Any(message => session.Errors.Any(error => message.Contains(error, StringComparison.Ordinal))),
        "vendor dependency error reached host diagnostics");
}
else
{
    Check(session.Errors.Count == 0 && session.Loaded.Count == 3, "three real be.789 IL2CPP BasePlugins");
    Check(Field(chain.Plugins["fixture.riz.config"].Instance!, "Value") is 23, "existing config read from the approved installation");
    Check(Field(chain.Plugins["fixture.riz.dependent"].Instance!, "Ready") is true, "BepInEx dependency activated first");
}
try { using var second = Open(approved); throw new Exception("duplicate startup accepted"); }
catch (InvalidOperationException) { Check(IL2CPPChainloader.Instance == chain, "second loader refused"); }
for (var i = 0; i < 20; i++)
{
    events.Publish(new GameSceneChanged("LevelList", "Level"));
    events.Publish(new RunStarted($"run-{i}", "mock-easy"));
}
Check(Field(sdk, "Count") is 40 && Field(observed, "Count") is 40, "one callback per subscriber across 20 synthetic runs");
Check(Field(sdk, "Last") is "run-19" && Field(observed, "Last") is "run-19", "matching run identity");
Check(log.HandlerFaults == 20, "throwing plugin did not stop event delivery");
Check(host.Disable("fixture.riz.sdk").Success, "disable SDK plugin");
events.Publish(new RunStarted("solo", null));
Check(Field(sdk, "Count") is 40 && Field(observed, "Count") is 41, "SDK released independently");
session.Dispose();
events.Publish(new RunStarted("after", null));
Check(Field(observed, "Count") is 41, "no callback after compatibility session ends");
Console.WriteLine($"PASS scenario={args[1]} checks={checks} gameExecuted=false nativeInterop=false");

internal sealed class TestLog : ILogger
{
    internal int HandlerFaults;
    internal List<string> Startup { get; } = new();
    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        if (message.StartsWith("[be.789 startup] ", StringComparison.Ordinal)) Startup.Add(message);
        if (exception?.Message == "controlled observer failure") HandlerFaults++;
        else if (level >= LogLevel.Warning) Console.WriteLine($"{level}: {message} {exception?.Message}");
    }
}
