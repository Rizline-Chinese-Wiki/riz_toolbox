using System.Text.Json;
using RizToolbox.Sdk;

namespace RizToolbox.Examples;

internal sealed partial class LocalCatalogRuntimeProbe
{
    // The browser owns this file, not the game or the chart provider. The SDK broker
    // exposes immutable copies only. A live receipt is checked before the stable key is used.
    private const string ScoreFile = "local-scores.json";
    private const int ScoreLimit = 2048;
    private sealed record Archive(int Version, LocalScoreRecord[] Records);
    private readonly Dictionary<string, LocalScoreRecord> _records = new(StringComparer.Ordinal);
    private Task<Result<byte[]>>? _reading;
    private IPluginStorageService? _scoreStore;
    private bool _dirty, _loadFailed, _saveFailed;

    private void StartScores()
    {
        var services = _context.GetService<IPluginServices>(InterPluginCapabilityIds.Services).Service;
        if (services is not null)
        {
            var registered = services.Publish<ILocalSongBrowser>(LocalSongBrowser.ServiceId, new(1, 0), new BrowserView(this));
            if (!registered.Success) Log("SCORE SERVICE REFUSED", registered.Error);
        }
        _scoreStore = _context.GetService<IPluginStorageService>(StorageCapabilityIds.Storage).Service;
        _reading = _scoreStore?.ReadAsync(PluginStorageArea.Data, ScoreFile);
    }

    private sealed class BrowserView : ILocalSongBrowser
    {
        private readonly LocalCatalogRuntimeProbe _browser;
        internal BrowserView(LocalCatalogRuntimeProbe browser) => _browser = browser;
        public OperationResult ShowChart(LocalContentId song, long revision, string chartId)
            => _browser.ShowChart(song, revision, chartId);

        public OperationResult<LocalScoreRecord?> ReadScore(string scoreKey)
        {
            if (_browser._disposed) return OperationResult<LocalScoreRecord?>.Fail(ErrorCode.ScopeExpired, "Browser disabled.");
            if (!LocalScoreRecord.IsKey(scoreKey)) return OperationResult<LocalScoreRecord?>.Fail(ErrorCode.InvalidArgument, "Invalid LOCAL score key.");
            if (_browser._reading is not null)
                return OperationResult<LocalScoreRecord?>.Fail(ErrorCode.NotReady, "Loading LOCAL scores.", retryable:true);
            var record = _browser.DisplayRecord(scoreKey);
            if (record is null && _browser._loadFailed)
                return OperationResult<LocalScoreRecord?>.Fail(ErrorCode.ContentInvalid, "Could not load the LOCAL archive. File preserved.");
            return OperationResult<LocalScoreRecord?>.Ok(record);
        }
    }

    private LocalScoreRecord? DisplayRecord(string key)
    {
        if (!_records.TryGetValue(key, out var record)) return null;
        return _scoreStore is null || _saveFailed || _dirty ? record with { SessionOnly = true } : record;
    }

    private static LocalScoreRecord Merge(LocalScoreRecord? previous, LocalScoreRecord next)
    {
        if (previous is null) return next;
        // A tie keeps all counters of the previous best. Never mix statistics from two runs.
        var best = previous.Best is { } first && (next.Best is null || first.Score >= next.Best.Score)
            ? first : next.Best;
        return next with { Clears = (int)Math.Min(int.MaxValue, (long)previous.Clears + next.Clears), Best = best };
    }

    private void ObserveScore(PendingResult pending, LocalRunResultSnapshot? capture)
    {
        if (pending.ScoreKey is not { } key || !LocalScoreRecord.IsKey(key) ||
            capture?.Result is not { Skipped: false } result ||
            capture.Song != pending.Song || capture.SongRevision != pending.SongRevision ||
            capture.ChartId != pending.ChartId || capture.RunGeneration <= 0 ||
            string.IsNullOrWhiteSpace(capture.LocalSessionId)) return;
        var score = new LocalScore(result.Score, result.Perfect, result.MaxPerfect, result.Bad, result.Miss, result.EndReason);
        if (!score.IsRecordable() || result.Crashed && result.EndReason == RunEndReason.Completed) return;
        if (!_records.TryGetValue(key, out var prior) && _records.Count >= ScoreLimit)
        {
            SetNotice("LOCAL record capacity reached.", "本地记录已满，未写入新谱面");
            return;
        }
        bool cleared = score.EndReason == RunEndReason.Completed;
        _records[key] = Merge(prior, new(key, cleared ? 1 : 0, cleared ? score : null, score));
        _dirty = true;
    }

    // Apply a completed read only on a menu frame, never block on a task. A malformed
    // archive is kept untouched and the browser continues with session-only records.
    private void MenuScores()
    {
        if (_reading is { IsCompleted: false }) return;
        if (_reading is { } read)
        {
            _reading = null;
            try
            {
                var data = read.GetAwaiter().GetResult();
                if (data.Success)
                {
                    var archive = JsonSerializer.Deserialize<Archive>(data.Value!);
                    if (archive is not { Version: 1, Records.Length: <= ScoreLimit })
                        throw new InvalidDataException("Unsupported LOCAL record file.");
                    var merged = new Dictionary<string, LocalScoreRecord>(StringComparer.Ordinal);
                    foreach (var row in archive.Records)
                    {
                        if (row is null || row.SessionOnly || !row.IsConsistent() || !merged.TryAdd(row.ScoreKey, row))
                            throw new InvalidDataException("Invalid or duplicate LOCAL score.");
                    }
                    foreach (var (key, value) in _records) merged[key] = Merge(merged.GetValueOrDefault(key), value);
                    if (merged.Count > ScoreLimit) throw new InvalidDataException("LOCAL record capacity reached.");
                    _records.Clear();
                    foreach (var row in merged) _records.Add(row.Key, row.Value);
                }
                else if (data.Error?.Code != ErrorCode.TargetMissing)
                    throw new IOException(data.Error?.Message);
            }
            catch (Exception error)
            {
                _loadFailed = true;
                _scoreStore = null;
                SetNotice(error.Message, "本地记录读取失败，已保留原文件");
                Log("SCORE LOAD REFUSED", error.Message);
            }
        }
        if (!_dirty || _scoreStore is null) return;
        _dirty = false;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Archive(1, _records.Values.ToArray()));
        var saved = _scoreStore.Write(PluginStorageArea.Data, ScoreFile, bytes);
        _saveFailed = !saved.Success;
        if (!saved.Success)
        {
            Log("SCORE SAVE REFUSED", saved.Error);
            SetNotice(Describe(saved.Error), "本地成绩未能保存");
        }
    }
}
