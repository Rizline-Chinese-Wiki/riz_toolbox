using RizToolbox.Core;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Core.Hooks;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

internal static class DeveloperPanelChecks
{
    private sealed class Modifications : IRunModificationService
    {
        public int Reads;
        public bool Full, Busy;
        public Result<RunModificationJournalSnapshot> Read(RunModificationQuery? query = null)
        {
            ++Reads;
            if (query?.MaximumEntries != 32) throw new InvalidOperationException("Unbounded modification read");
            if (Busy) return Result<RunModificationJournalSnapshot>.Fail(
                new(ErrorCode.Conflict, "Audit <busy>\nretry", RunModificationCapabilityIds.Read));
            var lifecycle = new GameLifecycleSnapshot("test", 77, 2, "InLevel", "run-42", "song-Easy",
                RunLifecyclePhase.Playing, false, true, true, true, Array.Empty<OperationError>());
            var record = new RunModificationRecord(1, "test", "run-42", 4, 2, "test.mod", "fixture",
                "override", "speed", RunModificationCategory.GameplayControl, RunModificationOutcome.Applied,
                RunModificationAssociation.CurrentObservedRun, "verified", 0.0);
            var effect = new RunModificationActiveEffect("effect-1", "test.mod", "fixture", "override", "speed",
                RunModificationCategory.GameplayControl, "verified", 4, false, false);
            var counters = new RunModificationCounters(1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            if (Full)
                return Result<RunModificationJournalSnapshot>.Ok(new(5,
                    lifecycle with { Phase = RunLifecyclePhase.ObservationLost, Paused = null, PauseAvailable = false },
                    Enumerable.Range(1, 32).Select(i => record with { Sequence = i, RunId = i == 1 ? null : record.RunId }).ToArray(),
                    Array.Empty<RunModificationRunInfo>(),
                    Enumerable.Range(1, 5).Select(i => effect with { EffectId = $"effect-{i}", TargetId = $"target-{i}" }).ToArray(),
                    new(36, 1, 1, 2, 3, 4, 5, 6, 0, 0, 0), true));
            return Result<RunModificationJournalSnapshot>.Ok(new(4, lifecycle,
                new[] { record }, Array.Empty<RunModificationRunInfo>(), new[] { effect }, counters, false));
        }
    }

    private sealed class Diagnostics : IDeveloperDiagnosticsService
    {
        public bool Ready;
        public int Reads;
        public int GraphReads;
        public int VolumeReads;
        public bool VolumeFault;
        public long Revision = 77;
        public OperationResult<IReadOnlyList<DeveloperVolumeInfo>> Volumes =
            OperationResult<IReadOnlyList<DeveloperVolumeInfo>>.Fail(ErrorCode.NotReady, "Settings not ready");
        public OperationResult<IReadOnlyList<DeveloperVolumeInfo>> ReadVolumes()
        {
            ++VolumeReads;
            if (VolumeFault) throw new InvalidOperationException("PRIVATE volume error");
            return Volumes;
        }
        public string? LastMod;
        public OperationResult<DeveloperModRelations> ReadRelations(string modId)
        {
            ++GraphReads;
            LastMod = modId;
            if (modId != "a")
                return OperationResult<DeveloperModRelations>.Fail(ErrorCode.TargetMissing, "模组已撤回");
            return OperationResult<DeveloperModRelations>.Ok(new(modId, new(1,0), true, new DeveloperModRule[]
            {
                new(DeveloperModRuleKind.Required, "a", new(1,0), true, "base", new(2,0), true, new(1,0), new(3,0), true),
                new(DeveloperModRuleKind.Optional, "a", new(1,0), true, "absent", null, false, new(1,0), null, null),
                new(DeveloperModRuleKind.Conflict, "opposite", new(1,0), false, "a", new(1,0), true, null, new(2,0), true),
                new(DeveloperModRuleKind.LoadAfter, "a", new(1,0), true, "ordered", null, false, null, null, null),
                new(DeveloperModRuleKind.Optional, "optional", new(3,0), true, "a", new(1,0), true, new(2,0), null, false),
            }, new[] { "indirect", "direct" }));
        }
        public OperationResult<DeveloperSnapshot> Read()
        {
            ++Reads;
            if (!Ready) return OperationResult<DeveloperSnapshot>.Fail(ErrorCode.NotReady, "Waiting for snapshot");
            return OperationResult<DeveloperSnapshot>.Ok(new(Revision, 312, "LevelList", 2, "run-42", "song-Easy",
                RunLifecyclePhase.Playing, false, true, null, 4,
                new[] { new DeveloperModInfo("test.mod", InstalledModState.Enabled, true, 1, 4, 2,
                    ErrorCode.NotReady, "<b>name</b>\nextra", true),
                    new DeveloperModInfo("a", InstalledModState.Enabled, true, 1, 0, 1, null, null, false)
                        { EntryChanged = true },
                    new DeveloperModInfo("riz.developer-panel", InstalledModState.Enabled, true, 1, 0, 1, null, null, false) },
                Enumerable.Range(0, 23).Select(i => new DeveloperCapabilityInfo(i == 0 ? GameplayCapabilityIds.Controls : $"cap.{i:00}", new(1,0),
                    i>0, 1, i==0 ? "not yet" : null)).ToArray(),
                new[] { new DeveloperModuleInfo("ui.input", AdapterModuleState.Active,
                    AdapterVerificationTier.RuntimeProbed, 1, null, null) }, Array.Empty<DeveloperLifecycleInfo>()));
        }
    }

    public static void Run(string packages)
    {
        using var loaded = PluginPackageLoader.LoadDirectory(packages, new CaptureLog());
        using var f = new Fixture();
        const string id = "riz.developer-panel";
        void Require(bool ok, string step)
        {
            if (!ok) throw new InvalidOperationException($"Developer panel {step}. " +
                string.Join(" ", f.Log.Messages.TakeLast(5)));
        }
        Require(loaded.Diagnostics.Count == 0 && loaded.Plugins.Single().Manifest.Id == id, "external package");
        var optional = loaded.Plugins.Single().Manifest.OptionalCapabilities;
        Require(optional?.Contains(GameSettingsCapabilityIds.Read) == true &&
            !optional.Contains(GameSettingsCapabilityIds.Override), "read-only settings opt-in");
        var manager = f.InstallManagement(out var scene);
        f.Registry.Register<object>(GameCapabilityIds.Runs, new());
        f.Registry.Register<IPerformanceService>(PerformanceCapabilityIds.Read, new CallbackPerformanceMonitor());
        var diagnostics = new Diagnostics();
        f.Registry.Register<IDeveloperDiagnosticsService>(DeveloperCapabilityIds.Inspect, diagnostics);
        var modifications = new Modifications();
        f.Registry.RegisterScoped<IRunModificationService>(RunModificationCapabilityIds.Read, _ => modifications);
        using var hooks = new HookDispatcher(f.Main, f.Log);
        using var services = new RizToolbox.Core.Services.InterPluginServiceRegistry(f.Main, f.Log);
        f.Registry.RegisterScoped<IPluginServices>(InterPluginCapabilityIds.Services, c => services.ForPlugin(c));
        void Declare<T>(HookPoint<T> point)
            => Require(hooks.Declare(point, "test", "test", "test").Success, point.Id);
        Declare(GameHookPoints.Pause);
        Declare(GameHookPoints.Resume);
        Declare(GameHookPoints.Judge);
        Declare(GameHookPoints.Retry);
        Declare(GameHookPoints.Back);
        Declare(GameHookPoints.Skip);
        f.Registry.RegisterScoped<IHookService>(HookCapabilityIds.Observe, c => hooks.ForPlugin(c));
        Require(f.Host.Register(loaded.Plugins.Single()).Success && f.Host.Enable(id).Success, "activate");
        var demand = f.Host.GetRequiredCapabilityDemand();
        Require(!demand.Contains(GameSettingsCapabilityIds.Override) && demand.Contains(GameSettingsCapabilityIds.Read) &&
            !demand.Contains(GameSettingsCapabilityIds.Changes), "developer panel needs read-only settings, without changes or slider access");
        var peers = services.ForPlugin(f.Contexts["b"]);
        var query = new ServiceQuery("riz.developer-panel.navigation", new(1, 0), new(2, 0));
        var view = peers.Lookup<IPluginDataService>(query);
        Require(view.Available && view.Descriptor?.ProviderId == id, "publish optional navigation");
        OperationResult<ServiceData> Navigate(string operation, string? page = null)
            => view.Service!.Invoke(new(operation, page == null ? null : new Dictionary<string, string> { ["page"] = page }));
        double elapsed = 0;
        void Tick(double delta = .1)
        {
            manager.Pump();
            f.Backend.Frame = new(Array.Empty<InputBinding>(), null, false, false, false, InputActionContext.Menu);
            f.Service.Tick();
            f.Events.Publish(new FrameUpdate(elapsed += delta));
        }
        int Subscribers() => hooks.GetDiagnostics().Sum(x => x.Subscribers);
        int Panels() => f.Backend.Windows.Count(x => x.Alive && x.MountId == UiMountIds.Overlay);
        NativeControl Find(string key) => f.Backend.Windows.Single(x => x.Alive && x.MountId == UiMountIds.Overlay)
            .Controls.Single(x => x.Id == key);
        void Click(string key)
        {
            var control = Find(key);
            control.UsesNativeActivation = true;
            control.QueueActivations();
            Tick();
        }
        bool Contains(string text) => Find("body").Text.Contains(text, StringComparison.Ordinal);
        Tick();
        Tick(2);
        Require(diagnostics.Reads == 0 && diagnostics.VolumeReads == 0 && Subscribers() == 0 && Panels() == 0, "closed at startup");
        Require(Navigate("status").Value?.Value == "closed" && Navigate("show", "bad").Error?.Code == ErrorCode.InvalidArgument &&
            Navigate("reload").Error?.Code == ErrorCode.InvalidArgument && !Navigate("close", "events").Success &&
            !Navigate("show").Success && diagnostics.Reads == 0 && Panels() == 0, "reject unknown panel requests without work");
        var settings = f.Backend.Windows.Where(x => x.Alive).SelectMany(x => x.Controls)
            .Single(x => x.Definition.UseSettingsTab && x.Text == "开发");
        settings.UsesNativeActivation = true;
        settings.QueueActivations();
        Tick();
        Require(Panels()==1 && Contains("Waiting for snapshot"),
            $"settings tab and unavailable capture (panels {Panels()}, reads {diagnostics.Reads}, created {f.Backend.Created}, clicks {settings.DrainCount}, pending {settings.PendingActivations}, state {f.Host.Statuses.Single(x=>x.Id==id).State}, focus {string.Join(',', f.Input("a").GetFocusStack())})");
        diagnostics.Ready = true;
        Tick(1);
        Require(Contains("run-42") && Contains("song-Easy") && Find("footer").Text.Contains("已截断"), "session");
        var reads = diagnostics.Reads;
        Tick();
        Require(reads == diagnostics.Reads, "idle throttling");
        Click("page1");
        Require(Contains("test.mod") && Contains("需重启") && !Contains("<b>") && !Contains("\nextra"), "mods");
        Require(diagnostics.GraphReads == 0, "no dependency work on other tabs");
        Click("page7");
        Require(Contains("模组已撤回") && diagnostics.LastMod == "test.mod", "unavailable dependency view");
        Click("activation");
        Click("next");
        Click("page7");
        Require(diagnostics.LastMod == "a" && Contains("间接依赖") && Contains("indirect") &&
            Contains("必需") && Contains("未安装") && Contains("对方声明冲突") && Contains("版本冲突") &&
            Find("footer").Text.StartsWith("1 / 2"), "current mod dependency report");
        int graphReads = diagnostics.GraphReads;
        Tick(1);
        Click("next");
        Require(Contains("仅决定加载顺序") && Contains("版本不符") && diagnostics.GraphReads == graphReads,
            "paging and redraw use the same report");
        Click("refresh");
        Require(diagnostics.GraphReads == graphReads + 1 && Contains("仅决定加载顺序"), "read fresh dependency status");
        Click("activation");
        Require(Contains("新的 DLL") && Find("activation").Text == "停用", "changed row");
        Click("activation");
        Require(Panels() == 0 && f.Backend.Choice?.ReadPrompt().Title == "确认停用模组", "native confirmation");
        Require(Navigate("show", "events").Error?.Code == ErrorCode.Conflict &&
            Navigate("close").Error?.Code == ErrorCode.Conflict && Subscribers() == 0, "no navigation over a native confirmation");
        void Answer(UiChoiceAnswer answer)
        {
            f.Backend.Choice!.Submitted = answer;
            Tick(); Tick();
        }
        Answer(UiChoiceAnswer.Cancel);
        Require(Panels()==1 && Contains("已取消") && Find("activation").Text == "停用", "cancel activation");
        Click("activation");
        Answer(UiChoiceAnswer.Confirm);
        Require(Find("refresh").Text == "重载 DLL" && Find("activation").Text == "启用", "explicitly stopped");
        Click("refresh");
        Require(Contains("不支持") && Find("activation").Text=="启用", "absent loader keeps mod disabled");
        Click("activation");
        Answer(UiChoiceAnswer.Confirm);
        Require(Find("activation").Text=="停用" && Contains("Enabled"), "confirmed activation");
        scene.Scene = "InLevel";
        Tick(1);
        Require(Contains("返回选曲页") && Find("activation").Text == "返回概览", "no in-run writes");
        scene.Scene = "LevelList";
        Click("next");
        Require(Contains("通过 Creator") && Find("activation").Text == "返回概览", "no self-replacement");
        Click("page2");
        Require(Contains("not yet") && Find("footer").Text.StartsWith("1 / 3"), "capabilities");
        Click("refresh");
        Require(Contains("riz.gameplay.controls") && Contains("Conditional") && Contains("not yet") &&
            Contains("Request 自动绑定当前局次") && Contains("RequiredLocalAttempt") && Contains("任意跳转关闭") &&
            Contains("变速默认关闭") && Contains("释放控制权") && Find("body").Text.Split('\n').Length == 10 &&
            Find("refresh").Text == "列表", "static and live capability details, full limits and recovery");
        Click("next");
        Require(Contains("cap.01") && Contains("未列入"), "unknown provider stays explicit");
        Click("refresh");
        Require(Find("footer").Text.StartsWith("1 / 3"), "return to the current group");
        Click("prev");
        Require(Contains("cap.22"), "previous wraps");
        Click("next");
        Require(Contains("not yet"), "next wraps");
        Click("page3");
        Require(Contains("ui.input"), "modules");
        var section = f.Ui("a").AddPauseSection("practice", _ => "PRIVATE");
        Require(section.Success, "pause registration");
        Click("page4");
        Require(Contains("挂点"), "UI");
        Require(Contains("已挂载") && Contains("riz.developer-panel / developer"), "settings button ownership");
        Require(Contains("暂停菜单") && Contains("等待显示") && Contains("a / practice") &&
            !Contains("PRIVATE") && f.SampleCount == 0, "section identity without formatting or sampling");
        section.Value!.Dispose();
        Require(f.Backend.TreeReads == 0 && Find("refresh").Text == "层级", "no automatic hierarchy scans");
        Click("refresh");
        Require(Contains("Canvas") && Find("activation").Text == "概览", "original roots");
        Click("next");
        Click("refresh");
        Require(Contains("Node200") && Contains("禁用") && Contains("隐藏") && !Contains("<b>") &&
            !Contains("\nextra") && Find("activation").Text == "上一级", "duplicate root and plain text");
        var treeReads = f.Backend.TreeReads;
        Tick(1); Tick(1);
        Require(f.Backend.TreeReads == treeReads, "no polling while viewing a branch");
        Click("prev");
        Require(Contains("Node210") && Find("footer").Text.StartsWith("11 / 11"), "wrapped last page");
        Click("next");
        Click("refresh");
        Require(Contains("Node10002"), "enter nested branch");
        Click("activation");
        Require(Contains("Node200"), "restore previous index");
        f.Backend.TreeChanged = 10;
        Click("refresh");
        Require(Contains("控件已改变") && Find("refresh").Text == "重读", "stale identity");
        Click("refresh");
        Require(Contains("Canvas") && f.Backend.TreeItems == f.Backend.TreeReleases, "recover at roots");
        Click("activation");
        Require(Contains("挂点") && Find("prev").Text == "上一页", "return to UI summary");

        Click("page5");
        Require(Subscribers() == 12, "subscriptions");
        foreach (var phase in new[] { HookPhase.Before, HookPhase.After })
        {
            hooks.Publish(GameHookPoints.Retry, phase, new(37));
            hooks.Publish(GameHookPoints.Back, phase, new(38));
            hooks.Publish(GameHookPoints.Skip, phase, new(39));
        }
        Tick(1);
        Require(Contains("Retry  #37") && Contains("Pause.Back  #38") && Contains("Skip  #39") &&
            Contains("Before") && Contains("After"), "controller callbacks");
        for (int i=1; i<=35; ++i) hooks.Publish(GameHookPoints.Pause, HookPhase.Before, new(i));
        hooks.Publish(GameHookPoints.Judge, HookPhase.After, new(36, 3, -0.02f));
        Tick(1);
        Require(Contains("After") && Contains("Judge  #36") && Contains("Before") &&
            Find("footer").Text.StartsWith("1 / 4"), "bounded trace");
        Click("prev");
        Require(Contains("Pause  #5") && !Contains("Pause  #4"), "oldest event expired");
        Click("page6");
        Require(Contains("P95") && Subscribers()==0, "performance and release");
        Require(modifications.Reads == 0, "no audit polling on other pages");
        modifications.Full = true;
        Click("page8");
        Require(Contains("丢弃 15") && Contains("拒绝 6") && Contains("暂停状态未知") && !Contains("进行中") &&
            Contains("target-5") && Contains("最近 32 条"), "all effects, drop counters and unknown pause");
        Tick(1);
        Click("next");
        Require(Contains("#32 ") && modifications.Reads == 1, "newest record first, no read on redraw or paging");
        Click("prev"); Click("prev");
        Require(Contains("#1 ") && Contains("局次 未关联") && modifications.Reads == 1, "oldest retained record");
        modifications.Busy = true;
        Click("refresh");
        Require(modifications.Reads == 2 && Contains("Audit") && !Contains("<busy>") && !Contains("#1 "),
            "refresh drops stale audit and sanitizes read error");
        modifications.Full = modifications.Busy = false;
        Tick(1);
        Require(modifications.Reads == 3 && Contains("未暂停") && !Contains("Audit"), "transient failure recovers");
        f.Events.Publish(new GameSceneChanged("LevelList","InLevel"));
        Tick();
        Require(modifications.Reads == 4 && Contains("当前局 run-42"), "scene change invalidates audit");
        Click("close");
        Require(Panels()==0, "close button");
        f.Press("F10");
        Tick();
        Require(modifications.Reads == 5 && Contains("当前局 run-42"), "reopening invalidates audit");
        Click("page6");
        Click("close");
        PluginResourceCounts? stable = null;
        for (int i=0; i<20; ++i)
        {
            reads = diagnostics.Reads;
            Tick(1);
            Require(reads==diagnostics.Reads, "no work while closed");
            f.Press("F10");
            Tick();
            Require(Panels()==1, "keyboard open");
            Click("page1"); Click("next"); Click("page7");
            Require(Contains("对方声明冲突") && !Contains("已撤回"), "reopen dependencies");
            Click("page8");
            Require(modifications.Reads == 6 + i && Contains("记录 1") && Contains("当前局 run-42") &&
                Contains("test.mod") && Contains("生效修改 1"),
                "reopen modification audit");
            Click("page4"); Click("refresh"); Click("refresh");
            Require(Contains("Node1100") && f.Backend.TreeItems == f.Backend.TreeReleases, "release hierarchy roots");
            f.Events.Publish(new GameSceneChanged("LevelList","InLevel"));
            Tick();
            Require(Contains("挂点") && !Contains("Node1100"), "discard branch on scene change");
            Click("page5");
            Require(Subscribers()==12, "reopen subscribers");
            f.Events.Publish(new GameSceneChanged("LevelList","InLevel"));
            Require(Subscribers()==0 && Panels()==0, "scene release");
            Tick();
            Require(Subscribers()==12 && Panels()==1, "single reattach");
            f.Press("F10");
            Tick();
            Require(Panels()==0 && Subscribers()==0, "keyboard close");
            var retained = f.Host.GetResourceCounts().Single(x=>x.PluginId==id);
            stable ??= retained;
            Require(stable==retained, $"resource growth in cycle {i}");
        }
        f.Press("F10");
        Tick();
        Require(Subscribers()==12 && f.Host.Disable(id).Success && Panels()==0 && Subscribers()==0, "disable open");
        Require(!f.Input("a").GetBindings().Any(x=>x.PluginId==id), "release hotkey");
        Require(!peers.Lookup<IPluginDataService>(query).Available, "withdraw navigation");
        Require(f.Host.Enable(id).Success, "restore developer panel");
        var current = peers.Lookup<IPluginDataService>(query);
        Require(current.Available && current.Descriptor!.Generation != view.Descriptor!.Generation, "new navigation generation");
        view = current;
        foreach (var page in new[] { "session", "mods", "capabilities", "modules", "ui", "events", "performance", "dependencies", "modifications" })
        {
            Require(Navigate("show", page).Value?.Value == "pending", $"request {page} before its first draw");
            Tick(1);
            var shown = Navigate("status").Value;
            Require(shown?.Value == "ready" && shown.Fields!["page"] == page &&
                Navigate("show", page).Value?.Value == "ready" && Panels() == 1, $"confirm {page} once");
            Require(Subscribers() == (page == "events" ? 12 : 0), $"trace demand {page}");
        }

        // Opening Effects, changing scenes and toggling F10 above must never sample volume.
        modifications.Full = true;
        Click("refresh");
        Click("next");
        Require(diagnostics.VolumeReads == 0 && Find("activation").Text == "查看音量" && Contains("#32 "),
            "volume inspection is opt-in even on the audit tab");
        Click("activation");
        Require(diagnostics.VolumeReads == 1 && Contains("待游戏就绪后刷新") &&
            Find("activation").Text == "返回审计" && Navigate("status").Value?.Fields?["volumeCount"] == "0",
            "unavailable settings stay explicit");
        Tick(1);
        Require(diagnostics.VolumeReads == 1, "no automatic retry while settings are unavailable");

        var empty = Array.Empty<MutationHolder<float>>();
        var volumes = new DeveloperVolumeInfo[]
        {
            new("rizline.audio.master-volume", .41f, .85f, .62f, new MutationHolder<float>[]
            {
                new("lease-1", "weak.mod", MutationStrategy.PriorityOverride, 1, 1, .24f, false, "lower priority"),
                new("lease-2", "high.mod", MutationStrategy.PriorityOverride, 20, 2, .62f, true, "highest priority")
            }),
            new("rizline.audio.music-volume", 0, null, null, empty),
            new("rizline.audio.hitfx-volume", .5f, .5f, .5f, empty),
            new("rizline.audio.uise-volume", .75f, .75f, .75f, empty)
        };
        diagnostics.Volumes = OperationResult<IReadOnlyList<DeveloperVolumeInfo>>.Ok(volumes);
        Click("refresh");
        bool VolumeRow(params string[] parts) => Find("body").Text.Split('\n').Any(row =>
            parts.All(part => row.Contains(part, StringComparison.Ordinal)));
        Require(diagnostics.VolumeReads == 2 && VolumeRow("总音量", "当前 0.41", "基线 0.85", "生效 0.62") &&
            VolumeRow("总音量", "胜出", "优先级 20", "high.mod") && VolumeRow("总音量", "持有", "优先级 1", "weak.mod") &&
            VolumeRow("音乐", "当前 0", "基线 —", "生效 —") && Contains("覆盖状态未知") &&
            Contains("打击音效") && Contains("界面音效") && Contains("无持有者"), "volume values, missing data and owners");
        diagnostics.Revision++;
        Tick(1);
        Click("next"); Click("prev");
        Require(diagnostics.VolumeReads == 2 && Contains("high.mod"), "redraw and paging keep the manual sample");
        volumes[0] = new("rizline.audio.master-volume", .34f, .34f, .34f, empty);
        Click("refresh");
        Require(diagnostics.VolumeReads == 3 && Contains("当前 0.34") && !Contains("high.mod"),
            "manual refresh replaces the last sample");
        diagnostics.VolumeFault = true;
        Click("refresh");
        Require(diagnostics.VolumeReads == 4 && Contains("音量读取失败") && !Contains("PRIVATE") && !Contains("0.34"),
            "isolate the volume provider exception and discard stale values");
        Click("activation");
        Require(Contains("#32 ") && diagnostics.VolumeReads == 4, "return to the previous audit page");
        diagnostics.VolumeFault = false;
        modifications.Busy = true;
        Click("refresh");
        Click("activation");
        Require(diagnostics.VolumeReads == 5 && Contains("当前 0.34") && !Contains("Audit"),
            "volume reads recover independently of the audit service");
        modifications.Busy = false;
        f.Events.Publish(new GameSceneChanged("LevelList", "InLevel"));
        Tick();
        Require(diagnostics.VolumeReads == 5 && !Contains("0.34") && Find("activation").Text == "查看音量",
            "scene change discards the volume view without sampling");
        var requested = Navigate("show", "volumes").Value;
        Require(requested?.Value == "pending" && requested.Fields?["page"] == "volumes" &&
            requested.Fields!.Count == 1 && diagnostics.VolumeReads == 5, "defer subpage getters to its first draw");
        Tick(1);
        var summary = Navigate("status").Value;
        Require(summary?.Value == "ready" && summary.Fields?["page"] == "volumes" &&
            summary.Fields?["volumeCount"] == "4" && summary.Fields.Count == 2 && Contains("当前 0.34") &&
            Navigate("show", "volumes").Value?.Value == "ready" && diagnostics.VolumeReads == 6,
            "report the rendered volume count without returning any setting values or resampling");
        Require(Navigate("show", "modifications").Value?.Value == "pending", "audit must render again");
        Tick(1);
        Require(Navigate("status").Value?.Fields?["page"] == "modifications" && !Contains("0.34") &&
            Navigate("close").Success && Navigate("show", "volumes").Value?.Value == "pending",
            "open the volume view while closed");
        Tick(1);
        Require(Navigate("status").Value?.Fields?["volumeCount"] == "4" && diagnostics.VolumeReads == 7,
            "preserve the subpage request while creating the first window");
        Require(Navigate("close").Success && Navigate("show", "volumes").Success && Navigate("close").Success,
            "cancel pending volume request");
        Tick(1);
        Require(diagnostics.VolumeReads == 7, "closing before draw must cancel the read");
        Require(Navigate("close").Value?.Value == "closed" && Navigate("close").Success && Panels() == 0 &&
            f.Host.Disable(id).Success, "close navigation twice and clean up");
        Console.WriteLine($"PASS Creator developer panel: nine pages, mod dependencies and modification audit, read-only volume subpage, on-demand original hierarchy, managed mod actions, real dispatcher, 20 cycles, {stable}.");
    }
}
