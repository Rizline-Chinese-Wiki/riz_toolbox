using RizToolbox.Sdk;

namespace RizToolbox.Examples;

internal sealed partial class LocalCatalogRuntimeProbe
{
    private long _songMountGeneration;
    private bool _showSongs, _returnToSongs, _catalogReady, _restorePlayedChart;
    private LocalSongSelectionSnapshot? _playedChart;
    private IUiControlHandle? _entry, _favoriteTab;
    private LocalRunResultSnapshot? _lastResult;

    private void EnsureSongPage(IOwnedUiService ui, IReadOnlyList<UiMountInfo> mounts, string? scene)
    {
        var mount = mounts.FirstOrDefault(x => x.Id == UiMountIds.SongSelect);
        if (scene != "LevelList" || mount is not { Available: true, Scene: "LevelList" })
        {
            CloseWindow();
            LeaveCatalog();
            if (scene != "LevelList") _showSongs = false;
            else if (_mountNotice != (mount?.Reason ?? "Waiting for the song card."))
            {
                _mountNotice = mount?.Reason ?? "Waiting for the song card.";
                Log("MOUNT UNAVAILABLE", new { scene, mountId = UiMountIds.SongSelect, notice = _mountNotice });
            }
            return;
        }

        if (_window?.IsAlive == true && _songMountGeneration == mount.Generation &&
            _entry?.GetText().Success == true) return;
        CloseWindow();
        _mountNotice = null;
        _showSongs |= _returnToSongs;
        _restorePlayedChart |= _returnToSongs;
        // This owner has no panel or authored geometry. All visual controls
        // come from DiscTabControl, the current card and the game's row mask.
        var created = ui.CreateWindow(new("local-catalog", mount.Id, "本地谱",
            new(new(0, 0, 1920, 1080))));
        if (!created.Success || created.Value is null) { Log("WINDOW REFUSED", created.Error); return; }
        _window = created.Value;
        _windowMount = mount.Id;
        _songMountGeneration = mount.Generation;
        try { _entry = Need(_window.AddDiscTab("open-local", "本地谱", () => Run(() => SwitchPage(!_showSongs)))); }
        catch { CloseWindow(); throw; }
        _returnToSongs = false;
        _returnCardChecks = 0;
        Log("WINDOW CREATED", new { _sceneGeneration, scene, mount = mount.Id, surface = "entry", mount.Generation });
    }

    private OperationResult ShowChart(LocalContentId song, long revision, string chartId)
    {
        if (_disposed || _window?.IsAlive != true || _windowMount != UiMountIds.SongSelect ||
            _entry?.GetText().Success != true)
            return OperationResult.Fail(ErrorCode.NotReady, "Open the song list before selecting a LOCAL chart.");
        if (_queuedPlay is not null || _pendingResult is not null)
            return OperationResult.Fail(ErrorCode.Conflict, "A LOCAL request is still active.");
        if (song is null || string.IsNullOrWhiteSpace(chartId) || revision <= 0)
            return OperationResult.Fail(ErrorCode.InvalidArgument, "Specify the exact song revision and chart.");
        var access = _window.CheckSongListAccess();
        if (!access.Success) return OperationResult.Fail(access.Error!);
        RefreshCatalog(restore: false);
        var row = _songs.FirstOrDefault(x => x.Song == song && x.Revision == revision);
        var chart = row?.Charts.FirstOrDefault(x => x.Id == chartId);
        if (row is null || chart is null) return OperationResult.Fail(ErrorCode.TargetExpired,
            "The song is no longer in this catalog or its revision changed.");

        var result = SelectRevision(row, chart);
        if (!result.Success || result.Value is null) return OperationResult.Fail(result.Error!);
        _restorePending = _restorePlayedChart = _returnToSongs = false;
        _restoreSong = null;
        _playedChart = null;
        _showSongs = true;
        _favoritesOnly = false;
        Text(_favoriteTab, "收藏");
        UseSelection(result.Value, persist: true);
        return _showSongs && _selection?.IsCurrent == true ? OperationResult.Ok()
            : OperationResult.Fail(ErrorCode.TargetExpired, "The song list changed during selection.");
    }

    private void SwitchPage(bool open)
    {
        if (_window?.IsAlive != true) return;
        _showSongs = open;
        _returnToSongs = false;
        _notice = "";
        if (!open)
        {
            LeaveCatalog();
            _favoritesOnly = false;
            _restorePlayedChart = false;
            _playedChart = null;
            _favoriteTab?.Dispose();
            _favoriteTab = null;
            _window.HideSongList();
            Text(_entry, "本地谱");
            return;
        }
        RefreshCatalog();
        Render();
    }

    private void RenderSongPage()
    {
        if (!_showSongs || _window is null) return;
        // The settings menu temporarily owns input. Leave the mounted list and
        // its selection untouched until the next refresh after the dialog closes.
        if (_window.CheckSongListAccess().Error?.Code == ErrorCode.Conflict) return;
        var songs = Visible();
        var snapshot = _selection?.IsCurrent == true ? _selection.Snapshot : null;
        var index = snapshot is null ? -1 : Array.FindIndex(songs, s => ReferenceEquals(s, snapshot.Song));
        if (index < 0 && songs.Length != 0 && _catalogReady && _chooseFirst)
        {
            _chooseFirst = false;
            _restorePending = false;
            Select(songs[0], songs[0].Charts.First(), persist: false);
            if (_selection?.IsCurrent == true && ReferenceEquals(_selection.Snapshot.Song, songs[0])) return;
        }
        var selected = Math.Max(0, index);
        var chart = index < 0 ? 0 : snapshot!.Song.Charts.ToList().FindIndex(c => c.Id == snapshot.Chart.Id);
        var last = index >= 0 && _lastResult is { } score && score.Song == snapshot!.Song.Song &&
            score.SongRevision == snapshot.Song.Revision && score.ChartId == snapshot.Chart.Id ? score.Result : null;
        var list = new UiSongList(Array.AsReadOnly(songs.Select(s => new UiSongRow(s, SongTitle(s, 76),
            _favorites.Contains(s.Song))).ToArray()), songs.Length == 0 ? -1 : selected, songs.Length == 0 ? -1 : chart,
            index >= 0 && chart >= 0 && _queuedPlay is null && snapshot!.Chart.HasPlaybackContent &&
                PlaySupport()?.Success == true,
            !_catalogReady ? "本地曲库暂不可用" : _notice, last)
        {
            LocalRecord = index >= 0 && snapshot!.Chart.ScoreKey is { } key ? DisplayRecord(key) : null
        };
        var shown = _window.ShowSongList(list, command => Run(() => SongCommand(list, command)));
        if (!shown.Success)
        {
            Log("PAGE REFUSED", shown.Error);
            SwitchPage(false);
            return;
        }
        if (_favoriteTab is null)
        {
            Text(_entry, "返回");
            var filter = _window.AddDiscTab("favorites-filter", "收藏", () => Run(() =>
            {
                _favoritesOnly = !_favoritesOnly;
                _chooseFirst = true;
                CancelQueuedPlay();
                Text(_favoriteTab, _favoritesOnly ? "全部" : "收藏");
                Render();
            }));
            _favoriteTab = filter.Value;
            Log("PAGE OPENED", new { _sceneGeneration, count = songs.Length, favoriteTab = filter.Success });
        }
    }

    private bool _chooseFirst = true;
    private void SongCommand(UiSongList view, UiSongCommand command)
    {
        if (!_showSongs || _window?.IsAlive != true) return;
        if (command.Kind == UiSongCommandKind.Return) { SwitchPage(false); return; }
        if (view.Songs.Count == 0) return;
        var song = view.Songs[view.SelectedIndex].Song;
        if (command.Kind == UiSongCommandKind.Select && (uint)command.Index < (uint)view.Songs.Count)
        {
            var row = view.Songs[command.Index].Song;
            _restorePending = false;
            Select(row, row.Charts.First(), persist: true);
        }
        else if (command.Kind == UiSongCommandKind.Chart && (uint)command.Index < (uint)song.Charts.Count)
            Select(song, song.Charts[command.Index], persist: true);
        else if (_selection?.IsCurrent == true && ReferenceEquals(_selection.Snapshot.Song, song) &&
            _selection.Snapshot.Chart.Id == song.Charts[view.ChartIndex].Id)
        {
            if (command.Kind == UiSongCommandKind.Play && view.CanPlay) RequestPlay(prepare: true);
            if (command.Kind == UiSongCommandKind.Favorite)
            {
                CancelQueuedPlay();
                _chooseFirst = true;
                ToggleFavorite();
            }
        }
        Render();
    }
}
