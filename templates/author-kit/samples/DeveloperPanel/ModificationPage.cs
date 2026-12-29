using RizToolbox.Sdk;

namespace DeveloperPanel;

public sealed partial class Plugin
{
    private const int RecordLimit = 32;
    private long _modificationRevision = -1;
    private string[]? _modificationLines;
    private string[]? _volumeLines;
    private int _volumePart, _volumeCount;
    private bool _volumePending;
    private bool VolumePage => _volumePending || _volumeLines != null;

    private void CloseVolumes()
    {
        if (VolumePage) { _presentedTab = -1; _last = ""; }
        _volumePending = false;
        _volumeLines = null;
        _volumeCount = 0;
    }

    private void ClearModifications()
    {
        CloseVolumes();
        _modificationLines = null;
    }

    private void DrawModifications(DeveloperSnapshot snapshot)
    {
        if (_volumePending) LoadVolumes();
        if (_volumeLines != null)
        {
            PresentEffects("效果    /    原版音量快照    ·    生效为最近协调结果", _volumeLines,
                ref _volumePart, "手动刷新", "返回审计");
            return;
        }
        if (_modificationLines is null || _modificationRevision != snapshot.Revision)
        {
            _modificationLines = null;
            var service = _ctx.Optional<IRunModificationService>(RunModificationCapabilityIds.Read);
            if (!service.Available || service.Service is null)
            {
                Present("效果    /    未提供", "当前运行时没有修改审计服务。", "—", "查看音量", "刷新", false);
                return;
            }

            var read = service.Service.Read(new(MaximumEntries: RecordLimit));
            if (!read.Success || read.Value is not { } journal)
            {
                Present("效果    /    暂不可用", Plain(read.Error?.Message ?? "无法读取修改审计。"),
                    "等待重新读取", "查看音量", "刷新", false);
                return;
            }
            _modificationLines = ModificationLines(journal).Select(Plain).ToArray();
            _modificationRevision = snapshot.Revision;
        }

        PresentEffects(Plain($"效果    /    {snapshot.Scene ?? "等待场景"}"), _modificationLines,
            ref _part, $"快照 {snapshot.Revision}", "查看音量");
    }

    private void PresentEffects(string title, string[] lines, ref int part, string status, string action)
    {
        const int size = 10;
        int count = Math.Max(1, (lines.Length + size - 1) / size);
        part = (part % count + count) % count;
        Present(title, string.Join("\n", lines.Skip(part * size).Take(size)),
            $"{part+1} / {count}    ·    {status}", action, "刷新", false);
    }

    // Read native getters only on explicit entry or refresh, never on the panel's periodic redraw.
    private void LoadVolumes()
    {
        _volumePending = false;
        _presentedTab = -1;
        _last = "";
        _volumePart = _volumeCount = 0;
        _volumeLines = new[] { "音量读取失败，请稍后刷新。" };
        try
        {
            var result = _developer.ReadVolumes();
            if (result.Success && result.Value is { Count: > 0 } volumes)
            {
                _volumeLines = volumes.SelectMany(VolumeLines).Select(Plain).ToArray();
                _volumeCount = volumes.Count;
            }
            else if (result.Error?.KnownCode == ErrorCode.NotReady)
                _volumeLines = new[] { "音量暂不可用。请确认设置读取已启用，待游戏就绪后刷新。" };
        }
        catch (Exception) { /* Keep the failure message, never stale readings or native error text. */ }
    }

    private static IEnumerable<string> VolumeLines(DeveloperVolumeInfo item)
    {
        static string Value(float? value) => value?.ToString("R", System.Globalization.CultureInfo.InvariantCulture) ?? "—";
        var name = item.Id switch
        {
            "rizline.audio.master-volume" => "总音量",
            "rizline.audio.music-volume" => "音乐",
            "rizline.audio.hitfx-volume" => "打击音效",
            "rizline.audio.uise-volume" => "界面音效",
            _ => item.Id
        };
        yield return $"{name}    当前 {Value(item.Current)}    基线 {Value(item.Baseline)}    生效 {Value(item.Effective)}";
        if (item.Baseline == null || item.Effective == null)
            yield return "  覆盖状态未知";
        else if (item.Holders.Count == 0)
            yield return "  无持有者";
        else
            foreach (var holder in item.Holders.OrderByDescending(h => h.Winner))
                yield return $"  {name}    {(holder.Winner ? "胜出" : "持有")}    优先级 {holder.Priority}    {holder.Owner}";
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
