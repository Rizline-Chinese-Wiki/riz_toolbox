namespace RizToolbox.Sdk;

/// <summary>A chart within a local song; Id is local to the song, Content references validated chart data.</summary>
public sealed record LocalSongChartRequest(string Id, string Name, LocalContentId Content)
{
    public LocalChartPlaybackMetadata? Playback { get; init; }
}
/// <summary>Provider-authored chart metadata, like the game's workshop chart
/// metadata. MaxHit/MaxScore are declared values, not a framework scoring formula.
/// DifficultyIndex 0/1/2 selects the pinned native JudgeDataList entry. This DTO
/// supplies content only; it cannot grant native startup or play permission.</summary>
public sealed record LocalChartPlaybackMetadata(int DifficultyIndex, int MaxHit, int MaxScore,
    string DifficultyText, string Designer, ResourceColor ThemeColor,
    float DifficultyRating = 0, string Illustrator = "");
/// <summary>One complete CPU catalog item. Id is always placed in the caller's plugin namespace.
/// Audio, cover and 1..16 charts must already be validated and published by the content registry.</summary>
public sealed record LocalSongRequest(string Id, string Title, string Artist, LocalContentId Audio,
    LocalContentId Cover, IReadOnlyList<LocalSongChartRequest> Charts);
public sealed record LocalSongChartSnapshot(string Id, string Name, LocalContentSnapshot Content)
{
    public LocalChartPlaybackMetadata? Playback { get; init; }
    /// <summary>Registration verified authored playback metadata and notes on lines with usable point segments for this revision.
    /// RequestPlay checks the retained selection and the current game state when called.</summary>
    public bool HasPlaybackContent { get; init; }
    /// <summary>Opaque, stable LOCAL record key for this provider, song, chart, validated chart/audio
    /// bytes and scoring metadata. Null without playback metadata. Changing a cover or republishing
    /// identical content preserves the key. Never use it to authorize play or associate a live result.</summary>
    public string? ScoreKey { get; init; }
}
/// <summary>Song registration alone grants no native playback admission. Use the selected chart's
/// HasPlaybackContent to present a play request and its RequestPlay receipt for the actual outcome.</summary>
public sealed record LocalSongSnapshot(LocalContentId Song, string Title, string Artist, long Revision,
    LocalContentSnapshot Audio, LocalContentSnapshot Cover, IReadOnlyList<LocalSongChartSnapshot> Charts,
    bool AvailableForGamePlayback);
/// <summary>Original counters copied from one independent LOCAL capture. Never an official score.</summary>
public sealed record LocalScore(long Score, int Perfect, int MaxPerfect, int Bad, int Miss, RunEndReason EndReason)
{
    public bool IsRecordable() => Score >= 0 && Perfect >= 0 && MaxPerfect >= 0 && Bad >= 0 && Miss >= 0 &&
        EndReason is RunEndReason.Completed or RunEndReason.Failed;
}

/// <summary>Best completed score and most recent completed or failed run for identical LOCAL content.</summary>
public sealed record LocalScoreRecord(string ScoreKey, int Clears, LocalScore? Best, LocalScore Latest)
{
    /// <summary>True if this view is only available in memory, for example after a storage failure.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool SessionOnly { get; init; }

    public static bool IsKey(string? value) =>
        value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

    /// <summary>Checks internal consistency only. Never use a local record as a trusted run receipt.</summary>
    public bool IsConsistent() => IsKey(ScoreKey) && Latest?.IsRecordable() == true &&
        Clears >= 0 && (Clears == 0) == (Best is null) &&
        (Best is null || Best.IsRecordable() && Best.EndReason == RunEndReason.Completed) &&
        (Latest.EndReason != RunEndReason.Completed || Best is not null && Latest.Score <= Best.Score);
}

/// <summary>Optional service published by tools.local-catalog through IPluginServices.
/// All calls use the host main thread. Resolve again when the browser is reloaded.</summary>
public interface ILocalSongBrowser
{
    /// <summary>Use the current chart's ScoreKey. Successful null means no matching LOCAL record.</summary>
    OperationResult<LocalScoreRecord?> ReadScore(string scoreKey);
    /// <summary>Present the exact published revision on the song-selection page.
    /// Requires explicit user intent. Never requests play, changes mods or writes official data.</summary>
    OperationResult ShowChart(LocalContentId song, long revision, string chartId);
}

public static class LocalSongBrowser
{
    public const string Provider = "tools.local-catalog";
    public const string ServiceId = Provider + ".browser";
    public static ServiceQuery Query => new(ServiceId, new(1,0), new(2,0));
}

/// <summary>One immutable catalog revision; metadata listing does not imply native game playback.</summary>
public sealed record LocalCatalogSnapshot(long Revision, IReadOnlyList<LocalSongSnapshot> Songs)
{
    /// <summary>Build short labels for songs whose titles look alike in the list.
    /// Build once on catalog change, before filtering, to keep the same copy recognizable on every page.</summary>
    public IReadOnlyDictionary<LocalContentId, string> TitlePrefixes()
    {
        var prefixes = new Dictionary<LocalContentId, string>();
        foreach (var group in Songs.GroupBy(song => song.Title.Length <= 30 ? song.Title : song.Title[..30],
                     StringComparer.OrdinalIgnoreCase))
        {
            if (group.Count() < 2) continue;
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ordinal = 0;
            foreach (var song in group)
            {
                ++ordinal;
                var id = song.Song.Id;
                var label = id.Length <= 16 ? id : "..." + id[^13..];
                // Two providers may use the same ID. Preserve import suffixes and
                // use catalog order for IDs with indistinguishable endings.
                if (!used.Add(label)) label = $"#{ordinal} {label}";
                prefixes.Add(song.Song, $"[{label}] ");
            }
        }
        return new System.Collections.ObjectModel.ReadOnlyDictionary<LocalContentId, string>(prefixes);
    }
}
public interface ILocalSongRegistration : IDisposable
{
    LocalSongSnapshot Snapshot { get; }
    bool IsPublished { get; }
}
/// <summary>Main-thread CPU song registry, independently queried through riz.content.local.catalog.
/// Withdrawal removes the item from future reads; existing selected/prepared consumers retain its exact resources.
/// Metadata and resource references are bounded immutable copies; resources share the existing content budget.</summary>
public interface ILocalCatalogProviderService
{
    Result<ILocalSongRegistration> RegisterSong(LocalSongRequest request, CancellationToken cancellationToken = default);
    Result<LocalCatalogSnapshot> Read();
}
public sealed record LocalSongSelectionSnapshot(LocalSongSnapshot Song, LocalSongChartSnapshot Chart, long Generation);

/// <summary>The captured result for the exact LOCAL launch. LocalSessionId and RunGeneration
/// identify the host's LOCAL transaction. Result preserves the copied counters and any
/// separately established lifecycle fields.</summary>
public sealed record LocalRunResultSnapshot(LocalContentId Song, long SongRevision, string ChartId,
    string LocalSessionId, long RunGeneration, RunFinished Result);

/// <summary>A main-thread observation owned by the requesting scope. A captured copy
/// remains readable after the native run retires, until the handle or scope is released.</summary>
public interface ILocalRunResultHandle : IDisposable
{
    /// <summary>NotReady while capture can still occur, TargetExpired when the launch ends without
    /// a result, ObservationUnavailable when result observation fails, and ScopeExpired after release.</summary>
    Result<LocalRunResultSnapshot> Read();
    /// <summary>Queue the same Return as the live LOCAL result window. Success acknowledges
    /// the request only. This handle stays readable after returning to the song list.</summary>
    Result RequestReturn() => Result.Fail(new(ErrorCode.OperationUnsupported,
        "This host cannot dispatch LOCAL result actions.", AudioContentCapabilityIds.LocalCatalogSelection));
    /// <summary>Follow a retry already requested in the pause or LOCAL result menu.
    /// Does not start a run. The old handle stays bound to its original attempt.
    /// Call once after the player's action, before the successor retires. Returns
    /// NotReady before a retry, Conflict after claiming it, or TargetExpired if gone.</summary>
    Result<ILocalRunResultHandle> ObservePlayerRetry() => Result<ILocalRunResultHandle>.Fail(new(ErrorCode.OperationUnsupported,
        "This host cannot observe player-initiated retries.", AudioContentCapabilityIds.LocalCatalogSelection));
    /// <summary>Queue Retry on this exact result and observe the next attempt separately.
    /// Only one action may be accepted per window. Dispose the new handle when done.
    /// Neither action can control a later run, an official result, or another request.</summary>
    Result<ILocalRunResultHandle> RequestRetry() => Result<ILocalRunResultHandle>.Fail(new(ErrorCode.OperationUnsupported,
        "This host cannot dispatch LOCAL result actions.", AudioContentCapabilityIds.LocalCatalogSelection));
}

/// <summary>Play requests expire when the selection capability is withdrawn.
/// A result handle from an accepted request remains owned by the requesting scope.</summary>
public interface ILocalCatalogSelection : IDisposable
{
    LocalSongSelectionSnapshot Snapshot { get; }
    bool IsCurrent { get; }
    /// <summary>Requests native playback only through an adapted host boundary.
    /// ContentInvalid includes the offending chart path when a note has no usable line segment.
    /// Missing production admission returns CapabilityUnavailable; an independent
    /// CPU-only catalog returns OperationUnsupported. No stock content is substituted.</summary>
    Result RequestPlay(CancellationToken cancellationToken = default);
    /// <summary>Requests the same admitted LOCAL play with an observation of this launch's exact result.
    /// A refused request returns its failure without a handle. The handle observes the first launch only,
    /// and disposal ends observation without cancelling gameplay. Release unused handles to free capacity.</summary>
    Result<ILocalRunResultHandle> RequestPlayWithResult(CancellationToken cancellationToken = default)
        => Result<ILocalRunResultHandle>.Fail(new(ErrorCode.OperationUnsupported,
            "This LOCAL selection does not support request result observation.", AudioContentCapabilityIds.LocalCatalogSelection));
}
/// <summary>Main-thread, per-enable-scope selection, queried through riz.content.local.selection.
/// A successful selection replaces that view's previous generation. Failed/cancelled selection preserves it.
/// Provider/content withdrawal or reconstruction invalidates new requests; old prepared host consumers retain resources.</summary>
public interface ILocalCatalogSelectionService
{
    /// <summary>Checks host support without starting a run, resolving a controller or changing selection.
    /// Success means a launcher is configured. The scene, chart and live protection still need admission at dispatch.</summary>
    Result CheckPlaySupport();
    Result<ILocalCatalogSelection> Select(LocalContentId song, string chartId, CancellationToken cancellationToken = default);
    /// <summary>Select the exact published snapshot obtained from the catalog or registration.
    /// A withdrawn or replaced row returns TargetExpired and preserves the current selection.</summary>
    Result<ILocalCatalogSelection> SelectRevision(LocalSongSnapshot song, string chartId, CancellationToken cancellationToken = default);
    Result<LocalSongSelectionSnapshot?> ReadCurrent();
}
