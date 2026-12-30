using RizToolbox.Sdk;

namespace ModManager;

public sealed partial class Plugin
{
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
}
