using System.Reflection;
using System.Runtime.InteropServices;
using RizToolbox.Adapter.Modules;
using RizToolbox.Adapter.UiInput;
using RizToolbox.Core;
using RizToolbox.Core.Input;
using RizToolbox.Sdk;
using RizToolbox.Examples;

if (args.Length == 2 && args[0] == "--creator-hud-package")
{
    using var loaded = RizToolbox.Hosting.PluginPackageLoader.LoadDirectory(args[1], new CaptureLog());
    Check(loaded.Diagnostics.Count == 0 && loaded.Plugins.Single().Manifest.Id == "sample.live-info");
    using var data = new OptionTestData();
    using var owner = new Fixture(data.Root);
    var clock = new HudClock();
    owner.Backend.HasPendingInput = false;
    owner.Registry.Register<IGameStateService>(AdapterOperationCapabilityIds.RunRead, new ManagerScene());
    owner.Registry.Register<IGameplayClockService>(GameplayCapabilityIds.Clock, clock);
    var plugin = loaded.Plugins.Single();
    Check(owner.Host.Register(plugin).Success);
    for (int i = 1; i <= 20; ++i)
    {
        owner.BeginHudRun("run-" + i);
        Check(owner.Host.Enable(plugin.Manifest.Id).Success);
        owner.Service.Tick();
        var text = owner.Backend.HudText!;
        Check(text.Contains("123,456") && text.Contains("98.23%") && text.Contains("Combo 8") &&
            text.Contains("Perfect 7") && text.Contains("Miss 0") && text.Contains("Chart 3"));
        Check(!owner.Backend.OnPause);
        owner.Playing = owner.Playing!.Value with { Paused = true };
        owner.Counters = owner.Counters! with { Paused = true, IsPlaying = false };
        owner.Service.Tick();
        Check(owner.Backend.OnPause && owner.Backend.HudText!.Contains("Combo 8"));
        owner.Playing = null;
        owner.Service.Tick();
        Equal(null, owner.Backend.HudText);
        owner.BeginHudRun("retry-" + i);
        owner.Service.Tick();
        Check(owner.Backend.HudText is not null);
        Check(owner.Host.Disable(plugin.Manifest.Id).Success);
        Equal(null, owner.Backend.HudText);
        owner.Service.Tick();
    }
    Equal(60, owner.Backend.HudMounts);
    Equal(60, owner.Backend.HudReleases);
    Equal(40, clock.Reads);
    Equal(0, owner.Backend.Created);
    Console.WriteLine("Independent Creator LiveInfo passed 20 enable, play, pause, hide, retry and disable cycles on the controlled HUD.");
    return 0;
}

if (args.Length == 2 && args[0] == "--creator-result-packages")
{
    using var loaded = RizToolbox.Hosting.PluginPackageLoader.LoadDirectory(args[1], new CaptureLog());
    Check(loaded.Diagnostics.Count == 0 && loaded.Plugins.Count == 2);
    var timing = loaded.Plugins.Single(p => p.Manifest.Id == "sample.timing-report");
    var detailed = loaded.Plugins.Single(p => p.Manifest.Id == "sample.judgement-analysis");
    Check(detailed.Manifest.OptionalCapabilities!.SequenceEqual(
        timing.Manifest.RequiredCapabilities!.Append(ModManagementCapabilityIds.Installed).Append(GameCapabilityIds.Scenes)));
    using var data = new OptionTestData();
    using var owner = new Fixture(data.Root);
    owner.Backend.HasPendingInput = false;
    owner.Registry.Register<object>(GameCapabilityIds.Runs, new());
    Check(owner.Host.Register(timing).Success);
    Check(owner.Host.Enable(timing.Manifest.Id).Success);
    for (int index = 1; index <= 20; ++index)
    {
        owner.Result = new(null, "song", 1000000, 1, 48, 0, 0, 0, false, false)
            { Timing = index == 1 ? null : new(index, index + 1) };
        owner.Service.Tick();
        Equal(index == 1 ? "本局未采集到判定数据" : $"Fast {index}    Late {index + 1}", owner.Backend.Label);
        owner.Result = null;
        owner.Service.Tick();
        Equal(null, owner.Backend.Label);
    }
    Check(owner.Host.Disable(timing.Manifest.Id).Success);
    Equal(20, owner.Backend.ResultMounts);
    Equal(20, owner.Backend.ResultReleases);
    Equal(0, owner.Backend.Created);
    var manager = owner.InstallManagement(out _);
    var settings = new ModContext(owner.Contexts["a"]).InstalledMods;
    var events = new OptionJudgements();
    owner.Registry.Register<IGameplayJudgementService>(JudgementCapabilityIds.Observe, events);
    Check(owner.Host.Register(detailed).Success && owner.Host.Enable(detailed.Manifest.Id).Success);
    var mod = settings.Read().Value!.Single(x => x.Id == detailed.Manifest.Id);
    var rows = settings.ReadSettings(mod).Value!.OfType<ModToggleSnapshot>().ToList();
    Equal(2, rows.Count);
    var request = settings.RequestToggleAsync(rows.Single(x => x.Id == "showTiming"));
    owner.Backend.Choice!.Submitted = UiChoiceAnswer.Confirm;
    owner.Service.Tick(); manager.Pump();
    Check(request.IsCompletedSuccessfully && request.Result.Value is { Value:false });
    Check(owner.Host.Disable(mod.Id).Success && owner.Host.Enable(mod.Id).Success);
    var after = settings.ReadSettings(settings.Read().Value!.Single(x => x.Id == mod.Id)).Value!.OfType<ModToggleSnapshot>().ToList();
    Check(!after.Single(x => x.Id=="showTiming").Value && after.Single(x => x.Id=="logDistribution").Value);
    owner.Result = new(null, "song", 1000000, 1, 48, 0, 0, 0, false, false) { Timing = new(4, 9) };
    owner.Service.Tick();
    Equal(null, owner.Backend.Label);
    owner.Result = null; owner.Service.Tick();
    var next = settings.RequestToggleAsync(after.Single(x => x.Id == "showTiming"));
    owner.Backend.Choice!.Submitted = UiChoiceAnswer.Confirm;
    owner.Service.Tick(); manager.Pump();
    Check(next.IsCompletedSuccessfully && next.Result.Success);
    owner.Result = new(null, "song", 1000000, 1, 48, 0, 0, 0, false, false) { Timing = new(7, 3) };
    owner.Service.Tick();
    Equal("Fast 7    Late 3", owner.Backend.Label);
    owner.Result = null; owner.Service.Tick();
    owner.Result = new(null, "song", 1000000, 1, 48, 0, 0, 0, false, false);
    owner.Service.Tick();
    Equal("暂无原版 Fast / Late 计数", owner.Backend.Label);
    owner.Result = null; owner.Service.Tick();
    var noLog = settings.RequestToggleAsync(after.Single(x => x.Id == "logDistribution"));
    owner.Backend.Choice!.Submitted = UiChoiceAnswer.Confirm;
    owner.Service.Tick(); manager.Pump();
    Check(noLog.IsCompletedSuccessfully && noLog.Result.Value is { Value:false });
    VerifyAnalysisPopup(owner, events, mod.Id);
    Console.WriteLine("PASS Creator results: 20 stock-area cycles, configurable Fast/Late, last-run settings popup, clean retry and disable.");
    return 0;
}

if (args.Length == 2 && args[0] == "--creator-developer-package")
{
    DeveloperPanelChecks.Run(args[1]);
    return 0;
}

if (args.Length == 2 && args[0] == "--creator-manager-package")
{
    ManagerInboxChecks.Run(args[1]);
    LocalCatalogScreenRegression.ManagerLocalCards(args[1]);
    using var loaded = RizToolbox.Hosting.PluginPackageLoader.LoadDirectory(args[1], new CaptureLog());
    Check(loaded.Diagnostics.Count==0 && loaded.Plugins.Count==1);
    var plugin=loaded.Plugins.Single();
    Equal("riz.mod-manager",plugin.Manifest.Id);
    using var data = new OptionTestData();
    using var f=new Fixture(data.Root);
    var manager=f.InstallManagement(out var menuScene);
    menuScene.Scene="MainMenu";
    f.Backend.SceneIdentity="2:MainMenu";
    using var services=new RizToolbox.Core.Services.InterPluginServiceRegistry(f.Main,f.Log);
    f.Registry.RegisterScoped<IPluginServices>(InterPluginCapabilityIds.Services,c=>services.ForPlugin(c));
    Check(f.Host.Register(plugin).Success);
    var file=Path.Combine(Path.GetTempPath(),"rtb-activation-"+Guid.NewGuid().ToString("N")+".json");
    var store=new PluginActivationStore(file);
    try
    {
        Check(store.Save(f.Host.CaptureActivationIntents()).Success);
        using var binding=store.Bind(f.Host).Value!;
        Check(f.Host.Enable(plugin.Manifest.Id).Success);
        double seconds=0;
        void Frame()
        {
            manager.Pump();
            f.Service.Tick();
            f.Events.Publish(new FrameUpdate(seconds+=.1));
        }
        Frame();
        var tab=f.Backend.Last.Controls.Single();
        Check(f.Backend.MainSettingsRequests == 1 && tab.Definition.UseSettingsTab && tab.Text=="模组");
        tab.UsesNativeActivation=true;
        FakeGameChoice Visible(string title)
        {
            var popup=f.Backend.Choice!;
            if (popup is null || !popup.Alive || !popup.ReadPrompt().Title.StartsWith(title,StringComparison.Ordinal))
                throw new InvalidOperationException($"Expected active {title}, got {popup?.ReadPrompt().Title}. " +
                    string.Join(" ",f.Log.Messages.TakeLast(4)));
            return popup;
        }
        void Answer(string title,int? index=null,bool cancel=false)
        {
            var popup=Visible(title);
            if (index.HasValue) popup.MenuSelection=index;
            popup.Submitted=cancel ? UiChoiceAnswer.Cancel : UiChoiceAnswer.Confirm;
            Frame(); Frame(); Frame();
            Equal(1,popup.Disposals);
        }
        void Open()
        {
            tab.QueueActivations(); Frame();
            Visible("模组");
            Check(f.Backend.LastMenu!.Items.SequenceEqual(new[]{"已安装","本地内容","获取模组","关于与诊断"}));
        }
        Open();
        Answer("模组",1);
        Check(Visible("本地内容").ReadPrompt().Message.Contains("不可用"));
        Answer("本地内容"); Answer("模组",2);
        Check(Visible("获取模组").ReadPrompt().Message.Contains("导入 ZIP"));
        Answer("获取模组"); Answer("模组",3);
        Check(Visible("关于与诊断").ReadPrompt().Message.Contains("SDK 1.8.0"));
        Answer("关于与诊断"); Answer("模组",0);
        Answer("已安装",1); Answer("b",0);
        Answer("确认停用模组",cancel:true);
        Check(f.Host.Statuses.Single(x=>x.Id=="b").State==PluginState.Enabled);
        Answer("已安装",cancel:true); Answer("模组",cancel:true);

        PluginResourceCounts? retained=null;
        for(int i=0;i<20;i++)
        {
            var enable=i%2==1;
            Open();
            Answer("模组",0);
            Check(f.Backend.LastMenu!.Items[1].EndsWith("  b",StringComparison.Ordinal));
            Answer("已安装",1);
            Equal(enable?"启用":"停用",f.Backend.LastMenu!.Items[0]);
            Answer("b",0);
            var confirm=Visible(enable?"确认启用模组":"确认停用模组");
            Check(confirm.ReadPrompt().Message.Contains("b  v1.0") && confirm.ReadPrompt().Message.Contains(plugin.Manifest.Id));
            Answer("确认");
            Check(Visible("模组管理").ReadPrompt().Message.Contains(enable?"已启用":"已停用"));
            Check((f.Host.Statuses.Single(x=>x.Id=="b").State==PluginState.Enabled)==enable);
            var persisted=store.Inspect().Value!.Single(x=>x.Id=="b");
            Check(persisted.DesiredEnabled==enable && persisted.ExplicitlyDisabled!=enable);
            Answer("模组管理"); Answer("已安装",cancel:true); Answer("模组",cancel:true);
            var now=f.Host.GetResourceCounts().Single(x=>x.PluginId==plugin.Manifest.Id);
            retained??=now;
            Equal(retained,now);
            Check(now.Scopes==1 && tab.Alive && f.Backend.LiveWindows==1 && !f.Input("a").GetFocusStack().Any());
        }
        var setting = new ModContext(f.Contexts["b"]).Settings.AddToggle("timing", "显示判定", true).Value!;
        Open(); Answer("模组",0); Answer("已安装",1); Answer("b",2);
        Equal("开    显示判定", f.Backend.LastMenu!.Items.Single());
        Answer("模组设置",0); Answer("确认更改设置",cancel:true);
        Check(setting.Value);
        Answer("模组设置",0); Answer("确认更改设置");
        Equal("关    显示判定", f.Backend.LastMenu!.Items.Single());
        Check(!setting.Value);
        Answer("模组设置",cancel:true); Answer("模组",cancel:true);
        var selection = new ModContext(f.Contexts["b"]).Settings.AddChoice("display", "显示范围", "current",
            new("all","所有难度"), new("current","当前难度"), new("none","无记录")).Value!;
        Open(); Answer("模组",0); Answer("已安装",1); Answer("b",2);
        Check(f.Backend.LastMenu!.Items.SequenceEqual(new[]{"关    显示判定", "显示范围    当前难度"}));
        Answer("模组设置",1);
        Equal(1, f.Backend.LastMenu!.Selected);
        Check(f.Backend.LastMenu.Items.SequenceEqual(new[]{"所有难度","当前难度","无记录"}));
        Answer("显示范围",1); // same selection
        Answer("模组设置",1); Answer("显示范围",cancel:true);
        Answer("模组设置",1); Answer("显示范围",2);
        Check(Visible("确认更改设置").ReadPrompt().Message.Contains("当前难度 → 无记录"));
        Answer("确认更改设置",cancel:true);
        Equal("current",selection.Value);
        Answer("模组设置",1); Answer("显示范围",0); Answer("确认更改设置");
        Equal("all",selection.Value);
        Equal("显示范围    所有难度", f.Backend.LastMenu!.Items[1]);
        Answer("模组设置",1); Equal(0, f.Backend.LastMenu!.Selected);
        Answer("显示范围",cancel:true); Answer("模组设置",cancel:true); Answer("模组",cancel:true);
        var theme=new ManagerThemes();
        Check(f.Host.Register(new Plugin("basic.theme",c=>
        {
            var view=c.GetService<IPluginServices>(InterPluginCapabilityIds.Services).Service!;
            Check(view.Publish<IPluginDataService>("basic.theme.library",new(1,0),theme).Success);
        })).Success);
        Check(f.Host.Enable("basic.theme").Success);
        Open(); Answer("模组",1); Answer("本地内容",1);
        Check(f.Backend.LastMenu!.Items.SequenceEqual(new[]{"当前  Mint · mint","Sky · sky"}));
        Answer("切换主题",1);
        Equal("sky",theme.Selected); Equal(1,theme.Changes);
        Answer("已选择主题"); Answer("模组",1); Answer("本地内容",1);
        Check(f.Host.Disable("basic.theme").Success && f.Host.Enable("basic.theme").Success);
        Answer("切换主题",0);
        Check(Visible("切换主题").ReadPrompt().Message.Contains("已停用或重载"));
        Equal("sky",theme.Selected); Equal(1,theme.Changes);
        Answer("切换主题"); Answer("模组",cancel:true);
        ManagerImpactChecks.Run(f, Open, Visible, Answer);
        Open(); Answer("模组",0); Answer("已安装",1); Answer("b",0);
        var closing=Visible("确认停用模组");
        Check(f.Host.Disable(plugin.Manifest.Id).Success);
        Frame();
        Check(!tab.Alive && closing.Disposals==1 && f.Backend.LiveWindows==0);
        Check(f.Host.Statuses.Single(x=>x.Id=="b").State==PluginState.Enabled);
        Equal(1, f.Backend.Created);
        Console.WriteLine($"PASS Creator ModManager, MainMenu settings, 4 pages, saved switches, list selection, theme select and reload, 20 confirmed toggles with read-back, cancel, unload. {retained}");
    }
    finally { File.Delete(file); }
    return 0;
}

if (args.Length == 2 && args[0] == "--creator-score-package")
{
    using var loaded = RizToolbox.Hosting.PluginPackageLoader.LoadDirectory(args[1], new CaptureLog());
    Check(loaded.Diagnostics.Count == 0 && loaded.Plugins.Count == 1);
    var scores = loaded.Plugins.Single();
    Equal("riz.song-scores", scores.Manifest.Id);
    using var f = new Fixture();
    f.Registry.Register<object>(GameCapabilityIds.Scenes, new());
    f.Registry.RegisterScoped<IOfficialChartSelectionService>(UiInputCapabilityIds.OfficialChartSelection, c => f.Service.ForPlugin(c));
    f.Backend.SceneIdentity = "2:LevelList";
    var stock = new OfficialChartSelectionSnapshot("song.hd", 2, 8, 11, null);
    f.Backend.SongScores = () => Result<OfficialSongScores>.Ok(NativeUiInputBackend.CompleteSongScores(stock, 1,
        new OfficialChartScore[] {
            new(new("song.ez","song","Sample","EZ"),null),
            new(new("song.hd","song","Sample","HD"), new("song.hd", 975800, .97, 128, 1, 2, IsClear:true)),
            new(new("song.in","song","Sample","IN"), new("song.in", 0, 0, 0, 0, 0)) }));
    Check(f.Host.Register(scores).Success);
    for (int pass=0; pass<20; pass++)
    {
        Check(f.Host.Enable(scores.Manifest.Id).Success);
        f.Events.Publish(new FrameUpdate(pass * 10));
        var tab = f.Backend.Last.Controls.Single();
        Check(tab.Definition.UseDiscTab && tab.Text == "查分");
        Equal(pass, f.Backend.SongScoreReads);
        tab.UsesNativeActivation = true;
        tab.QueueActivations();
        f.Service.Tick();
        var popup = f.Backend.Choice!;
        var view = popup.ReadPrompt();
        Equal("Sample · 最佳成绩",view.Title);
        Check(view.Message.Contains("▸ HD    975,800    已通关") && view.Message.Contains("EZ    暂无记录") &&
            view.Message.Contains("IN    0") && view.Message.Contains("Hit 128    Bad 1    Miss 2"));
        Equal(pass+1, f.Backend.SongScoreReads);
        if (pass%2 == 0) { popup.Submitted = UiChoiceAnswer.Cancel; f.Service.Tick(); }
        Check(f.Host.Disable(scores.Manifest.Id).Success);
        Equal(1, popup.Disposals);
        Equal(0, f.Backend.LiveWindows);
        Check(!tab.Alive);
    }
    Equal(0, f.Backend.NavigationCalls);
    Equal(0, f.Backend.OfficialSelectionReads);
    using var saved = new OptionTestData();
    using var live = new Fixture(saved.Root);
    var manager=live.InstallManagement(out _);
    live.Registry.RegisterScoped<IOfficialChartSelectionService>(UiInputCapabilityIds.OfficialChartSelection,
        c => live.Service.ForPlugin(c));
    live.Backend.SongScores = f.Backend.SongScores;
    var edit = new ModContext(live.Contexts["a"]).InstalledMods;
    Check(live.Host.Register(scores).Success && live.Host.Enable(scores.Manifest.Id).Success);
    void Select(string id)
    {
        var mod=edit.Read().Value!.Single(x=>x.Id==scores.Manifest.Id);
        var option=edit.ReadSettings(mod).Value!.OfType<ModChoiceSnapshot>().Single();
        var task=edit.RequestChoiceAsync(option,id);
        live.Backend.Choice!.Submitted=UiChoiceAnswer.Confirm;
        live.Service.Tick(); manager.Pump();
        Check(task.IsCompletedSuccessfully && task.Result.Success);
    }
    string ReadDisplay(int reads)
    {
        live.Events.Publish(new FrameUpdate(100+reads));
        var button=live.Backend.Last.Controls.Single();
        button.UsesNativeActivation=true;
        button.QueueActivations();
        live.Service.Tick();
        var popup=live.Backend.Choice!;
        var message=popup.ReadPrompt().Message;
        popup.Submitted=UiChoiceAnswer.Cancel; live.Service.Tick();
        Equal(reads, live.Backend.SongScoreReads);
        return message;
    }
    Select("current");
    Equal(0,live.Backend.SongScoreReads);
    var current=ReadDisplay(1);
    Check(current.Contains("▸ HD") && current.Contains("Hit 128") && !current.Contains("EZ") && !current.Contains("IN"));
    Select("unfinished");
    Check(live.Host.Disable(scores.Manifest.Id).Success && live.Host.Enable(scores.Manifest.Id).Success);
    var unfinished=ReadDisplay(2);
    Check(!unfinished.Contains("HD") && !unfinished.Contains("Hit 128") &&
        unfinished.Contains("EZ    暂无记录") && unfinished.Contains("IN    0"));
    live.Backend.SongScores=()=>Result<OfficialSongScores>.Ok(new(stock,new OfficialChartScore[] {
        new(new("song.hd","song","Sample","HD"),new("song.hd",975800,.97,128,1,2,IsClear:true)),
        new(new("song.in","song","Sample","IN"),new("song.in",999999,1,132,0,0,IsFullCombo:true)) }));
    Equal("已读取的难度均已通关。",ReadDisplay(3));
    Select("all");
    var all=ReadDisplay(4);
    Check(all.Contains("HD") && all.Contains("IN") && all.Contains("FC"));
    Check(live.Host.Disable(scores.Manifest.Id).Success);
    Equal(0,live.Backend.LiveWindows);
    Console.WriteLine("PASS Creator stock score archive, 20 enable / click / release cycles, three saved filters, one read per click.");
    return 0;
}

var checks = new (string Name, Action Run)[]
{
    ("Mod settings need no game setting reader, validate labels, reject duplicate IDs and stay scoped", () => {
        using var data = new OptionTestData();
        using var f = new Fixture(data.Root);
        var b = new ModContext(f.Contexts["b"]);
        Check(!b.Settings.AddToggle("test", "Test").Success);
        f.InstallManagement(out _);
        var a = new ModContext(f.Contexts["a"]);
        Equal(ErrorCode.WrongThread,Task.Run(() => b.Settings.AddToggle("showTiming","Test")).Result.Error!.Code);
        foreach (var id in new[] {"","a/b","a.b"," a",new string('x',41)})
            Equal(ErrorCode.InvalidArgument, b.Settings.AddToggle(id,"Label").Error!.Code);
        foreach (var label in new[] {" ","a\nb","<b>", "A\u202eB",new string('x',41)})
            Equal(ErrorCode.InvalidArgument, b.Settings.AddToggle("test",label).Error!.Code);
        var registration = b.Settings.AddToggle("showTiming","显示判定",true);
        Check(registration.Success && registration.Value is { IsActive:true, Value:true });
        Equal(ErrorCode.Conflict,b.Settings.AddToggle("SHOWtiming","Again").Error!.Code);
        Check(a.Settings.AddToggle("showTiming","Other mod").Success);
        var mod = a.InstalledMods.Read().Value!.Single(m => m.Id=="b");
        Equal(1,a.InstalledMods.ReadSettings(mod).Value!.Count);
        for (int i=1; i<32; i++) Check(b.Settings.AddToggle("label"+i,"Label "+i).Success);
        Equal(ErrorCode.QuotaExceeded,b.Settings.AddToggle("extra","Overflow").Error!.Code);
        registration.Value!.Dispose(); registration.Value.Dispose();
        Check(!registration.Value.IsActive);
        Check(b.Settings.AddToggle("showTiming","显示判定").Success);
        Check(f.Host.Disable("b").Success);
        Equal(ErrorCode.ScopeExpired,b.Settings.AddToggle("test","Late").Error!.Code);
        Equal(ErrorCode.TargetExpired,a.InstalledMods.ReadSettings(mod).Error!.Code);
        Check(!Directory.Exists(data.Root) || !File.Exists(data.FileFor("b","showtiming")));
    }),
    ("Mod choices freeze labels, validate IDs, share the quota and block forged or stale selections", () => {
        using var data=new OptionTestData();
        using var f=new Fixture(data.Root);
        var b=new ModContext(f.Contexts["b"]);
        var items=new ModChoiceItem[] { new("all","全部"),new("one","当前") };
        Check(!b.Settings.AddChoice("show","范围","one",items).Success);
        f.InstallManagement(out _);
        Equal(ErrorCode.WrongThread,Task.Run(()=>b.Settings.AddChoice("show","范围","one",items)).Result.Error!.Code);
        foreach (var invalid in new ModChoiceItem[][] {
            null!, Array.Empty<ModChoiceItem>(), new[]{items[0]}, new[]{items[0],null!},
            new[]{items[0],new ModChoiceItem("ALL","X")}, new[]{items[0],new ModChoiceItem("one","全部")},
            new[]{items[0],new ModChoiceItem("a/b","X")}, new[]{items[0],new ModChoiceItem("one","<b>")},
            new[]{items[0],new ModChoiceItem("one","A\u202eB")}, new[]{items[0],items[1],new("b","B"),new("c","C"),new("d","D")}
        }) Equal(ErrorCode.InvalidArgument,b.Settings.AddChoice("show","范围","all",invalid).Error!.Code);
        Equal(ErrorCode.InvalidArgument,b.Settings.AddChoice("show","范围","ONE",items).Error!.Code);
        var handle=b.Settings.AddChoice("show","范围","one",items).Value!;
        items[0]=new("bad","伪造");
        Equal(ErrorCode.Conflict,b.Settings.AddToggle("SHOW","冲突").Error!.Code);
        var view=new ModContext(f.Contexts["a"]).InstalledMods;
        var row=view.ReadSettings(view.Read().Value![1]).Value!.OfType<ModChoiceSnapshot>().Single();
        Equal("全部",row.Items[0].Label);
        Throws<NotSupportedException>(()=>((IList<ModChoiceItem>)row.Items)[0]=items[0]);
        Equal(ErrorCode.TargetExpired,view.RequestChoiceAsync(row with { Items=items },"bad").Result.Error!.Code);
        Equal(ErrorCode.TargetExpired,view.RequestChoiceAsync(row with { Label="伪造" },"all").Result.Error!.Code);
        Equal(ErrorCode.InvalidArgument,view.RequestChoiceAsync(row,"one").Result.Error!.Code);
        Equal(ErrorCode.InvalidArgument,view.RequestChoiceAsync(row,"bad").Result.Error!.Code);
        Equal(0,f.Backend.LiveWindows);
        for(int i=1;i<32;i++) Check(b.Settings.AddToggle("label"+i,"选项").Success);
        Equal(ErrorCode.QuotaExceeded,b.Settings.AddChoice("extra","选择","one",items).Error!.Code);
        handle.Dispose(); handle.Dispose();
        Check(!handle.IsActive && handle.Value is null);
        Check(b.Settings.AddChoice("show","范围","one",items).Success);
        Equal(ErrorCode.TargetExpired,view.RequestChoiceAsync(row,"one").Result.Error!.Code);
    }),
    ("Mod list edits persist IDs across label changes, reordered options and twenty confirmations", () => {
        using var data=new OptionTestData();
        using var f=new Fixture(data.Root);
        var manager=f.InstallManagement(out _);
        var view=new ModContext(f.Contexts["a"]).InstalledMods;
        var b=new ModContext(f.Contexts["b"]);
        var handle=b.Settings.AddChoice("show","范围","one",new("all","全部"),new("one","当前"),new("none","未游玩")).Value!;
        var mod=view.Read().Value![1];
        var row=view.ReadSettings(mod).Value!.OfType<ModChoiceSnapshot>().Single();
        var first=row;
        for(int i=1;i<=20;i++)
        {
            var id=i%2==1?"all":"none";
            var pending=view.RequestChoiceAsync(row,id);
            Check(!pending.IsCompleted && handle.Value==row.Value);
            Equal(ErrorCode.Conflict,view.RequestActivationAsync(mod,false).Result.Error!.Code);
            Equal(ErrorCode.Conflict,view.RequestChoiceAsync(row,id).Result.Error!.Code);
            var popup=f.Backend.Choice!;
            Check(popup.ReadPrompt().Message.Contains("范围") && popup.ReadPrompt().Message.Contains("请求来自 a"));
            popup.Submitted=UiChoiceAnswer.Confirm; f.Service.Tick();
            Check(!pending.IsCompleted && row.Value==handle.Value);
            manager.Pump(); manager.Pump();
            Check(pending.IsCompletedSuccessfully && pending.Result.Success);
            row=pending.Result.Value!;
            Equal((long)i,row.Revision);
            Equal(id,handle.Value);
            Equal(ErrorCode.TargetExpired,view.RequestChoiceAsync(first,"all").Result.Error!.Code);
        }
        Check(f.Host.Disable("b").Success && f.Host.Enable("b").Success);
        Check(!handle.IsActive && handle.Value is null);
        var updated=new ModContext(f.Contexts["b"]);
        Equal(ErrorCode.ConfigInvalid,updated.Settings.AddChoice("show","范围","all",new("all","All"),new("one","Current")).Error!.Code);
        var current=updated.Settings.AddChoice("SHOW","Range","all",new("none","Not played"),new("all","All")).Value!;
        Equal("none",current.Value);
        Equal(ErrorCode.TargetExpired,view.RequestChoiceAsync(row,"all").Result.Error!.Code);
    }),
    ("List confirmation preserves external edits and expires with the scene, registration or either scope", () => {
        foreach (var scenario in new[]{"scene","dispose","disable","manager","cancel","external"})
        {
            using var data=new OptionTestData();
            using var f=new Fixture(data.Root);
            var manager=f.InstallManagement(out var scene);
            var a=new ModContext(f.Contexts["a"]).InstalledMods;
            var b=new ModContext(f.Contexts["b"]).Settings.AddChoice("demo","Demo","a",new("a","A"),new("b","B")).Value!;
            var row=a.ReadSettings(a.Read().Value![1]).Value!.OfType<ModChoiceSnapshot>().Single();
            var pending=a.RequestChoiceAsync(row,"b");
            var popup=f.Backend.Choice!;
            string path=Path.Combine(data.Root,"config","plugin-b","config-choice-demo.json");
            if (scenario=="dispose") b.Dispose();
            if (scenario=="disable") Check(f.Host.Disable("b").Success);
            if (scenario=="manager") Check(f.Host.Disable("a").Success);
            if (scenario=="scene") scene.Generation++;
            if (scenario=="external")
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path,"\"foreign\"");
            }
            popup.Submitted=scenario=="cancel"?UiChoiceAnswer.Cancel:UiChoiceAnswer.Confirm;
            f.Service.Tick(); manager.Pump();
            Check(pending.IsCompletedSuccessfully && !pending.Result.Success);
            Equal(1,popup.Disposals);
            Equal(b.IsActive ? "a" : null,b.Value);
            if(scenario=="external") Equal("\"foreign\"",File.ReadAllText(path));
            else Check(!File.Exists(path));
        }
    }),
    ("Only a confirmed live toggle changes, survives reload and rejects old receipts over 20 edits", () => {
        using var data=new OptionTestData();
        using var f=new Fixture(data.Root);
        var manager=f.InstallManagement(out var scene);
        var a=new ModContext(f.Contexts["a"]).InstalledMods;
        var mod=a.Read().Value!.Single(x=>x.Id=="b");
        var b=new ModContext(f.Contexts["b"]);
        var option=b.Settings.AddToggle("showTiming","显示判定",true).Value!;
        var row=a.ReadSettings(mod).Value!.OfType<ModToggleSnapshot>().Single();
        Equal(ErrorCode.TargetExpired,a.RequestToggleAsync(row with {Label="Forged"}).Result.Error!.Code);
        Equal(ErrorCode.TargetExpired,a.RequestToggleAsync(row with {PluginId="a"}).Result.Error!.Code);
        scene.Scene="Game";
        Equal(ErrorCode.InvalidGameState,a.RequestToggleAsync(row).Result.Error!.Code);
        scene.Scene="LevelList";
        var original=row;
        for(int i=1;i<=20;i++)
        {
            var pending=a.RequestToggleAsync(row);
            Check(!pending.IsCompleted && option.Value==row.Value);
            Equal(ErrorCode.Conflict,a.RequestActivationAsync(mod,false).Result.Error!.Code);
            var prompt=f.Backend.Choice!;
            Check(prompt.ReadPrompt().Message.Contains(row.Label));
            prompt.Submitted=UiChoiceAnswer.Confirm;
            f.Service.Tick();
            Check(!pending.IsCompleted && row.Value==option.Value);
            manager.Pump(); manager.Pump();
            Check(pending.IsCompletedSuccessfully && pending.Result.Success);
            row=pending.Result.Value!;
            Equal((long)i,row.Revision);
            Equal(i%2==0,option.Value);
            Equal(option.Value,bool.Parse(File.ReadAllText(data.FileFor("b","showtiming"))));
            Equal(ErrorCode.TargetExpired,a.RequestToggleAsync(original).Result.Error!.Code);
        }
        Check(f.Host.Disable("b").Success && f.Host.Enable("b").Success);
        Check(!option.IsActive);
        var renewed=new ModContext(f.Contexts["b"]).Settings.AddToggle("showTiming","显示判定",false);
        Check(renewed.Value!.Value);
        Equal(ErrorCode.TargetExpired,a.RequestToggleAsync(row).Result.Error!.Code);
    }),
    ("Option confirmation expires on scene change, owner withdrawal, disable or manager unload", () => {
        foreach(var scenario in new[]{"scene","dispose","disable","manager","cancel"})
        {
            using var data=new OptionTestData();
            using var f=new Fixture(data.Root);
            var manager=f.InstallManagement(out var scene);
            var a=new ModContext(f.Contexts["a"]).InstalledMods;
            var b=new ModContext(f.Contexts["b"]).Settings.AddToggle("demo","Demo").Value!;
            var pending=a.RequestToggleAsync(a.ReadSettings(a.Read().Value![1]).Value!.OfType<ModToggleSnapshot>().Single());
            var popup=f.Backend.Choice!;
            if(scenario=="dispose") b.Dispose();
            if(scenario=="disable") Check(f.Host.Disable("b").Success);
            if(scenario=="manager") Check(f.Host.Disable("a").Success);
            if(scenario=="scene") scene.Generation++;
            popup.Submitted=scenario=="cancel"?UiChoiceAnswer.Cancel:UiChoiceAnswer.Confirm;
            f.Service.Tick(); manager.Pump();
            Check(pending.IsCompletedSuccessfully && !pending.Result.Success);
            Equal(1,popup.Disposals);
            Check(!File.Exists(data.FileFor("b","demo")) && !b.Value);
        }
    }),
    ("Invalid, replaced or unwritable option files cannot change the live value", () => {
        using var data=new OptionTestData();
        using var f=new Fixture(data.Root);
        var manager=f.InstallManagement(out _);
        var a=new ModContext(f.Contexts["a"]).InstalledMods;
        var b=new ModContext(f.Contexts["b"]);
        string path=data.FileFor("b","demo");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path,"{");
        Equal(ErrorCode.ConfigInvalid,b.Settings.AddToggle("demo","Demo").Error!.Code);
        File.WriteAllText(path,"false");
        var option=b.Settings.AddToggle("demo","Demo",true).Value!;
        var row=a.ReadSettings(a.Read().Value![1]).Value!.OfType<ModToggleSnapshot>().Single();
        foreach (string replacement in new[]{"true","{","blocked"})
        {
            var pending=a.RequestToggleAsync(row);
            if (replacement=="blocked") { File.Delete(path); Directory.CreateDirectory(path); }
            else File.WriteAllText(path,replacement);
            try
            {
                f.Backend.Choice!.Submitted=UiChoiceAnswer.Confirm; f.Service.Tick(); manager.Pump();
                Check(pending.IsCompletedSuccessfully && !pending.Result.Success && !option.Value);
                if(replacement!="blocked") Equal(replacement,File.ReadAllText(path));
            }
            finally { if(Directory.Exists(path)) Directory.Delete(path); }
        }
    }),
    ("Activation consent cancels cleanly, blocks competing requests and commits only at the host boundary", () => {
        using var f = new Fixture();
        var manager = f.InstallManagement(out var game);
        var a = new ModContext(f.Contexts["a"]).InstalledMods;
        var b = new ModContext(f.Contexts["b"]).InstalledMods;
        var mods = a.Read().Value!;
        Check(mods.Select(x=>x.Id).SequenceEqual(new[]{"a","b"}));
        Equal(ErrorCode.OperationUnsupported,a.RequestActivationAsync(mods[0],false).Result.Error!.Code);
        Equal(ErrorCode.WrongThread,Task.Run(()=>a.Read()).Result.Error!.Code);
        game.Scene="Game";
        Equal(ErrorCode.InvalidGameState,a.RequestActivationAsync(mods[1],false).Result.Error!.Code);
        game.Scene="LevelList";
        var cancelled=a.RequestActivationAsync(mods[1],false);
        Check(!cancelled.IsCompleted);
        Equal(ErrorCode.Conflict,b.RequestActivationAsync(mods[0],false).Result.Error!.Code);
        var dialog=f.Backend.Choice!;
        Check(dialog.ReadPrompt().Message.Contains("b  v1.0") && dialog.ReadPrompt().Message.Contains("请求来自 a"));
        manager.Pump(); Check(!cancelled.IsCompleted);
        dialog.Submitted=UiChoiceAnswer.Cancel;
        f.Service.Tick(); manager.Pump();
        Check(cancelled.IsCompletedSuccessfully && cancelled.Result.Error!.Code==ErrorCode.Cancelled);
        Equal(1,dialog.Disposals);
        var pending=a.RequestActivationAsync(mods[1],false);
        f.Backend.Choice!.Submitted=UiChoiceAnswer.Confirm;
        f.Service.Tick();
        Check(!pending.IsCompleted && b.Read().Success);
        manager.Pump(); manager.Pump();
        Check(pending.IsCompletedSuccessfully && pending.Result.Value!.Current is
            { State:InstalledModState.Disabled, ExplicitlyDisabled:true, DesiredEnabled:false });
        Equal(ErrorCode.ScopeExpired,b.Read().Error!.Code);
        Equal(ErrorCode.TargetExpired,a.RequestActivationAsync(mods[1],true).Result.Error!.Code);
    }),
    ("Stale scene, new installation, removed requester and destroyed window cannot replay a player answer", () => {
        foreach(var mode in new[]{"scene","scene-name","changed","disabled","closed"})
        {
            using var f = new Fixture();
            var manager=f.InstallManagement(out var game);
            var a=new ModContext(f.Contexts["a"]).InstalledMods;
            var pending=a.RequestActivationAsync(a.Read().Value![1],false);
            var dialog=f.Backend.Choice!;
            if (mode=="closed") f.Backend.SceneIdentity="3:MainMenu";
            else dialog.Submitted=UiChoiceAnswer.Confirm;
            f.Service.Tick();
            if(mode=="changed") Check(f.Host.Register(new Plugin("c",_=>{})).Success);
            if(mode=="disabled") Check(f.Host.Disable("a").Success);
            if(mode=="scene") game.Generation++;
            if(mode=="scene-name") game.Scene="FakeMainMenu";
            manager.Pump();
            Check(pending.IsCompletedSuccessfully && !pending.Result.Success);
            Equal(mode switch { "disabled"=>ErrorCode.ScopeExpired, "closed"=>ErrorCode.Cancelled, _=>ErrorCode.TargetExpired },
                pending.Result.Error!.Code);
            Check(f.Host.Statuses.Single(x=>x.Id=="b").State==PluginState.Enabled && dialog.Disposals==1);
        }
    }),
    ("Player activation retains required dependency intent, wakes waiters, and reports persistence failure", () => {
        using var f = new Fixture();
        OperationError? save=null;
        var manager=f.InstallManagement(out _, ()=>save);
        var a=new ModContext(f.Contexts["a"]).InstalledMods;
        var dependent=new Plugin("dependent",_=>{},new[]{new PluginDependency("b",new(1,0))});
        Check(f.Host.Register(dependent).Success && f.Host.Enable("dependent").Success);
        var snapshot=a.Read().Value!;
        Check(snapshot.Single(x=>x.Id=="dependent").Requires.SequenceEqual(new[]{"b"}));
        var off=a.RequestActivationAsync(snapshot[1],false);
        Check(f.Backend.Choice!.ReadPrompt().Message.Contains("1 个运行中的模组"));
        f.Backend.Choice.Submitted=UiChoiceAnswer.Confirm; f.Service.Tick(); manager.Pump();
        Check(off.IsCompletedSuccessfully && off.Result.Success);
        Check(a.Read().Value!.Single(x=>x.Id=="dependent") is { State:InstalledModState.Waiting, DesiredEnabled:true });
        f.Host.ActivationIntentsChanged += ()=>save=new(ErrorCode.ConfigInvalid,"disk fault");
        var on=a.RequestActivationAsync(a.Read().Value![1],true);
        f.Backend.Choice!.Submitted=UiChoiceAnswer.Confirm; f.Service.Tick(); manager.Pump();
        Check(on.IsCompletedSuccessfully && on.Result.Error!.Code==ErrorCode.ConfigInvalid);
        Check(a.Read().Value!.All(x=>x.State==InstalledModState.Enabled));
    }),
    ("Activation reports waiting separately from enabled and never fabricates a fallback confirmation", () => {
        using var f = new Fixture();
        var manager=f.InstallManagement(out _);
        var a=new ModContext(f.Contexts["a"]).InstalledMods;
        Check(f.Host.Register(new Plugin("waiting",_=>{},required:new[]{"fixture.wait"})).Success);
        var target=a.Read().Value!.Single(x=>x.Id=="waiting");
        f.Backend.ChoiceSupported=false;
        Check(!a.RequestActivationAsync(target,true).Result.Success && f.Backend.Choice is null);
        f.Backend.ChoiceSupported=true;
        var request=a.RequestActivationAsync(target,true);
        f.Backend.Choice!.Submitted=UiChoiceAnswer.Confirm; f.Service.Tick(); manager.Pump();
        Check(request.IsCompletedSuccessfully && request.Result.Value?.Current is
            { State:InstalledModState.Waiting, DesiredEnabled:true });
        f.Registry.Register<object>("fixture.wait",new());
        Equal(InstalledModState.Enabled,a.Read().Value!.Single(x=>x.Id=="waiting").State);
    }),
    ("Settings registration follows menu scenes without becoming a disc or a persistent page", () => {
        using var f = new Fixture();
        f.Registry.Register<object>(GameCapabilityIds.Scenes, new());
        var calls = 0;
        var menu = new ModContext(f.Contexts["a"]).Menu;
        using var registration = menu.AddSettingsButton("manage","模组",()=>calls++).Value!;
        using var disc = menu.AddSongSelectButton("disc", "查分", () => calls += 100).Value!;
        f.Events.Publish(new FrameUpdate(0));
        Equal(1, f.Backend.MainSettingsRequests);
        Equal(1, f.Backend.LiveWindows);
        var first = f.Backend.Last.Controls.Single();
        Check(first.Definition.UseSettingsTab && !first.Definition.UseDiscTab && first.Text == "模组");
        var reads = f.Backend.SceneReads;
        for (int i = 1; i <= 60; i++) f.Events.Publish(new FrameUpdate(i / 100d));
        Equal(reads, f.Backend.SceneReads);
        first.UsesNativeActivation = true;
        first.QueueActivations(); f.Service.Tick();
        Equal(1, calls);
        first.QueueActivations();
        f.Backend.SceneIdentity = "2:FakeMainMenu";
        f.Events.Publish(new GameSceneChanged("MainMenu","FakeMainMenu"));
        f.Events.Publish(new FrameUpdate(.7));
        f.Service.Tick();
        Check(!first.Alive && f.Backend.MainSettingsRequests == 2 && calls == 1);
        var fake = f.Backend.Last.Controls.Single();
        Check(fake.Definition.UseSettingsTab && f.Backend.LiveWindows == 1);
        fake.UsesNativeActivation = true;
        fake.QueueActivations(); f.Service.Tick();
        Equal(2, calls);
        f.Backend.SceneIdentity = "3:LevelList";
        f.Events.Publish(new GameSceneChanged("FakeMainMenu","LevelList"));
        f.Events.Publish(new FrameUpdate(1));
        Check(!fake.Alive && f.Backend.LiveWindows == 2);
        disc.Dispose();
        var tab = f.Backend.Windows.Single(w => w.Alive).Controls.Single();
        Check(!tab.Definition.UseDiscTab && tab.Definition.UseSettingsTab && tab.Text=="模组");
        tab.UsesNativeActivation = true;
        tab.QueueActivations();
        f.Service.Tick();
        Equal(3, calls);
        tab.QueueActivations();
        registration.Dispose();
        f.Service.Tick();
        Check(calls==3 && !tab.Alive && f.Backend.LiveWindows==0);
    }),
    ("Main settings reject stale runs and release one live entry across twenty menu cycles", () => {
        using var f = new Fixture();
        var manager = f.InstallManagement(out var game);
        var ctx = new ModContext(f.Contexts["a"]);
        var target = ctx.InstalledMods.Read().Value!.Single(x => x.Id=="b");
        var calls = 0;
        for (int i=0; i<20; ++i)
        {
            var previous = game.Scene;
            game.Scene = i % 2 == 0 ? "MainMenu" : "FakeMainMenu";
            f.Backend.SceneIdentity = $"{++game.Generation}:{game.Scene}";
            f.Events.Publish(new GameSceneChanged(previous,game.Scene));
            using var registration = ctx.Menu.AddSettingsButton("manage", "模组", () => ++calls).Value!;
            f.Events.Publish(new FrameUpdate(2*i));
            Check(f.Backend.LiveWindows==1 && f.Backend.MainSettingsRequests==i+1);
            var tab = f.Backend.Last.Controls.Single();
            tab.UsesNativeActivation = true;
            tab.QueueActivations();
            f.Service.Tick();
            Equal(i+1, calls);
            game.Run = "in-progress";
            Equal(ErrorCode.InvalidGameState, ctx.InstalledMods.RequestActivationAsync(target,false).Result.Error!.Code);
            game.Run = null;
            game.Playing = true;
            Equal(ErrorCode.InvalidGameState, ctx.InstalledMods.RequestActivationAsync(target,false).Result.Error!.Code);
            game.Playing = false;
            var pending = ctx.InstalledMods.RequestActivationAsync(target,false);
            Check(!pending.IsCompleted);
            f.Backend.Choice!.Submitted = UiChoiceAnswer.Confirm;
            f.Service.Tick();
            game.Run = "new-run";
            manager.Pump();
            Check(pending.IsCompletedSuccessfully && !pending.Result.Success);
            game.Run = null;
            tab.QueueActivations();
            registration.Dispose();
            f.Service.Tick();
            Check(!tab.Alive && f.Backend.LiveWindows==0 && calls==i+1 && !f.Input("a").GetFocusStack().Any());
        }
        Check(f.Host.Statuses.Single(x=>x.Id=="b").State==PluginState.Enabled);
    }),
    ("Stock button snapshots respect owners, developer access, phases and detached lifetimes without extra native reads", () => {
        using var f = new Fixture();
        f.Registry.Register<object>(GameCapabilityIds.Scenes, new());
        var first = new ModContext(f.Contexts["a"]).Menu;
        var second = new ModContext(f.Contexts["b"]).Menu;
        var view = f.Ui("b");
        using var a = first.AddSettingsButton("same", "模组", () => {}).Value!;
        using var b = second.AddSongSelectButton("same", "查分", () => {}).Value!;
        Equal(new MenuButtonSnapshot("a", "same", "模组", MenuButtonLocation.Settings, UiMountIds.MainMenu,
            MenuButtonState.Waiting, null), first.ReadButtons().Value!.Single());
        Equal(new MenuButtonSnapshot("b", "same", "查分", MenuButtonLocation.SongSelect, null,
            MenuButtonState.OutsideScene, null), second.ReadButtons().Value!.Single());
        Code(ErrorCode.CapabilityUnavailable, first.ReadButtons(includeOtherMods: true).Error);
        Code(ErrorCode.WrongThread, Task.Run(() => first.ReadButtons()).GetAwaiter().GetResult().Error);
        Code(ErrorCode.WrongThread, Task.Run(() => view.ReadMenuButtons(true)).GetAwaiter().GetResult().Error);
        f.Registry.Register<object>(DeveloperCapabilityIds.Inspect, new());
        f.Events.Publish(new FrameUpdate(0));
        var previous = first.ReadButtons(true).Value!;
        Equal(2, previous.Count);
        Check(previous is IList<MenuButtonSnapshot> { IsReadOnly: true });
        Equal(MenuButtonState.Attached, previous.Single(x => x.PluginId == "a").State);
        f.Backend.SceneIdentity = "2:LevelList";
        f.Backend.SongSelectReady = false;
        f.Events.Publish(new GameSceneChanged("MainMenu", "LevelList"));
        f.Events.Publish(new FrameUpdate(1));
        var waiting = second.ReadButtons().Value!.Single();
        Equal(MenuButtonState.Waiting, waiting.State);
        Equal(ErrorCode.TargetMissing, waiting.FailureCode);
        var reads = f.Backend.SceneReads;
        for (var i = 0; i < 30; i++) Equal(2, first.ReadButtons(true).Value!.Count);
        Equal(reads, f.Backend.SceneReads);
        Equal(0, f.Backend.TreeReads);
        f.Backend.SongSelectReady = true;
        f.Returning = true;
        f.Events.Publish(new FrameUpdate(1.6));
        Check(first.ReadButtons(true).Value!.All(row => row.State == MenuButtonState.Waiting));
        var deferred = f.Ui("b").GetMounts();
        Check(deferred.Single(x => x.Id == UiMountIds.Overlay).Available);
        Check(deferred.Single(x => x.Id == UiMountIds.SongSelect) is { Available: false, FailureCode: ErrorCode.TargetMissing });
        Equal(0, f.Backend.LiveWindows);
        f.Returning = false;
        f.Events.Publish(new FrameUpdate(1.61));
        Equal(2, f.Backend.LiveWindows);
        f.Events.Publish(new FrameUpdate(2.5));
        Equal(2, f.Backend.LiveWindows);
        Check(first.ReadButtons(true).Value!.All(row => row.State == MenuButtonState.Attached &&
            row.MountId == UiMountIds.SongSelect && row.FailureCode is null));
        Equal(1, f.Log.Messages.Count(x => x.Contains("Stock tab b/same attached") && x.Contains("TargetMissing")));
        Equal(MenuButtonState.OutsideScene, previous.Single(x => x.PluginId == "b").State);
        Equal(MenuButtonState.Waiting, waiting.State);
        Check(f.Host.Disable("b").Success);
        Code(ErrorCode.ScopeExpired, view.ReadMenuButtons().Error);
        Equal("a", first.ReadButtons(true).Value!.Single().PluginId);
        a.Dispose();
        Equal(0, first.ReadButtons(true).Value!.Count);
    }),
    ("Missing main settings never fall back to an overlay and retries stop for unsupported selectors", () => {
        using var f = new Fixture();
        f.Registry.Register<object>(GameCapabilityIds.Scenes, new());
        f.Backend.MenuReady = false;
        var menu = new ModContext(f.Contexts["a"]).Menu;
        using var registration = menu.AddSettingsButton("mods", "模组", () => throw new Exception()).Value!;
        f.Events.Publish(new FrameUpdate(0));
        Equal(0, f.Backend.MainSettingsRequests);
        f.Backend.MenuReady = true;
        f.Backend.MainSettingsSupported = false;
        for (int i=1; i<=20; i++) f.Events.Publish(new FrameUpdate(i));
        Equal(1, f.Backend.MainSettingsRequests);
        var unsupported = menu.ReadButtons().Value!.Single();
        Equal(MenuButtonState.Unavailable, unsupported.State);
        Check(unsupported.FailureCode is not null);
        Equal(0, f.Backend.Created);
        f.Backend.MainSettingsSupported = true;
        f.Backend.SceneIdentity = "2:Level";
        f.Events.Publish(new GameSceneChanged("MainMenu","Level"));
        f.Events.Publish(new FrameUpdate(21));
        Equal(0, f.Backend.Created);
        Check(menu.ReadButtons().Value!.Single() is { State:MenuButtonState.OutsideScene, FailureCode:null });
        f.Backend.SceneIdentity = "3:MainMenu";
        f.Events.Publish(new GameSceneChanged("Level","MainMenu"));
        f.Events.Publish(new FrameUpdate(22));
        Equal(1, f.Backend.Created);
        Check(menu.ReadButtons().Value!.Single() is { State:MenuButtonState.Attached, FailureCode:null });
        using var window = f.Ui("b").CreateWindow(Window("separate") with { MountId = UiMountIds.MainMenu }).Value!;
        var forged = window.AddButton(new UiControlDefinition("stale","模组",new(0,0,1,1)){UseSettingsTab=true}, () => {});
        Equal(ErrorCode.InvalidArgument, forged.Error!.Code);
        Equal(2, f.Backend.MainSettingsRequests);
    }),
    ("Stock menu takes a snapshot, confirms one selection and releases before callbacks", () => {
        using var f = new Fixture();
        var labels = new[] { "已安装", "本地内容", "获取模组", "关于与诊断" };
        var values = new List<int?>();
        var ui = f.Ui("a");
        var original = new UiMenuPrompt("mods", "模组", labels, 1);
        using var menu = ui.ShowMenu(original, answer => {
            Check(!f.Input("a").GetFocusStack().Any());
            values.Add(answer);
        }).Value!;
        labels[0]="mutated";
        Equal("已安装",f.Backend.LastMenu!.Items[0]);
        Equal("已安装\n本地内容\n获取模组\n关于与诊断",menu.ReadPrompt().Value!.Message);
        Equal(1, f.Backend.Choice!.MenuSelection);
        Equal(ErrorCode.Conflict,f.Ui("b").ShowMenu(original,values.Add).Error!.Code);
        f.Backend.Choice.MenuSelection=3;
        f.Service.Tick(); Equal(0, values.Count);
        f.Backend.Choice.Submitted = UiChoiceAnswer.Confirm;
        f.Service.Tick(); f.Service.Tick();
        Check(values.SequenceEqual(new int?[]{3}) && !menu.IsAlive && f.Backend.Created==0);
        using var cancel = ui.ShowMenu(original,values.Add).Value!;
        f.Backend.Choice!.Submitted = UiChoiceAnswer.Cancel;
        f.Service.Tick();
        Check(values.SequenceEqual(new int?[]{3,null}) && !cancel.IsAlive);
    }),
    ("Stock menu rejects malformed or unsupported prompts and ignores stale selections", () => {
        using var f = new Fixture();
        var ui = f.Ui("a");
        var item = new UiMenuPrompt("menu","模拟",new[]{"ok"});
        int called = 0;
        foreach(var invalid in new[]{item with{Selected=-1},item with{Selected=1},item with{Title="a\nb"},
            item with{Items=Array.Empty<string>()},item with{Items=new[]{"a","b","c","d","e"}},
            item with{Items=new[]{"\r"}},item with{Items=new[]{new string('a',41)}}})
            Equal(ErrorCode.InvalidArgument,ui.ShowMenu(invalid, _=>called++).Error!.Code);
        Equal(ErrorCode.WrongThread, Task.Run(()=>ui.ShowMenu(item,_=>called++).Error!.Code).Result);
        f.Backend.ChoiceSupported=false;
        Check(!ui.ShowMenu(item, _=>called++).Success && f.Backend.Created==0);
        f.Backend.ChoiceSupported=true;
        using var first=ui.ShowMenu(item, _=>called++).Value!;
        f.Backend.Choice!.MenuSelection=2;
        f.Backend.Choice.Submitted=UiChoiceAnswer.Confirm;
        f.Service.Tick();
        using var second=ui.ShowMenu(item, _=>called++).Value!;
        f.Backend.Choice!.Submitted=UiChoiceAnswer.Confirm;
        f.Host.Disable("a");
        f.Service.Tick();
        Check(called==0 && !second.IsAlive && !f.Input("b").GetFocusStack().Any());
    }),
    ("Original directional menu input wraps and cancels opposite edges", () => {
        Equal(3,NativeUiInputBackend.MoveMenu(0,4,true,false));
        Equal(0,NativeUiInputBackend.MoveMenu(3,4,false,true));
        Equal(2,NativeUiInputBackend.MoveMenu(2,3,true,true));
        Equal(1,NativeUiInputBackend.MoveMenu(1,3,false,false));
        Equal(0,NativeUiInputBackend.MoveMenu(0,1,true,false));
    }),
    ("Song button registration validates build, scope, identity, thread and capabilities", () => {
        using var f = new Fixture();
        var menu = new ModContext(f.Contexts["a"]).Menu;
        Check(!menu.AddSongSelectButton("query","查分",()=>{}).Success);
        f.Registry.Register<object>(GameCapabilityIds.Scenes, new());
        f.Backend.SupportsSongButtons = false;
        Equal(ErrorCode.OperationUnsupported, menu.AddSongSelectButton("query","查分",()=>{}).Error!.Code);
        f.Backend.SupportsSongButtons = true;
        Equal(ErrorCode.InvalidArgument, menu.AddSongSelectButton("query","x\ny",()=>{}).Error!.Code);
        Equal(ErrorCode.InvalidArgument, menu.AddSongSelectButton("bad/id","x",()=>{}).Error!.Code);
        Equal(ErrorCode.WrongThread, Task.Run(()=>menu.AddSongSelectButton("query","查分",()=>{})).Result.Error!.Code);
        using var first = menu.AddSongSelectButton("query","查分",()=>{}).Value!;
        Equal(ErrorCode.Conflict,menu.AddSongSelectButton("query","查分",()=>{}).Error!.Code);
        Check(new ModContext(f.Contexts["b"]).Menu.AddSongSelectButton("query","统计",()=>{}).Success);
        first.Dispose();
        Check(menu.AddSongSelectButton("query","查分",()=>{}).Success);
        Equal(0,f.Backend.Created);
        f.Host.Disable("a");
        Check(!menu.AddSongSelectButton("other","查分",()=>{}).Success);
    }),
    ("Scene changes, delayed stock cards and replaced tabs do not poll a mounted card or leak callbacks", () => {
        using var f = new Fixture();
        f.Registry.Register<object>(GameCapabilityIds.Scenes, new());
        var calls = 0;
        using var handle = new ModContext(f.Contexts["a"]).Menu.AddSongSelectButton("query","查分",()=>calls++).Value!;
        f.Events.Publish(new FrameUpdate(0));
        Equal(0,f.Backend.Created);
        f.Backend.SceneIdentity = "3:LevelList";
        f.Backend.SongSelectReady = false;
        f.Events.Publish(new GameSceneChanged("MainMenu","LevelList"));
        f.Events.Publish(new FrameUpdate(1));
        f.Backend.SongSelectReady = true;
        f.Events.Publish(new FrameUpdate(1.1));
        Equal(0,f.Backend.Created);
        f.Events.Publish(new FrameUpdate(2));
        Equal(1,f.Backend.LiveWindows);
        var tab=f.Backend.Last.Controls.Single();
        var reads=f.Backend.SceneReads;
        for (int i=0;i<50;i++) f.Events.Publish(new FrameUpdate(3+i));
        Equal(reads,f.Backend.SceneReads);
        tab.UsesNativeActivation=true;
        tab.QueueActivations(); f.Service.Tick();
        Equal(1,calls);
        f.Backend.Last.Expired=true; f.Service.Tick();
        f.Events.Publish(new FrameUpdate(55));
        Equal(1,f.Backend.LiveWindows);
        f.Backend.Last.Controls.Single().QueueActivations();
        f.Backend.SceneIdentity="4:MainMenu";
        f.Events.Publish(new GameSceneChanged("LevelList","MainMenu"));
        f.Service.Tick(); f.Events.Publish(new FrameUpdate(60));
        Equal(0,f.Backend.LiveWindows); Equal(1,calls);
        handle.Dispose();
        f.Backend.SceneIdentity="5:LevelList";
        f.Events.Publish(new GameSceneChanged("MainMenu","LevelList"));
        f.Events.Publish(new FrameUpdate(61));
        Equal(0,f.Backend.LiveWindows);
    }),
    ("Selected-song records preserve null, zero, chart order and reject unrelated or duplicate data", () => {
        var s = new OfficialChartSelectionSnapshot("a",5,7,9,null);
        var a = new OfficialChartScore(new("a","S","Title","EZ"), null);
        var b = new OfficialChartScore(new("b","S","Title","HD"), new("b",0,0,0,0,0));
        var items = new[]{a,b};
        var result = NativeUiInputBackend.CompleteSongScores(s,0,items);
        items[0]=b;
        Check(result.Charts[0].Best==null && result.Charts[1].Best!.Score==0 && result.Charts[0].Chart.Id=="a");
        void Reject(int index, params OfficialChartScore[] rows) =>
            Throws<InvalidOperationException>(()=>NativeUiInputBackend.CompleteSongScores(s,index,rows));
        Reject(-1,a,b); Reject(1,a,b); Reject(0,a,a);
        Reject(0,a,b with { Chart=b.Chart with { SongId="other" } });
        Reject(0,a,b with { Best=b.Best! with { ChartId="a" } });
        Reject(0,a,b with { Best=b.Best! with { RawCompletion=double.NaN } });
        Reject(0,Enumerable.Repeat(a,33).ToArray());
    }),
    ("Original score label reads are opt-in and leave the numeric path available", () => {
        using var f = new Fixture();
        f.Registry.RegisterScoped<IOfficialChartSelectionService>(UiInputCapabilityIds.OfficialChartSelection, c=>f.Service.ForPlugin(c));
        var read = new ModContext(f.Contexts["a"]).Selection;
        var display = new OfficialScoreDisplay("0000000/1000000", "0/48", "0", "0", "0.00%");
        var scores = new OfficialSongScores(new("a", 5, 7, 9, null),
            new[] { new OfficialChartScore(new("a", "S", "Title", "EZ"), null) });
        f.Backend.SongScores = () => Result<OfficialSongScores>.Ok(
            f.Backend.ScoreDisplayRequested ? scores with { Display = display } : scores);
        Check(read.ReadSongScores().Value!.Display is null);
        Check(read.ReadSongScores(includeDisplay: true).Value!.Display == display);
        f.Backend.SongScores = () => f.Backend.ScoreDisplayRequested
            ? Result<OfficialSongScores>.Fail(new(ErrorCode.TargetExpired, "label moved"))
            : Result<OfficialSongScores>.Ok(scores);
        Equal(ErrorCode.TargetExpired, read.ReadSongScores(includeDisplay: true).Error!.Code);
        Check(read.ReadSongScores().Value!.Charts.Single().Best is null);
        Equal(4, f.Backend.SongScoreReads);
    }),
    ("Score reads require the correct thread and a live scope on both sides of the read", () => {
        using var f = new Fixture();
        f.Registry.RegisterScoped<IOfficialChartSelectionService>(UiInputCapabilityIds.OfficialChartSelection, c=>f.Service.ForPlugin(c));
        var read = new ModContext(f.Contexts["a"]).Selection;
        Equal(ErrorCode.WrongThread,Task.Run(()=>read.ReadSongScores()).Result.Error!.Code);
        Equal(ErrorCode.WrongThread,Task.Run(()=>read.ReadSongScores(includeDisplay: true)).Result.Error!.Code);
        Equal(0,f.Backend.SongScoreReads);
        f.Backend.SongScores=()=> {
            f.Host.Disable("a");
            return Result<OfficialSongScores>.Fail(new(ErrorCode.NotReady,"test"));
        };
        Equal(ErrorCode.ScopeExpired,read.ReadSongScores().Error!.Code);
        Equal(ErrorCode.ScopeExpired,read.ReadSongScores().Error!.Code);
        Equal(1,f.Backend.SongScoreReads);
    }),
    ("Original hierarchy reads require Developer access and never scan on idle ticks", () => {
        using var f = new Fixture();
        var view = f.Ui("a");
        Code(ErrorCode.CapabilityUnavailable, view.ReadUiChildren().Error);
        f.Registry.Register<object>(DeveloperCapabilityIds.Inspect, new());
        f.Service.Tick(); f.Service.Tick();
        Code(ErrorCode.WrongThread, Task.Run(() => view.ReadUiChildren()).GetAwaiter().GetResult().Error);
        Code(ErrorCode.InvalidArgument, view.ReadUiChildren(offset: -1).Error);
        Equal(0, f.Backend.TreeReads);
        f.Backend.RejectTree = true;
        Code(ErrorCode.OperationUnsupported, view.ReadUiChildren().Error);
        f.Host.Disable("a");
        Code(ErrorCode.ScopeExpired, view.ReadUiChildren().Error);
        Equal(1, f.Backend.TreeReads); Equal(0, f.Backend.Created);
    }),
    ("UI hierarchy keeps identical sibling names distinct and pages without retaining roots", () => {
        using var f = new Fixture();
        f.Registry.Register<object>(DeveloperCapabilityIds.Inspect, new());
        var view = f.Ui("a");
        var root = view.ReadUiChildren().Value!;
        Equal(2, root.Children.Count);
        Equal(root.Children[0], root.Children[1]);
        Code(ErrorCode.TargetExpired, f.Ui("b").ReadUiChildren(root.Children[0]).Error);
        Code(ErrorCode.TargetExpired, view.ReadUiChildren(root.Children[1] with { }).Error);
        var a = view.ReadUiChildren(root.Children[0]).Value!;
        var b = view.ReadUiChildren(root.Children[1]).Value!;
        Equal(8, a.Children.Count); Equal(11, a.Parent.ChildCount);
        Equal("Node100", a.Children[0].Name); Equal("Node200", b.Children[0].Name);
        Check(!a.Children[2].Active && a.Children[1].Interactable == false);
        var tail = view.ReadUiChildren(b.Parent, 8).Value!;
        Equal(3, tail.Children.Count); Equal(8, tail.Offset); Equal("Node210", tail.Children[2].Name);
        Equal(0, view.ReadUiChildren(tail.Children[2]).Value!.Children.Count);
        Code(ErrorCode.InvalidArgument, view.ReadUiChildren(a.Parent, int.MaxValue).Error);
        var node = a.Children[0];
        for (int depth = 2; depth <= 16; depth++) node = view.ReadUiChildren(node).Value!.Children[0];
        Code(ErrorCode.QuotaExceeded, view.ReadUiChildren(node).Error);
        Equal(f.Backend.TreeItems, f.Backend.TreeReleases);
        Throws<NotSupportedException>(() => ((IList<DeveloperUiNode>)a.Children).Clear());
    }),
    ("Hierarchy rejects changed roots, reentry, scene flips and interrupted native traversal", () => {
        using var f = new Fixture();
        f.Registry.Register<object>(DeveloperCapabilityIds.Inspect, new());
        var view = f.Ui("a");
        var child = view.ReadUiChildren().Value!.Children[0];
        f.Backend.FaultInTree = true;
        Code(ErrorCode.TargetExpired, view.ReadUiChildren(child).Error);
        f.Backend.FaultInTree = false;
        f.Backend.TreeChanged = 10;
        Code(ErrorCode.TargetExpired, view.ReadUiChildren(child).Error);
        f.Backend.TreeChanged = 0;
        ErrorCode? nested = null;
        f.Backend.WhenReadingTree = () => {
            nested = view.ReadUiChildren().Error?.Code;
            f.Backend.SceneIdentity = "2:Other";
        };
        Code(ErrorCode.TargetExpired, view.ReadUiChildren(child).Error); Equal(ErrorCode.Conflict, nested);
        f.Backend.WhenReadingTree = null;
        f.Service.Tick();
        f.Backend.SceneIdentity = "1:MainMenu";
        f.Service.Tick();
        Code(ErrorCode.TargetExpired, view.ReadUiChildren(child).Error);
        Equal(f.Backend.TreeItems, f.Backend.TreeReleases); Equal(0, f.Backend.Created);
    }),
    ("Text status is scoped and detached, without formatting again or reading the scene", () => {
        using var f = new Fixture();
        f.Registry.Register<object>(GameCapabilityIds.Runs, new());
        var a = f.Ui("a"); var b = f.Ui("b");
        int callbacks = 0;
        ErrorCode? reentrant = null;
        Check(a.AddHudSection("live", _ => {
            ++callbacks; reentrant = a.ReadTextSections().Error?.Code;
            return "top\nmiddle\nbottom";
        }).Success);
        Check(a.AddPauseSection("live", _ => "pause").Success);
        Check(b.AddHudSection("live", _ => "one\ntwo").Success);
        Check(a.ReadTextSections().Value!.All(x => x.PluginId == "a" && x.State == UiTextState.Waiting));
        Equal(1, b.ReadTextSections().Value!.Count);
        Code(ErrorCode.CapabilityUnavailable, a.ReadTextSections(true).Error);
        Code(ErrorCode.WrongThread, Task.Run(() => a.ReadTextSections()).GetAwaiter().GetResult().Error);
        f.Registry.Register<object>(DeveloperCapabilityIds.Inspect, new());
        f.BeginHudRun(); f.Service.TickHud(0);
        Equal(ErrorCode.NotReady, reentrant);
        var snapshot = a.ReadTextSections(true).Value!;
        Equal(3, snapshot.Count);
        Check(snapshot is IList<UiTextSectionSnapshot> { IsReadOnly: true });
        Equal(new UiTextSectionSnapshot("b", "live", UiTextLocation.GameplayHud,
            UiTextState.Attached, 2, 1, null), snapshot.Single(x => x.PluginId == "b"));
        Equal(3, snapshot.Single(x => x.PluginId == "a" && x.Location == UiTextLocation.GameplayHud).AttachedLines);
        int sceneReads = f.Backend.SceneReads;
        for (var i = 0; i < 30; i++) Equal(3, a.ReadTextSections(true).Value!.Count);
        Equal(sceneReads, f.Backend.SceneReads); Equal(1, f.SampleCount); Equal(1, callbacks);
        Equal(1, f.Backend.Attempts); Equal(0, f.Backend.TreeReads);
        f.Playing = f.Playing!.Value with { Paused = true };
        f.Counters = f.Counters! with { Paused = true, IsPlaying = false };
        f.Service.TickHud(.01);
        Equal(UiTextLocation.PauseMenu, a.ReadTextSections(true).Value!.Single(x => x.State == UiTextState.Attached).Location);
        Equal(UiTextState.Waiting, b.ReadTextSections().Value!.Single().State);
        f.Host.Disable("b");
        Code(ErrorCode.ScopeExpired, b.ReadTextSections().Error);
        Equal(2, a.ReadTextSections(true).Value!.Count);
        Equal(UiTextState.Attached, snapshot.Single(x => x.PluginId == "b").State);
        f.Playing = null; f.Service.TickHud(.02);
        Check(a.ReadTextSections().Value!.All(x => x.State == UiTextState.Waiting && x.AttachedLines == 0));
    }),
    ("HUD waits for the lifecycle when native pause or resume lands first", () => {
        using var f = new Fixture();
        f.Registry.Register<object>(GameCapabilityIds.Runs, new());
        var view = f.Ui("a");
        Check(view.AddHudSection("playing", _ => "live").Success);
        Check(view.AddPauseSection("paused", _ => "pause").Success);
        f.BeginHudRun(); f.Service.TickHud(0);
        Equal("live", f.Backend.HudText);
        for (int i = 0; i < 20; i++)
        {
            bool paused = i % 2 == 0;
            double at = i + .25;
            f.Backend.NativePaused = paused;
            f.Service.TickHud(at);
            Equal(null, f.Backend.HudText);
            Check(view.ReadTextSections().Value!.All(x => x.State == UiTextState.Waiting && x.AttachedLines == 0));
            int attempts = f.Backend.Attempts;
            f.Service.TickHud(at + .001);
            Equal(attempts, f.Backend.Attempts);
            f.Playing = f.Playing!.Value with { Paused = paused };
            f.Counters = f.Counters! with { Paused = paused, IsPlaying = !paused };
            f.Service.TickHud(at + .01);
            Equal(paused ? "pause" : "live", f.Backend.HudText);
            Equal(paused, f.Backend.OnPause);
            Equal(1, view.ReadTextSections().Value!.Count(x => x.State == UiTextState.Attached));
        }
        Equal(21, f.Backend.HudMounts); Equal(20, f.Backend.HudReleases);
        Check(!f.Log.Messages.Any(m => m.Contains("Original gameplay HUD")));
        f.Playing = null; f.Service.TickHud(20);
        Equal(21, f.Backend.HudReleases);
    }),
    ("HUD reports persistent native drift and does not carry it into a retry", () => {
        using var f = new Fixture();
        f.Registry.Register<object>(GameCapabilityIds.Runs, new());
        var view = f.Ui("a");
        Check(view.AddHudSection("live", _ => "live").Success);
        f.Backend.NativePaused = true;
        f.BeginHudRun(); f.Service.TickHud(0);
        Equal(UiTextState.Waiting, view.ReadTextSections().Value!.Single().State);
        f.Service.TickHud(.25);
        Equal(UiTextState.Unavailable, view.ReadTextSections().Value!.Single().State);
        Equal(1, f.Log.Messages.Count(m => m.Contains("Original gameplay HUD unavailable.")));
        f.Service.TickHud(.5);
        Equal(2, f.Backend.Attempts); Equal(0, f.Backend.HudMounts);
        f.BeginHudRun("retry"); f.Service.TickHud(.51);
        Equal(UiTextState.Waiting, view.ReadTextSections().Value!.Single().State);
        f.Backend.NativePaused = false; f.Service.TickHud(.77);
        Equal("live", f.Backend.HudText);
        Equal(UiTextState.Attached, view.ReadTextSections().Value!.Single().State);
    }),
    ("Text status separates formatter and layout failures and clears them on recovery", () => {
        using var f = new Fixture();
        f.Registry.Register<object>(GameCapabilityIds.Runs, new());
        var ui = f.Ui("a");
        string? value = " ";
        Check(ui.AddHudSection("one", _ => value).Success);
        Check(ui.AddHudSection("broken", _ => throw new InvalidOperationException("private")).Success);
        Check(ui.AddHudSection("invalid", _ => "<b>x</b>").Success);
        UiTextSectionSnapshot Read(string id) => ui.ReadTextSections().Value!.Single(x => x.Id == id);
        f.BeginHudRun(); f.Service.TickHud(0);
        Equal(UiTextState.Hidden, Read("one").State);
        Equal(UiTextState.FormatFailed, Read("broken").State);
        Equal(ErrorCode.InternalError, Read("broken").FailureCode);
        Equal(ErrorCode.InvalidArgument, Read("invalid").FailureCode);
        value = "ok"; f.Backend.FailHudMount = true;
        f.Service.TickHud(.25);
        Equal(new UiTextSectionSnapshot("a", "one", UiTextLocation.GameplayHud,
            UiTextState.Unavailable, 1, 0, ErrorCode.InternalError), Read("one"));
        Equal(UiTextState.FormatFailed, Read("broken").State);
        f.Backend.FailHudMount = false; f.Service.TickHud(2);
        Equal(UiTextState.Unavailable, Read("one").State); Equal(1, f.Backend.Attempts);
        f.Service.TickHud(2.25);
        Equal(UiTextState.Attached, Read("one").State); Equal(null, Read("one").FailureCode);
        f.Counters = null; f.Service.TickHud(2.5);
        Equal(UiTextState.Waiting, Read("one").State);
    }),
    ("Stock result text status records fit and respects exact LOCAL popup lifetimes", () => {
        using var f = new Fixture();
        var ui = f.Service.ForPlugin(f.Contexts["a"]);
        var result = new RunFinished(null, "test", 800, .9, 8, 1, 0, 1, false, false);
        int calls = 0;
        var first = ui.AddResultSection("first", _ => { ++calls; return new string('x', 30); }).Value!;
        Check(ui.AddResultSection("second", _ => "too long for the remaining popup space").Success);
        Check(ui.AddResultSection("hidden", _ => null).Success);
        Check(ui.AddResultSection("error", _ => "bad\ntext").Success);
        UiTextSectionSnapshot Read(string id) => ui.ReadTextSections().Value!.Single(x => x.Id == id);
        f.Result = result; f.Service.Tick();
        Equal(UiTextState.Attached, Read("first").State);
        Equal(UiTextState.OutOfSpace, Read("second").State);
        Equal(UiTextState.Hidden, Read("hidden").State);
        Equal(ErrorCode.InvalidArgument, Read("error").FailureCode);
        f.Result = null; f.Service.Tick();
        Equal(UiTextState.Waiting, Read("first").State);
        Equal(new string('x', 30), ui.PrepareLocalSummary(result, out var popup));
        Equal(UiTextState.Waiting, Read("first").State);
        popup!.Publish(local: true, ErrorCode.ObservationUnavailable);
        Equal(new UiTextSectionSnapshot("a", "first", UiTextLocation.LocalResult,
            UiTextState.Unavailable, 1, 0, ErrorCode.ObservationUnavailable), Read("first"));
        ui.PrepareLocalSummary(result, out var replacement);
        replacement!.Publish(local: true, null); popup.Dispose();
        Equal(UiTextState.Attached, Read("first").State);
        Equal(UiTextLocation.LocalResult, Read("first").Location);
        Equal(1, calls);
        first.Dispose();
        Check(ui.AddResultSection("first", _ => "new registration").Success);
        Equal(UiTextState.Waiting, Read("first").State);
        Equal(UiTextState.OutOfSpace, Read("second").State);
        replacement.Dispose();
        Equal(UiTextLocation.Result, Read("first").Location);
        Check(ui.ReadTextSections().Value!.All(x => x.State == UiTextState.Waiting));
    }),
    ("Result readback failure is unavailable until a new original result attaches", () => {
        using var f = new Fixture();
        var ui = f.Ui("a");
        Check(ui.AddResultSection("timing", _ => "Slow 1").Success);
        f.Backend.FailResultMount = true;
        f.Result = new(null, "one", 800, .9, 8, 1, 0, 1, false, false);
        f.Service.Tick();
        var unavailable = ui.ReadTextSections().Value!.Single();
        Equal(UiTextState.Unavailable, unavailable.State);
        Equal(ErrorCode.InternalError, unavailable.FailureCode);
        Equal(0, unavailable.AttachedLines); Equal(0, f.Backend.ResultMounts);
        f.Backend.FailResultMount = false;
        f.Result = new(null, "two", 900, 1, 9, 1, 0, 0, false, false);
        f.Service.Tick();
        Equal(new UiTextSectionSnapshot("a", "timing", UiTextLocation.Result,
            UiTextState.Attached, 1, 1, null), ui.ReadTextSections().Value!.Single());
        Equal(1, f.Backend.ResultMounts); Equal(0, f.Backend.Created);
    }),
    ("Gameplay HUD uses the original side margin only", () => {
        Equal((40f, 40f, 480f, 120f), NativeUiInputBackend.HudBounds(1920, 1080, 607.5f, 30, 40));
        Equal(245f, NativeUiInputBackend.HudBounds(1250, 960, 600, 30, 40).Width);
        Throws<InvalidOperationException>(() => NativeUiInputBackend.HudBounds(1080, 1920, 1080, 30, 40));
        Throws<InvalidOperationException>(() => NativeUiInputBackend.HudBounds(1920, float.NaN, 600, 30, 40));
        Throws<InvalidOperationException>(() => NativeUiInputBackend.HudBounds(1920, 1080, 600, 0, 40));
    }),
    ("Narrow HUDs stay on screen and paused status keeps clear of the button column", () => {
        Equal((200f, 80f, 420f, 120f), NativeUiInputBackend.HudBounds(1920, 1080, 600, 30, 40, 1600, 1000));
        Throws<InvalidOperationException>(() => NativeUiInputBackend.HudBounds(1920, 1080, 600, 30, 40, 1100, 900));
        var bounds = NativeUiInputBackend.PauseBounds(550, 80, 53, -62.7f, 550, 388);
        Check(bounds.Y > 130 && bounds.Width == 550 && bounds.Height == 144);
        Throws<InvalidOperationException>(() => NativeUiInputBackend.PauseBounds(550, 80, 53, -62.7f, 380, 388));
        Throws<InvalidOperationException>(() => NativeUiInputBackend.PauseBounds(550, 80, 53, float.NaN, 550, 388));
    }),
    ("Pause sections own an independent slot and only run during a verified pause", () => {
        using var f = new Fixture();
        f.Registry.Register<object>(GameCapabilityIds.Runs, new());
        f.BeginHudRun();
        int reads = 0;
        var ui = f.Ui("a");
        var pause = ui.AddPauseSection("info", x => { ++reads; return $"Paused {x.Live!.Combo}"; });
        Check(pause.Success);
        Code(ErrorCode.Conflict, ui.AddPauseSection("info", _ => "duplicate").Error);
        f.Service.TickHud(0); Equal(0, f.SampleCount);
        Check(ui.AddHudSection("info", _ => "playing").Success);
        f.Service.TickHud(.01); Equal("playing", f.Backend.HudText);
        f.Playing = f.Playing!.Value with { Paused = true };
        f.Service.TickHud(.02); Equal(null, f.Backend.HudText); Equal(0, reads);
        f.Counters = f.Counters! with { Paused = true, IsPlaying = false };
        f.Service.TickHud(.3); Equal("Paused 8", f.Backend.HudText); Equal(1, reads);
        Check(f.Backend.OnPause);
        f.BeginHudRun();
        f.Service.TickHud(.31); Equal("playing", f.Backend.HudText); Check(!f.Backend.OnPause);
        pause.Value!.Dispose(); Equal("playing", f.Backend.HudText);
        f.Playing = f.Playing!.Value with { Paused = true };
        f.Service.TickHud(.32); Equal(null, f.Backend.HudText); Equal(1, reads);
        Equal(3, f.Backend.HudMounts); Equal(3, f.Backend.HudReleases);
    }),
    ("One HUD sample is shared even when no overlay or input is active", () => {
        using var f = new Fixture();
        f.Backend.HasPendingInput = false;
        var a = new ModContext(f.Contexts["a"]).UI;
        Code(ErrorCode.CapabilityUnavailable, a.AddHudSection("live", _ => "test").Error);
        f.Registry.Register<object>(AdapterOperationCapabilityIds.RunRead, new());
        Check(a.AddHudSection("live", x => $"{x.RunId}\r\nCombo {x.Live!.Combo}\nBest 9").Success);
        Code(ErrorCode.Conflict, a.AddHudSection("live", _ => "duplicate").Error);
        Check(f.Ui("b").AddHudSection("live", _ => "other\nextra").Success);
        f.Service.Tick(); Equal(0, f.SampleCount);
        f.BeginHudRun();
        f.Service.TickHud(0); f.Service.TickHud(.249);
        Equal("one\nCombo 8\nBest 9\nother", f.Backend.HudText);
        Equal(1, f.SampleCount);
        f.Service.TickHud(.25); Equal(2, f.SampleCount); Equal(1, f.Backend.HudMounts);
        f.Playing = null; f.Service.TickHud(.26); Equal(null, f.Backend.HudText);
        f.BeginHudRun(); f.Service.TickHud(.27); Equal(2, f.Backend.HudMounts);
        f.BeginHudRun("retry"); f.Service.TickHud(.28);
        Equal(3, f.Backend.HudMounts); Equal("retry\nCombo 8\nBest 9\nother", f.Backend.HudText);
        f.Backend.Expired = true; f.Service.TickHud(.55); Equal(4, f.Backend.HudMounts);
        f.Host.Disable("a"); Equal(null, f.Backend.HudText);
        f.Service.Tick(); Equal("other\nextra", f.Backend.HudText);
        Check(!a.AddHudSection("later", _ => "stale").Success);
        f.Host.Disable("b"); Equal(null, f.Backend.HudText);
        f.Service.Tick(); Equal(6, f.SampleCount);
        Equal(f.Backend.HudMounts, f.Backend.HudReleases); Equal(0, f.Backend.Created);
    }),
    ("Gameplay HUD drops unknown, paused and stale snapshots and rechecks after formatting", () => {
        using var f = new Fixture();
        f.Registry.Register<object>(GameCapabilityIds.Runs, new());
        f.BeginHudRun();
        int reads = 0;
        Check(f.Ui("a").AddHudSection("live", x => {
            reads++; f.Service.TickHud(100); f.BeginHudRun("changed"); return x.RunId;
        }).Success);
        var current = f.Counters!;
        double now = 0;
        foreach (var invalid in new GameStateSnapshot?[] { null, current with { SessionId = "other" },
            current with { SceneGeneration = 9 }, current with { RunId = "old" }, current with { Live = null },
            current with { Paused = true }, current with { Paused = null }, current with { IsPlaying = false },
            current with { Scene = "LevelList" } })
        {
            f.Counters = invalid; f.Service.TickHud(++now);
        }
        Equal(0, reads);
        f.Counters = current; f.Service.TickHud(++now);
        Equal(1, reads); Equal(0, f.Backend.Attempts);
        f.Service.TickHud(++now); Equal("changed", f.Backend.HudText);
        f.Service.Dispose(); Equal(1, f.Backend.HudReleases);
    }),
    ("HUD isolates failed formatters, callback disposal and missing original layouts", () => {
        using var f = new Fixture();
        var a = f.Ui("a");
        f.Registry.Register<object>(GameCapabilityIds.Runs, new()); f.BeginHudRun();
        f.Backend.SupportsHudSections = false;
        Code(ErrorCode.OperationUnsupported, a.AddHudSection("live", _ => "x").Error);
        f.Backend.SupportsHudSections = true;
        Code(ErrorCode.InvalidArgument, a.AddHudSection("bad/id", _ => "x").Error);
        IDisposable? remove = null;
        remove = a.AddHudSection("remove", _ => { remove!.Dispose(); return "stale"; }).Value!;
        var bad = "a\nb\nc\nd";
        Check(a.AddHudSection("bad", _ => bad).Success);
        Check(a.AddHudSection("broken", _ => throw new Exception()).Success);
        Check(f.Ui("b").AddHudSection("live", _ => "working").Success);
        Code(ErrorCode.QuotaExceeded, a.AddHudSection("over", _ => "x").Error);
        f.Service.TickHud(0); Equal(0, f.Backend.Attempts);
        f.Backend.FailHudMount = true;
        f.Service.TickHud(.1); Equal(1, f.Backend.Attempts);
        f.Backend.FailHudMount = false; f.Service.TickHud(2); Equal(1, f.Backend.Attempts);
        f.Service.TickHud(2.1); Equal("working", f.Backend.HudText);
        bad = new string('a', 45); f.Service.TickHud(3); Equal("working", f.Backend.HudText);
        bad = "<b>rich</b>"; f.Service.TickHud(4); Equal("working", f.Backend.HudText);
        bad = "plain"; f.Service.TickHud(5); Equal("plain\nworking", f.Backend.HudText);
        Equal(0, f.Backend.Created);
    }),
    ("Result sections use actual counts, share one stock label and release on disable", () => {
        using var f = new Fixture();
        var author = new ModContext(f.Contexts["a"]);
        var other = new ModContext(f.Contexts["b"]);
        Check(!author.Results.AddSection("timing", _ => "no source").Success);
        f.Registry.Register<object>(GameCapabilityIds.Runs, new());
        int reads = 0;
        var first = author.Results.AddSection("timing", r => {
            reads++;
            return r.Timing is { } t ? $"Fast {t.Fast}  Late {t.Late}" : "No timing";
        });
        Check(first.Success);
        Check(!author.Results.AddSection("timing", _ => "duplicate").Success);
        Check(other.Results.AddSection("timing", r => $"Score {r.Score}").Success);
        f.Backend.HasPendingInput = false;
        f.Service.Tick(); Equal(0, reads);
        f.Result = new(null, "test", 800, .9, 8, 1, 0, 1, false, false)
            { Timing = RizToolbox.Adapter.ResultTimingReader.FromCounts(3, 0) };
        for (int i = 0; i < 30; ++i) f.Service.Tick();
        Equal(1, reads); Equal(1, f.Backend.ResultMounts); Equal(0, f.Backend.Created);
        Equal("Fast 3  Late 0   Score 800", f.Backend.Label);
        f.Result = null; f.Service.Tick(); Equal(null, f.Backend.Label);
        f.Result = new(null, "test", 900, 1, 9, 1, 0, 0, false, false)
            { Timing = RizToolbox.Adapter.ResultTimingReader.FromCounts(0, -1) };
        f.Service.Tick(); Equal("No timing   Score 900", f.Backend.Label);
        Equal(2, reads);
        f.Host.Disable("a"); Equal(null, f.Backend.Label);
        f.Service.Tick(); Equal("Score 900", f.Backend.Label);
        Check(!author.Results.AddSection("z", _ => "stale").Success);
        first.Value!.Dispose();
        f.Host.Disable("b"); Equal(null, f.Backend.Label); Equal(f.Backend.ResultMounts, f.Backend.ResultReleases);
    }),
    ("Summary formatter failures, reentrancy and unsupported layouts are isolated without a window", () => {
        using var f = new Fixture();
        var a = f.Ui("a");
        f.Backend.SupportsResultSections = false;
        Equal(ErrorCode.OperationUnsupported, a.AddResultSection("bad", _ => "x").Error!.Code);
        f.Backend.SupportsResultSections = true;
        Check(a.AddResultSection("broken", _ => throw new Exception("formatter")).Success);
        Check(a.AddResultSection("invalid", _ => "<b>hidden</b>").Success);
        Check(a.AddResultSection("control", _ => "x\ny").Success);
        IDisposable? once = null;
        once = a.AddResultSection("reentrant", _ => { once!.Dispose(); return "removed"; }).Value;
        Check(f.Ui("b").AddResultSection("ok", _ => "ok").Success);
        f.Result = new(null, null, 0, 0, 0, 0, 0, 0, false, false);
        f.Service.Tick(); f.Service.Tick();
        Equal("ok", f.Backend.Label); Equal(0, f.Backend.Created);
        Equal(1, f.Log.Messages.Count(m => m.Contains("broken")));
        var view = f.Service.ForPlugin(f.Contexts["b"]);
        Equal("ok", view.PrepareLocalSummary(f.Result, out var pending));
        pending!.Dispose();
        Equal(UiTextLocation.Result, view.ReadTextSections().Value!.Single().Location);
        Equal(UiTextState.Attached, view.ReadTextSections().Value!.Single().State);
        f.Service.Dispose(); Equal(null, f.Backend.Label);
    }),
    ("An idle UI without windows skips scene probes and opens its first window in the current scene", () => {
        using var f = new Fixture(); var ui = f.Ui("a");
        f.Backend.HasPendingInput = false;
        int before = f.Backend.SceneReads;
        for (int i = 0; i < 64; ++i) f.Service.Tick();
        f.Backend.SceneIdentity = "2:LevelList"; f.Service.Tick();
        Equal(before, f.Backend.SceneReads);
        var panel = ui.CreateWindow(Window()).Value!;
        f.Service.Tick(); Check(panel.IsAlive); Equal(1, f.Backend.Last.Layouts);
        f.Backend.SceneIdentity = "3:Level"; f.Service.Tick(); Check(!panel.IsAlive);
    }),
    ("First input after idle only survives if captured in the current scene", () => {
        using var f = new Fixture(); f.Backend.Edges = new();
        int pressed = 0;
        Check(f.Input("a").Register(Action("first", "F1"), _ => pressed++).Success);
        f.Backend.HasPendingInput = false;
        f.Backend.SceneIdentity = "2:LevelList"; f.Service.Tick();
        f.Backend.HasPendingInput = true;
        f.Backend.CapturedInputScene = "2:LevelList"; f.Backend.QueueInput(1, "F1");
        f.Service.Tick(); Equal(1, pressed);
        f.Backend.QueueInput(2, "F1"); f.Backend.SceneIdentity = "3:MainMenu";
        f.Service.Tick(); Equal(1, pressed);
        f.Backend.QueueInput(3, "F1"); f.Service.Tick(); Equal(1, pressed);
        f.Backend.CapturedInputScene = "3:MainMenu"; f.Backend.QueueInput(4, "F1");
        f.Service.Tick(); Equal(2, pressed);
    }),
    ("Idle and keyboard-only frames keep window layout without pointer hit testing", () => {
        using var f = new Fixture(); var panel = f.Ui("a").CreateWindow(Window()).Value!;
        var native = f.Backend.Last;
        var pointer = new UiPoint(100, 110);
        f.Backend.Frame = Empty() with { Pointer = pointer }; f.Service.Tick();
        f.Backend.Frame = Empty() with { Pointer = pointer, Pressed = new[] { new InputBinding(InputDeviceKind.Keyboard, "F8") } };
        f.Service.Tick(); Equal(0, native.HitTests); Equal(2, native.Layouts);
        f.Mouse(true, false, pointer); f.Mouse(false, true, pointer);
        Equal(2, native.HitTests); Check(panel.IsAlive);
        var right = new InputBinding(InputDeviceKind.Mouse, "Right"); int clicks = 0;
        Check(f.Input("a").Register(new("right", right), _ => ++clicks).Success);
        f.Backend.Frame = Empty() with { Pointer = pointer, Pressed = new[] { right } }; f.Service.Tick();
        Equal(3, native.HitTests); Equal(0, clicks);
        f.Backend.Frame = Empty() with { Pointer = new UiPoint(600, 600), Pressed = new[] { right } }; f.Service.Tick();
        Equal(4, native.HitTests); Equal(1, clicks);
    }),
    ("Idle queued backend still handles first edge, window updates and scene retirement", () => {
        using var f = new Fixture(); var input = f.Input("a"); int pressed = 0;
        var handle = input.Register(Action("idle", "F1"), _ => pressed++).Value!;
        f.Backend.HasPendingInput = false;
        var before = f.Backend.Captures;
        f.Service.Tick(); f.Service.Tick();
        Equal(before, f.Backend.Captures);
        f.Backend.HasPendingInput = true;
        f.Press("F1"); Equal(1, pressed); Equal(before + 1, f.Backend.Captures);
        handle.Dispose(); f.Backend.HasPendingInput = false;
        var panel = f.Ui("a").CreateWindow(Window()).Value!;
        f.Service.Tick(); Equal(before + 2, f.Backend.Captures);
        f.Backend.SceneIdentity = "2:MainMenu";
        f.Service.Tick(); Check(!panel.IsAlive); Equal(before + 2, f.Backend.Captures);
    }),
    ("Immutable input binding snapshots refresh on register, rebind and dispose", () => {
        using var f = new Fixture(); var input = f.Input("a");
        var empty = input.GetBindings();
        var handle = input.Register(Action("idle", "F1"), _ => { }).Value!;
        var previous = input.GetBindings();
        Check(handle.Rebind(new(InputDeviceKind.Keyboard, "F2")).Success);
        Equal("F2", input.GetBindings().Single().Binding.Control);
        Equal("F1", previous.Single().Binding.Control); Equal(0, empty.Count);
        handle.Dispose(); Equal(0, input.GetBindings().Count);
    }),
    ("Two plugin contexts own identical local window/control IDs independently", () => {
        using var f = new Fixture(); var a = f.Ui("a").CreateWindow(Window()).Value!; var b = f.Ui("b").CreateWindow(Window()).Value!;
        Equal("a/panel", a.Id); Equal("b/panel", b.Id);
        Check(a.AddLabel(Control()).Success && b.AddLabel(Control()).Success); Check(!a.AddLabel(Control()).Success);
        f.Host.Disable("a"); Check(!a.IsAlive && b.IsAlive); Equal(1, f.Backend.LiveWindows);
    }),
    ("Window duplicates and unknown or absent mounts refuse before native creation", () => {
        using var f = new Fixture(); var ui = f.Ui("a"); Check(ui.CreateWindow(Window()).Success);
        Code(ErrorCode.Conflict, ui.CreateWindow(Window()).Error);
        Code(ErrorCode.OperationUnsupported, ui.CreateWindow(Window("unknown") with { MountId = "not-a-mount" }).Error);
        f.Backend.MenuReady = false; Code(ErrorCode.TargetMissing, ui.CreateWindow(Window("menu") with { MountId = UiMountIds.MainMenu }).Error); Equal(1, f.Backend.Created);
    }),
    ("Invalid rectangles fonts themes and oversized text cannot reach native writes", () => {
        using var f = new Fixture(); var ui = f.Ui("a");
        Code(ErrorCode.InvalidArgument, ui.CreateWindow(Window() with { Layout = new(new(float.NaN, 0, 100, 100)) }).Error);
        Code(ErrorCode.OperationUnsupported, ui.CreateWindow(Window() with { Theme = new("arbitrary.ttf") }).Error);
        Code(ErrorCode.OperationUnsupported, ui.CreateWindow(Window() with { Theme = new(Foreground: new(2, 0, 0, 1)) }).Error);
        Equal(0, f.Backend.Created); var window = ui.CreateWindow(Window()).Value!;
        Code(ErrorCode.InvalidArgument, window.AddTextField(Control() with { Text = "too long" }, characterLimit: 2).Error);
        Code(ErrorCode.InvalidArgument, window.AddLabel(Control() with { Rect = new(490, 0, 100, 20) }).Error); Equal(0, f.Backend.Last.Controls.Count);
    }),
    ("Control focus and native text polling use the production service path", () => {
        using var f = new Fixture(); var window = f.Ui("a").CreateWindow(Window()).Value!; var values = new List<string>();
        var text = window.AddTextField(Control(), values.Add).Value!; Check(text.Focus().Success); Check(f.Input("a").GetFocusStack().Single().TextEditing);
        f.Backend.Last.Controls.Single().Text = "typed"; f.Service.Tick(); f.Service.Tick(); Equal(1, values.Count); Equal("typed", values[0]);
        Check(text.SetText("programmatic").Success); f.Service.Tick(); Equal(1, values.Count);
    }),
    ("Window actions can bind through a different capability view of the same real plugin scope", () => {
        using var f = new Fixture(); f.Ui("a").CreateWindow(Window());
        Check(f.Input("a").Register(Action("key", "F1") with { WindowId = "panel" }, _ => { }).Success);
        var child = f.Contexts["a"].CreateScope("sibling"); var childInput = child.GetService<IInputActionService>(UiInputCapabilityIds.Actions).Service!;
        Code(ErrorCode.TargetMissing, childInput.Register(Action("other", "F2") with { WindowId = "panel" }, _ => { }).Error);
    }),
    ("Duplicate actions and overlapping bindings identify every existing owner", () => {
        using var f = new Fixture(); Check(f.Input("a").Register(Action("same", "F1", InputActionContext.Menu), _ => { }).Success);
        Check(f.Input("b").Register(Action("same", "F1", InputActionContext.Gameplay), _ => { }).Success);
        var conflict = f.Input("a").Register(Action("global", "F1"), _ => { }); Code(ErrorCode.Conflict, conflict.Error);
        Check(conflict.Error!.Message.Contains("a:a/same") && conflict.Error.Message.Contains("b:b/same"));
        Code(ErrorCode.Conflict, f.Input("a").Register(Action("same", "F2"), _ => { }).Error); Equal(2, f.Input("a").GetBindings().Count);
    }),
    ("Failed rebind is atomic and successful rebind changes the polled production binding", () => {
        using var f = new Fixture(); int a = 0, b = 0;
        var first = f.Input("a").Register(Action("first", "F1"), _ => a++).Value!;
        f.Input("b").Register(Action("second", "F2"), _ => b++);
        Code(ErrorCode.Conflict, first.Rebind(new(InputDeviceKind.Keyboard, "F2")).Error);
        f.Press("F1"); Equal(1, a); Equal(0, b); Check(first.Rebind(new(InputDeviceKind.Keyboard, "F3")).Success);
        f.Press("F1"); f.Press("F3"); Equal(2, a); Equal("F3", f.Input("a").GetBindings().Single(x => x.PluginId == "a").Binding.Control);
    }),
    ("Keyboard mouse and gamepad are independently declared; unmapped devices are refused", () => {
        using var f = new Fixture(); var input = f.Input("a");
        Equal(InputSupport.Unsupported, input.GetDevices().Single(x => x.Device == InputDeviceKind.Gamepad).Support);
        Code(ErrorCode.OperationUnsupported, input.Register(new("pad", new(InputDeviceKind.Gamepad, "A")), _ => { }).Error);
        Code(ErrorCode.OperationUnsupported, input.Register(Action("chord", "Ctrl+F1"), _ => { }).Error);
        Check(input.Register(new("mouse", new(InputDeviceKind.Mouse, "Left")), _ => { }).Success);
        f.Backend.KeyboardReady = false; Code(ErrorCode.OperationUnsupported, input.Register(Action("key", "F1"), _ => { }).Error);
        Check(input.Register(new("right", new(InputDeviceKind.Mouse, "Right")), _ => { }).Success);
    }),
    ("Current device removal and disable skip raw reads and recover without changing device state", () => {
        var addedReads = 0; var enabledReads = 0; var controlReads = 0;
        bool added = true, enabled = true;
        NativeUiInputBackend.DeviceSample Capture(bool present = true) => NativeUiInputBackend.CaptureDevice(present,
            () => { addedReads++; return added; }, () => { enabledReads++; return enabled; }, () => controlReads++);
        var initial = Capture(); Equal(InputSupport.RuntimeAvailable, NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, initial).Support);
        Equal(1, controlReads);
        enabled = false; var disabled = Capture();
        Equal(InputSupport.SymbolVerified, NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, disabled).Support);
        Check(NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, disabled).Reason!.Contains("disabled"));
        Equal(1, controlReads); Equal(2, addedReads); Equal(2, enabledReads);
        added = false; var removed = Capture();
        Check(NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, removed).Reason!.Contains("not added"));
        Equal(1, controlReads); Equal(3, addedReads); Equal(2, enabledReads);
        var missing = Capture(false); Check(NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, missing).Reason!.Contains("is null"));
        Equal(3, addedReads); Equal(2, enabledReads); Equal(1, controlReads);
        added = enabled = true; var recovered = Capture();
        Equal(InputSupport.RuntimeAvailable, NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, recovered).Support);
        Equal(2, controlReads); Equal(4, addedReads); Equal(3, enabledReads);
    }),
    ("Device availability requires a successful fresh capture and remains independent by device", () => {
        var unsampled = NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, default);
        Equal(InputSupport.SymbolVerified, unsampled.Support); Check(unsampled.Reason!.Contains("not been sampled"));
        var sample = NativeUiInputBackend.CaptureDevice(true, () => true, () => true, () => { });
        Equal(InputSupport.RuntimeAvailable, NativeUiInputBackend.DeviceStatus(InputDeviceKind.Keyboard, sample).Support);
        // Capture starts from default each frame. A failing capture cannot reuse the prior successful value.
        sample = NativeUiInputBackend.TryCaptureDevice(() => NativeUiInputBackend.CaptureDevice(true, () => true, () => true,
            () => throw new IOException("fixture control read failure")), out var failure);
        Equal(InputSupport.SymbolVerified, NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, sample, captureFailure: failure).Support);
        Check(NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, sample, captureFailure: failure).Reason!.Contains("IOException"));
        var keyboard = NativeUiInputBackend.CaptureDevice(true, () => true, () => true, () => { });
        var mouse = NativeUiInputBackend.CaptureDevice(true, () => true, () => false, () => throw new InvalidOperationException("Disabled mouse must not read controls."));
        Equal(InputSupport.RuntimeAvailable, NativeUiInputBackend.DeviceStatus(InputDeviceKind.Keyboard, keyboard).Support);
        Equal(InputSupport.SymbolVerified, NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, mouse).Support);
        Check(NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, mouse).Reason!.Contains("disabled"));
        foreach (var partial in new[] {
            new NativeUiInputBackend.DeviceSample(false, true, true, true, true),
            new NativeUiInputBackend.DeviceSample(true, false, true, true, true),
            new NativeUiInputBackend.DeviceSample(true, true, false, true, true),
            new NativeUiInputBackend.DeviceSample(true, true, true, false, true),
            new NativeUiInputBackend.DeviceSample(true, true, true, true, false) })
            Check(NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, partial).Support != InputSupport.RuntimeAvailable);
    }),
    ("Temporary native root state and control read failures retry and recover on the next capture", () => {
        foreach (var stage in new[] { "root", "added", "enabled", "control", "root-cleanup" })
        {
            var calls = 0; var controls = 0;
            NativeUiInputBackend.DeviceSample Read()
            {
                calls++; var failing = calls == 1;
                if (failing && stage == "root") throw new InvalidOperationException("fixture native root failure");
                var result = NativeUiInputBackend.CaptureDevice(true,
                    () => failing && stage == "added" ? throw new IOException("fixture device state failure") : true,
                    () => failing && stage == "enabled" ? throw new IOException("fixture device state failure") : true,
                    () => { controls++; if (failing && stage == "control") throw new InvalidOperationException("fixture native control failure"); });
                if (failing && stage == "root-cleanup") throw new InvalidOperationException("fixture native root cleanup failure");
                return result;
            }
            var first = NativeUiInputBackend.TryCaptureDevice(Read, out var failure);
            Check(!first.CaptureSucceeded && failure is not null);
            var refused = NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, first, captureFailure: failure);
            Equal(InputSupport.SymbolVerified, refused.Support); Check(refused.Reason!.Contains("retry next frame"));
            var second = NativeUiInputBackend.TryCaptureDevice(Read, out failure);
            Check(second.CaptureSucceeded && failure is null); Equal(2, calls);
            Equal(InputSupport.RuntimeAvailable, NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, second, captureFailure: failure).Support);
            Equal(stage is "control" or "root-cleanup" ? 2 : 1, controls);
        }
    }),
    ("Permanent symbol failures remain unsupported while temporary device failures do not affect the other device", () => {
        var keyboard = NativeUiInputBackend.TryCaptureDevice(() => NativeUiInputBackend.CaptureDevice(true, () => true, () => true, () => { }), out var keyboardFailure);
        var mouse = NativeUiInputBackend.TryCaptureDevice(() => throw new IOException("native-address-private-fixture"), out var mouseFailure);
        var healthy = NativeUiInputBackend.DeviceStatus(InputDeviceKind.Keyboard, keyboard, captureFailure: keyboardFailure);
        var temporary = NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, mouse, captureFailure: mouseFailure);
        Equal(InputSupport.RuntimeAvailable, healthy.Support); Equal(InputSupport.SymbolVerified, temporary.Support);
        Check(!temporary.Reason!.Contains("native-address-private-fixture")); Check(temporary.Reason.Contains("IOException"));
        var unsupported = NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, keyboard, "InputDevice.get_enabled signature differs.", mouseFailure);
        Equal(InputSupport.Unsupported, unsupported.Support); Equal("InputDevice.get_enabled signature differs.", unsupported.Reason);
        // A stale successful sample cannot override this frame's failure either.
        Equal(InputSupport.SymbolVerified, NativeUiInputBackend.DeviceStatus(InputDeviceKind.Mouse, keyboard, captureFailure: mouseFailure).Support);
    }),
    ("After-input collector copies only declared actions and drains ordered updates once", () => {
        using var collector = new InputUpdateEdgeCollector();
        var key = new InputBinding(InputDeviceKind.Keyboard, "F8");
        var owners = new List<InputBindingOwner> { new("a", "a/f8", key, InputActionContext.Global, null) };
        Check(collector.Add(1, 16, owners, new[] { new InputBinding(InputDeviceKind.Keyboard, "F9") }, null, false, false, 10));
        Equal(0, collector.Pending);
        Check(collector.Add(2, 16, owners, new[] { key }, null, false, false, 11));
        owners.Clear();
        var first = collector.Drain(); Equal(1, first.Count); Equal("a/f8", first[0].Actions.Single().Owner.ActionId);
        Equal(2L, first[0].Invocation); Equal((uint?)11, first[0].UpdateCount); Equal(0, collector.Drain().Count);
    }),
    ("Collector deduplicates native invocations and input ordinals without merging separate edges", () => {
        using var collector = new InputUpdateEdgeCollector(); var key = new InputBinding(InputDeviceKind.Keyboard, "F8");
        var owners = new[] { new InputBindingOwner("a", "a/f8", key, InputActionContext.Global, null) };
        Check(collector.Add(1, 16, owners, new[] { key }, null, false, false, uint.MaxValue));
        Check(!collector.Add(1, 16, owners, new[] { key }, null, false, false, uint.MaxValue));
        Check(!collector.Add(2, 16, owners, new[] { key }, null, false, false, uint.MaxValue));
        Check(collector.Add(3, 16, owners, new[] { key }, null, false, false, 0));
        Check(collector.Add(4, 1, owners, new[] { key }, null, false, false, 0));
        Equal(2L, collector.Duplicates); Check(collector.Drain().Select(x => x.Invocation).SequenceEqual(new long[] { 1, 3, 4 }));
    }),
    ("Multiple input updates between Host frames each dispatch once through the real service", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); int count = 0;
        Check(f.Input("a").Register(Action("f8", "F8"), _ => count++).Success);
        f.Backend.QueueInput(1, "F8"); f.Backend.QueueInput(2, "F8"); f.Service.Tick(); Equal(2, count);
        f.Service.Tick(); Equal(2, count); f.Backend.QueueInput(3, "F8"); f.Service.Tick(); Equal(3, count);
    }),
    ("Already-drained queued edges cannot reach an identically re-created action", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); var old = 0; var replacement = 0; IInputActionHandle? action = null;
        action = f.Input("a").Register(Action("f8", "F8"), _ => {
            old++; action!.Dispose(); Check(f.Input("a").Register(Action("f8", "F8"), _ => replacement++).Success);
        }).Value!;
        f.Backend.QueueInput(1, "F8"); f.Backend.QueueInput(2, "F8"); f.Service.Tick();
        Equal(1, old); Equal(0, replacement);
        f.Backend.QueueInput(3, "F8"); f.Service.Tick(); Equal(1, replacement);
    }),
    ("Scope withdrawal and rebind discard their queued action epochs", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); var first = 0; var second = 0;
        var action = f.Input("a").Register(Action("key", "F8"), _ => first++).Value!;
        f.Backend.QueueInput(1, "F8"); Check(action.Rebind(new(InputDeviceKind.Keyboard, "F9")).Success);
        f.Service.Tick(); Equal(0, first); f.Backend.QueueInput(2, "F9"); f.Service.Tick(); Equal(1, first);
        f.Backend.QueueInput(3, "F9"); f.Host.Disable("a"); Check(f.Input("b").Register(Action("fresh", "F9"), _ => second++).Success);
        f.Service.Tick(); Equal(1, first); Equal(0, second);
        f.Backend.QueueInput(4, "F9"); f.Service.Tick(); Equal(1, second);
    }),
    ("Queued menu edges do not transfer to a later gameplay registration sharing the key", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); var menu = 0; var game = 0;
        f.Input("a").Register(Action("menu", "F8", InputActionContext.Menu), _ => menu++);
        f.Backend.QueueInput(1, "F8");
        f.Input("b").Register(Action("game", "F8", InputActionContext.Gameplay), _ => game++);
        f.Backend.Frame = Empty() with { Context = InputActionContext.Gameplay }; f.Service.Tick(); Equal(0, menu); Equal(0, game);
        f.Backend.Frame = Empty() with { Context = InputActionContext.Gameplay };
        f.Backend.QueueInput(2, "F8"); f.Service.Tick(); Equal(1, game);
    }),
    ("Queued updates re-evaluate modal focus after each callback and honor current text editing", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); var next = 0;
        f.Input("a").Register(Action("open", "F1"), _ => f.Ui("a").CreateWindow(Window() with { Modal = true }));
        f.Input("b").Register(Action("next", "F2"), _ => next++);
        f.Backend.QueueInput(1, "F1"); f.Backend.QueueInput(2, "F2"); f.Service.Tick(); Equal(0, next);
        f.Host.Disable("a"); f.Backend.QueueInput(3, "F2"); f.Backend.Frame = Empty() with { ExternalTextEditing = true }; f.Service.Tick(); Equal(0, next);
        f.Backend.QueueInput(4, "F2"); f.Service.Tick(); Equal(1, next);
    }),
    ("Closing a modal before Host dispatch cannot replay its blocked shortcut", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); var count = 0;
        f.Input("b").Register(Action("key", "F8"), _ => count++);
        var modal = f.Ui("a").CreateWindow(Window() with { Modal = true }).Value!;
        f.Backend.QueueInput(1, "F8"); modal.Dispose(); f.Service.Tick(); Equal(0, count);
        f.Backend.QueueInput(2, "F8"); f.Service.Tick(); Equal(1, count);
    }),
    ("Native text editing at capture prevents shortcut delivery after editing ends", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); var count = 0;
        f.Input("a").Register(Action("key", "F8"), _ => count++);
        f.Backend.Frame = Empty() with { ExternalTextEditing = true };
        f.Backend.QueueInput(1, "F8"); f.Backend.Frame = Empty(); f.Service.Tick(); Equal(0, count);
        f.Backend.QueueInput(2, "F8"); f.Service.Tick(); Equal(1, count);
    }),
    ("Owned text focus at capture is not lost when the field blurs before dispatch", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); var count = 0;
        var window = f.Ui("a").CreateWindow(Window()).Value!;
        var field = window.AddTextField(Control()).Value!; Check(field.Focus().Success);
        f.Input("a").Register(Action("key", "F8"), _ => count++);
        f.Service.Tick(); f.Service.Tick(); // Let the two-frame native focus request settle.
        f.Backend.QueueInput(1, "F8"); f.Backend.Last.Controls.Single().Focused = false;
        f.Service.Tick(); Equal(0, count);
        f.Backend.QueueInput(2, "F8"); f.Service.Tick(); Equal(1, count);
    }),
    ("Window focus restored after capture does not inherit another window's key", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); var count = 0;
        var first = f.Ui("a").CreateWindow(Window()).Value!;
        var second = f.Ui("b").CreateWindow(Window()).Value!;
        f.Input("a").Register(Action("key", "F8") with { WindowId = "panel" }, _ => count++);
        Check(second.Focus().Success); f.Backend.QueueInput(1, "F8");
        Check(first.Focus().Success); f.Service.Tick(); Equal(0, count);
        f.Backend.QueueInput(2, "F8"); f.Service.Tick(); Equal(1, count);
    }),
    ("Application focus regained before dispatch cannot replay a background key", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); var count = 0;
        f.Input("a").Register(Action("key", "F8"), _ => count++);
        f.Backend.ApplicationFocused = false; f.Backend.QueueInput(1, "F8");
        f.Backend.ApplicationFocused = true; f.Service.Tick(); Equal(0, count);
        f.Backend.QueueInput(2, "F8"); f.Service.Tick(); Equal(1, count);
    }),
    ("A native button callback cannot transfer a queued key to a replacement action", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); var old = 0; var replacement = 0;
        var action = f.Input("a").Register(Action("key", "F8"), _ => old++).Value!;
        var window = f.Ui("a").CreateWindow(Window()).Value!;
        window.AddButton(Control(), () => {
            action.Dispose();
            Check(f.Input("a").Register(Action("key", "F8"), _ => replacement++).Success);
        });
        var button = f.Backend.Last.Controls.Single(); button.UsesNativeActivation = true;
        f.Backend.QueueInput(1, "F8"); button.QueueActivations(); f.Service.Tick();
        Equal(0, old); Equal(0, replacement);
        f.Backend.QueueInput(2, "F8"); f.Service.Tick(); Equal(1, replacement);
    }),
    ("An earlier action callback cannot rebind another action onto somebody else's queued key", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); var old = 0; var recipient = 0;
        IInputActionHandle? previous = null, existing = null;
        f.Input("a").Register(Action("trigger", "F1"), _ => {
            previous!.Dispose(); Check(existing!.Rebind(new(InputDeviceKind.Keyboard, "F8")).Success);
        });
        previous = f.Input("a").Register(Action("old", "F8"), _ => old++).Value!;
        existing = f.Input("b").Register(Action("existing", "F9"), _ => recipient++).Value!;
        f.Backend.QueueInput(1, "F1", "F8"); f.Service.Tick(); Equal(0, old); Equal(0, recipient);
        f.Backend.QueueInput(2, "F8"); f.Service.Tick(); Equal(1, recipient);
    }),
    ("A shortcut that changes scenes retires the rest of the same input update", () => {
        using var f = new Fixture();
        f.Backend.Edges = new();
        f.Backend.UseNativeSceneInput = true;
        f.Backend.GamepadReady = true;
        var transitionKey = new InputBinding(InputDeviceKind.Keyboard, "F1");
        var menuKey = new InputBinding(InputDeviceKind.Keyboard, "F8");
        var gamepadButton = new InputBinding(InputDeviceKind.Gamepad, "ButtonSouth");
        var transitions = 0;
        var menuCalls = 0;
        var gamepadCalls = 0;
        Check(f.Input("a").Register(new("transition", transitionKey, InputActionContext.Menu), _ => {
            transitions++;
            f.Backend.SceneIdentity = "2:MainMenu";
        }).Success);
        Check(f.Input("b").Register(new("menu", menuKey, InputActionContext.Menu), _ => menuCalls++).Success);
        Check(f.Input("b").Register(new("pad", gamepadButton), _ => gamepadCalls++).Success);

        f.Backend.QueueBindings(1, transitionKey, menuKey, gamepadButton);
        f.Service.Tick();
        Equal(1, transitions);
        Equal((0, 0), (menuCalls, gamepadCalls));

        f.Service.Tick();
        f.Backend.QueueBindings(2, menuKey, gamepadButton);
        f.Service.Tick();
        Equal((1, 1), (menuCalls, gamepadCalls));
    }),
    ("Scene reset and collector disposal reject queued history while native buttons stay independent", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); var keys = 0; var clicks = 0;
        f.Input("a").Register(Action("key", "F8"), _ => keys++); f.Backend.QueueInput(1, "F8");
        f.Backend.SceneIdentity = "2:MainMenu"; f.Service.Tick(); Equal(0, keys);
        var window = f.Ui("a").CreateWindow(Window()).Value!; window.AddButton(Control(), () => clicks++);
        var button = f.Backend.Last.Controls.Single(); button.UsesNativeActivation = true;
        f.Backend.Edges.Dispose(); button.QueueActivations(); f.Service.Tick(); Equal(1, clicks); Equal(0, keys);
        Check(!f.Backend.Edges.Add(2, 16, Array.Empty<InputBindingOwner>(), Array.Empty<InputBinding>(), null, true, false));
    }),
    ("Batch and edge quota overflow clears and retires the collector explicitly", () => {
        var key = new InputBinding(InputDeviceKind.Keyboard, "F8");
        var owners = new[] { new InputBindingOwner("a", "a/key", key, InputActionContext.Menu, null) };
        using var batches = new InputUpdateEdgeCollector(capacity: 1);
        Check(batches.Add(1, 16, owners, new[] { key }, null, false, false));
        Check(!batches.Add(2, 16, owners, new[] { key }, null, false, false));
        Check(batches.Retired && batches.Failure!.Contains("overflowed")); Equal(1L, batches.OverflowCount); Equal(0, batches.Drain().Count);
        using var edges = new InputUpdateEdgeCollector(edgeCapacity: 1);
        Check(edges.Add(1, 16, owners, new[] { key }, null, false, false));
        var captured = edges.Drain().Single().Actions.Single(); Check(edges.IsCurrent(captured));
        Check(edges.Add(2, 16, owners, new[] { key }, null, false, false));
        Check(!edges.Add(3, 16, owners, new[] { key }, null, false, false));
        Check(edges.Retired && !edges.IsCurrent(captured) && edges.Drain().Count == 0);
    }),
    ("Context filtering allows disjoint menu and gameplay registrations", () => {
        using var f = new Fixture(); int menu = 0, game = 0;
        f.Input("a").Register(Action("menu", "F1", InputActionContext.Menu), _ => menu++);
        f.Input("b").Register(Action("game", "F1", InputActionContext.Gameplay), _ => game++);
        f.Press("F1", InputActionContext.Menu); f.Press("F1", InputActionContext.Gameplay); f.Press("F1", InputActionContext.None);
        Equal(1, menu); Equal(1, game);
    }),
    ("Modal focus blocks global shortcuts while the top modal's own action remains usable", () => {
        using var f = new Fixture(); int global = 0, modal = 0;
        f.Input("b").Register(Action("global", "F1"), _ => global++);
        var window = f.Ui("a").CreateWindow(Window() with { Modal = true }).Value!;
        f.Input("a").Register(Action("close", "F2") with { WindowId = "panel" }, _ => modal++);
        f.Press("F1"); f.Press("F2"); Equal(0, global); Equal(1, modal);
        window.Dispose(); f.Press("F1"); Equal(1, global); Check(f.Input("a").GetBindings().All(x => x.ActionId != "a/close"));
    }),
    ("Nested modals preserve the stack and removing a lower modal cannot steal focus", () => {
        using var f = new Fixture(); var lower = f.Ui("a").CreateWindow(Window() with { Modal = true }).Value!;
        var upper = f.Ui("b").CreateWindow(Window() with { Modal = true }).Value!;
        Equal(2, f.Input("a").GetFocusStack().Count); Code(ErrorCode.Conflict, lower.Focus().Error);
        lower.Dispose(); Equal("b/panel", f.Input("a").GetFocusStack().Single().WindowId); upper.Dispose(); Equal(0, f.Input("a").GetFocusStack().Count);
    }),
    ("Closing the top modal returns framework focus to the previous owned window", () => {
        using var f = new Fixture(); var lower = f.Ui("a").CreateWindow(Window() with { Modal = true }).Value!;
        var upper = f.Ui("b").CreateWindow(Window() with { Modal = true }).Value!; upper.Dispose();
        Equal(lower.Id, f.Input("a").GetFocusStack().Single().WindowId); Check(lower.Focus().Success);
    }),
    ("Opening a modal over a pending text focus still delivers its first captured shortcut", () => {
        using var f = new Fixture();
        f.Backend.Edges = new();
        var lower = f.Ui("a").CreateWindow(Window() with { Modal = true }).Value!;
        var field = lower.AddTextField(Control()).Value!;
        var nativeField = f.Backend.Last.Controls.Single();
        int lowerCalls = 0, upperCalls = 0;
        Check(f.Input("a").Register(Action("shortcut", "F1") with { WindowId = "panel" }, _ => lowerCalls++).Success);
        Check(field.Focus().Success);

        var upper = f.Ui("b").CreateWindow(Window() with { Modal = true }).Value!;
        nativeField.Focused = false; // Unity deselects the lower field when the upper panel is selected.
        Check(f.Input("b").Register(Action("shortcut", "F2") with { WindowId = "panel" }, _ => upperCalls++).Success);
        f.Backend.QueueInput(1, "F1", "F2");
        Equal(1, f.Backend.Edges.Pending);
        f.Service.Tick();
        Equal(0, lowerCalls);
        Equal(1, upperCalls);

        upper.Dispose();
        Equal(lower.Id, f.Input("a").GetFocusStack().Single().WindowId);
        f.Backend.QueueInput(2, "F1");
        f.Service.Tick();
        Equal(1, lowerCalls);

        Check(field.Focus().Success);
        f.Service.Tick();
        f.Service.Tick(); // Wait for native focus to settle before testing active editing.
        f.Backend.QueueInput(3, "F1");
        f.Service.Tick();
        Equal(1, lowerCalls);
    }),
    ("A covered field's late native focus sample cannot block the current modal's shortcut", () => {
        using var f = new Fixture();
        f.Backend.Edges = new();
        var lower = f.Ui("a").CreateWindow(Window() with { Modal = true }).Value!;
        var field = lower.AddTextField(Control()).Value!;
        var nativeField = f.Backend.Last.Controls.Single();
        Check(field.Focus().Success);

        f.Ui("b").CreateWindow(Window() with { Modal = true });
        Check(nativeField.Focused); // Its last native sample still reports focus; the top window owns input now.
        var calls = 0;
        Check(f.Input("b").Register(Action("shortcut", "F2") with { WindowId = "panel" }, _ => calls++).Success);
        f.Service.Tick();
        f.Backend.QueueInput(1, "F2");
        Equal(1, f.Backend.Edges.Pending);
        f.Service.Tick();
        Equal(1, calls);
    }),
    ("Text input suppresses corresponding framework shortcuts including its owner's", () => {
        using var f = new Fixture(); int count = 0; var window = f.Ui("a").CreateWindow(Window()).Value!;
        var text = window.AddTextField(Control()).Value!; f.Input("a").Register(Action("edit", "F1"), _ => count++); text.Focus();
        f.Press("F1"); Equal(0, count); f.Backend.Last.Controls.Single().Focused = false; f.Service.Tick(); f.Service.Tick(); f.Press("F1"); Equal(1, count);
        f.Backend.Frame = Empty() with { ExternalTextEditing = true, Pressed = new[] { new InputBinding(InputDeviceKind.Keyboard, "F1") } }; f.Service.Tick(); Equal(1, count);
    }),
    ("One callback opening a modal immediately prevents the next shortcut callback", () => {
        using var f = new Fixture(); int next = 0;
        f.Input("a").Register(Action("open", "F1"), _ => f.Ui("a").CreateWindow(Window() with { Modal = true }));
        f.Input("b").Register(Action("next", "F2"), _ => next++);
        f.Backend.Frame = Empty() with { Pressed = new[] { new InputBinding(InputDeviceKind.Keyboard, "F1"), new InputBinding(InputDeviceKind.Keyboard, "F2") } }; f.Service.Tick(); Equal(0, next);
    }),
    ("Self-disable during dispatch removes all following callbacks from that scope", () => {
        using var f = new Fixture(); int later = 0;
        f.Input("a").Register(Action("stop", "F1"), _ => f.Host.Disable("a"));
        f.Input("a").Register(Action("later", "F2"), _ => later++);
        f.Backend.Frame = Empty() with { Pressed = new[] { new InputBinding(InputDeviceKind.Keyboard, "F1"), new InputBinding(InputDeviceKind.Keyboard, "F2") } }; f.Service.Tick(); Equal(0, later);
    }),
    ("Faulting shortcut and text callbacks are isolated with owner diagnostics", () => {
        using var f = new Fixture(); int healthy = 0;
        f.Input("a").Register(Action("bad", "F1"), _ => throw new InvalidOperationException("callback failure"));
        f.Input("b").Register(Action("good", "F2"), _ => healthy++); f.Press("F1"); f.Press("F2"); Equal(1, healthy); Check(f.Input("b").GetBindings().All(x => x.PluginId != "a"));
        var window = f.Ui("a").CreateWindow(Window()).Value!; int faults = 0;
        window.AddTextField(Control(), _ => { faults++; throw new InvalidOperationException("text failure"); });
        f.Backend.Last.Controls[0].Text = "first"; f.Service.Tick(); f.Backend.Last.Controls[0].Text = "second"; f.Service.Tick(); Equal(1, faults); Check(f.Log.Messages.Any(x => x.Contains("a/panel")));
    }),
    ("Overlapping panels route pointer clicks to the top owned panel only", () => {
        using var f = new Fixture(); int lower = 0, upper = 0, shortcut = 0;
        f.Ui("a").CreateWindow(Window()).Value!.AddButton(Control(), () => lower++);
        f.Ui("b").CreateWindow(Window()).Value!.AddButton(Control(), () => upper++);
        f.Input("a").Register(new("mouse", new(InputDeviceKind.Mouse, "Left")), _ => shortcut++);
        f.Mouse(true, false, new(10, 10)); f.Mouse(false, true, new(10, 10)); Equal(0, lower); Equal(1, upper); Equal(0, shortcut);
    }),
    ("Button callback requires matching left release inside and is removed on disposal", () => {
        using var f = new Fixture(); int count = 0; var window = f.Ui("a").CreateWindow(Window()).Value!; var button = window.AddButton(Control(), () => count++).Value!;
        f.Mouse(true, false, new(10, 10)); f.Mouse(false, true, new(900, 900)); Equal(0, count);
        button.Dispose(); f.Mouse(true, false, new(10, 10)); f.Mouse(false, true, new(10, 10)); Equal(0, count);
    }),
    ("Native button activation is delivered without mouse input and drained exactly once", () => {
        using var f = new Fixture(); int count = 0;
        f.Ui("a").CreateWindow(Window()).Value!.AddButton(Control(), () => count++);
        var native = f.Backend.Last.Controls.Single(); native.UsesNativeActivation = true; native.QueueActivations();
        f.Backend.Frame = Empty(); f.Service.Tick(); Equal(1, count); Equal(1, native.DrainCount); Equal(0, native.PendingActivations);
        f.Service.Tick(); f.Service.Tick(); Equal(1, count); Equal(3, native.DrainCount);
    }),
    ("Native activation replaces geometric mouse activation in the same frame", () => {
        using var f = new Fixture(); int count = 0;
        f.Ui("a").CreateWindow(Window()).Value!.AddButton(Control(), () => count++);
        var native = f.Backend.Last.Controls.Single(); native.UsesNativeActivation = true;
        f.Mouse(true, false, new(10, 10)); Equal(0, count); native.QueueActivations();
        f.Mouse(false, true, new(10, 10)); Equal(1, count);
        // A second plain geometric click cannot create a second source of native-button callbacks.
        f.Mouse(true, false, new(10, 10)); f.Mouse(false, true, new(10, 10)); Equal(1, count);
    }),
    ("Queued native activations cannot survive control window scope or scene expiration", () => {
        foreach (var expiration in new[] { "control", "window", "scope", "scene" })
        {
            using var f = new Fixture(); int count = 0;
            var window = f.Ui("a").CreateWindow(Window()).Value!; var button = window.AddButton(Control(), () => count++).Value!;
            var native = f.Backend.Last.Controls.Single(); native.UsesNativeActivation = true; native.QueueActivations(2);
            switch (expiration)
            {
                case "control": button.Dispose(); break;
                case "window": window.Dispose(); break;
                case "scope": f.Host.Disable("a"); break;
                case "scene": f.Backend.SceneIdentity = "2:MainMenu"; break;
            }
            f.Service.Tick(); f.Service.Tick(); Equal(0, count); Check(!native.Alive); Equal(0, native.PendingActivations);
            // A fresh control with the same local IDs has a new native queue, so an old activation cannot target it.
            if (expiration == "scope") continue;
            if (expiration == "control") window.Dispose();
            var replacement = f.Ui("a").CreateWindow(Window()).Value!; replacement.AddButton(Control(), () => count++);
            f.Backend.Last.Controls.Single().UsesNativeActivation = true; f.Service.Tick(); Equal(0, count);
        }
    }),
    ("A modal discards another window's queued native activations rather than replaying them later", () => {
        using var f = new Fixture(); int count = 0;
        f.Ui("a").CreateWindow(Window()).Value!.AddButton(Control(), () => count++);
        var native = f.Backend.Last.Controls.Single(); native.UsesNativeActivation = true; native.QueueActivations(3);
        var modal = f.Ui("b").CreateWindow(Window() with { Modal = true }).Value!;
        f.Service.Tick(); Equal(0, count); Equal(1, native.DrainCount); Equal(0, native.PendingActivations);
        modal.Dispose(); f.Service.Tick(); Equal(0, count);
        native.QueueActivations(); f.Service.Tick(); Equal(1, count);
    }),
    ("First native callback opening a modal stops the same batch and later buttons immediately", () => {
        using var f = new Fixture(); int first = 0, later = 0; IUiWindowHandle? modal = null;
        var window = f.Ui("a").CreateWindow(Window()).Value!;
        window.AddButton(Control("open"), () => {
            first++; if (modal is null) modal = f.Ui("b").CreateWindow(Window() with { Modal = true }).Value!;
        });
        window.AddButton(Control("later"), () => later++);
        var nativeFirst = f.Backend.Last.Controls[0]; var nativeLater = f.Backend.Last.Controls[1];
        nativeFirst.UsesNativeActivation = nativeLater.UsesNativeActivation = true;
        nativeFirst.QueueActivations(3); nativeLater.QueueActivations(2);
        f.Service.Tick(); Equal(1, first); Equal(0, later); Check(modal is not null);
        Equal(0, nativeFirst.PendingActivations); Equal(0, nativeLater.PendingActivations);
        modal!.Dispose(); f.Service.Tick(); Equal(1, first); Equal(0, later);
    }),
    ("Native activation floods have a bounded per-frame dispatch and excess is not replayed", () => {
        using var f = new Fixture(); int count = 0;
        f.Ui("a").CreateWindow(Window()).Value!.AddButton(Control(), () => count++);
        var native = f.Backend.Last.Controls.Single(); native.UsesNativeActivation = true; native.QueueActivations(20);
        f.Service.Tick(); Equal(8, count); Equal(0, native.PendingActivations);
        f.Service.Tick(); Equal(8, count); native.QueueActivations(); f.Service.Tick(); Equal(9, count);
    }),
    ("Scene identity changes destroy both actual mount windows and overlay windows", () => {
        using var f = new Fixture(); var overlay = f.Ui("a").CreateWindow(Window()).Value!; var menu = f.Ui("b").CreateWindow(Window() with { MountId = UiMountIds.MainMenu }).Value!;
        var control = overlay.AddLabel(Control()).Value!; f.Backend.SceneIdentity = "2:MainMenu"; f.Service.Tick();
        Check(!overlay.IsAlive && !menu.IsAlive); Code(ErrorCode.TargetExpired, control.SetText("late").Error); Equal(0, f.Backend.LiveWindows);
        Check(f.Ui("a").CreateWindow(Window()).Success); Code(ErrorCode.TargetExpired, control.GetText().Error);
    }),
    ("Returning through FakeMainMenu retires old focus and admits only fresh menu input", () => {
        using var f = new Fixture(); f.Backend.Edges = new(); f.Backend.UseNativeSceneInput = true;
        var old = f.Ui("a").CreateWindow(Window() with { Modal = true }).Value!;
        var control = old.AddLabel(Control()).Value!; Check(old.Focus().Success);
        var menuKeys = 0; var globalKeys = 0;
        Check(f.Input("b").Register(Action("menu-return", "F8") with { Context = InputActionContext.Menu }, _ => menuKeys++).Success);
        Check(f.Input("b").Register(Action("global-return", "F9") with { Context = InputActionContext.Global }, _ => globalKeys++).Success);
        f.Backend.QueueInput(1, "F8"); f.Backend.SceneIdentity = "2:FakeMainMenu"; f.Service.Tick();
        Equal(0, menuKeys); Check(!old.IsAlive); Code(ErrorCode.TargetExpired, control.SetText("stale").Error);
        Equal(0, f.Input("b").GetFocusStack().Count);
        Check(f.Ui("b").CreateWindow(Window() with { MountId = UiMountIds.MainMenu }).Success);
        f.Backend.QueueInput(2, "F8"); f.Service.Tick(); Equal(1, menuKeys);
        f.Backend.SceneIdentity = "3:UnknownScene"; f.Service.Tick();
        f.Backend.QueueInput(3, "F8", "F9"); f.Service.Tick(); Equal(1, menuKeys); Equal(1, globalKeys);
    }),
    ("Mount expiry retires controls and stale handles cannot affect replacement instances", () => {
        using var f = new Fixture(); var window = f.Ui("a").CreateWindow(Window()).Value!; var control = window.AddLabel(Control()).Value!;
        f.Backend.Last.Expired = true; f.Service.Tick(); Check(!window.IsAlive); Code(ErrorCode.TargetExpired, control.SetText("stale").Error);
        var replacement = f.Ui("a").CreateWindow(Window()).Value!; control.Dispose(); Check(replacement.IsAlive);
    }),
    ("Late public scene notification retires a probe window created after native scene detection", () => {
        var root = Path.Combine(Path.GetTempPath(), "RizToolbox.ProbeScene." + Guid.NewGuid().ToString("N"));
        try
        {
            using var f = new Fixture(root);
            Check(f.Contexts["a"].Configuration.Save("local-catalog-proof", new { Enabled = true }).Success);
            LocalCatalogRuntimeProbe.Start(f.Contexts["a"]);
            f.Service.Tick(); f.Events.Publish(new FrameUpdate(2)); Equal(1, f.Backend.LiveWindows);
            f.Events.Publish(new GameSceneChanged("GameStart", "MainMenu") { SceneGeneration = 2 });
            Equal(0, f.Backend.LiveWindows);
            f.Events.Publish(new FrameUpdate(4)); Equal(1, f.Backend.LiveWindows); Equal(2, f.Backend.Created);
            Check(!f.Log.Messages.Any(x => x.Contains("WINDOW REFUSED", StringComparison.Ordinal)));
        }
        finally
        {
            var config = Path.Combine(root, "config", "plugin-a", "config-local-catalog-proof.json");
            if (File.Exists(config)) File.Delete(config);
            if (Directory.Exists(Path.GetDirectoryName(config)!)) Directory.Delete(Path.GetDirectoryName(config)!);
            if (Directory.Exists(Path.Combine(root, "config"))) Directory.Delete(Path.Combine(root, "config"));
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }),
    ("Context disable cleans windows actions focus callbacks and rejects old service views", () => {
        using var f = new Fixture(); var ui = f.Ui("a"); var input = f.Input("a");
        var window = ui.CreateWindow(Window() with { Modal = true }).Value!; window.AddTextField(Control()).Value!.Focus();
        var action = input.Register(Action("key", "F1"), _ => { }).Value!; f.Host.Disable("a");
        Equal(0, f.Backend.LiveWindows); Equal(0, f.Input("b").GetFocusStack().Count); Equal(0, f.Input("b").GetBindings().Count);
        Code(ErrorCode.ScopeExpired, action.Rebind(new(InputDeviceKind.Keyboard, "F2")).Error);
        Code(ErrorCode.ScopeExpired, ui.CreateWindow(Window()).Error);
    }),
    ("Wrong-thread mutations return WrongThread without touching backend", () => {
        using var f = new Fixture(); var direct = f.Service.ForPlugin(f.Contexts["a"]); Result<IUiWindowHandle>? result = null;
        var thread = new Thread(() => result = direct.CreateWindow(Window())); thread.Start(); thread.Join(); Code(ErrorCode.WrongThread, result!.Error); Equal(0, f.Backend.Created);
    }),
    ("Native creation and control construction failures roll back all transferred objects", () => {
        using var f = new Fixture(); f.Backend.FailCreate = true; Code(ErrorCode.InternalError, f.Ui("a").CreateWindow(Window()).Error); Equal(0, f.Backend.LiveWindows);
        f.Backend.FailCreate = false; var window = f.Ui("a").CreateWindow(Window()).Value!; f.Backend.Last.FailControlRead = true;
        Code(ErrorCode.InternalError, window.AddLabel(Control()).Error); Equal(0, f.Backend.Last.Controls.Count); window.Dispose(); Equal(0, f.Backend.LiveWindows);
    }),
    ("One cleanup failure cannot leave another plugin window or callback behind", () => {
        using var f = new Fixture(); f.Ui("a").CreateWindow(Window()); f.Backend.Last.ThrowDispose = true;
        f.Ui("b").CreateWindow(Window()); f.Service.Dispose(); Equal(0, f.Backend.LiveWindows); Check(f.Backend.Disposed);
    }),
    ("Navigation is a declared one-way original menu command and rejects invalid state and modals", () => {
        using var f = new Fixture(); var nav = f.Nav("a"); Check(nav.GetTargets().Single().NativeMethod.Contains("EnterCurrentButton"));
        Code(ErrorCode.OperationUnsupported, nav.Navigate("invented.page").Error); f.Backend.NavigationReady = false;
        Code(ErrorCode.NavigationUnavailable, nav.Navigate(NativeUiInputBackend.ActivateSelected).Error); f.Backend.NavigationReady = true;
        var modal = f.Ui("a").CreateWindow(Window() with { Modal = true }).Value!; Code(ErrorCode.NavigationUnavailable, nav.Navigate(NativeUiInputBackend.ActivateSelected).Error);
        modal.Dispose(); Check(nav.Navigate(NativeUiInputBackend.ActivateSelected).Success); Equal(1, f.Backend.NavigationCalls);
    }),
    ("Layouts update scaling and reject shrinking across existing controls", () => {
        using var f = new Fixture(); var window = f.Ui("a").CreateWindow(Window()).Value!; window.AddLabel(Control() with { Rect = new(300, 0, 180, 30) });
        Code(ErrorCode.InvalidArgument, window.SetLayout(new(new(0, 0, 400, 200))).Error);
        Check(window.SetLayout(new(new(0, 0, 800, 500), 1280, 720)).Success); f.Service.Tick(); Equal(1280f, window.GetViewport().Value!.ReferenceWidth);
    }),
    ("Reference coordinates round-trip at 4K and ultrawide while letterbox clicks are rejected", () => {
        var layout = new UiLayout(new(0, 0, 500, 400));
        var fourK = UiCoordinates.Fit(3840, 2160, 144, new(0, 0, 3840, 2160), layout); Equal(2f, fourK.PixelsPerReferenceUnit);
        var wide = UiCoordinates.Fit(3440, 1440, 0, new(0, 0, 3440, 1440), layout); Check(wide.LetterboxX > 0 && wide.Dpi is null);
        var point = new UiPoint(123, 456); var back = UiCoordinates.ScreenToUi(wide, UiCoordinates.UiToScreen(wide, point).Value!).Value!;
        Check(Math.Abs(point.X - back.X) < .001 && Math.Abs(point.Y - back.Y) < .001); Code(ErrorCode.InvalidArgument, UiCoordinates.ScreenToUi(wide, new(0, 720)).Error);
        Code(ErrorCode.InvalidArgument, UiCoordinates.UiToScreen(wide, new(float.NaN, 2)).Error);
    }),
    ("Portrait and offset pixel viewports preserve lower-left screen versus top-left UI origins", () => {
        var view = UiCoordinates.Fit(1080, 1920, null, new(20, 40, 1000, 1800), new(new(0, 0, 500, 400)));
        var top = UiCoordinates.UiToScreen(view, new(0, 0)).Value!; var bottom = UiCoordinates.UiToScreen(view, new(0, 1080)).Value!;
        Check(top.Y > bottom.Y); Check(Math.Abs(UiCoordinates.ScreenToUi(view, top).Value!.Y) < .001);
        Throws<ArgumentException>(() => UiCoordinates.Fit(0, 100, null, new(0, 0, 100, 100), new(new(0, 0, 50, 50))));
    }),
    ("UI input stays dormant without demand and releases only after its retained consumer ends", () => {
        using var main = new MainThreadDispatcher(); var log = new CaptureLog(); var events = new EventHub(log); var backends = new List<Backend>();
        var module = new UiInputModule(() => { var backend = new Backend(); backends.Add(backend); return backend; }, main, log, events);
        var registry = new CapabilityRegistry(new("test", "test", "test", "test"));
        using var modules = new ModuleManager(registry, new UiDemandSymbols(), log, "test", "test");
        modules.Add(module, RizToolbox.Adapter.RizlineAdapter.IsDemandManaged(module));
        modules.Tick(0); events.Publish(new FrameUpdate(0)); Equal(0, backends.Count);
        modules.SetCapabilityDemand(new[] { UiInputCapabilityIds.Actions }); modules.Tick(1);
        var first = backends.Single(); var before = first.Captures;
        Equal(4, module.Manifest.Capabilities.Count); events.Publish(new FrameUpdate(1)); Equal(before + 1, first.Captures);
        var hostView = module.GetHostUi();
        modules.SetRetainedCapability(UiInputCapabilityIds.Windows, true);
        modules.SetCapabilityDemand(Array.Empty<string>()); modules.Tick(2); Check(!first.Disposed);
        modules.SetRetainedCapability(UiInputCapabilityIds.Windows, false); modules.Tick(3);
        events.Publish(new FrameUpdate(3)); Equal(before + 1, first.Captures); Check(first.Disposed);
        Equal(0, hostView.GetMounts().Count);
        modules.SetCapabilityDemand(new[] { UiInputCapabilityIds.Windows }); modules.Tick(4);
        Equal(2, backends.Count); Check(!ReferenceEquals(hostView, module.GetHostUi()));
    }),
    ("Window action generation expires when a same-ID window is reconstructed", () => {
        using var f = new Fixture(); var first = f.Ui("a").CreateWindow(Window()).Value!; int old = 0;
        f.Input("a").Register(Action("old", "F1") with { WindowId = "panel" }, _ => old++); first.Dispose();
        var next = f.Ui("a").CreateWindow(Window()).Value!; next.Focus(); f.Press("F1"); Equal(0, old); Equal(0, f.Input("a").GetBindings().Count);
    }),
    ("Repeated window/action release does not retain managed callbacks in the scope view", () => {
        using var f = new Fixture(); var view = f.Service.ForPlugin(f.Contexts["a"]);
        for (var i = 0; i < 100; i++)
        {
            var window = view.CreateWindow(Window()).Value!; window.AddButton(Control(), () => { });
            var action = view.Register(Action("key", "F1") with { WindowId = "panel" }, _ => { }).Value!; window.Dispose(); action.Dispose();
        }
        Equal(0, view.RetainedOwnedCount); Equal(0, f.Backend.LiveWindows); Equal(0, view.GetBindings().Count);
    }),
    ("Throwing diagnostic sinks cannot stop later callbacks or owned cleanup", () => {
        using var f = new Fixture(); int good = 0; f.Log.Throw = true;
        f.Input("a").Register(Action("bad", "F1"), _ => throw new InvalidOperationException("callback"));
        f.Input("b").Register(Action("good", "F2"), _ => good++);
        f.Backend.Frame = Empty() with { Pressed = new[] { new InputBinding(InputDeviceKind.Keyboard, "F1"), new InputBinding(InputDeviceKind.Keyboard, "F2") } }; f.Service.Tick(); Equal(1, good);
        f.Ui("a").CreateWindow(Window()); f.Backend.Last.ThrowDispose = true; f.Ui("b").CreateWindow(Window()); f.Service.Dispose(); Equal(0, f.Backend.LiveWindows);
    }),
    ("Exact Vector3 ABI allows only the adapter struct and rejects matching arbitrary structs", () => {
        var type = Type.GetType("RizToolbox.Runtime.NativeAbi, RizToolbox.Runtime", true)!; var size = type.GetMethod("SizeOf", BindingFlags.Static | BindingFlags.NonPublic)!;
        Equal(12, (int)size.Invoke(null, new object[] { typeof(NativeVector3) })!); Throws<TargetInvocationException>(() => size.Invoke(null, new object[] { typeof(ImpostorVector3) }));
        var assembly = type.Assembly; var fieldType = assembly.GetType("RizToolbox.Runtime.NativeFieldLayout")!; var layoutType = assembly.GetType("RizToolbox.Runtime.NativeTypeLayout")!;
        var kindType = assembly.GetType("RizToolbox.Runtime.NativeValueKind")!; var fields = Array.CreateInstance(fieldType, 3);
        for (var i = 0; i < 3; i++) fields.SetValue(Activator.CreateInstance(fieldType, new object[] { new[] { "x", "y", "z" }[i], "System.Single", i * 4 }), i);
        object Layout(int bytes) => Activator.CreateInstance(layoutType, new object?[] { "UnityEngine.Vector3", Enum.Parse(kindType, "Struct"), bytes, false, IntPtr.Zero, null, fields })!;
        var validate = type.GetMethod("ValidateNativeStruct", BindingFlags.Static | BindingFlags.NonPublic)!;
        validate.Invoke(null, new[] { Layout(12) }); Throws<TargetInvocationException>(() => validate.Invoke(null, new[] { Layout(16) }));
        fields.SetValue(Activator.CreateInstance(fieldType, new object[] { "z", "System.Int32", 8 }), 2); Throws<TargetInvocationException>(() => validate.Invoke(null, new[] { Layout(12) }));
    })
};
checks = checks.Concat(GamepadInputRegression.Cases).ToArray();
checks = checks.Concat(CanvasProjectionRegression.Cases).ToArray();
checks = checks.Concat(OfficialChartSelectionRegression.Cases).Concat(OfficialPlayCliRegression.Cases)
    .Concat(OfficialResultBackRegression.Cases).ToArray();
checks = checks.Append(("LOCAL catalog follows the selected chart from menu to song list and dispatches only current requests", LocalCatalogScreenRegression.Run)).ToArray();
checks = checks.Append(("The original song list reaches every row and chart and cancels play on a replaced card", LocalCatalogScreenRegression.NativeSongPage)).ToArray();
checks = checks.Append(("The standalone LOCAL browser plays an author song only after a click", LocalCatalogScreenRegression.RunStandardBrowser)).ToArray();
checks = checks.Append(("Same-title LOCAL copies stay distinct from favorites to results", LocalCatalogScreenRegression.DistinguishCopies)).ToArray();
checks = checks.Append(("Long LOCAL IDs retain suffixes and distinguish matching endings", LocalCatalogScreenRegression.LongCopyLabels)).ToArray();
checks = checks.Append(("A pending LOCAL play is cancelled on selection, scene, revision or scope change", LocalCatalogScreenRegression.QueuedBrowserPlay)).ToArray();
checks = checks.Append(("LOCAL folders publish multiple charts and refresh only on menu entry, including equal-byte edits", LocalCatalogScreenRegression.FolderChanges)).ToArray();
checks = checks.Append(("Malformed LOCAL folders are isolated and invalid updates preserve the previous song", LocalCatalogScreenRegression.FolderFailures)).ToArray();
checks = checks.Append(("The standalone LOCAL browser shows only the accepted launch result through scene and selection changes", LocalCatalogScreenRegression.RunStandardBrowserResultLifecycle)).ToArray();
checks = checks.Append(("LOCAL stock cards retain exact per-chart scores across selection, retries and reactivation", LocalCatalogScreenRegression.IndependentScoreCards)).ToArray();
checks = checks.Append(("Malformed LOCAL archives stay untouched while new results remain session-only", LocalCatalogScreenRegression.DamagedScoreArchive)).ToArray();
checks = checks.Append(("The LOCAL browser follows player retries without a catalog remount or a second launch request", LocalCatalogScreenRegression.RunStandardBrowserPlayerRetries)).ToArray();
checks = checks.Append(("The standalone LOCAL browser releases replaced and abandoned result observations", LocalCatalogScreenRegression.RunStandardBrowserResultCleanup)).ToArray();
checks = checks.Concat(new (string Name, Action Run)[]
{
    ("One declaration per capability preserves each visual operation and restricts aliases", AdapterCatalogChecks.OneDeclarationPerCapability),
    ("Menu and LOCAL metadata describe real constraints without activating services", AdapterCatalogChecks.MenuAndPlayback),
    ("One-shot messages release the stock popup before a reply can reuse its ID", () => {
        using var f = new Fixture();
        var menu = new ModContext(f.Contexts["a"]).Menu;
        var prompt = new UiChoicePrompt("report", "上局判定", "Fast 5   Late 6");
        Equal(ErrorCode.WrongThread, Task.Run(() => menu.ShowMessage(prompt)).Result.Error!.Code);
        int replies = 0;
        Check(menu.ShowMessage(prompt, answer =>
        {
            if (answer == UiChoiceAnswer.Confirm && menu.ShowMessage(prompt).Success) replies++;
        }).Success);
        var first = f.Backend.Choice!;
        Equal(ErrorCode.Conflict, menu.ShowMessage(prompt).Error!.Code);
        first.Submitted = UiChoiceAnswer.Confirm;
        f.Service.Tick();
        var second = f.Backend.Choice!;
        Check(replies == 1 && first.Disposals == 1 && second.Alive && second != first);
        second.Submitted = UiChoiceAnswer.Cancel;
        f.Service.Tick();
        Check(second.Disposals == 1 && f.Input("a").GetFocusStack().Count == 0);
        Check(menu.ShowMessage(prompt, _ => replies++).Success);
        var last = f.Backend.Choice!;
        Check(f.Host.Disable("a").Success);
        last.Submitted = UiChoiceAnswer.Confirm;
        f.Service.Tick();
        Check(replies == 1 && last.Disposals == 1);
        Equal(ErrorCode.ScopeExpired, menu.ShowMessage(prompt).Error!.Code);
        Equal(ErrorCode.ScopeExpired, menu.ReadButtons().Error!.Code);
    }),
    ("A native stock choice has no custom window, accepts one original answer and releases modal focus", () => {
        using var f = new Fixture();
        var ui = f.Ui("a");
        var prompt = new UiChoicePrompt("demo", "本地谱", "确认重试\n取消返回选曲");
        var values = new List<UiChoiceAnswer>();
        using var choice = ui.ShowChoice(prompt, values.Add).Value!;
        Check(choice.IsAlive && choice.ReadPrompt().Value == prompt && f.Backend.Created == 0);
        Check(f.Input("a").GetFocusStack().Single().Modal);
        Check(f.Ui("b").ShowChoice(prompt, values.Add).Error?.Code == ErrorCode.Conflict);
        Check(f.Ui("b").CreateWindow(Window() with { Modal = true }).Error?.Code == ErrorCode.Conflict);
        f.Backend.Choice!.Submitted = UiChoiceAnswer.Confirm;
        f.Service.Tick(); f.Service.Tick();
        Check(values.SequenceEqual(new[] { UiChoiceAnswer.Confirm }) && !f.Input("b").GetFocusStack().Any());
        Check(!choice.ReadPrompt().Success && choice.Dismiss().Success);
        using var other = f.Ui("b").ShowChoice(prompt, values.Add).Value!;
        f.Backend.Choice!.Submitted = UiChoiceAnswer.Cancel;
        f.Service.Tick(); f.Service.Tick();
        Check(values.SequenceEqual(new[] { UiChoiceAnswer.Confirm, UiChoiceAnswer.Cancel }));
    }),
    ("Game confirmation does not swallow a player answer racing an SDK dismissal", () => {
        using var f = new Fixture();
        var confirmed = 0;
        using var choice = f.Ui("a").ShowChoice(new("dialog", "继续", "重试"), _ => ++confirmed).Value!;
        var native = f.Backend.Choice!;
        native.Opening = true;
        Check(choice.Dismiss().Error is { Code: ErrorCode.NotReady, Retryable: true } && !native.Closed);
        native.Opening = false;
        native.Submitted = UiChoiceAnswer.Confirm;
        Check(choice.Dismiss().Error?.Code == ErrorCode.Conflict);
        f.Service.Tick();
        Check(confirmed == 1 && choice.Dismiss().Success);
    }),
    ("SDK dismissal, scene exit and plugin disable cannot replay a popup answer", () => {
        foreach (var exit in new[] { "dismiss", "scene", "disable" })
        {
            using var f = new Fixture();
            var calls = 0;
            using var choice = f.Ui("a").ShowChoice(new("dialog", "Title", "Message"), _ => calls++).Value!;
            var native = f.Backend.Choice!;
            if (exit == "dismiss") Check(choice.Dismiss().Success && native.Closed);
            if (exit == "scene") f.Backend.SceneIdentity = "2:LevelList";
            if (exit == "disable") Check(f.Host.Disable("a").Success);
            native.Submitted = UiChoiceAnswer.Cancel;
            f.Service.Tick();
            Check(calls == 0 && !f.Input("b").GetFocusStack().Any());
            choice.Dispose();
            Check(native.Disposals == 1);
        }
    }),
    ("Native choice validates plain text, thread, conflict and unsupported build without a fallback overlay", () => {
        using var f = new Fixture();
        var ui = f.Ui("a");
        var prompt = new UiChoicePrompt("slot", "Title", "Message");
        foreach (var item in new[] { prompt with { Id = "" }, prompt with { Title = "a\nb" }, prompt with { Message = "\0" },
            prompt with { Title = new string('a', 65) }, prompt with { Message = new string('a', 1025) } })
            Check(ui.ShowChoice(item, _ => { }).Error?.Code == ErrorCode.InvalidArgument);
        Check(Task.Run(() => ui.ShowChoice(prompt, _ => { }).Error?.Code).Result == ErrorCode.WrongThread);
        f.Backend.ChoiceSupported = false;
        Check(!ui.ShowChoice(prompt, _ => { }).Success && f.Backend.Created == 0 && f.Backend.Choice is null);
        f.Backend.ChoiceSupported = true;
        using var choice = ui.ShowChoice(prompt, _ => throw new InvalidOperationException("consumer")).Value!;
        var native = f.Backend.Choice!;
        native.Submitted = UiChoiceAnswer.Cancel;
        f.Service.Tick();
        Check(native.Disposals == 1 && !choice.IsAlive && f.Ui("b").ShowChoice(prompt, _ => { }).Success);
    }),
    ("Disc tabs leave space for localized sorting and expand back when the last extra tab closes", () => {
        // TopBar 1045, Content inset 8, left margin 19. Sort includes its right margin.
        Equal(1f, NativeUiInputBackend.FitDiscSelector(1037, 19, 150, 820));
        foreach (var right in new[] { 119f, 150f, 207f })
        foreach (var preferred in new[] { 930f, 1000f, 1130f })
        {
            var scale = NativeUiInputBackend.FitDiscSelector(1037, 19, right, preferred);
            Check(scale > 0 && scale < 1 && 19 + preferred * scale + 18 + right <= 1037.01f);
        }
        foreach (var preferred in new[] { 0, -1, float.NaN, float.PositiveInfinity })
        {
            var rejected = false;
            try { NativeUiInputBackend.FitDiscSelector(1037, 19, 150, preferred); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected);
        }
    }),
    ("Game song selection is exclusive, snapshot based and cannot host a hand-built panel", () => {
        using var f = new Fixture();
        f.Backend.SceneIdentity = "2:LevelList";
        var definition = new UiWindowDefinition("songs", UiMountIds.SongSelect, "本地谱", new(new(0, 0, 1920, 1080)));
        using var a = f.Ui("a").CreateWindow(definition).Value!;
        var first = f.Backend.Last;
        using var b = f.Ui("b").CreateWindow(definition).Value!;
        Check(!a.AddLabel(Control()).Success && !a.AddButton(Control(), () => { }).Success);
        Check(a.AddDiscTab("entry", "本地谱", () => { }).Success && !a.AddDiscTab("bad", "bad\n", () => { }).Success);
        using var regular = f.Ui("a").CreateWindow(Window()).Value!;
        Check(!regular.AddDiscTab("entry", "游戏", () => { }).Success);
        var empty = new UiSongList(Array.Empty<UiSongRow>(), -1, -1, false);
        Check(!regular.ShowSongList(empty, _ => { }).Success);
        Check(!a.ShowSongList(empty with { CanPlay = true }, _ => { }).Success);
        Check(!a.ShowSongList(empty with { ChartIndex = 0 }, _ => { }).Success);
        Check(!a.ShowSongList(empty with { Songs = new UiSongRow[129] }, _ => { }).Success);
        Check(!a.ShowSongList(empty with { Notice = new string('A', 257) }, _ => { }).Success);
        Check(first.Page is null);
        var rows = new List<UiSongRow>();
        Check(a.ShowSongList(empty with { Songs = rows }, _ => { }).Success);
        rows.Add(null!);
        Check(first.Page!.Shown.Songs.Count == 0);
        f.Registry.RegisterScoped<IOfficialChartSelectionService>(UiInputCapabilityIds.OfficialChartSelection, c => f.Service.ForPlugin(c));
        var official = f.Contexts["b"].GetService<IOfficialChartSelectionService>(UiInputCapabilityIds.OfficialChartSelection).Service!;
        var nav = f.Nav("b");
        Check(nav.GetTargets().All(target => !target.Available) &&
            nav.Navigate(NativeUiInputBackend.ActivateSelected).Error?.Code == ErrorCode.NavigationUnavailable &&
            official.ReadCurrent().Error?.Code == ErrorCode.NavigationUnavailable &&
            official.ReadSongScores().Error?.Code == ErrorCode.NavigationUnavailable &&
            official.ReadSongScores(includeDisplay: true).Error?.Code == ErrorCode.NavigationUnavailable && f.Backend.SongScoreReads==0 &&
            f.Backend.NavigationCalls == 0 && f.Backend.OfficialSelectionReads == 0);
        Check(a.CheckSongListAccess().Success && b.CheckSongListAccess().Error?.Code == ErrorCode.Conflict);
        Check(b.ShowSongList(empty, _ => { }).Error?.Code == ErrorCode.Conflict);
        a.HideSongList();
        Check(first.Page.Disposed && nav.GetTargets().Single().Available);
        Check(b.ShowSongList(empty, _ => { }).Success);
    }),
    ("Modal input, stale projection and a failing handler cannot leak a native song command", () => {
        using var f = new Fixture();
        f.Backend.SceneIdentity = "2:LevelList";
        using var owner = f.Ui("a").CreateWindow(new("song", UiMountIds.SongSelect, "歌曲", new(new(0, 0, 10, 10)))).Value!;
        var calls = 0;
        var empty = new UiSongList(Array.Empty<UiSongRow>(), -1, -1, false);
        Check(owner.ShowSongList(empty, _ => ++calls).Success);
        var page = f.Backend.Last.Page!;
        using var popup = f.Ui("b").ShowChoice(new("guard", "Title", "Message"), _ => { }).Value!;
        Check(owner.CheckSongListAccess().Error?.Code == ErrorCode.Conflict);
        page.Pending = new(UiSongCommandKind.Return);
        f.Service.Tick();
        Check(popup.Dismiss().Success);
        f.Service.Tick();
        Check(calls == 0);
        page.Pending = new(UiSongCommandKind.Return);
        Check(owner.ShowSongList(empty with { Notice = "updated" }, _ => ++calls).Success);
        f.Service.Tick();
        Check(calls == 0 && !page.Disposed);
        Check(owner.ShowSongList(empty, _ => throw new InvalidDataException("fault")).Success);
        page.Pending = new(UiSongCommandKind.Return);
        f.Service.Tick();
        Check(page.Disposed && owner.IsAlive && owner.ShowSongList(empty, _ => ++calls).Success);
    }),
    ("Author multi-chart selection, return and scores stay on the exact song and difficulty", LocalCatalogScreenRegression.MultiChartCard)
}).ToArray();
var failures = 0;
foreach (var check in checks) try { check.Run(); Console.WriteLine("PASS " + check.Name); } catch (Exception ex) { failures++; Console.Error.WriteLine("FAIL " + check.Name + ": " + ex); }
Console.WriteLine($"UI/input checks: {checks.Length - failures}/{checks.Length} passed."); return failures == 0 ? 0 : 1;

static UiWindowDefinition Window(string id = "panel") => new(id, UiMountIds.Overlay, "Owned window", new(new(0, 0, 500, 400)));
static UiControlDefinition Control(string id = "control") => new(id, "text", new(0, 0, 180, 40));
static InputActionDefinition Action(string id, string key, InputActionContext context = InputActionContext.Global) => new(id, new(InputDeviceKind.Keyboard, key), context);
static UiInputFrame Empty() => new(Array.Empty<InputBinding>(), null, false, false, false, InputActionContext.Menu);
static void VerifyAnalysisPopup(Fixture owner, OptionJudgements events, string id)
{
    long sequence = 0;
    void Note(string run, float delta, GameplayClockUnit unit = GameplayClockUnit.Seconds,
        JudgementDeltaKind kind = JudgementDeltaKind.MeasuredTimeDifference, string session = "session", int early = 3)
        => events.Observe!(new(++sequence, 1, delta, null, "sample", unit, "sample")
        {
            OriginalReturned = true, RuntimeNote = new(session, run, sequence), DeltaKind = kind,
            CountersAfter = new(0, 0, 3, early, 2, 1, 0)
        });
    void Start(string run) => owner.Events.Publish(new RunStarted(run, "song") { SessionId = "session" });
    void Finish(string run, int? fast, bool associated = true)
    {
        var result = new RunFinished(run, "song", 980000, .98, 51, 13, 2, 1, false, false)
            { SessionId = "session", AssociatedWithObservedStart = associated, Timing = fast is int n ? new(n, 5) : null };
        owner.Events.Publish(new GameLifecycleChange(GameLifecycleChangeKind.RunEnded, RunLifecyclePhase.Playing,
            new("session", 10, 3, "Level", run, "song", RunLifecyclePhase.Finished, null, true, true, true,
                Array.Empty<OperationError>()),
            new(DateTimeOffset.UtcNow, LifecycleObservationSource.VerifiedCallback, 0, "result"),
            RunEndReason.Completed, result));
    }
    double time = 1;
    string Read(bool keep = false)
    {
        owner.Events.Publish(new FrameUpdate(time++));
        var tab = owner.Backend.Windows.Single(w => w.Alive).Controls.Single();
        Check(tab.Definition.UseSettingsTab && !tab.Definition.UseDiscTab && tab.Text == "上局判定");
        tab.UsesNativeActivation = true;
        tab.QueueActivations();
        owner.Service.Tick();
        var popup = owner.Backend.Choice!;
        Check(popup.Alive);
        var prompt = popup.ReadPrompt();
        Equal("上局判定", prompt.Title);
        if (!keep)
        {
            popup.Submitted = UiChoiceAnswer.Cancel;
            owner.Service.Tick();
            Equal(1, popup.Disposals);
        }
        return prompt.Message;
    }
    Check(Read().Contains("暂无判定记录"));
    Start("first");
    Note("first", .12f);
    Start("retry");
    Note("retry", 0);
    Note("retry", -.030f);
    Note("retry", .060f);
    Note("retry", -.090f);
    Note("retry", .004f, GameplayClockUnit.RawGameUnits);
    Note("retry", float.NaN);
    Note("retry", 0, kind: JudgementDeltaKind.Sentinel);
    Note("retry", .22f, session: "wrong");
    Note("first", .12f);
    Finish("first", 77);
    Finish("retry", 11);
    Note("retry", .22f);
    Finish("retry", 99);
    string report = Read();
    Check(report.Contains("原版结算    Fast 11    Late 5") && !report.Contains("末次采样") &&
        report.Contains("Perfect 51    MaxPerfect 13    Bad 2    Miss 1") && report.Contains("非计时 1 次    无效 1 次"));
    Check(report.Contains("共 4 次") && report.Contains("[0,30)  1") && report.Contains("[30,60)  1") &&
        report.Contains("[60,90)  1") && report.Contains("90 及以上  1") && report.Contains("1 次偏差单位未确认"));
    Equal(report, Read());
    Start("empty");
    Finish("empty", 31, associated: false);
    Check(Read().Contains("没有采集到判定数据"));
    Start("no-counters");
    Note("no-counters", 0, kind: JudgementDeltaKind.Sentinel, early: -1);
    Finish("no-counters", null);
    string missing = Read();
    Check(missing.Contains("暂无 Fast / Late 数据") && missing.Contains("原版结算    Perfect 51") &&
        missing.Contains("非计时 1 次    无效 0 次") && !missing.Contains("[0,30)"));
    Start("sample-only");
    Note("sample-only", .012f);
    Finish("sample-only", null);
    string sampled = Read();
    Check(sampled.Contains("末次采样    Fast 3    Late 2") && sampled.Contains("原版结算    Perfect 51") &&
        !sampled.Contains("原版结算    Fast"));
    Start("raw");
    Note("raw", .01f, GameplayClockUnit.RawGameUnits);
    owner.Backend.SceneIdentity = "4:MainMenu";
    owner.Events.Publish(new GameSceneChanged("Level", "MainMenu"));
    string raw = Read();
    Check(raw.Contains("末次采样    Fast 3    Late 2") && !raw.Contains("[0,30)") && !raw.Contains("非计时") &&
        raw.Contains("暂无可换算为毫秒") && raw.Contains("1 次偏差单位未确认"));
    Finish("raw", 7);
    string final = Read(keep: true);
    Check(final.Contains("原版结算    Fast 7    Late 5") && !final.Contains("末次采样") && !final.Contains("[0,30)"));
    Check(!owner.Log.Messages.Any(m => m.Contains("Judgement analysis ")));
    var active = owner.Backend.Choice!;
    Check(owner.Host.Disable(id).Success && events.Active == 0 && events.Observe is null);
    Equal(1, active.Disposals);
    Equal(0, owner.Backend.LiveWindows);
    Check(owner.Host.Enable(id).Success && events.Active == 1 && Read().Contains("暂无判定记录"));
    Check(owner.Host.Disable(id).Success && events.Active == 0);
    Equal(0, owner.Backend.LiveWindows);
}

static void Check(bool value) { if (!value) throw new InvalidOperationException("Check failed."); }
static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"Expected {expected}, observed {actual}."); }
static void Code(ErrorCode code, OperationError? error) => Equal(code, error?.Code);
static void Throws<T>(Action run) where T : Exception { try { run(); } catch (T) { return; } throw new InvalidOperationException("Expected " + typeof(T).Name); }

[StructLayout(LayoutKind.Sequential)] readonly record struct ImpostorVector3(float X, float Y, float Z);
sealed class UiDemandSymbols : IModuleSymbolResolver
{ public AdapterSymbolProbe Probe(AdapterSymbolRequirement symbol) => new(symbol.Id, true, symbol.Type, null); }
sealed class CaptureLog : ILogger
{
    public List<string> Messages { get; } = new();
    public bool Throw;
    public void Log(LogLevel level, string message, Exception? exception = null) { Messages.Add(message); if (Throw) throw new IOException("sink failure"); }
}
sealed class Plugin : IRizPlugin
{
    private readonly Action<IPluginContext> _capture;
    public PluginManifest Manifest { get; }
    public Plugin(string id, Action<IPluginContext> capture, PluginDependency[]? dependencies=null, string[]? required=null)
    { Manifest = new(id, new(1, 0), new(1, 0), Dependencies:dependencies, RequiredCapabilities:required); _capture = capture; }
    public void Enable(IPluginContext context) => _capture(context);
    public void Disable() { }
}
sealed class OptionTestData : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "rtb-options-" + Guid.NewGuid().ToString("N"));
    public string FileFor(string plugin, string name)
        => Path.Combine(Root, "config", "plugin-" + plugin, "config-toggle-" + name + ".json");
    public void Dispose()
    {
        if (!Directory.Exists(Root)) return;
        var config = Path.Combine(Root, "config");
        if (Directory.Exists(config))
        {
            foreach (var dir in Directory.GetDirectories(config))
            {
                foreach (var file in Directory.GetFiles(dir, "config-toggle-*.json")) File.Delete(file);
                foreach (var file in Directory.GetFiles(dir, "config-choice-*.json")) File.Delete(file);
                Directory.Delete(dir);
            }
            Directory.Delete(config);
        }
        Directory.Delete(Root);
    }
}
sealed class OptionJudgements : IGameplayJudgementService, IDisposable
{
    internal int Active;
    internal Action<GameplayJudgementObservation>? Observe;
    public Result<JudgementObserverStatus> GetStatus() => throw new NotSupportedException();
    public Result<IDisposable> Subscribe(Action<GameplayJudgementObservation> observer, int priority = 0)
    {
        Observe = observer;
        Active++;
        return Result<IDisposable>.Ok(this);
    }
    public void Dispose() { Observe = null; Active--; }
}
sealed class ManagerThemes : IPluginDataService
{
    public string Selected = "mint";
    public int Changes;
    public Result<ServiceData> Invoke(ServiceRequest request)
    {
        if (request.Operation == "select")
        {
            Selected=request.Arguments!["id"];
            Changes++;
        }
        return Result<ServiceData>.Ok(new(Selected,new Dictionary<string,string>{{"mint","Mint"},{"sky","Sky"}}));
    }
}
sealed class ManagerScene : IGameStateService
{
    public string Scene="LevelList";
    public string? Run;
    public bool Playing;
    public long Generation=2;
    public Result<GameStateSnapshot> GetSnapshot() =>
        Result<GameStateSnapshot>.Ok(new(Scene,Run,null,Playing){SceneGeneration=Generation,SessionId="fixture"});
}
sealed class Fixture : IDisposable
{
    public MainThreadDispatcher Main { get; } = new();
    public CaptureLog Log { get; } = new();
    public Backend Backend { get; } = new();
    public CapabilityRegistry Registry { get; } = new(new("test", "test", "test", "test"));
    public Dictionary<string, IScopedPluginContext> Contexts { get; } = new();
    public RunFinished? Result;
    public HudRun? Playing;
    public GameStateSnapshot? Counters;
    public int SampleCount;
    public void BeginHudRun(string run = "one")
    {
        Playing = new("test", 3, run);
        Counters = new("Level", run, "song", true)
        {
            SessionId = "test", SceneGeneration = 3, Paused = false,
            Live = new(8, 9, 7, 6, 1, 0, 1000, 1000000, .3f, 1, 3, false)
                { LeftDisplay = new(0, "123,456"), RightDisplay = new(1, "98.23%") }
        };
    }
    public bool Returning;
    public UiInputService Service { get; }
    public PluginHost Host { get; }
    public EventHub Events { get; }
    public Fixture(string? dataRoot = null)
    {
        var events = Events = new EventHub(Log); Service = new(Main, Log, Backend)
        {
            LocalRunOwnsUi = () => Returning,
            CurrentResult = () => Result,
            HudRun = () => Playing,
            HudSnapshot = () => { ++SampleCount; return Counters; }
        };
        Registry.RegisterScoped<IOwnedUiService>(UiInputCapabilityIds.Windows, c => Service.ForPlugin(c));
        Registry.RegisterScoped<IInputActionService>(UiInputCapabilityIds.Actions, c => Service.ForPlugin(c));
        Registry.RegisterScoped<IGameNavigationService>(UiInputCapabilityIds.Navigation, c => Service.ForPlugin(c));
        Host = new(Registry, Main, events, Log, dataRoot);
        foreach (var id in new[] { "a", "b" }) { Host.Register(new Plugin(id, c => Contexts[id] = (IScopedPluginContext)c)); if (!Host.Enable(id).Success) throw new InvalidOperationException("Enable failed."); }
    }
    public InstalledModManager InstallManagement(out ManagerScene game, Func<OperationError?>? saveFailure=null)
    {
        game = new ManagerScene();
        Backend.SceneIdentity="2:LevelList";
        Registry.Register<IGameStateService>(GameCapabilityIds.Scenes,game);
        var manager = new InstalledModManager(Host,saveFailure);
        Registry.RegisterScoped<IInstalledModService>(ModManagementCapabilityIds.Installed,manager.ForPlugin);
        return manager;
    }
    public IOwnedUiService Ui(string owner) => Contexts[owner].GetService<IOwnedUiService>(UiInputCapabilityIds.Windows).Service!;
    public IInputActionService Input(string owner) => Contexts[owner].GetService<IInputActionService>(UiInputCapabilityIds.Actions).Service!;
    public IGameNavigationService Nav(string owner) => Contexts[owner].GetService<IGameNavigationService>(UiInputCapabilityIds.Navigation).Service!;
    public void Press(string key, InputActionContext context = InputActionContext.Menu) { Backend.Frame = new(new[] { new InputBinding(InputDeviceKind.Keyboard, key) }, null, false, false, false, context); Service.Tick(); }
    public void Mouse(bool down, bool up, UiPoint point) { Backend.Frame = new(down ? new[] { new InputBinding(InputDeviceKind.Mouse, "Left") } : Array.Empty<InputBinding>(), point, down, up, false, InputActionContext.Menu); Service.Tick(); }
    public void Dispose() { Host.Dispose(); Service.Dispose(); Main.Dispose(); }
}
sealed partial class Backend : IUiInputBackend, IStockResultBackend
{
    public bool SupportsResultSections { get; set; } = true;
    public string? Label;
    public int ResultMounts, ResultReleases;
    public bool FailResultMount;
    public IDisposable MountResultText(string text)
    {
        if (FailResultMount) throw new InvalidOperationException("Result control is unavailable.");
        if (Label is not null) throw new Exception("Result label was not released.");
        Label = text; ++ResultMounts;
        return new LabelOwner(this);
    }
    private sealed class LabelOwner : IDisposable
    {
        private readonly Backend _backend;
        public LabelOwner(Backend backend) => _backend = backend;
        public void Dispose() { _backend.Label = null; _backend.ResultReleases++; }
    }
    private string _scene = "1:MainMenu";
    public int SceneReads;
    public string SceneIdentity { get { SceneReads++; return _scene; } set => _scene = value; }
    public string? CapturedInputScene { get; set; }
    public bool MenuReady = true, KeyboardReady = true, NavigationReady = true, ApplicationFocused = true, FailCreate, Disposed, GamepadReady;
    public int Created, Captures, NavigationCalls;
    public bool HasPendingInput { get; set; } = true;
    public Func<Result<OfficialChartSelectionSnapshot>>? OfficialSelection;
    public Func<OfficialChartSelectionSnapshot, Result>? OfficialPlaySubmission;
    public int OfficialSelectionReads;
    public List<NativeWindow> Windows { get; } = new();
    public NativeWindow Last => Windows.Last();
    public int LiveWindows => Windows.Count(x => x.Alive);
    public UiInputFrame Frame = new(Array.Empty<InputBinding>(), null, false, false, false, InputActionContext.Menu);
    public bool UseNativeSceneInput;
    private UiInputFrame CurrentFrame => UseNativeSceneInput ? Frame with { Context = NativeUiInputBackend.InputContext(SceneIdentity.Split(':', 2)[1]) } : Frame;
    public InputUpdateEdgeCollector? Edges;
    private Func<IReadOnlyList<InputBindingOwner>> _bindingSource = () => Array.Empty<InputBindingOwner>();
    private Func<IReadOnlyList<InputFocusInfo>> _focusSource = () => Array.Empty<InputFocusInfo>();
    public void SetInputBindingSource(Func<IReadOnlyList<InputBindingOwner>> source) => _bindingSource = source;
    public void SetInputFocusSource(Func<IReadOnlyList<InputFocusInfo>> source) => _focusSource = source;
    public void InvalidateInputAction(string id) => Edges?.InvalidateAction(id);
    public bool IsCurrentInputAction(InputActionEdge action) => Edges?.IsCurrent(action) ?? true;
    public void ClearInput() => Edges?.Reset();
    public void QueueInput(long invocation, params string[] keys)
        => QueueBindings(invocation, keys.Select(key => new InputBinding(InputDeviceKind.Keyboard, key)).ToArray());
    public void QueueBindings(long invocation, params InputBinding[] bindings)
        => Edges!.Add(invocation, 16, _bindingSource(), bindings, null, false, false, (uint)invocation,
            new(CurrentFrame.Context, Frame.ExternalTextEditing, ApplicationFocused, _focusSource()));
    public void LoseGamepad() { GamepadReady = false; NativeUiInputBackend.InvalidateGamepadEdges(Edges!, _bindingSource()); }
    public bool SupportsSongButtons { get; set; } = true;
    public Func<Result<OfficialSongScores>>? SongScores;
    public int SongScoreReads;
    public bool ScoreDisplayRequested;
    public Result<OfficialSongScores> ReadOfficialSongScores(bool includeDisplay)
    {
        ScoreDisplayRequested = includeDisplay;
        SongScoreReads++;
        return SongScores?.Invoke() ?? Result<OfficialSongScores>.Fail(new(ErrorCode.NotReady, "No scores."));
    }
    public bool SongSelectReady = true;
    public long SongCanvasGeneration = 1;
    public IReadOnlyList<UiMountInfo> GetMounts(UiMountInfo? pendingSongList)
    {
        var scene = SceneIdentity.Split(':', 2)[1];
        var menu = MenuReady && scene is ("MainMenu" or "FakeMainMenu");
        var song = SongSelectReady && scene == "LevelList";
        return new[] { new UiMountInfo(UiMountIds.Overlay, true, scene, null, 1, "owned"),
            new UiMountInfo(UiMountIds.MainMenu, menu, menu ? scene : null, menu ? null : "menu absent", 2, "borrowed"),
            pendingSongList ?? new UiMountInfo(UiMountIds.SongSelect, song, song ? scene : null, song ? null : "card absent", SongCanvasGeneration, "borrowed") };
    }
    public IReadOnlyList<InputDeviceInfo> GetDevices() => new[] { new InputDeviceInfo(InputDeviceKind.Keyboard, KeyboardReady ? InputSupport.RuntimeAvailable : InputSupport.Unsupported, "test", "keyboard unavailable"), new InputDeviceInfo(InputDeviceKind.Mouse, InputSupport.RuntimeAvailable, "test", null), new InputDeviceInfo(InputDeviceKind.Gamepad, GamepadReady ? InputSupport.RuntimeAvailable : InputSupport.Unsupported, "synthetic digital gamepad", "fixture unavailable") };
    public bool ChoiceSupported = true;
    public FakeGameChoice? Choice;
    public UiMenuPrompt? LastMenu;
    public IStockChoiceWindow OpenMenu(UiMenuPrompt menu)
    {
        if (!ChoiceSupported) throw new NotSupportedException("Not a verified build.");
        LastMenu = menu;
        return Choice = new(new(menu.Id,menu.Title,string.Join("\n",menu.Items))) { MenuSelection = menu.Selected };
    }
    public IStockChoiceWindow OpenChoice(UiChoicePrompt prompt)
        => ChoiceSupported ? Choice = new(prompt) : throw new NotSupportedException("Not a verified build.");
    public int MainSettingsRequests;
    public bool MainSettingsSupported = true;
    public IUiNativeWindow CreateMainSettings(string qualifiedId, UiWindowDefinition definition)
    {
        ++MainSettingsRequests;
        if (!MainSettingsSupported) throw new NotSupportedException("Selector absent.");
        if (definition.MountId != UiMountIds.MainMenu || definition.Modal) throw new Exception("Wrong selector.");
        return Create(qualifiedId, definition);
    }
    public IUiNativeWindow Create(string qualifiedId, UiWindowDefinition definition)
    { if (FailCreate) throw new InvalidOperationException("creation fault"); Created++; var window = new NativeWindow(definition); Windows.Add(window); return window; }
    public UiInputFrame Capture(IReadOnlyList<InputBindingOwner> bindings)
    {
        Captures++; var frame = CurrentFrame; Frame = new(Array.Empty<InputBinding>(), null, false, false, false, InputActionContext.Menu);
        return Edges is null ? frame : frame with { Updates = Edges.Drain(), Pressed = Array.Empty<InputBinding>(), LeftDown = false, LeftUp = false };
    }
    public IReadOnlyList<GameNavigationTarget> GetNavigationTargets() => new[] { new GameNavigationTarget(NativeUiInputBackend.ActivateSelected, NavigationReady, NavigationReady ? null : "not ready", "GameManager.mainMenuControl.EnterCurrentButton", new[] { "menu ready" }, false) };
    public Result Navigate(string id) => id != NativeUiInputBackend.ActivateSelected ? Result.Fail(new(ErrorCode.OperationUnsupported, "unknown")) : !NavigationReady ? Result.Fail(new(ErrorCode.NavigationUnavailable, "not ready")) : Navigate();
    private Result Navigate() { NavigationCalls++; return Result.Ok(); }
    public Result SubmitOfficialPlay(OfficialChartSelectionSnapshot expected)
        => OfficialPlaySubmission?.Invoke(expected) ?? Result.Fail(new(ErrorCode.OperationUnsupported, "No observed chart submit is attached."));
    public Result<OfficialChartSelectionSnapshot> ReadOfficialChartSelection()
    {
        OfficialSelectionReads++;
        return OfficialSelection?.Invoke() ?? Result<OfficialChartSelectionSnapshot>.Fail(new(ErrorCode.NavigationUnavailable,
            "The official card has no selected chart.", UiInputCapabilityIds.OfficialChartSelection, Retryable: true));
    }
    public void Dispose() { Disposed = true; Edges?.Dispose(); }
}
sealed class FakeGameChoice : IStockChoiceWindow
{
    private readonly UiChoicePrompt _prompt;
    internal FakeGameChoice(UiChoicePrompt prompt) => _prompt = prompt;
    public int? MenuSelection { get; set; }
    public int Disposals;
    public bool Closed, Opening;
    public bool Alive => Disposals == 0;
    public UiChoiceAnswer? Submitted { get; set; }
    public UiChoicePrompt ReadPrompt() => _prompt;
    public Result Dismiss()
    {
        if (Submitted is not null) return Result.Fail(new(ErrorCode.Conflict, "Player submitted first."));
        if (Opening) return Result.Fail(new(ErrorCode.NotReady, "Opening.", Retryable: true));
        Closed = true;
        return Result.Ok();
    }
    public bool HitTest(UiPoint screen) => true;
    public UiViewport Viewport => throw new NotSupportedException();
    public void Layout(UiLayout layout) => throw new NotSupportedException();
    public IUiNativeControl Add(UiControlKind kind, UiControlDefinition definition, int limit) => throw new NotSupportedException();
    public void Focus() { }
    public void Dispose() { Disposals++; }
}

sealed class StockSongPage : IStockSongView
{
    public UiSongList Shown { get; private set; } = null!;
    public UiSongCommand? Pending;
    public bool Disposed;
    public void Present(UiSongList list)
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        if (Shown is null || !NativeUiInputBackend.SameSongView(Shown, list)) Pending = null;
        Shown = list;
    }

    public UiSongCommand? TakeCommand()
    {
        ObjectDisposedException.ThrowIf(Disposed, this);
        var command = Pending;
        Pending = null;
        return command is null ? null : NativeUiInputBackend.ResolveSongCommand(Shown, command);
    }

    public void Dispose() { Disposed = true; Pending = null; }
}

sealed class NativeWindow : IUiNativeWindow
{
    public bool Expired, ThrowDispose, FailControlRead;
    private bool _disposed;
    private UiLayout _layout;
    public bool Alive => !_disposed && !Expired;
    public List<NativeControl> Controls { get; } = new();
    public StockSongPage? Page { get; private set; }
    public IStockSongView OpenSongs()
    {
        if (Page is { Disposed: false }) throw new InvalidOperationException("The stock template was opened twice.");
        return Page = new StockSongPage();
    }
    public string MountId { get; }
    public UiWindowDefinition Definition { get; }
    public NativeWindow(UiWindowDefinition definition) => (_layout, MountId, Definition) = (definition.Layout, definition.MountId, definition);
    public UiViewport Viewport => UiCoordinates.Fit(1920, 1080, null, new(0, 0, 1920, 1080), _layout);
    public int Layouts, HitTests;
    public void Layout(UiLayout layout) { Layouts++; _layout = layout; }
    public bool HitTest(UiPoint point) { HitTests++; return point.X is >= 0 and < 500 && point.Y is >= 0 and < 400; }
    public IUiNativeControl Add(UiControlKind kind, UiControlDefinition definition, int characterLimit)
    { var control = new NativeControl(this, definition, kind == UiControlKind.TextField, FailControlRead); Controls.Add(control); return control; }
    public void Focus() { foreach (var control in Controls) control.Focused = false; }
    public void Dispose() { if (_disposed) return; _disposed = true; foreach (var control in Controls.ToArray()) control.Dispose(); if (ThrowDispose) throw new InvalidOperationException("cleanup fault"); }
}
sealed class NativeControl : IUiNativeControl
{
    private readonly NativeWindow _window; private string _text; private readonly bool _field, _failRead; private bool _disposed;
    public bool Focused;
    public bool UsesNativeActivation { get; set; }
    public int DrainCount { get; private set; }
    public int PendingActivations { get; private set; }
    public string Id { get; }
    public UiControlDefinition Definition { get; }
    public NativeControl(NativeWindow window, UiControlDefinition definition, bool field, bool failRead)
        => (_window, Id, _text, _field, _failRead, Definition) = (window, definition.Id, definition.Text, field, failRead, definition);
    public bool Alive => !_disposed && _window.Alive;
    public bool IsFocused => Focused;
    public string Text { get => _failRead ? throw new InvalidOperationException("read fault") : _text; set => _text = value; }
    public bool HitTest(UiPoint point) => point.X is >= 0 and < 180 && point.Y is >= 0 and < 40;
    public void Focus() { if (!_field) throw new NotSupportedException(); Focused = true; }
    public void QueueActivations(int count = 1)
    { if (count < 1) throw new ArgumentOutOfRangeException(nameof(count)); if (!_disposed) PendingActivations = checked(PendingActivations + count); }
    public int DrainActivations() { DrainCount++; var count = PendingActivations; PendingActivations = 0; return count; }
    public void Dispose() { if (_disposed) return; _disposed = true; PendingActivations = 0; _window.Controls.Remove(this); }
}
