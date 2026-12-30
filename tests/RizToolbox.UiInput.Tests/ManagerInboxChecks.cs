using System.Text.Json;
using RizToolbox.Core;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

internal static class ManagerInboxChecks
{
    internal static void Run(string packageRoot)
    {
        using var loaded = PluginPackageLoader.LoadDirectory(packageRoot, new CaptureLog());
        var plugin = loaded.Plugins.Single();
        var temp = Directory.CreateTempSubdirectory("rtb-manager-inbox-");
        try
        {
            using var f = new Fixture();
            var manager = f.InstallManagement(out var scene);
            var inbox = new LocalPackageCatalog(temp.FullName);
            var catalog = new DeferredCatalog();
            f.Registry.RegisterScoped<IPackageCatalogService>(PackageCapabilityIds.Catalog, context =>
            {
                catalog.Inner = inbox.ForPlugin(context);
                return catalog;
            });
            if (!f.Host.Register(plugin).Success || !f.Host.Enable(plugin.Manifest.Id).Success)
                throw new InvalidOperationException("Failed to enable the Creator manager.");
            double elapsed = 0;
            void Tick()
            {
                manager.Pump();
                f.Service.Tick();
                f.Events.Publish(new FrameUpdate(elapsed+=.05));
            }
            void Require(bool value,string message)
            {
                if (!value) throw new InvalidOperationException(message+" "+string.Join(" ",f.Log.Messages.TakeLast(3)));
            }
            Tick();
            var tab = f.Backend.Last.Controls.Single();
            tab.UsesNativeActivation = true;
            string folder = Path.Combine(temp.FullName,"Inbox");
            Require(!Directory.Exists(folder),"Catalog opened while idle");
            Directory.CreateDirectory(folder);
            string zip = Path.Combine(folder,"Sea Glass.zip");
            File.WriteAllText(zip,"not executable, a proposal is not an import");
            var receiptFolder = Directory.CreateDirectory(Path.Combine(temp.FullName,"package-receipts"));
            var receipt = Path.Combine(receiptFolder.FullName,"glass.json");
            File.WriteAllText(receipt,JsonSerializer.Serialize(new{schema=1,id="glass",version="1.0.0"}));
            FakeGameChoice Wait(string title)
            {
                var stop = System.Diagnostics.Stopwatch.StartNew();
                while (stop.ElapsedMilliseconds < 5000)
                {
                    Tick();
                    var popup = f.Backend.Choice;
                    if (popup is { Alive:true } && popup.ReadPrompt().Title.StartsWith(title,StringComparison.Ordinal)) return popup;
                    Thread.Sleep(1);
                }
                throw new InvalidOperationException($"Expected {title}, got {f.Backend.Choice?.ReadPrompt().Title}. " +
                    string.Join(" ", f.Log.Messages.TakeLast(4)));
            }
            void Answer(string title,int? index=null,bool cancel=false)
            {
                var prompt = Wait(title);
                if (index.HasValue) prompt.MenuSelection=index;
                prompt.Submitted = cancel ? UiChoiceAnswer.Cancel : UiChoiceAnswer.Confirm;
                Tick();
                Require(prompt.Disposals==1, "unreleased stock prompt " + title);
            }
            string[] Requests() => Directory.Exists(Path.Combine(temp.FullName,"package-requests")) ?
                Directory.GetFiles(Path.Combine(temp.FullName,"package-requests"),"*.json") : Array.Empty<string>();
            void CheckPending(PackageChange change)
            {
                Require(Wait("获取模组").ReadPrompt().Message.Contains("待办"),"missing review notice");
                var request = JsonSerializer.Deserialize<PackageRequest>(File.ReadAllText(Requests().Single()),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                Require(request.Change==change && request.RequestedBy==plugin.Manifest.Id &&
                    (change==PackageChange.Import || request.Target?.Id=="glass"),"wrong request identity");
                Answer("获取模组");
                Answer("模组",2);
                foreach (var route in change == PackageChange.Import ? new[]{0} :
                    change == PackageChange.Remove ? new[]{1} : new[]{0,1})
                {
                    Answer("获取模组", route);
                    var title=route == 0 ? "收件箱" : "更新或卸载";
                    var action=change switch { PackageChange.Import=>"导入", PackageChange.Update=>"更新", _=>"卸载" };
                    Wait(title);
                    Require(f.Backend.LastMenu!.Items.Single().StartsWith("待"+action, StringComparison.Ordinal),
                        "missing pending action in " + title);
                    Answer(title,0);
                    var details=Wait("撤销待办").ReadPrompt().Message;
                    Require(details.Contains(action+"申请") && (request.Archive==null || details.Contains(request.Archive.Name)) &&
                        (request.Target==null || details.Contains(request.Target.Id)), "wrong pending details");
                    Answer("撤销待办",cancel:true);
                    Require(Requests().Single().EndsWith(request.Id.ToString("N")+".json"),"cancel replaced the proposal");
                    Answer("模组",2);
                }
                Answer("获取模组",2);
                Answer("待办",0);
                Answer("撤销待办");
                Require(Wait("获取模组").ReadPrompt().Message.Contains("已撤销") && Requests().Length==0, "withdrawal failed");
                Answer("获取模组");
                Answer("模组",2);
            }
            // The popup animation timeout must never resubmit accepted work.
            var slow = new TaskCompletionSource<OperationResult<PackageCatalogSnapshot>>();
            catalog.Replies.Enqueue(slow.Task);
            tab.QueueActivations();
            Answer("模组", 2);
            for (int i = 0; i < 60; i++) Tick();
            Require(catalog.Queries == 1 && !catalog.Token.IsCancellationRequested, "slow query replayed or cancelled");
            scene.Scene = "MainMenu";
            f.Backend.SceneIdentity = $"{++scene.Generation}:{scene.Scene}";
            f.Events.Publish(new GameSceneChanged("LevelList", scene.Scene));
            Require(catalog.Token.IsCancellationRequested, "scene left a query active");
            slow.SetResult(OperationResult<PackageCatalogSnapshot>.Fail(ErrorCode.ContentInvalid, "stale"));
            Tick(); Tick();
            Require(!tab.Alive && f.Backend.Choice?.Alive != true, "stale tab or query survived a scene change");
            tab = f.Backend.Last.Controls.Single();
            tab.UsesNativeActivation = true;

            // A failed query must return control to the menu without submitting a second request.
            catalog.Replies.Enqueue(Task.FromCanceled<OperationResult<PackageCatalogSnapshot>>(new CancellationToken(true)));
            catalog.Replies.Enqueue(Task.FromException<OperationResult<PackageCatalogSnapshot>>(new IOException("offline")));
            tab.QueueActivations();
            foreach (var expected in new[] { ErrorCode.Cancelled, ErrorCode.InternalError })
            {
                int before = catalog.Queries;
                Answer("模组", 2);
                Require(Wait("模组管理").ReadPrompt().Message.Contains(expected.ToString()) &&
                    catalog.Queries == before + 1, "faulted catalog query replayed or misreported");
                Answer("模组管理");
            }
            Require(Requests().Length == 0, "faulted query wrote a package request");
            Answer("模组",2);
            Answer("获取模组",0);
            Answer("收件箱",0);
            Answer("申请导入",cancel:true);
            Require(Requests().Length==0, "cancel created a pending file");
            Answer("模组",2);
            Answer("获取模组",0);
            Answer("收件箱",0);
            Answer("申请导入");
            CheckPending(PackageChange.Import);
            Answer("获取模组",1);
            Answer("更新或卸载",0);
            Answer("glass",0);
            Answer("收件箱",0);
            Answer("申请更新");
            CheckPending(PackageChange.Update);
            Answer("获取模组",1);
            Answer("更新或卸载",0);
            Answer("glass",1);
            Answer("申请卸载");
            CheckPending(PackageChange.Remove);
            // A proposal from a different SDK mod is visible, never withdrawn on its behalf.
            var peer = inbox.ForPlugin(f.Contexts["a"]);
            var row = peer.QueryAsync().GetAwaiter().GetResult().Value!.Archives.Single();
            var other = peer.RequestAsync(PackageChange.Import, row).GetAwaiter().GetResult().Value!;
            Answer("获取模组",cancel:true);
            Answer("模组",2);
            Answer("获取模组",0);
            Answer("收件箱",0);
            Require(Wait("待办").ReadPrompt().Message.Contains("来自 a") &&
                Requests().Single().EndsWith(other.Id.ToString("N")+".json"),"other mod's pending request");
            Answer("待办");
            Answer("获取模组",3);
            Require(Wait("导入本地 ZIP").ReadPrompt().Message.Contains("RizToolbox/Inbox"),"missing local folder");
            Require(f.Host.Disable(plugin.Manifest.Id).Success && f.Backend.LiveWindows==0 && File.Exists(zip) &&
                File.Exists(receipt),"disable releases UI, keeps inputs");
            Console.WriteLine("PASS stock package menu: lazy inbox, pending file and mod rows, cancel, import, update, removal, 3 withdrawals, other owner and unload.");
        }
        finally
        {
            if (temp.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                temp.Name.StartsWith("rtb-manager-inbox-",StringComparison.Ordinal)) temp.Delete(true);
        }
    }

    private sealed class DeferredCatalog : IPackageCatalogService
    {
        internal IPackageCatalogService Inner = null!;
        internal readonly Queue<Task<OperationResult<PackageCatalogSnapshot>>> Replies = new();
        internal CancellationToken Token;
        internal int Queries;
        public Task<OperationResult<PackageCatalogSnapshot>> QueryAsync(CancellationToken cancellation = default)
        {
            Queries++;
            Token = cancellation;
            return Replies.TryDequeue(out var reply) ? reply : Inner.QueryAsync(cancellation);
        }
        public Task<OperationResult<PackageRequest>> RequestAsync(PackageChange change, PackageArchive? archive,
            ManagedModPackage? target = null, CancellationToken cancellation = default)
            => Inner.RequestAsync(change, archive, target, cancellation);
        public Task<OperationResult<PackageRequest>> WithdrawAsync(PackageRequest request, CancellationToken cancellation = default)
            => Inner.WithdrawAsync(request, cancellation);
    }
}
