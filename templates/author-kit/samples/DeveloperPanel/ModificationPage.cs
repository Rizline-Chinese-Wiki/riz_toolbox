using RizToolbox.Sdk;

namespace DeveloperPanel;

public sealed partial class Plugin
{
    private long _modificationRevision = -1;
    private string[]? _modificationLines;

    private void DrawModifications(DeveloperSnapshot snapshot)
    {
        var service = _ctx.Optional<IRunModificationService>(RunModificationCapabilityIds.Read);
        if (!service.Available || service.Service is null)
        {
            Present("效果    /    未提供", "当前运行时没有修改审计服务。\n需要重新检查能力状态。", "—", "回到模组", "刷新", false);
            return;
        }

        if (_modificationLines is null || _modificationRevision != snapshot.Revision)
        {
            _modificationRevision = snapshot.Revision;
            var read = service.Service.Read(new(MaximumEntries: 32));
            _modificationLines = ModificationLines(read).Select(Plain).ToArray();
        }

        const int size = 10;
        int count = Math.Max(1, (_modificationLines.Length + size - 1) / size);
        _part = (_part % count + count) % count;
        Present(Plain($"效果    /    {snapshot.Scene ?? "等待场景"}"),
            string.Join("\n", _modificationLines.Skip(_part * size).Take(size)),
            $"{_part+1} / {count}    ·    快照 {snapshot.Revision}", "回到模组", "刷新", false);
    }

    private static IEnumerable<string> ModificationLines(Result<RunModificationJournalSnapshot> result)
    {
        if (!result.Success || result.Value is not { } journal)
        {
            yield return result.Error?.Message ?? "修改审计暂不可用";
            yield break;
        }

        var counters = journal.Counters;
        yield return $"记录 {counters.Recorded}    未关联 {counters.Unassociated}    丢弃 {counters.DroppedInvalid + counters.DroppedCapacity}";
        if (journal.Lifecycle.RunId is { } run)
            yield return $"当前局 {run}    {journal.Lifecycle.Phase}    {(journal.Lifecycle.Paused == true ? "已暂停" : "进行中")}";
        else
            yield return "当前没有可确认的局次";
        if (journal.ActiveEffects.Count != 0)
        {
            yield return $"生效修改 {journal.ActiveEffects.Count}";
            foreach (var effect in journal.ActiveEffects.Take(4))
                yield return $"  {effect.Owner} / {effect.Operation} / {effect.TargetId}";
        }
        else yield return "当前没有持续生效的修改";
        if (journal.Records.Count == 0) yield return "最近没有修改记录";
        foreach (var item in journal.Records.TakeLast(6))
            yield return $"{item.Owner}  {item.Operation}  {item.Outcome}  局次 {item.RunId ?? "未关联"}";
        if (journal.Truncated) yield return "记录已截断，只显示最近 32 条";
        if (counters.InternalFailures != 0) yield return $"审计内部错误 {counters.InternalFailures}";
    }
}
