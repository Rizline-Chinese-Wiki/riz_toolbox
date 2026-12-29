using System.Text;
using RizToolbox.Sdk;

namespace DeveloperPanel;

/// <summary>Installed only by Creator. Every row comes from a public SDK service.
/// Keep the event tail bounded and read heavier pages only when the panel is open.</summary>
public sealed partial class Plugin : RizMod
{
    private ModContext _ctx = null!;
    private IDeveloperDiagnosticsService _developer = null!;
    private IInputActionService _input = null!;
    private IPluginScope? _page, _trace;
    private IUiWindowHandle? _window;
    private IUiControlHandle? _summary, _body, _footer;
    private readonly Queue<string> _tail = new();
    private bool _bindingDone, _open, _watching;
    private double _bindAt, _drawAt;
    private int _tab, _part;
    private string _last = "";
    private ErrorCode? _openFailure;
    private const int ModificationTab = 8;
    private static readonly string[] Pages = { "会话", "模组", "能力", "适配", "界面", "事件", "性能", "依赖", "效果" };

    public override void OnEnable(ModContext ctx)
    {
        _ctx = ctx;
        _developer = ctx.Developer;
        _input = ctx.Input;
        _bindingDone = _open = _watching = false;
        _tab = _part = 0;
        _feedback = "";
        _feedbackId = null;
        ClearActions();
        _bindAt = _drawAt = 0;
        _tail.Clear();
        var settings = ctx.Menu.AddSettingsButton("developer", "开发", Toggle);
        if (!settings.Success) ctx.Log.Log(LogLevel.Warning, settings.Error!.Message);
        ctx.Events.Subscribe<GameSceneChanged>(x =>
        {
            ClearActions();
            Append($"场景  {x.PreviousScene} → {x.Scene}");
            ReleasePage();
            _drawAt = 0;
        });
        ctx.Events.Subscribe<RunStarted>(x => Append($"开局  {x.RunId}  {x.ChartId}"));
        ctx.Events.Subscribe<RunFinished>(x => Append($"结算  {x.RunId}  {x.EndReason}  {x.Score}"));
        ctx.Events.Subscribe<FrameUpdate>(Frame);
        PublishNavigation(ctx);
    }

    private void Toggle()
    {
        if (_input.GetFocusStack().Any(x => x.Modal || x.TextEditing)) return;
        _open = !_open;
        _drawAt = 0;
        if (!_open) ReleasePage();
    }

    private void Frame(FrameUpdate frame)
    {
        double now = frame.ElapsedSeconds;
        if (!_bindingDone && now >= _bindAt)
        {
            _bindAt = now + 1;
            if (_input.GetDevices().Any(x => x.Device == InputDeviceKind.Keyboard &&
                x.Support == InputSupport.RuntimeAvailable))
            {
                var hotkey = _input.Register(new("panel", new(InputDeviceKind.Keyboard, "F10")), _ => Toggle());
                _bindingDone = hotkey.Success || hotkey.Error?.Code == ErrorCode.Conflict;
                if (hotkey.Success) _ctx.Own(hotkey.Value!);
                else if (_bindingDone) _ctx.Log.Log(LogLevel.Warning, "F10 已占用，请从主菜单或选曲页的设置打开开发面板。");
            }
        }
        if (!AdvanceAction() || !_open || now < _drawAt) return;
        _drawAt = now + .5;
        if (_window?.IsAlive != true)
        {
            // The first window may not exist yet when another mod asks for a subpage.
            var pending = _volumePending;
            ReleasePage();
            _volumePending = pending;
            if (!Open()) { _drawAt = now + 1; return; }
        }
        Draw();
    }

    private void ReleasePage()
    {
        _presentedTab = -1;
        _window = null;
        _primary = _secondary = _previous = _next = null;
        ClearTree();
        ClearRelations();
        ClearModifications();
        _selected = null;
        _canReload = false;
        _summary = _body = _footer = null;
        _last = "";
        StopWatching();
        _page?.Dispose();
        _page = null;
    }

    private bool Open()
    {
        var scope = _ctx.CreateScope("panel", ScopeLifetime.Scene);
        try
        {
            var ui = scope.GetService<IOwnedUiService>(UiInputCapabilityIds.Windows).Service;
            if (ui is null || ui.GetMounts().All(x => x.Id != UiMountIds.Overlay || !x.Available)) return false;
            // AddSettingsButton already owns a window named "developer" in this mod.
            var created = ui.CreateWindow(new("diagnostics", UiMountIds.Overlay, "RizToolbox   /   Creator",
                new(new(36, 48, 948, 636)), Theme:new(FontSize:20, Background:new(.04f,.075f,.13f,.96f))));
            if (!created.Success)
            {
                var reason = created.Error!;
                if (_openFailure != reason.Code)
                    _ctx.Log.Log(LogLevel.Warning, $"开发面板暂不可用 ({reason.Code}) {reason.Message}");
                _openFailure = reason.Code;
                return false;
            }
            _openFailure = null;
            var window = created.Value!;
            _summary = Need(window.AddLabel(new("summary", "正在读取宿主状态…", new(22, 56, 904, 46))));
            for (int i=0; i<Pages.Length; i++)
            {
                int tab = i;
                Need(window.AddButton(new("page" + i, Pages[i], new(18+i*98,108,91,46)), () =>
                {
                    SelectTab(tab);
                }));
            }
            _body = Need(window.AddLabel(new("body", "…", new(22, 174, 902, 346))));
            _footer = Need(window.AddLabel(new("footer", "", new(22,550,250,46))));
            _previous = Need(window.AddButton(new("prev", "上一页", new(278,548,108,50)), () => Move(-1)));
            _next = Need(window.AddButton(new("next", "下一页", new(398,548,108,50)), () => Move(1)));
            _primary = Need(window.AddButton(new("activation", "模组", new(518,548,116,50)), Activation));
            _secondary = Need(window.AddButton(new("refresh", "刷新", new(646,548,124,50)), Refresh));
            Need(window.AddButton(new("close", "收起 F10", new(782,548,142,50)), Toggle));
            _window = window;
            _page = scope;
            return true;
        }
        finally { if (_page is null) { scope.Dispose(); _summary = _body = _footer = null; } }
    }

    private static IUiControlHandle Need(Result<IUiControlHandle> result)
        => result.Success ? result.Value! : throw new InvalidOperationException(result.Error!.Message);

    public override void OnDisable()
    {
        _open = false;
        ClearActions();
        ReleasePage();
        _tail.Clear();
    }

    private void Draw()
    {
        _selected = null;
        _canReload = false;
        if (Exploring) { DrawTree(); return; }
        var result = _developer.Read();
        if (!result.Success)
        {
            _presentedTab = -1;
            ClearRelations();
            ClearModifications();
            _summary!.SetText("宿主状态暂不可用");
            _body!.SetText(Plain(result.Error!.Message));
            _footer!.SetText("等待下一次采集");
            _previous!.SetText("上一页");
            _next!.SetText("下一页");
            _primary!.SetText("模组");
            _secondary!.SetText("刷新");
            _last = "";
            return;
        }
        var snapshot = result.Value!;
        if (_tab == RelationsTab) { DrawRelations(snapshot); return; }
        if (_tab == ModificationTab) { DrawModifications(snapshot); return; }
        const int size = 10;
        var mods = _tab == 1;
        var detail = _tab == 2 && _detail != null;
        var rows = mods || detail ? Array.Empty<string>() : Rows(snapshot).ToArray();
        int count = Math.Max(1, mods ? snapshot.Mods.Count : (rows.Length+size-1)/size);
        _part = (_part % count + count) % count;
        if (mods) rows = ModRows(snapshot).ToArray();
        if (detail)
        {
            var sorted = Capabilities(snapshot).ToArray();
            count = Math.Max(1, sorted.Length);
            var index = Array.FindIndex(sorted, x => x.Id == _detail);
            _part = Math.Max(0, index);
            if (index >= 0) rows = CapabilityRows(sorted[index], snapshot).ToArray();
            else rows = new[] { "该能力已撤回，请回到列表重新选择。" };
        }
        var first = !mods ? "模组" : _selected is null ? "返回概览" : _selected.ExplicitlyDisabled ? "启用" : "停用";
        var second = _canReload ? "重载 DLL" : detail ? "列表" :
            _tab == 2 && rows.Length > 0 ? "详情" : _tab == 4 ? "层级" : "刷新";
        var title = Plain($"{Pages[_tab]}    /    {snapshot.Scene ?? "等待场景"}    ·    {snapshot.Phase?.ToString() ?? "—"}    ·    {snapshot.ChartId ?? "—"}");
        var lines = rows.Length==0 ? "此页暂无记录" : string.Join("\n",rows.Skip(mods || detail ? 0 : _part*size).Take(size).Select(Plain));
        string footer = $"{_part+1} / {count}    ·    快照 {snapshot.Revision}" +
            (snapshot.TruncatedValues > 0 ? "    ·    已截断" : "");
        Present(title, lines, footer, first, second, false);
    }

    private void Present(string title, string lines, string footer, string first, string second, bool tree)
    {
        var next = tree + first + second + title + "\n" + lines + "\n" + footer;
        if (_last == next) return;
        if (!_previous!.SetText(tree ? "上一个" : "上一页").Success ||
            !_next!.SetText(tree ? "下一个" : "下一页").Success ||
            !_primary!.SetText(first).Success || !_secondary!.SetText(second).Success ||
            !_summary!.SetText(title).Success || !_body!.SetText(lines).Success || !_footer!.SetText(footer).Success)
        {
            ReleasePage();
            return;
        }
        _last = next;
        _presentedTab = _tab;
    }

    // Native labels can parse rich text. Keep external names to one plain line.
    private const int LineWidth = 76;

    private static string Plain(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "—";
        var b = new System.Text.StringBuilder();
        int width = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            width += rune.IsAscii ? 1 : 2;
            if (width > LineWidth) { b.Append('…'); break; }
            if (System.Text.Rune.IsControl(rune) || rune.Value is '<' or '>' or 0x2028 or 0x2029 ||
                System.Text.Rune.GetUnicodeCategory(rune) == System.Globalization.UnicodeCategory.Format)
                b.Append(' ');
            else b.Append(rune.ToString());
        }
        return b.ToString();
    }

    private IEnumerable<string> Rows(DeveloperSnapshot snapshot)
    {
        string Flag(bool? v) => v.HasValue ? v.Value ? "是" : "否" : "未知";
        switch (_tab)
        {
            case 0:
                yield return $"RizToolbox Creator    SDK {SdkInfo.Version}    {_ctx.Build.GameVersion}";
                yield return $"场景    {snapshot.Scene}   ·   代次 {snapshot.SceneGeneration}";
                yield return $"当前局次    {snapshot.RunId ?? "未关联"}";
                yield return $"谱面    {snapshot.ChartId ?? "未识别"}";
                yield return $"游戏控制器    {Flag(snapshot.ControllerObserved)}    关卡数据    {Flag(snapshot.InformationObserved)}";
                yield return $"已暂停    {Flag(snapshot.Paused)}    宿主帧    {snapshot.HostTick}";
                yield return $"模组    {snapshot.Mods.Count(x=>x.State==InstalledModState.Enabled)} / {snapshot.Mods.Count}  启用";
                yield return $"能力    {snapshot.Capabilities.Count(x=>x.Available)} / {snapshot.Capabilities.Count}  可用";
                yield return "底部页码对应当前分类。F10 收起或打开面板。";
                yield return "在主菜单或选曲页可停用、重载和启用单个模组。";
                break;
            case 2:
                // Always one line per entry. Selection indexes and page numbers
                // must refer to the same group, including unavailable capabilities.
                foreach (var x in Capabilities(snapshot))
                    yield return $"{(x.Available?"可用":"未就绪")}    {x.Id}    v{x.Version}    " +
                        (x.Available ? $"#{x.Generation}" : x.UnavailableReason ?? "当前未发布");
                break;
            case 3:
                foreach (var x in snapshot.Modules)
                {
                    yield return $"{x.State}    {x.Id}    {x.Verification}    探测 {x.ProbeAttempts}";
                    if (x.Failure is not null || x.Detail is not null) yield return $"    {x.Failure}    {x.Detail}";
                }
                break;
            case 4:
                var tabs = _ctx.Menu.ReadButtons(includeOtherMods: true);
                if (tabs.Success && tabs.Value is { } buttons)
                {
                    foreach (var button in buttons)
                    {
                        var location = button.Location == MenuButtonLocation.Settings ? "设置" : "曲包栏";
                        var state = button.State switch
                        {
                            MenuButtonState.Attached => "已挂载",
                            MenuButtonState.OutsideScene => "不在目标场景",
                            MenuButtonState.Waiting => "等待加载",
                            _ => "当前场景不可用"
                        };
                        var failure = button.FailureCode is { } code ? $"  {code}" : "";
                        yield return $"{location}   {button.Title}   {state}{failure}   {button.PluginId} / {button.Id}";
                    }
                }
                else yield return $"按钮状态不可用   {tabs.Error?.Code}";
                var sections = _ctx.UI.ReadTextSections(includeOtherMods: true);
                if (sections.Success && sections.Value is { } labels)
                {
                    foreach (var item in labels)
                    {
                        var area = item.Location switch
                        {
                            UiTextLocation.GameplayHud => "游玩 HUD",
                            UiTextLocation.PauseMenu => "暂停菜单",
                            UiTextLocation.LocalResult => "本地结算",
                            _ => "原版结算"
                        };
                        var display = item.State switch
                        {
                            UiTextState.Attached => $"已挂载 {item.AttachedLines}/{item.RequestedLines} 行",
                            UiTextState.Hidden => "未提供文字",
                            UiTextState.FormatFailed => "生成文字失败",
                            UiTextState.OutOfSpace => "剩余空间不足",
                            UiTextState.Unavailable => "未确认挂载",
                            _ => "等待显示"
                        };
                        var reason = item.FailureCode is { } code ? $"  {code}" : "";
                        yield return $"{area}   {display}{reason}   {item.PluginId} / {item.Id}";
                    }
                }
                else yield return $"文字状态不可用   {sections.Error?.Code}";
                foreach (var mount in _ctx.UI.GetMounts())
                    yield return $"挂点   {mount.Id}    {(mount.Available ? "可用" : mount.Reason)}";
                foreach (var key in _input.GetBindings())
                    yield return $"{key.Binding.Control}    {key.PluginId} / {key.ActionId}    {key.Context}";
                foreach (var focus in _input.GetFocusStack())
                    yield return $"焦点   {focus.PluginId} / {focus.WindowId}";
                var targets = _ctx.Optional<ITargetService>(TargetCapabilityIds.Targets);
                if (targets.Service is { } service)
                    foreach (var t in service.GetTargets().Take(256))
                        yield return $"对象   {t.Key}    {t.Metadata.Role}    #{t.Generation}";
                else yield return "语义对象服务未就绪";
                break;
            case 5:
                ObserveHooks();
                foreach (var line in _tail.Reverse()) yield return line;
                foreach (var x in snapshot.Changes.Reverse())
                    yield return $"#{x.Revision}    {x.Kind}    {x.Phase}    {x.Source}    {x.EndReason}";
                break;
            case 6:
                yield return "宿主回调窗口毫秒    P95 / P99 / 峰值    ·    非整帧耗时";
                foreach (var x in _ctx.Diagnostics.GetSnapshot().Callbacks.OrderByDescending(x=>x.P95Milliseconds).Take(128))
                    yield return $"{x.P95Milliseconds:F2} / {x.P99Milliseconds:F2} / {x.WindowMaximumMilliseconds:F2}    {x.Owner} / {x.Operation}";
                break;
        }
    }

    private string? _detail;

    private static IEnumerable<DeveloperCapabilityInfo> Capabilities(DeveloperSnapshot snapshot)
        => snapshot.Capabilities.OrderBy(x=>x.Available).ThenBy(x=>x.Id,StringComparer.Ordinal);

    private static IEnumerable<string> CapabilityRows(DeveloperCapabilityInfo live, DeveloperSnapshot snapshot)
    {
        yield return $"{live.Id}    v{live.Version}    #{live.Generation}";
        yield return live.Available ? "当前服务可用，请逐项检查操作" : $"未就绪    {live.UnavailableReason ?? "当前未发布"}";
        var row = SdkCapabilityGuide.Find(live.Id);
        if (row is null) { yield return "此项未列入当前 SDK 的公共目录。"; yield break; }
        var accessor = row.ContextMember is { } member ? "ctx." + member : row.Service?.Split('.').Last();
        yield return $"{row.Usage}    {accessor}";
        yield return $"入口    {row.Source}    {row.Provider}";
        var module = snapshot.Modules.FirstOrDefault(m => m.Id == row.Provider);
        yield return $"验证    {module?.Verification.ToString() ?? (row.Provider=="host" ? "宿主" : "无当前记录")}    {row.Mode}";
        yield return $"条件    {row.Scenes}    {row.Access}";
        // Long restrictions get the optional navigation hint's row. Never push score
        // impact or recovery off the ten-row page. Keep SDK identifiers intact.
        var limit = $"限制 {row.Limit}";
        var boundary = 0;
        var width = 0;
        for (var i = 0; i < limit.Length; ++i)
        {
            width += limit[i] < 128 ? 1 : 2;
            if (width > LineWidth) break;
            if (limit[i] == '。') boundary = i + 1;
        }
        var wrap = width > LineWidth && boundary > 0;
        if (wrap)
        {
            yield return limit[..boundary];
            yield return "     " + limit[boundary..];
        }
        else yield return limit;
        yield return $"成绩影响    {row.Score}    以本局实际保护状态为准";
        yield return $"恢复    {row.Recovery}";
        if (!wrap) yield return "上一页、下一页切换条目。点「列表」返回。";
    }

    private void Append(string line)
    {
        if (_tail.Count == 32) _tail.Dequeue();
        _tail.Enqueue(Plain(line));
    }

    private void StopWatching()
    {
        _trace?.Dispose();
        _trace = null;
        _watching = false;
    }

    private void ObserveHooks()
    {
        if (_watching || _page is not { IsActive: true } page) return;
        _trace = page.CreateScope("trace", ScopeLifetime.Scene);
        var service = _trace.GetService<IHookService>(HookCapabilityIds.Observe);
        _watching = true;
        if (!service.Available || service.Service is not { } hooks) { Append("原版回调观察未启用"); return; }
        foreach (var phase in new[]{HookPhase.Before,HookPhase.After})
        {
            Watch(GameHookPoints.Pause, phase, x => $"Pause  #{x.Invocation}");
            Watch(GameHookPoints.Resume, phase, x => $"Resume  #{x.Invocation}");
            Watch(GameHookPoints.Retry, phase, x => $"Retry  #{x.Invocation}");
            Watch(GameHookPoints.Back, phase, x => $"Pause.Back  #{x.Invocation}");
            Watch(GameHookPoints.Skip, phase, x => $"Skip  #{x.Invocation}");
            Watch(GameHookPoints.Judge, phase, x => $"Judge  #{x.Invocation}  type={x.JudgeType}  raw={x.DeltaTime:G5}");
        }

        void Watch<T>(HookPoint<T> point, HookPhase phase, Func<T,string> format)
        {
            var sub = hooks.Subscribe(point, phase, x => Append($"{phase}    {format(x)}"));
            if (!sub.Success) Append($"{point.Id}    {sub.Error!.Code}");
        }
    }
}
