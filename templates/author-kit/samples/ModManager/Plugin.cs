using RizToolbox.Sdk;
using Activation = RizToolbox.Sdk.OperationResult<RizToolbox.Sdk.ModActivationReceipt>;

namespace ModManager;

/// <summary>Stock Settings tab and popups only. No filesystem, loader, or Unity reference.</summary>
public sealed class Plugin : RizMod
{
    private ModContext _context = null!;
    private IPluginScope? _frames;
    private Func<OperationError?>? _next;
    private (Task<Activation> Work, Action Back)? _activation;
    private Task<OperationResult<PackageCatalogSnapshot>>? _catalog;
    private Task<OperationResult<PackageRequest>>? _request;
    private bool _withdrawing;
    private (Task Work, Func<OperationError?> ReadError)? _option;
    private Action? _refreshOptions;
    private double? _since;
    private int _page;

    public override void OnEnable(ModContext context)
    {
        _context = context;
        var tab = context.Menu.AddSettingsButton("manager", "模组", () =>
        {
            if (_frames is null) Home();
        });
        if (!tab.Success) throw new InvalidOperationException(tab.Error!.Message);
        context.Events.Subscribe<GameSceneChanged>(_ => Stop());
    }

    public override void OnDisable() => Stop();

    private void Stop()
    {
        _frames?.Dispose();
        _catalog = null;
        _request = null;
        _frames = null;
        _next = null;
        _activation = null;
        _option = null;
        _refreshOptions = null;
        _since = null;
    }

    // Original windows leave the stack after their exit animation. Retry only
    // during a transition, never while idle or after changing scenes.
    private void Schedule(Func<OperationError?> next)
    {
        _next = next;
        _since = null;
        if (_frames is null)
        {
            _frames = _context.CreateScope("transition", ScopeLifetime.Scene);
            _frames.Events.Subscribe<FrameUpdate>(Tick);
        }
    }

    private void Tick(FrameUpdate frame)
    {
        if (_catalog is { } query)
        {
            if (!query.IsCompleted) return;
            _catalog = null;
            var snapshot = query.GetAwaiter().GetResult();
            if (snapshot.Success) Packages(snapshot.Value!);
            else Error(snapshot.Error!);
            return;
        }
        if (_request is { } request)
        {
            if (!request.IsCompleted) return;
            _request = null;
            var response = request.GetAwaiter().GetResult();
            if (response.Error?.Code == ErrorCode.Conflict)
                Info("获取模组", "申请未完成。请检查待办是否重复或已满，或等当前操作结束后重试。", OpenPackages);
            else if (!response.Success) Error(response.Error!);
            else Info("获取模组", _withdrawing ? "已撤销待办，原文件保留。" :
                "已加入待办。退出游戏后打开 RizToolbox.exe，点「待办」核对并确认。当前模组没有变动。", Home);
            return;
        }
        if (_option is { } edit)
        {
            if (!edit.Work.IsCompleted) return;
            _option = null;
            var refresh = _refreshOptions!;
            _refreshOptions = null;
            var changeError = edit.ReadError();
            if (changeError is null || changeError.Code == ErrorCode.Cancelled) refresh();
            else Error(changeError);
            return;
        }
        if (_activation is { } pending)
        {
            if (!pending.Work.IsCompleted) return;
            _activation = null;
            var result = pending.Work.GetAwaiter().GetResult();
            if (result.Success)
            {
                var current = result.Value!.Current;
                Info("模组管理", $"{Name(current.Id)}\n{Status(current)}", pending.Back);
            }
            else if (result.Error!.Code == ErrorCode.Cancelled) pending.Back();
            else Error(result.Error);
            return;
        }
        if (_next is not { } next) { Stop(); return; }
        _since ??= frame.ElapsedSeconds;
        var error = next();
        if (!ReferenceEquals(_next, next) || _activation is not null || _option is not null ||
            _catalog != null || _request != null) return;
        if (error is not null && (error.Code is ErrorCode.Conflict or ErrorCode.NotReady) &&
            frame.ElapsedSeconds - _since.Value < 2) return;
        Stop();
        if (error is not null) _context.Log.Log(LogLevel.Warning, error.Message);
    }

    private void Menu(string title, string[] items, Action<int?> answer, int selected = 0, Func<bool>? canOpen = null)
        => Schedule(() => canOpen?.Invoke() == false ? null :
            _context.UI.ShowMenu(new("manage", title, items, selected), answer).Error);

    private void Info(string title, string message, Action back, Action? confirm = null)
    {
        IUiChoiceHandle? handle = null;
        Schedule(() =>
        {
            var popup = _context.UI.ShowChoice(new("info", title, message), answer =>
            {
                handle?.Dispose();
                if (answer == UiChoiceAnswer.Confirm && confirm != null) confirm();
                else back();
            });
            handle = popup.Value;
            return popup.Error;
        });
    }

    private void Home() => Menu("模组", new[] { "已安装", "本地内容", "获取模组", "关于与诊断" }, choice =>
    {
        switch (choice)
        {
            case 0: Installed(0); break;
            case 1: Content(); break;
            case 2: OpenPackages(); break;
            case 3: About(); break;
        }
    });

    private void OpenPackages()
    {
        if (!_context.Optional<IPackageCatalogService>(PackageCapabilityIds.Catalog).Available)
        {
            Info("获取模组", "退出游戏，打开 RizToolbox.exe。\n选择「导入 ZIP」，选中模组、曲包或主题 ZIP。\n重新启动后查看「已安装」或「本地内容」。", Home);
            return;
        }
        Schedule(() =>
        {
            _catalog = _context.Packages.QueryAsync(_frames!.Lifetime);
            return null;
        });
    }

    private void Packages(PackageCatalogSnapshot data)
    {
        Menu("获取模组", new[] { $"收件箱   {data.Archives.Count}", $"更新或卸载   {data.ManagedMods.Count}",
            $"待办   {data.Pending.Count}", data.Skipped == 0 ? "如何导入" : $"如何导入   已跳过 {data.Skipped} 项" }, choice =>
        {
            switch (choice)
            {
                case 0: Archives(0, null); break;
                case 1: Managed(0); break;
                case 2: Pending(0); break;
                case 3: Help(); break;
                default: Home(); break;
            }
        });

        void Help() => Info("导入本地 ZIP",
            "把可信的模组、主题或单曲 ZIP 放入游戏目录的\nBepInEx/RizToolbox/Inbox\n重新打开「获取模组」并选择文件。退出游戏后在安装器「待办」中确认。", Home);

        void Archives(int page, ManagedModPackage? target)
        {
            if (data.Archives.Count == 0) { Help(); return; }
            PackageRequest? Queued(PackageArchive file) => data.Pending.FirstOrDefault(p => p.Archive?.Name == file.Name);
            Page("收件箱", data.Archives, page, x => Label(Queued(x), x.Name), p => Archives(p, target), item =>
            {
                if (Queued(item) is { } queued) Review(queued);
                else ConfirmRequest(target == null ? PackageChange.Import : PackageChange.Update, item, target);
            });
        }
        void Managed(int page)
        {
            if (data.ManagedMods.Count == 0)
            {
                Info("更新或卸载", "没有可管理的外部模组。这里只列出安装器已记录归属的导入包。\n随包功能可在「已安装」启停。", Home);
                return;
            }
            PackageRequest? Queued(ManagedModPackage mod) => data.Pending.FirstOrDefault(p => p.Target?.Id == mod.Id);
            Page("更新或卸载", data.ManagedMods, page, x => Label(Queued(x), $"{x.Id}   v{x.Version}"), Managed, item =>
            {
                if (Queued(item) is { } queued) { Review(queued); return; }
                Menu(Short(item.Id, 38), new[] { "从收件箱更新", "卸载并保留配置" }, answer =>
                {
                    if (answer == 0) Archives(0, item);
                    else if (answer == 1) ConfirmRequest(PackageChange.Remove, null, item);
                    else Managed(page);
                });
            });
        }
        static string Label(PackageRequest? request, string name) =>
            request == null ? name : "待" + ChangeName(request.Change) + "  " + name;
        void Pending(int page)
        {
            if (data.Pending.Count == 0) { Info("待办", "没有待确认的更改。", Home); return; }
            Page("待办", data.Pending, page, x => ChangeName(x.Change) + "  " + (x.Target?.Id ?? x.Archive?.Name),
                Pending, Review);
        }
        void Review(PackageRequest item)
        {
            if (item.RequestedBy != _context.Id)
            {
                Info("待办", "此请求来自 " + Short(item.RequestedBy, 46) + "。请在安装器中确认或撤销。", OpenPackages);
                return;
            }
            ConfirmRequest(item.Change, item.Archive, item.Target, item);
        }
    }

    private static string ChangeName(PackageChange change) => change switch
    {
        PackageChange.Import => "导入", PackageChange.Update => "更新", PackageChange.Remove => "卸载", _ => "未知"
    };

    private void ConfirmRequest(PackageChange change, PackageArchive? file, ManagedModPackage? target,
        PackageRequest? withdraw = null)
    {
        IUiChoiceHandle? handle = null;
        string title = withdraw != null ? "撤销待办" : "申请" + ChangeName(change);
        string message = (target == null ? "" : Short(target.Id, 52) + "  v" + target.Version + "\n") +
            (file == null ? "" : Short(file.Name, 70) + "\n") +
            (withdraw != null ? "撤销这条" + ChangeName(change) + "申请？原文件将保留。" : "加入待办？退出游戏后仍需在安装器确认。");
        Schedule(() =>
        {
            var popup = _context.UI.ShowChoice(new("request", title, message), answer =>
            {
                handle?.Dispose();
                if (answer != UiChoiceAnswer.Confirm) { Home(); return; }
                Schedule(() =>
                {
                    _withdrawing = withdraw != null;
                    _request = withdraw != null ? _context.Packages.WithdrawAsync(withdraw, _frames!.Lifetime)
                        : _context.Packages.RequestAsync(change, file, target, _frames!.Lifetime);
                    return null;
                });
            });
            handle = popup.Value;
            return popup.Error;
        });
    }

    private void Installed(int page)
    {
        var result = _context.InstalledMods.Read();
        if (!result.Success) { Error(result.Error!); return; }
        var all = result.Value!;
        if (all.Count == 0) { Info("已安装", "没有已注册的模组。", Home); return; }
        _page = Page("已安装", all, page, x => $"{Status(x)}  {Name(x.Id)}", Installed,
            item => Manage(item, () => Installed(_page)));
    }

    private void Manage(InstalledMod item, Action back, InstalledMod? issue = null)
    {
        if (item.Id == _context.Id)
        {
            Info("模组管理", $"v{item.Version}\n如需停用此入口，请退出游戏并使用安装器。", back);
            return;
        }
        bool enable = !item.DesiredEnabled && item.State != InstalledModState.Enabled;
        var action = enable ? "启用" : "停用";
        var actions = new List<string> { action, "查看依赖与状态" };
        bool configurable = item.State == InstalledModState.Enabled &&
            _context.InstalledMods.ReadSettings(item).Value is { Count: > 0 };
        if (configurable) actions.Add("模组设置");
        else if (item.State == InstalledModState.Faulted && !enable) actions.Add("重试启用");
        int impactIndex = item.State == InstalledModState.Enabled ? actions.Count : -1;
        if (impactIndex >= 0) actions.Add("停用影响");

        // Both the original popup and the action menu can outlive the problem they describe.
        bool Current() => issue is null || CheckTarget(issue, item, back);
        Menu(ManagementName(item) + " · " + Status(item), actions.ToArray(), selected =>
        {
            if (selected is null) { back(); return; }
            if (selected == impactIndex) { DisableImpact(item, 0); return; }
            if (selected == 2 && configurable) { Options(item, 0); return; }
            if (selected == 1) { Details(item, back); return; }
            Schedule(() =>
            {
                if (!Current()) return null;
                var pending = _context.InstalledMods.RequestActivationAsync(item, enable || selected == 2);
                if (pending.IsCompletedSuccessfully && pending.Result.Error?.Code == ErrorCode.Conflict)
                    return pending.Result.Error;
                _activation = (pending, back);
                return null;
            });
        }, canOpen: Current);
    }

    private sealed record Dependent(string Id, Guid InstanceId, Version Version, string Via);

    private Dependent[]? ReadDependents(InstalledMod target, Dependent[]? expected)
    {
        var result = _context.InstalledMods.Read();
        if (!result.Success) { Error(result.Error!); return null; }
        var active = result.Value!.Where(mod => mod.State == InstalledModState.Enabled).ToArray();
        if (active.Any(mod => mod.Id == target.Id && mod.InstanceId == target.InstanceId))
        {
            // Requires contains only mandatory dependencies. Breadth-first traversal
            // gives direct links priority even when a longer path reaches the same mod.
            var dependents = active.SelectMany(mod => mod.Requires.Select(id => (id, mod)))
                .ToLookup(edge => edge.id, edge => edge.mod, StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal) { target.Id };
            var queue = new Queue<string>();
            queue.Enqueue(target.Id);
            var rows = new List<Dependent>();
            while (queue.TryDequeue(out var via))
            {
                foreach (var mod in dependents[via])
                {
                    if (!seen.Add(mod.Id)) continue;
                    rows.Add(new(mod.Id, mod.InstanceId, mod.Version, via));
                    queue.Enqueue(mod.Id);
                }
            }
            var ordered = rows.OrderByDescending(row => row.Via == target.Id)
                .ThenBy(row => row.Id, StringComparer.Ordinal).ToArray();
            if (expected is null || ordered.SequenceEqual(expected)) return ordered;
        }
        Info("停用影响", "模组状态或依赖关系已变化，请重新选择模组。", () => Installed(_page));
        return null;
    }

    private void DisableImpact(InstalledMod target, int page, Dependent[]? expected = null)
    {
        var rows = ReadDependents(target, expected);
        if (rows is null) return;
        void Back() => Installed(_page);
        if (rows.Length == 0)
        {
            Info("停用影响", $"当前没有运行中的模组直接或间接依赖「{Name(target.Id)}」。", Back);
            return;
        }
        int direct = rows.Count(row => row.Via == target.Id);
        string Label(Dependent row)
        {
            var group = row.Via == target.Id ? "直接" : "间接";
            var name = Name(row.Id);
            // Long package IDs can share a prefix. Keep their suffix and a stable list number.
            return name.Length <= 32 ? $"{group}    {name}" :
                $"{group} #{Array.IndexOf(rows, row) + 1}  {Short(name, 14)}{name[^9..]}";
        }
        Page($"停用影响 · 运行中  直接 {direct}  间接 {rows.Length - direct}", rows, page, Label,
            next => DisableImpact(target, next, rows), row =>
            {
                if (ReadDependents(target, rows) is null) return;
                string relation = row.Via == target.Id ? "直接依赖" : $"通过 {row.Via} 间接依赖";
                Info("依赖详情", $"{row.Id}    v{row.Version}\n正在运行，{relation} {target.Id}。\n仅列出必需依赖。",
                    () => DisableImpact(target, page, rows));
            }, Back);
    }

    private void Options(InstalledMod item, int page)
    {
        var options = _context.InstalledMods.ReadSettings(item);
        if (!options.Success) { Error(options.Error!); return; }
        if (options.Value is not { Count: > 0 } rows) { Installed(_page); return; }
        void Refresh() => Options(item, page);
        Page("模组设置 · " + Short(Name(item.Id), 28), rows, page, row => row switch
        {
            ModToggleSnapshot toggle => (toggle.Value ? "开    " : "关    ") + row.Label,
            ModChoiceSnapshot choice => Short(choice.Label, 16) + "    " +
                choice.Items.Single(x => x.Id == choice.Value).Label,
            _ => row.Label
        }, next => Options(item, next), row =>
        {
            if (row is ModToggleSnapshot toggle)
                Edit(() => _context.InstalledMods.RequestToggleAsync(toggle), Refresh);
            else if (row is ModChoiceSnapshot choice)
            {
                var items = choice.Items.ToArray();
                int current = Array.FindIndex(items, x => x.Id == choice.Value);
                Menu(choice.Label, items.Select(x => x.Label).ToArray(), selected =>
                {
                    if (selected is null || selected == current) { Refresh(); return; }
                    Edit(() => _context.InstalledMods.RequestChoiceAsync(choice, items[selected.Value].Id), Refresh);
                }, current);
            }
        });
    }

    private void Edit<T>(Func<Task<OperationResult<T>>> request, Action refresh)
    {
        Schedule(() =>
        {
            var pending = request();
            if (pending.IsCompletedSuccessfully && pending.Result.Error?.Code == ErrorCode.Conflict)
                return pending.Result.Error;
            _refreshOptions = refresh;
            _option = (pending, () => pending.GetAwaiter().GetResult().Error);
            return null;
        });
    }

    // Optional peer integration. No filesystem access or dependency on
    // the other plugin's assembly, and no stale provider after a reload.
    private ServiceResolution<IPluginDataService>? ThemeService()
    {
        var services = _context.Optional<IPluginServices>(InterPluginCapabilityIds.Services);
        var lookup = services.Service?.Lookup<IPluginDataService>(new("basic.theme.library",new(1,0),new(2,0)));
        return lookup is { Available:true, Descriptor.ProviderId:"basic.theme" } ? lookup : null;
    }

    private void Content()
    {
        if (ThemeService() is null) { Local(0); return; }
        Menu("本地内容", new[]{"本地曲目","切换主题"}, choice =>
        {
            if (choice == 0) Local(0);
            else if (choice == 1) Themes(0);
            else Home();
        });
    }

    private void Themes(int page)
    {
        var service = ThemeService();
        var result = service?.Service?.Invoke(new("list"));
        if (result?.Value?.Fields is not { Count:>0 } entries)
        {
            Info("切换主题",result?.Error?.Code==ErrorCode.NotReady ? "主题正在加载，请稍后重试。" :
                "请先从安装器导入主题 ZIP 并启用「自定义主题」。",Home);
            return;
        }
        var rows = entries.OrderBy(x=>x.Value,StringComparer.Ordinal).ThenBy(x=>x.Key,StringComparer.Ordinal).ToArray();
        Page("切换主题",rows,page,item=>(item.Key==result.Value.Value ? "当前  " : "")+item.Value+" · "+item.Key,
            Themes, item=>
            {
                var live=ThemeService();
                if (live?.Service is null || live.Descriptor?.Generation!=service!.Descriptor!.Generation)
                {
                    Info("切换主题","主题模组已停用或重载，请重新打开主题列表。",Home);
                    return;
                }
                var selected=live.Service.Invoke(new("select",new Dictionary<string,string>{{"id",item.Key}}));
                if (!selected.Success) { Error(selected.Error!); return; }
                Info("已选择主题", Short(item.Value,40)+"\n匹配的场景将使用此主题。",Home);
            });
    }

    private void Local(int page)
    {
        var catalog = _context.Optional<ILocalCatalogProviderService>(AudioContentCapabilityIds.LocalCatalog);
        var snapshot = catalog.Service?.Read().Value;
        var songs = snapshot?.Songs;
        if (songs is not { Count: > 0 })
        {
            Info("本地内容", songs is null ? "本地目录不可用，请检查曲库模组。" :
                "暂时没有本地曲目。\n可从安装器导入曲包 ZIP。", Home);
            return;
        }
        var prefixes = snapshot!.TitlePrefixes();
        Page("本地内容", songs, page, song => $"{prefixes.GetValueOrDefault(song.Song)}{song.Title} · {song.Artist}",
            Local, song => LocalCharts(song, page, 0));
    }

    private ServiceResolution<ILocalSongBrowser>? Browser()
    {
        var peers = _context.Optional<IPluginServices>(InterPluginCapabilityIds.Services).Service;
        var view = peers?.Lookup<ILocalSongBrowser>(LocalSongBrowser.Query);
        return view is { Available: true, Descriptor.ProviderId: LocalSongBrowser.Provider } ? view : null;
    }

    private bool IsCurrent(LocalSongSnapshot song)
    {
        var catalog = _context.Optional<ILocalCatalogProviderService>(AudioContentCapabilityIds.LocalCatalog).Service;
        if (catalog?.Read().Value?.Songs.Any(row => row.Song == song.Song && row.Revision == song.Revision) == true) return true;
        Info("本地内容", "这首歌已经更新或移除，请重新选择。", () => Local(0));
        return false;
    }

    private void LocalCharts(LocalSongSnapshot song, int songPage, int page)
    {
        if (!IsCurrent(song)) return;
        string Label(LocalSongChartSnapshot chart) => chart.Playback is not { } data ? $"{chart.Name}    仅浏览"
            : string.Equals(chart.Name, data.DifficultyText, StringComparison.OrdinalIgnoreCase)
                ? chart.Name : $"{chart.Name}    {data.DifficultyText}";
        var labels = song.Charts.GroupBy(chart => Short(Label(chart), 38), StringComparer.OrdinalIgnoreCase)
            .SelectMany(group => group.Select((chart, i) => (chart.Id, Text: group.Count() > 1
                ? $"#{i + 1}  {Label(chart)}" : Label(chart)))).ToDictionary(x => x.Id, x => x.Text);
        Page(Short(song.Title, 31), song.Charts, page, chart => labels[chart.Id],
            next => LocalCharts(song, songPage, next), chart => ChartActions(song, chart, songPage, page), () => Local(songPage));
    }

    private void ChartActions(LocalSongSnapshot song, LocalSongChartSnapshot chart, int songPage, int page)
    {
        if (!IsCurrent(song)) return;
        var current = Browser();
        var options = new List<string> { "谱面详情" };
        if (current?.Service is not null)
        {
            options.Add("本地成绩");
            if (_context.Game.GetSnapshot().Value is { Scene: "LevelList", RunId: null, IsPlaying: false })
                options.Add("在选曲页定位");
        }
        void Back() => ChartActions(song, chart, songPage, page);
        Menu(Short(song.Title, 24) + " · " + Short(chart.Name, 16), options.ToArray(), choice =>
        {
            if (choice is null) { LocalCharts(song, songPage, page); return; }
            if (!IsCurrent(song)) return;
            if (choice == 0)
            {
                var details = chart.Playback is { } data
                    ? $"谱师    {Short(data.Designer, 34)}\n难度    {Short(data.DifficultyText, 12)}    理论分    {data.MaxScore}"
                    : "未提供游玩信息";
                Info("谱面详情", $"{Short(song.Title, 28)} · {Short(song.Artist, 24)}\n{details}\n" +
                    $"来源    {song.Song.Namespace} / {song.Song.Id}\n谱面 ID    {chart.Id}\n" +
                    (chart.HasPlaybackContent ? "开局条件以选曲页为准" : "当前谱面仅供浏览"), Back);
                return;
            }
            bool SameProvider(ServiceResolution<ILocalSongBrowser>? live) =>
                live?.Service != null && live.Descriptor?.Generation == current?.Descriptor?.Generation;
            void Expired() => Info("本地内容", "本地谱入口已停用或重载，请重新打开列表。", () => Local(songPage));
            if (choice == 1)
            {
                var live = Browser();
                if (!SameProvider(live)) { Expired(); return; }
                var score = chart.ScoreKey is { } key ? live!.Service!.ReadScore(key) : null;
                var message = score?.Value is { } record && record.ScoreKey == chart.ScoreKey
                    ? ScoreText(record)
                    : score?.Error?.Code == ErrorCode.NotReady ? "正在读取本地成绩，请稍后再试。"
                    : score?.Error?.Code == ErrorCode.ContentInvalid ? "本地记录读取失败，原文件已保留。"
                    : score?.Error is not null ? "本地成绩暂不可用。" : "这张谱面还没有本地记录。";
                Info("本地成绩", Short(song.Title, 25) + " · " + Short(chart.Name, 16) + "\n" + message, Back);
                return;
            }
            if (choice != 2 || options.Count != 3 ||
                _context.Game.GetSnapshot().Value is not { Scene: "LevelList", RunId: null, IsPlaying: false }) return;
            // The original popup must have relinquished focus. Never reuse a
            // provider instance from before a reload or submit Play on selection.
            Schedule(() =>
            {
                var live = Browser();
                if (!SameProvider(live)) { Expired(); return null; }
                var result = live!.Service!.ShowChart(song.Song, song.Revision, chart.Id);
                if (!result.Success)
                    Info("本地内容", "暂时无法定位这张谱面，请回到选曲页重新打开本地谱。", () => Local(songPage));
                return null;
            });
        });
    }

    private static string ScoreText(LocalScoreRecord record)
    {
        static string Line(LocalScore score) => $"{score.Score}    Bad {score.Bad}    Miss {score.Miss}";
        var best = record.Best is { } score ? Line(score) : "尚未通关";
        var latest = record.Latest.EndReason == RunEndReason.Completed ? "通关" : "失败";
        return $"最佳    {best}\n最近（{latest}）    {Line(record.Latest)}\n通关 {record.Clears} 次    {(record.SessionOnly ? "仅本次运行" : "仅本地记录")}";
    }

    private int Page<T>(string title, IReadOnlyList<T> items, int page, Func<T,string> label,
        Action<int> navigate, Action<T> select, Action? back = null)
    {
        int size = items.Count <= 4 ? 4 : 3;
        int pages = (items.Count + size - 1) / size;
        page = Math.Clamp(page, 0, pages - 1);
        var rows = items.Skip(page * size).Take(size).ToArray();
        var names = rows.Select(item => Short(label(item), 38)).ToList();
        if (pages > 1) names.Add(page + 1 == pages ? "回到第一页" : "下一页");
        Menu($"{title}    {page+1}/{pages}", names.ToArray(), index =>
        {
            if (index is null) (back ?? Home)();
            else if (index.Value == rows.Length) navigate((page + 1) % pages);
            else select(rows[index.Value]);
        });
        return page;
    }

    private static bool NeedsAttention(InstalledMod item) => !item.ExplicitlyDisabled &&
        item.State is InstalledModState.Faulted or InstalledModState.Waiting;

    private void About()
    {
        var snapshot = _context.InstalledMods.Read();
        if (!snapshot.Success) { Error(snapshot.Error!); return; }
        var mods = snapshot.Value!;
        int waiting = mods.Count(m => NeedsAttention(m) && m.State == InstalledModState.Waiting);
        int faulted = mods.Count(m => NeedsAttention(m) && m.State == InstalledModState.Faulted);
        bool issues = waiting + faulted > 0;
        Info("关于与诊断", $"RizToolbox 0.4.0    SDK {SdkInfo.Version}\n游戏    {Short(_context.Build.GameVersion, 32)}\n" +
            $"运行中 {mods.Count(m => m.State == InstalledModState.Enabled)}/{mods.Count}    " +
            $"等待 {waiting}    异常 {faulted}\n" +
            (issues ? "确认查看异常和等待中的模组。" : "可在「已安装」查看原因。退出游戏后可用安装器修复。"),
            Home, issues ? () => Issues(0) : null);
    }

    private void Issues(int page)
    {
        var snapshot = _context.InstalledMods.Read();
        if (!snapshot.Success) { Error(snapshot.Error!); return; }
        var rows = snapshot.Value!.Where(NeedsAttention).OrderByDescending(m => m.State == InstalledModState.Faulted)
            .ThenBy(m => m.Id, StringComparer.Ordinal).ToArray();
        if (rows.Length == 0) { About(); return; }
        string Label(InstalledMod item)
        {
            var name = Name(item.Id);
            if (name.Length > 32) name = $"#{Array.IndexOf(rows, item)+1}  {Short(name, 14)}{name[^9..]}";
            return $"{Status(item)}  {name}";
        }
        page = Page("异常与等待", rows, page, Label, Issues, item => Details(item, () => Issues(page), true), About);
    }

    private static string ManagementName(InstalledMod item)
    {
        var name = Name(item.Id);
        return name.Length <= 32 ? name : Short(name, 21) + name[^11..];
    }

    // Requires is a new read-only collection on each read. Match the host's activation fields.
    private static bool Same(InstalledMod expected, InstalledMod? actual) =>
        actual != null && expected.Id == actual.Id && expected.InstanceId == actual.InstanceId &&
        expected.Version == actual.Version && expected.State == actual.State &&
        expected.DesiredEnabled == actual.DesiredEnabled && expected.ExplicitlyDisabled == actual.ExplicitlyDisabled &&
        expected.Failure == actual.Failure;

    private bool CheckTarget(InstalledMod issue, InstalledMod target, Action back)
    {
        var snapshot = _context.InstalledMods.Read();
        if (!snapshot.Success) { Error(snapshot.Error!); return false; }
        var mods = snapshot.Value!;
        var current = mods.FirstOrDefault(m => m.Id == issue.Id);
        if (current != null && Same(issue, current) && Same(target, Advice(current, mods).Target)) return true;
        Info("异常与等待", "模组状态已变化，请刷新列表。", back);
        return false;
    }

    private void Details(InstalledMod selected, Action back, bool fromIssues = false)
    {
        // Activation and dependencies may have changed while the stock menu was open.
        var snapshot = _context.InstalledMods.Read();
        if (!snapshot.Success) { Error(snapshot.Error!); return; }
        var mods = snapshot.Value!;
        if (fromIssues && !mods.Any(NeedsAttention)) { About(); return; }
        var item = mods.FirstOrDefault(m => m.Id == selected.Id);
        if (item == null || !Same(selected, item))
        {
            Info(fromIssues ? "异常与等待" : "模组详情", "模组状态已变化，请刷新列表。", back);
            return;
        }
        string reason = item.Failure is { } code ? $"    原因    {ErrorCodes.Normalize(code)}" : "";
        string heading = $"{Short(item.Id, 40)}  v{item.Version}\n状态    {Status(item)}{reason}";
        string hint = "";
        if (NeedsAttention(item))
        {
            var (advice, target) = Advice(item, mods);
            if (fromIssues && target != null)
            {
                // Keep the stock popup to four lines. The action menu still offers full details.
                if (target.Id == item.Id)
                    advice = item.DesiredEnabled ? "可选择「重试启用」，仍异常请联系作者。" : "可选择「启用」，仍异常请联系作者。";
                Info("模组详情", $"{heading}\n{advice}\n确认管理 {ManagementName(target)}。", back,
                    () => Manage(target, back, item));
                return;
            }
            hint = "\n" + advice;
        }
        string required = item.Requires.Count == 0 ? "无" : string.Join("、", item.Requires);
        Info("模组详情", $"{heading}\n依赖    {Short(required, 46)}{hint}", back);
    }

    private (string Hint, InstalledMod? Target) Advice(InstalledMod item, IReadOnlyList<InstalledMod> mods)
    {
        // The player API exposes required IDs and error codes, not version constraints or conflict partners.
        const string cycle = "请检查依赖和加载顺序是否形成循环。";
        if (item.Failure == ErrorCode.DependencyCycle) return (cycle, null);
        bool actionable = item.Id != _context.Id &&
            item.Failure is not (ErrorCode.Conflict or ErrorCode.SdkIncompatible or ErrorCode.CapabilityUnavailable);
        foreach (var id in item.Requires)
        {
            var dependency = mods.FirstOrDefault(m => m.Id == id);
            if (dependency is { State: InstalledModState.Enabled }) continue;
            var state = dependency == null ? "未注册" : dependency.ExplicitlyDisabled ? "已停用" : Status(dependency);
            var hint = $"必需依赖 {Short(Name(id), 30)} {state}。";
            if (!actionable || id == _context.Id ||
                dependency is not { State: InstalledModState.Disabled or InstalledModState.Faulted } ||
                dependency.Failure is ErrorCode.Conflict or ErrorCode.SdkIncompatible or ErrorCode.CapabilityUnavailable)
                return (hint, null);
            if (dependency.Failure == ErrorCode.DependencyCycle || RequiresItself(dependency, mods)) return (cycle, null);
            return (hint, dependency);
        }
        var advice = item.Failure switch
        {
            ErrorCode.DependencyUnsatisfied => "请核对必需依赖的版本和启用状态。",
            ErrorCode.Conflict => "请检查已启用的模组之间是否存在冲突。",
            ErrorCode.SdkIncompatible => "请检查模组与框架的版本是否兼容。",
            ErrorCode.CapabilityUnavailable => "请检查当前场景和游戏版本是否支持所需功能。",
            _ when item.State == InstalledModState.Faulted => "请在「已安装」中重试启用，仍异常请联系作者。",
            _ => "请稍后再查看。若仍在等待，请使用安装器诊断。"
        };
        return (advice, actionable && item.State == InstalledModState.Faulted ? item : null);
    }

    // A disabled or faulted provider can mask a cycle before the host reaches its dependencies.
    private static bool RequiresItself(InstalledMod target, IReadOnlyList<InstalledMod> mods)
    {
        if (target.Requires.Count == 0) return false;
        var byId = mods.ToDictionary(m => m.Id, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(target.Requires);
        while (pending.TryPop(out var id))
        {
            if (id == target.Id) return true;
            if (!seen.Add(id) || !byId.TryGetValue(id, out var mod)) continue;
            foreach (var required in mod.Requires) pending.Push(required);
        }
        return false;
    }

    private void Error(OperationError reason)
    {
        _context.Log.Log(LogLevel.Warning, reason.Message);
        string message = reason.Code switch
        {
            ErrorCode.TargetExpired => "文件、模组或场景已变化，请重新选择。",
            ErrorCode.ContentInvalid => "无法读取本地目录，请检查 ZIP 和安装记录。",
            ErrorCode.DependencyUnsatisfied => "无法启用，请检查依赖。",
            ErrorCode.ConfigInvalid => "配置读取或保存失败，已保留当前设置。",
            ErrorCode.Conflict => "设置或模组状态发生冲突，请重新打开页面。",
            _ => "操作未完整完成，请检查实时状态和安装器诊断。"
        };
        Info("模组管理", message + "\n" + reason.Code, Home);
    }

    private static string Short(string text, int limit)
    {
        string plain = new(text.Where(c => !char.IsControl(c) && c is not ('<' or '>')).ToArray());
        if (string.IsNullOrWhiteSpace(plain)) return "未命名";
        return plain.Length <= limit ? plain : plain[..(char.IsHighSurrogate(plain[limit-2]) ? limit-2 : limit-1)] + "…";
    }

    private static string Status(InstalledMod item) => item.State switch
    {
        InstalledModState.Enabled => "已启用",
        InstalledModState.Waiting => "等待中",
        // The host keeps the last failure for diagnostics after the player stops a mod.
        InstalledModState.Faulted when item.ExplicitlyDisabled => "已停用",
        InstalledModState.Faulted => "异常",
        InstalledModState.Disabled => "已停用",
        _ => "切换中"
    };

    private static string Name(string id) => id switch
    {
        "riz.mod-manager" => "模组管理",
        "riz.developer-panel" => "开发面板",
        "riz.song-scores" => "成绩工具",
        "sample.local-library" => "本地曲库",
        "tools.local-catalog" => "本地谱入口",
        "sample.play-keys" => "游玩快捷键",
        "riz.practice-tools" => "练习工具",
        "riz.background-play" => "后台播放",
        "sample.judgement-analysis" => "判定分析",
        "basic.theme" => "自定义主题",
        _ => id
    };
}
