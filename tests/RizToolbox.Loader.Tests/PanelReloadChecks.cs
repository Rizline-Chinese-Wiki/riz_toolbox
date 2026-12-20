using System.Security.Cryptography;
using System.Text.Json;
using RizToolbox.Core;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Hosting;
using RizToolbox.Sdk;
using static Helpers;
using Reload = RizToolbox.Sdk.OperationResult<RizToolbox.Sdk.ModReloadReceipt>;

internal static class PanelReloadChecks
{
    public static void Run()
    {
        const string id = "fixture.reload";
        using var h = new HostHarness(package:false, failingBinding:false);
        var log = (StructuredDiagnosticLogger)Reflect.Get(h.Host, "_log")!;
        var host = (PluginHost)Reflect.Get(h.Host, "_plugins")!;
        var registry = (CapabilityRegistry)Reflect.Get(h.Host, "_capabilities")!;
        var root = Path.Combine(log.GetSnapshot().DirectoryPath!, "panel");
        var path = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
        var dll = Path.Combine(path, "ReloadFixture.dll");
        var manifest = Path.Combine(path, "plugin.json");
        var initial = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "v1", "ReloadFixture.dll"));
        File.WriteAllBytes(dll, initial);
        var json = JsonSerializer.Serialize(new { id, version="1.0.0", minSdk="1.8.0", entryAssembly="ReloadFixture.dll",
            entryType="ReloadFixture.Plugin", reloadable=true });
        File.WriteAllText(manifest, json);
        var loaded = PluginPackageLoader.LoadDirectory(root, log);
        Reflect.Set(h.Host, "_packages", loaded);
        Reflect.Set(h.Host, "_discovery", PluginPackageLoader.DiscoverDirectory(root, log));
        Check(host.Register(loaded.Plugins.Single()).Success && host.Enable(id).Success, "Initial plugin failed.");

        var stock = new Stock();
        registry.Register<IGameStateService>(GameCapabilityIds.Scenes, stock);
        registry.Register<IOwnedUiService>(UiInputCapabilityIds.Windows, stock);
        Reflect.Call(h.Host, "RegisterDeveloperView");
        var manager = (InstalledModManager)Reflect.Call(h.Host, "CreateModManager")!;
        registry.RegisterScoped<IInstalledModService>(ModManagementCapabilityIds.Installed, manager.ForPlugin);
        var author = new Author();
        Check(host.Register(author).Success && host.Enable(author.Manifest.Id).Success, "Manager failed.");
        var service = author.Service;
        InstalledMod Read() => service.Read().Value!.Single(x => x.Id == id);
        Task<Reload> Request() => service.RequestReloadAsync(Read());
        void Await(Func<bool> condition, string step)
        {
            Check(SpinWait.SpinUntil(() => { manager.Pump(); return condition(); }, 5000), step);
        }
        void Expect(Task<Reload> t, ErrorCode code)
        {
            Await(() => t.IsCompleted, $"Timeout expecting {code}.");
            Check(t.Result.Error?.Code == code, $"Expected {code}, got {t.Result.Error}.");
        }
        Task<Reload> Open()
        {
            var t = Request();
            Await(() => t.IsCompleted || stock.Dialog is { IsAlive:true }, "No confirmation.");
            Check(!t.IsCompleted, $"Premature result: {(t.IsCompleted ? t.Result.Error : null)}");
            return t;
        }

        Expect(Request(), ErrorCode.Conflict);
        Check(host.Disable(id).Success, "Disable fixture.");
        var old = Read();
        Reflect.Set(h.Host, "_configuration", Reflect.Configuration("{}"));
        Expect(Request(), ErrorCode.OperationUnsupported);
        Reflect.Set(h.Host, "_configuration", Reflect.Configuration("{\"mode\":\"Developer\"}"));
        Expect(Request(), ErrorCode.Conflict); // unchanged image
        stock.Scene = "InLevel";
        Expect(Request(), ErrorCode.InvalidGameState);
        stock.Scene = "LevelList";
        File.WriteAllText(manifest, json.Replace("1.0.0", "1.0.1"));
        Expect(Request(), ErrorCode.InvalidArgument);
        File.WriteAllText(manifest, json);
        Check(stock.Dialog is null, "Rejected operations opened a popup.");

        // A PE overlay changes the hash without changing the fixture's assembly identity.
        var next = initial.Concat(new byte[] { 42 }).ToArray();
        var expectedHash = Convert.ToHexString(SHA256.HashData(next));
        File.WriteAllBytes(dll, next);
        h.PublishScan();
        var inspect = (IDeveloperDiagnosticsService)Reflect.Get(h.Host, "_developer")!;
        Check(inspect.Read().Value!.Mods.Single(x => x.Id == id).EntryChanged, "No reload hint.");
        var staging = Request();
        ++stock.Generation;
        Expect(staging, ErrorCode.TargetExpired);
        Check(stock.Dialog is null, "Expired staging opened a dialog.");
        var cancelled = Open();
        Expect(Request(), ErrorCode.Conflict);
        Check(service.RequestActivationAsync(old,true).Result.Error?.Code == ErrorCode.Conflict, "Concurrent activation.");
        stock.Dialog!.Answer(UiChoiceAnswer.Cancel);
        Expect(cancelled, ErrorCode.Cancelled);
        var leaving = Open();
        ++stock.Generation;
        stock.Dialog!.Answer(UiChoiceAnswer.Confirm);
        Expect(leaving, ErrorCode.TargetExpired);
        Check(Read().InstanceId == old.InstanceId && !stock.Dialog.IsAlive, "Stale request committed.");

        var active = Open();
        var dialog = stock.Dialog!;
        Check(dialog.Prompt.Message.Contains(expectedHash[..16]) && dialog.Prompt.Message.Contains(id), "Unbound prompt.");
        File.WriteAllBytes(dll, initial);
        dialog.Answer(UiChoiceAnswer.Confirm);
        Check(!active.IsCompleted && Read().InstanceId == old.InstanceId, "Replaced inside UI callback.");
        manager.Pump();
        var result = active.Result;
        Check(result.Success && result.Value!.Sha256 == expectedHash && result.Value.Current.InstanceId != old.InstanceId &&
              result.Value.Current is { State:InstalledModState.Disabled, ExplicitlyDisabled:true }, "Wrong receipt.");
        Check(!dialog.IsAlive && Read().InstanceId == result.Value!.Current.InstanceId, "Replacement is not current.");
        var current = (PluginLoadResult)Reflect.Get(h.Host, "_packages")!;
        Check(current.Plugins.Single().GetType().Assembly != loaded.Plugins.Single().GetType().Assembly &&
            current.Packages.Single().CheckForUpdates().ChangedFiles.Single() == "ReloadFixture.dll",
            "Loaded bytes from a subsequent build.");
        Expect(service.RequestReloadAsync(old), ErrorCode.TargetExpired);
        var withdrawn = Open();
        Check(host.Disable(author.Manifest.Id).Success, "Disable requesting mod.");
        Expect(withdrawn, ErrorCode.ScopeExpired);
        stock.Dialog!.Answer(UiChoiceAnswer.Confirm);
        manager.Pump();
        Check(!stock.Dialog.IsAlive && ReferenceEquals(current, Reflect.Get(h.Host,"_packages")), "Late answer committed.");
        Check(host.Enable(id).Success, "Replacement could not be enabled.");
    }

    private sealed class Author : IRizPlugin
    {
        public PluginManifest Manifest => new("test.manager", new(1,0), new(1,8));
        internal IInstalledModService Service = null!;
        public void Enable(IPluginContext context) =>
            Service = context.GetService<IInstalledModService>(ModManagementCapabilityIds.Installed).Service!;
        public void Disable() { }
    }

    private sealed class Stock : IGameStateService, IOwnedUiService
    {
        public string Scene = "LevelList";
        public long Generation;
        public Popup? Dialog;
        public OperationResult<GameStateSnapshot> GetSnapshot() => OperationResult<GameStateSnapshot>.Ok(
            new(Scene,null,null,false) { SceneGeneration=Generation, SessionId="panel" });
        public Result<IUiChoiceHandle> ShowChoice(UiChoicePrompt prompt, Action<UiChoiceAnswer> answer) =>
            Result<IUiChoiceHandle>.Ok(Dialog = new(prompt, answer));
        public IReadOnlyList<UiMountInfo> GetMounts() => Array.Empty<UiMountInfo>();
        public Result<IUiWindowHandle> CreateWindow(UiWindowDefinition definition) => throw new NotSupportedException();
    }

    private sealed class Popup : IUiChoiceHandle
    {
        public UiChoicePrompt Prompt { get; }
        public Action<UiChoiceAnswer> Answer { get; }
        public Popup(UiChoicePrompt prompt, Action<UiChoiceAnswer> answer) => (Prompt,Answer)=(prompt,answer);
        public string Id => Prompt.Id;
        public bool IsAlive { get; private set; } = true;
        public Result<UiChoicePrompt> ReadPrompt() => Result<UiChoicePrompt>.Ok(Prompt);
        public Result Dismiss() { Dispose(); return Result.Ok(); }
        public void Dispose() => IsAlive=false;
    }
}
