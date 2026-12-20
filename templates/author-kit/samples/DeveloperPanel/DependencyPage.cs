using RizToolbox.Sdk;

namespace DeveloperPanel;

public sealed partial class Plugin
{
    private const int RelationsTab = 7;
    private string? _modId;
    private long _relationRevision;
    private string[]? _relationLines;

    private void ClearRelations()
    {
        _modId = null;
        _relationLines = null;
    }

    private void DrawRelations(DeveloperSnapshot snapshot)
    {
        _modId ??= snapshot.Mods.FirstOrDefault()?.Id;
        if (_relationLines == null || _relationRevision != snapshot.Revision)
        {
            _relationRevision = snapshot.Revision;
            _relationLines = _modId == null ? new[] { "尚无模组记录" } :
                RelationLines(_developer.ReadRelations(_modId)).Select(Plain).ToArray();
        }
        const int size = 10;
        int count = Math.Max(1, (_relationLines.Length + size - 1) / size);
        _part = (_part % count + count) % count;
        Present(Plain($"依赖    /    {_modId ?? "等待模组"}"),
            string.Join("\n", _relationLines.Skip(_part * size).Take(size)),
            $"{_part+1} / {count}    ·    快照 {snapshot.Revision}", "回到模组", "刷新", false);
    }

    private static IEnumerable<string> RelationLines(OperationResult<DeveloperModRelations> result)
    {
        if (result.Value is not { } info)
        {
            yield return result.Error?.Message ?? "依赖信息暂不可用";
            yield break;
        }
        yield return $"版本 {info.Version}    {(info.Enabled ? "已启用" : "未启用")}    在「模组」页切换查看对象";
        if (info.ActiveDependents.Count > 0)
        {
            yield return $"停用时还会影响 {info.ActiveDependents.Count} 个正在运行的模组（含间接依赖）";
            foreach (var id in info.ActiveDependents) yield return "   " + id;
        }
        else yield return "没有正在运行的模组依赖它。";
        if (info.Rules.Count == 0) yield return "没有声明的依赖、冲突或加载顺序。";
        foreach (var rule in info.Rules)
        {
            var direction = rule.OwnerId == info.Id;
            var label = rule.Kind switch
            {
                DeveloperModRuleKind.Required => direction ? "必需" : "依赖本模组",
                DeveloperModRuleKind.Optional => direction ? "可选" : "可选使用本模组",
                DeveloperModRuleKind.Conflict => direction ? "冲突声明" : "对方声明冲突",
                _ => direction ? "排在它之后" : "排在本模组之后"
            };
            yield return label + "    " + (direction ? rule.TargetId : rule.OwnerId);
            if (rule.Kind == DeveloperModRuleKind.LoadAfter)
            {
                yield return "   仅决定加载顺序";
                continue;
            }
            var range = rule.MinVersion == null ? "" : "≥ " + rule.MinVersion;
            if (rule.MaxVersionExclusive != null) range += "  < " + rule.MaxVersionExclusive;
            if (range.Length == 0) range = "任意版本";
            var version = rule.TargetVersion == null ? "未安装" : rule.TargetVersion.ToString();
            string status = rule.Kind == DeveloperModRuleKind.Conflict
                ? rule.MatchesVersion == true ? "版本冲突，不能同时启用" : "未命中"
                : rule.MatchesVersion == false ? "版本不符" : rule.TargetEnabled ? "已启用" : "不可用";
            yield return $"   {(direction ? "对方" : "本模组")} {version}    {range}    {status}";
        }
    }
}
