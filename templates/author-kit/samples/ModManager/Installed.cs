using RizToolbox.Sdk;

namespace ModManager;

public sealed partial class Plugin
{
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
        var actions = new List<(string, Action)>
        {
            (enable ? "启用" : "停用", () => Activate(enable)),
            ("查看依赖与状态", () => Details(item, back))
        };
        if (item.State == InstalledModState.Enabled)
        {
            if (_context.InstalledMods.ReadSettings(item).Value is { Count: > 0 })
                actions.Add(("模组设置", () => Options(item, 0)));
            actions.Add(("停用影响", () => DisableImpact(item, 0)));
        }
        else if (item.State == InstalledModState.Faulted && !enable)
            actions.Add(("重试启用", () => Activate(true)));

        // Recheck the diagnosis both before opening and before making a change.
        bool Current() => issue is null || CheckTarget(issue, item, back);
        Actions(ManagementName(item) + " · " + Status(item), actions, back, Current);

        void Activate(bool value) =>
            Request(_ => _context.InstalledMods.RequestActivationAsync(item, value), result =>
            {
                if (result.Success)
                {
                    var current = result.Value!.Current;
                    Info("模组管理", $"{Name(current.Id)}\n{Status(current)}", back);
                }
                else if (result.Error!.Code == ErrorCode.Cancelled) back();
                else Error(result.Error);
            }, retryBusy: true, canStart: Current);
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
        => Request(_ => request(), result =>
        {
            if (result.Success || result.Error!.Code == ErrorCode.Cancelled) refresh();
            else Error(result.Error);
        }, retryBusy: true);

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
