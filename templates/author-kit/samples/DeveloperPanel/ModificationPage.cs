using RizToolbox.Sdk;

namespace DeveloperPanel;

public sealed partial class Plugin
{
    private const int RecordLimit = 32;
    private long _modificationRevision = -1;
    private string[]? _modificationLines;

    private void DrawModifications(DeveloperSnapshot snapshot)
    {
        if (_modificationLines is null || _modificationRevision != snapshot.Revision)
        {
            _modificationLines = null;
            var service = _ctx.Optional<IRunModificationService>(RunModificationCapabilityIds.Read);
            if (!service.Available || service.Service is null)
            {
                Present("效果    /    未提供", "当前运行时没有修改审计服务。", "—", "回到模组", "刷新", false);
                return;
            }

            var read = service.Service.Read(new(MaximumEntries: RecordLimit));
            if (!read.Success || read.Value is not { } journal)
            {
                Present("效果    /    暂不可用", Plain(read.Error?.Message ?? "无法读取修改审计。"),
                    "等待重新读取", "回到模组", "刷新", false);
                return;
            }
            _modificationLines = ModificationLines(journal).Select(Plain).ToArray();
            _modificationRevision = snapshot.Revision;
        }

        const int size = 10;
        int count = Math.Max(1, (_modificationLines.Length + size - 1) / size);
        _part = (_part % count + count) % count;
        Present(Plain($"效果    /    {snapshot.Scene ?? "等待场景"}"),
            string.Join("\n", _modificationLines.Skip(_part * size).Take(size)),
            $"{_part+1} / {count}    ·    快照 {snapshot.Revision}", "回到模组", "刷新", false);
    }

    private static IEnumerable<string> ModificationLines(RunModificationJournalSnapshot journal)
    {
        var counters = journal.Counters;
        var dropped = counters.DroppedInvalid + counters.DroppedCapacity + counters.DroppedReentrant +
            counters.DroppedExpired + counters.DroppedStaleLifecycle;
        yield return $"记录 {counters.Recorded}    未关联 {counters.Unassociated}    丢弃 {dropped}";
        if (journal.Lifecycle.RunId is { } run)
        {
            var pause = journal.Lifecycle.Paused switch { true => "已暂停", false => "未暂停", null => "暂停状态未知" };
            yield return $"当前局 {run}    {journal.Lifecycle.Phase}    {pause}";
        }
        else
            yield return "当前没有可确认的局次";
        if (counters.RejectedWrongThread != 0) yield return $"线程不符，拒绝 {counters.RejectedWrongThread} 次";
        if (counters.InternalFailures != 0) yield return $"审计内部错误 {counters.InternalFailures}";
        if (counters.EvictedRecords != 0) yield return $"已淘汰 {counters.EvictedRecords} 条历史记录";
        if (journal.ActiveEffects.Count != 0)
        {
            yield return $"生效修改 {journal.ActiveEffects.Count}";
            foreach (var effect in journal.ActiveEffects)
                yield return $"  {effect.Owner} / {effect.Operation} / {effect.TargetId}";
        }
        else yield return "当前没有持续生效的修改";
        if (journal.Records.Count == 0) yield return "最近没有修改记录";
        if (journal.Truncated) yield return $"记录已截断，只显示最近 {journal.Records.Count} 条";
        foreach (var item in journal.Records.Reverse())
            yield return $"#{item.Sequence}  {item.Owner}  {item.Operation}  {item.Outcome}  局次 {item.RunId ?? "未关联"}";
    }
}
