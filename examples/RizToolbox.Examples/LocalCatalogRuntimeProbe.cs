using System.Text.Json;
using RizToolbox.Sdk;

namespace RizToolbox.Examples;

/// <summary>An opt-in consumer of the independent LOCAL catalog. It never supplies a Workshop ID or calls stock SetInfo.</summary>
internal sealed partial class LocalCatalogRuntimeProbe : IDisposable
{
    private const int ProofPageSize = 6, BrowserPageSize = 7, SongRowPitch = 48;
    private const int MaximumVisibleSongs = 128, MaximumFavorites = 128;
    private const string PreferencesName = "local-catalog-selection";
    private readonly IPluginContext _context;
    private readonly bool _observeResults;
    private readonly int _pageSize;
    private readonly List<IUiControlHandle> _rows = new();
    private readonly HashSet<LocalContentId> _favorites = new();
    private IUiWindowHandle? _window;
    private IUiControlHandle? _status, _pageLabel, _details, _chart, _favorite, _filter, _play, _noticeLabel;
    private ILocalCatalogSelection? _selection;
    private ILocalCatalogSelection? _queuedPlay;
    private bool _waitForFrame;
    private PendingResult? _pendingResult;
    private LocalSongSnapshot[] _songs = Array.Empty<LocalSongSnapshot>();
    private IReadOnlyDictionary<LocalContentId, string> _titlePrefixes = new Dictionary<LocalContentId, string>();
    private Preferences _preferences = new();
    private string _catalogStatus = "Waiting for the LOCAL catalog capability.";
    private string _notice = "Select a song and chart.";
    private string? _storageFailure;
    private string? _mountNotice;
    private string? _windowMount;
    private LocalSongSnapshot? _restoreSong;
    private double _nextPoll;
    private double _nextCardCheck;
    private int _returnCardChecks;
    private long _sceneGeneration, _lastCatalogRevision = -1;
    private int _page, _lastPublishedCount = -1;
    private bool _preferencesAttempted, _preferencesLoaded, _restorePending = true, _favoritesOnly, _disposed;

    internal static void Start(IPluginContext context)
    {
        var config = context.Configuration.Load("local-catalog-proof", () => new ProbeSettings());
        if (!config.Success) { context.Log.Log(LogLevel.Warning, "LocalCatalogProbe configuration refused: " + config.Error); return; }
        if (config.Value?.Enabled != true) return;
        if (config.Value.PublishValidationFixture) LocalCatalogValidationProvider.Start(context);
        StartBrowser(context, observeResults: false);
    }

    internal static void StartBrowser(IPluginContext context, bool observeResults)
    {
        var probe = context.Own(new LocalCatalogRuntimeProbe(context, observeResults));
        if (observeResults) probe.StartScores();
        context.Events.Subscribe<GameSceneChanged>(probe.SceneChanged);
        context.Events.Subscribe<FrameUpdate>(probe.Tick);
    }

    private LocalCatalogRuntimeProbe(IPluginContext context, bool observeResults)
    {
        _context = context;
        _observeResults = observeResults;
        if (observeResults) _notice = "";
        _pageSize = observeResults ? BrowserPageSize : ProofPageSize;
    }

    private void Tick(FrameUpdate frame)
    {
        if (_disposed) return;
        if (_queuedPlay is { } queued)
        {
            // The button and FrameUpdate may be dispatched in the same Unity
            // frame. Let a complete frame pass before the synchronous SDK call.
            if (_waitForFrame) { _waitForFrame = false; return; }
            _queuedPlay = null;
            Run(() =>
            {
                if (!ReferenceEquals(queued, _selection) || !queued.IsCurrent || _window?.IsAlive != true)
                    SetNotice("Play cancelled. Select a current chart in the song list.", "曲目已变化，请重新选择");
                else RequestPlay(prepare: false);
                if (_window?.IsAlive == true) Render();
            });
            return;
        }
        var returningCard = frame.ElapsedSeconds < _nextPoll;
        if (returningCard)
        {
            // LevelList is reported before LevelList.LoadOver. For this return
            // only, retry the stock mount for at most one normal poll interval.
            // Do not repeat score reads, save operations or launch requests.
            if (!_returnToSongs || _returnCardChecks == 0 || frame.ElapsedSeconds < _nextCardCheck) return;
            --_returnCardChecks;
            _nextCardCheck = frame.ElapsedSeconds + 0.05;
        }
        else _nextPoll = frame.ElapsedSeconds + 1;
        try
        {
            if (!returningCard)
            {
                // A pause retry no longer visits LevelList. Follow the player's
                // attempt even while this browser has no mounted window.
                FollowPlayerRetry();
                EnsurePreferences();
            }
            EnsureWindow(returningCard);
            if (_window?.IsAlive != true) return;
            RefreshCatalog();
            Render();
        }
        catch (Exception error) { SetNotice("Catalog observation failed: " + Limit(error.Message, 180)); Log("OBSERVATION FAILED", error.Message); }
    }

    private void EnsureWindow(bool returningCard = false)
    {
        if (!_observeResults && _window?.IsAlive == true) return;
        if (!_observeResults) CloseWindow();
        var ui = _context.GetService<IOwnedUiService>(UiInputCapabilityIds.Windows).Service;
        if (ui is null) { CloseWindow(); LeaveCatalog(); return; }
        var mounts = ui.GetMounts();
        var scene = mounts.FirstOrDefault(x => x.Id == UiMountIds.Overlay)?.Scene;
        if (_observeResults)
        {
            if (!returningCard && CatalogMount(scene) is not null)
            {
                PollResult();
                MenuScores();
            }
            EnsureSongPage(ui, mounts, scene);
            return;
        }
        var mountId = CatalogMount(scene);
        if (mountId is null) { LeaveCatalog(); return; }
        var mount = mounts.FirstOrDefault(x => x.Id == mountId && x.Scene == scene);
        if (mount?.Available != true)
        {
            var notice = mount?.Reason ?? $"Catalog mount unavailable in {scene}.";
            if (_mountNotice != notice) { _mountNotice = notice; Log("MOUNT UNAVAILABLE", new { scene, mountId, notice }); }
            return;
        }
        _mountNotice = null;
        var created = ui.CreateWindow(new("local-catalog", mountId, "LOCAL catalog",
            new(new(75, 165, 680, 800)), Theme: new(FontSize: 18)));
        if (!created.Success || created.Value is null) { Log("WINDOW REFUSED", created.Error); return; }
        _window = created.Value;
        _windowMount = mountId;
        try { AddControls(); }
        catch { CloseWindow(); throw; }
        Log("WINDOW CREATED", new { _sceneGeneration, scene, mount = mountId });
    }

    private static string? CatalogMount(string? scene) => scene switch
    {
        "MainMenu" or "FakeMainMenu" => UiMountIds.MainMenu,
        "LevelList" => UiMountIds.Overlay,
        _ => null
    };

    private void AddControls()
    {
        _status = Need(_window!.AddLabel(new("catalog-status", "", new(15, 40, 650, 65))));
        for (var i = 0; i < _pageSize; i++)
        {
            var row = i;
            _rows.Add(Need(_window.AddButton(new("song-" + i, "", new(15, 115 + i * SongRowPitch, 650, 42)), () => Run(() => SelectRow(row)))));
        }
        var rowSpace = (ProofPageSize - _pageSize) * SongRowPitch;
        Button("previous", "Previous", new(15, 415 - rowSpace, 135, 42), () => { _page = Math.Max(0, _page - 1); Render(); });
        Button("next", "Next", new(160, 415 - rowSpace, 135, 42), () => { _page = Math.Min(PageCount() - 1, _page + 1); Render(); });
        Button("refresh", "Refresh", new(305, 415 - rowSpace, 135, 42), () => { EnsurePreferences(true); RefreshCatalog(); Render(); });
        _filter = Button("favorites-filter", "All songs", new(450, 415 - rowSpace, 215, 42), () => { _favoritesOnly = !_favoritesOnly; _page = 0; Render(); });
        _pageLabel = Need(_window.AddLabel(new("page", "", new(15, 465 - rowSpace, 650, 30))));
        _details = Need(_window.AddLabel(new("selection", "", new(15, 505 - rowSpace, 650, 105))));
        _chart = Need(_window.AddLabel(new("chart", "", new(15, 620 - rowSpace, 390, 38))));
        Button("previous-chart", "< Chart", new(420, 615 - rowSpace, 115, 42), () => SelectChart(-1));
        Button("next-chart", "Chart >", new(550, 615 - rowSpace, 115, 42), () => SelectChart(1));
        _favorite = Button("favorite", "Favorite", new(15, 675 - rowSpace, 210, 44), ToggleFavorite);
        _play = Button("play", "Select a chart", new(235, 675 - rowSpace, 210, 44), () => RequestPlay(prepare: false));
        Button("clear-selection", "Clear selection", new(455, 675 - rowSpace, 210, 44), ClearSelection);
        _noticeLabel = Need(_window.AddLabel(new("notice", "", new(15, 730 - rowSpace, 650, 60))));
    }

    private IUiControlHandle Button(string id, string text, UiRect rect, Action clicked)
        => Need(_window!.AddButton(new(id, text, rect), () => Run(clicked)));

    private void Run(Action action)
    {
        if (_disposed) return;
        try { action(); }
        catch (Exception error) { SetNotice("Action failed: " + Limit(error.Message, 180)); Log("ACTION FAILED", error.Message); }
    }

    private void RefreshCatalog(bool restore = true)
    {
        _catalogReady = false;
        var lookup = _context.GetService<ILocalCatalogProviderService>(AudioContentCapabilityIds.LocalCatalog);
        if (!lookup.Available || lookup.Service is null)
        {
            _songs = Array.Empty<LocalSongSnapshot>(); _catalogStatus = "Catalog unavailable: " + Limit(lookup.Error?.Message, 160);
            ReleaseSelection("catalog-unavailable"); return;
        }
        var read = lookup.Service.Read();
        if (!read.Success || read.Value is null)
        {
            _songs = Array.Empty<LocalSongSnapshot>(); _catalogStatus = Describe(read.Error);
            ReleaseSelection("catalog-read-refused"); return;
        }
        var catalog = read.Value;
        _catalogReady = true;
        _songs = catalog.Songs.Take(MaximumVisibleSongs).ToArray();
        _catalogStatus = $"LOCAL revision {catalog.Revision}: {catalog.Songs.Count} published song(s)" +
            (catalog.Songs.Count > MaximumVisibleSongs ? $"; showing first {MaximumVisibleSongs}" : "");
        if (_lastCatalogRevision != catalog.Revision || _lastPublishedCount != catalog.Songs.Count)
        {
            _titlePrefixes = catalog.TitlePrefixes();
            if (_observeResults)
                Log("CATALOG", new { catalog.Revision, count = catalog.Songs.Count, indexed = _songs.Length });
            else
                Log("CATALOG", new { catalog.Revision, count = catalog.Songs.Count, displayed = _songs.Length });
            _lastCatalogRevision = catalog.Revision; _lastPublishedCount = catalog.Songs.Count;
        }
        if (_selection is not null && (!_selection.IsCurrent || !_songs.Any(x => x.Song == _selection.Snapshot.Song.Song && x.Revision == _selection.Snapshot.Song.Revision)))
        { ReleaseSelection("song-withdrawn-or-revised"); SetNotice("Selected content was withdrawn or revised; select a current row.", "曲目已更新，请重新选择"); }
        if (!restore || (_observeResults && !_showSongs)) return;
        if (_observeResults && _selection is null) _chooseFirst = true;
        // A result-menu retry keeps the original song and chart. Restore that
        // exact revision even when the optional storage service is absent.
        if (_observeResults && _restorePlayedChart && _playedChart is { } played)
        {
            _restorePlayedChart = false;
            _playedChart = null;
            _restorePending = false;
            _restoreSong = null;
            if (Visible().Any(song => ReferenceEquals(song, played.Song)))
            {
                Select(played.Song, played.Chart, persist: false);
                return;
            }
        }
        if (_restorePending && _preferencesLoaded && _preferences.LastSong is { } id)
        {
            var saved = _songs.SingleOrDefault(x => x.Song == id);
            if (saved is not null && _context.GetCapability(AudioContentCapabilityIds.LocalCatalogSelection).Available)
            {
                _restorePending = false;
                var expected = _restoreSong; _restoreSong = null;
                if (expected is not null && !ReferenceEquals(expected, saved))
                { SetNotice("Saved song was replaced. Select its current revision.", "上次游玩的曲目已更新，请重新选择"); return; }
                var chart = saved.Charts.FirstOrDefault(x => x.Id == _preferences.LastChart) ?? saved.Charts.First();
                var index = Array.IndexOf(Visible(), saved);
                if (index >= 0) _page = index / _pageSize;
                Select(saved, chart, persist: false);
            }
        }
    }

    // Group once per catalog revision, across all pages and before favorites
    // filtering. Even the shortest title shown on a play request must identify
    // the selected copy. Keep the suffix added by the song packer.
    private string SongTitle(LocalSongSnapshot song, int length)
        => _titlePrefixes.TryGetValue(song.Song, out var prefix)
            ? prefix + Limit(song.Title, length - prefix.Length)
            : Limit(song.Title, length);

    private LocalSongSnapshot[] Visible() => _favoritesOnly ? _songs.Where(x => _favorites.Contains(x.Song)).ToArray() : _songs;
    private int PageCount() => Math.Max(1, (Visible().Length + _pageSize - 1) / _pageSize);
    private void SelectRow(int row)
    {
        var visible = Visible(); var index = _page * _pageSize + row;
        if ((uint)index >= (uint)visible.Length) { SetNotice("No published song in this row.", "曲目已更新，请重新选择"); return; }
        _restorePending = false;
        Select(visible[index], visible[index].Charts.First(), persist: true);
    }

    private void SelectChart(int delta)
    {
        if (_selection is null || !_selection.IsCurrent) { SetNotice("Select a current song first.", "请先选择曲目"); return; }
        var current = _selection.Snapshot; var charts = current.Song.Charts;
        var index = 0; while (index < charts.Count && charts[index].Id != current.Chart.Id) index++;
        var next = (index + delta + charts.Count) % charts.Count;
        Select(current.Song, charts[next], persist: true);
    }

    private Result<ILocalCatalogSelection> SelectRevision(LocalSongSnapshot song, LocalSongChartSnapshot chart)
    {
        var lookup = _context.GetService<ILocalCatalogSelectionService>(AudioContentCapabilityIds.LocalCatalogSelection);
        return lookup.Available && lookup.Service is not null
            ? lookup.Service.SelectRevision(song, chart.Id)
            : Result<ILocalCatalogSelection>.Fail(lookup.Error ?? new(ErrorCode.CapabilityUnavailable, "LOCAL selection unavailable."));
    }

    private void Select(LocalSongSnapshot song, LocalSongChartSnapshot chart, bool persist)
    {
        var result = SelectRevision(song, chart);
        if (!result.Success || result.Value is null) { SetNotice(Describe(result.Error), "选择失败，请刷新曲库"); Log("SELECT REFUSED", result.Error); return; }
        UseSelection(result.Value, persist);
    }

    private void UseSelection(ILocalCatalogSelection selection, bool persist)
    {
        _queuedPlay = null;
        _chooseFirst = false;
        var previous = _selection; _selection = selection;
        try { previous?.Dispose(); } catch (Exception error) { Log("PREVIOUS SELECTION RELEASE FAILED", error.Message); }
        var selected = _selection.Snapshot;
        Log("SELECTED", new { selected.Song.Song, selected.Song.Revision, chart = selected.Chart.Id, selected.Generation, _selection.IsCurrent });
        SetNotice("Selected " + Limit(selected.Chart.Name, 60) + ".", "");
        if (persist && _preferencesLoaded) SavePreferences(_preferences with { LastSong = selected.Song.Song, LastChart = selected.Chart.Id });
        Render();
    }

    private Result? PlaySupport() => _context.GetService<ILocalCatalogSelectionService>(
        AudioContentCapabilityIds.LocalCatalogSelection).Service?.CheckPlaySupport();

    private bool HasCurrentPlayMount()
    {
        var requiredMount = _observeResults ? UiMountIds.SongSelect : UiMountIds.Overlay;
        if (_windowMount != requiredMount || _window?.IsAlive != true || (_observeResults && !_showSongs)) return false;
        var ui = _context.GetService<IOwnedUiService>(UiInputCapabilityIds.Windows).Service;
        return ui?.GetMounts().Any(x => x.Id == requiredMount && x.Available && x.Scene == "LevelList" &&
            (!_observeResults || x.Generation == _songMountGeneration)) == true;
    }

    private void RequestPlay(bool prepare)
    {
        if (_queuedPlay is not null) return;
        var selection = _selection;
        if (selection is null || !selection.IsCurrent) { SetNotice("Select a current song first.", "请先选择曲目"); return; }
        var snapshot = selection.Snapshot;
        if (!snapshot.Chart.HasPlaybackContent)
        {
            SetNotice(snapshot.Chart.Playback is null ? "This chart has no playback metadata." : "Check the chart's notes and line points for playback.", "谱面信息不完整，暂时无法游玩");
            return;
        }
        var support = PlaySupport();
        if (support?.Success != true)
        {
            SetNotice(support?.Error?.Message ?? "LOCAL selection unavailable.", "当前环境仅支持浏览");
            return;
        }
        if (!HasCurrentPlayMount())
        { SetNotice("Open the song list to request play.", "选曲页正在切换，请稍后再试"); return; }
        if (prepare)
        {
            _queuedPlay = selection;
            _waitForFrame = true;
            if (_observeResults && _preferencesLoaded && (_preferences.LastSong != snapshot.Song.Song ||
                _preferences.LastChart != snapshot.Chart.Id))
                SavePreferences(_preferences with { LastSong = snapshot.Song.Song, LastChart = snapshot.Chart.Id });
            SetNotice($"Preparing {SongTitle(snapshot.Song, 30)} / {Limit(snapshot.Chart.Name, 18)}. First launch may take a while.", $"正在加载 {SongTitle(snapshot.Song, 30)} / {Limit(snapshot.Chart.Name, 18)}");
            return;
        }
        if (_observeResults)
        {
            RequestObservedPlay(selection, snapshot);
            return;
        }

        var result = selection.RequestPlay();
        Log("PLAY RECEIPT", new { snapshot.Song.Song, snapshot.Generation, result.Success, result.Error });
        SetNotice(result.Success ? "Play request accepted." : Describe(result.Error));
    }

    private void RequestObservedPlay(ILocalCatalogSelection selection, LocalSongSelectionSnapshot snapshot)
    {
        var request = selection.RequestPlayWithResult();
        Log("PLAY RECEIPT", new { snapshot.Song.Song, snapshot.Generation, request.Success, request.Error });
        if (!request.Success || request.Value is null)
        {
            SetNotice(Describe(request.Error), "暂时无法开局，请稍后重试");
            return;
        }
        if (_disposed)
        {
            ReleaseResult(request.Value);
            return;
        }

        var previous = _pendingResult;
        _pendingResult = new(request.Value, snapshot.Song.Song, snapshot.Song.Revision, snapshot.Chart.Id, snapshot.Chart.ScoreKey);
        _playedChart = snapshot;
        _returnToSongs = true;
        ReleaseResult(previous?.Handle);
        SetNotice("Play request accepted.", "开局中…");
    }

    private void FollowPlayerRetry()
    {
        if (_pendingResult is not { } pending) return;
        var next = pending.Handle.ObservePlayerRetry();
        if (!next.Success || next.Value is null) return;
        // A result-menu retry can happen without returning to the catalog. Preserve
        // the finished attempt before releasing it. A pause retry has no result.
        try { ObserveScore(pending, pending.Handle.Read().Value); }
        catch (Exception error) { Log("RETRY SCORE UNAVAILABLE", error.Message); }
        _pendingResult = pending with { Handle = next.Value };
        ReleaseResult(pending.Handle);
    }

    private void PollResult()
    {
        if (_pendingResult is not { } pending) return;

        Result<LocalRunResultSnapshot> read;
        try { read = pending.Handle.Read(); }
        catch (Exception error) { read = Result<LocalRunResultSnapshot>.Fail(new(ErrorCode.ObservationUnavailable, error.Message)); }
        if (!read.Success && read.Error is { KnownCode: ErrorCode.NotReady, Retryable: true }) return;

        if (read.Success && read.Value is { } snapshot && snapshot.Result is { } result &&
            snapshot.Song == pending.Song && snapshot.SongRevision == pending.SongRevision && snapshot.ChartId == pending.ChartId)
        {
            _lastResult = snapshot;
            _notice = "";
            ObserveScore(pending, snapshot);
            Log("RESULT", new { pending.Song, pending.SongRevision, pending.ChartId, result });
        }
        else
        {
            Log("RESULT UNAVAILABLE", read.Error ?? new(ErrorCode.ObservationUnavailable,
                "The captured result did not match this LOCAL request."));
            SetNotice("Capture unavailable.", "本局未记录成绩");
        }

        _pendingResult = null;
        ReleaseResult(pending.Handle);
    }

    private void ReleaseResult(ILocalRunResultHandle? handle)
    {
        if (handle is null) return;
        try { handle.Dispose(); }
        catch (Exception error) { Log("RESULT RELEASE FAILED", error.Message); }
    }

    private void ToggleFavorite()
    {
        if (_selection is null || !_selection.IsCurrent) { SetNotice("Select a current song first.", "请先选择曲目"); return; }
        if (!_preferencesLoaded) { SetNotice("Preferences unavailable: " + Limit(_storageFailure, 150), "暂时无法保存收藏"); return; }
        var id = _selection.Snapshot.Song.Song; var items = _favorites.ToHashSet();
        if (!items.Remove(id))
        {
            if (items.Count >= MaximumFavorites) { SetNotice($"Favorite limit {MaximumFavorites} reached.", $"最多收藏 {MaximumFavorites} 首"); return; }
            items.Add(id);
        }
        SavePreferences(_preferences with { Favorites = items.OrderBy(x => x.Namespace, StringComparer.Ordinal).ThenBy(x => x.Id, StringComparer.Ordinal).ToArray() });
        Render();
    }

    private void ClearSelection()
    {
        _restorePending = false; ReleaseSelection("clear"); SetNotice("Selection released.", "从右侧选择一首曲目");
        if (_preferencesLoaded) SavePreferences(_preferences with { LastSong = null, LastChart = null });
        Render();
    }

    private void EnsurePreferences(bool retry = false)
    {
        if (_preferencesLoaded || (_preferencesAttempted && !retry)) return;
        var storage = _context.GetService<IPluginStorageService>(StorageCapabilityIds.Storage);
        if (!storage.Available || storage.Service is null) { _storageFailure = storage.Error?.Message; return; }
        _preferencesAttempted = true;
        var loaded = storage.Service.LoadConfiguration(PreferencesName, 1, () => new Preferences(), validate: ValidatePreferences);
        if (!loaded.Success || loaded.Value is null) { _storageFailure = Describe(loaded.Error); Log("PREFERENCES REFUSED", loaded.Error); return; }
        _preferences = loaded.Value.Value; _preferencesLoaded = true; _storageFailure = null;
        _favorites.Clear(); foreach (var id in _preferences.Favorites) _favorites.Add(id);
        Log("PREFERENCES LOADED", new { _preferences.LastSong, _preferences.LastChart, favorites = _favorites.Count });
    }

    private void SavePreferences(Preferences value)
    {
        var storage = _context.GetService<IPluginStorageService>(StorageCapabilityIds.Storage);
        if (!storage.Available || storage.Service is null) { SetNotice("Preferences unavailable: " + Limit(storage.Error?.Message, 160), "暂时无法保存选择"); return; }
        var saved = storage.Service.SaveConfiguration(PreferencesName, 1, value, ValidatePreferences);
        if (!saved.Success) { SetNotice(Describe(saved.Error), "未能保存选择"); Log("PREFERENCES SAVE REFUSED", saved.Error); return; }
        _preferences = value; _favorites.Clear(); foreach (var id in value.Favorites) _favorites.Add(id);
        Log("PREFERENCES SAVED", new { value.LastSong, value.LastChart, favorites = _favorites.Count });
    }

    private static string? ValidatePreferences(Preferences value)
    {
        if (value is null || value.Favorites is null || value.Favorites.Length > MaximumFavorites ||
            value.Favorites.Any(x => !ValidId(x)) || value.Favorites.Distinct().Count() != value.Favorites.Length ||
            (value.LastSong is not null && !ValidId(value.LastSong)) ||
            (value.LastChart is not null && !ValidPart(value.LastChart)) || (value.LastSong is null && value.LastChart is not null))
            return "LOCAL preferences require bounded unique stable content IDs; the original configuration is preserved.";
        return null;
    }
    private static bool ValidId(LocalContentId? id) => id is not null && ValidPart(id.Namespace) && ValidPart(id.Id);
    private static bool ValidPart(string? value) => value is { Length: > 0 and <= 128 } && value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '_' or '-');

    private void Render()
    {
        if (_window?.IsAlive != true) return;
        if (_observeResults) { RenderSongPage(); return; }
        Text(_status, _catalogStatus);
        var visible = Visible(); _page = Math.Clamp(_page, 0, Math.Max(0, (visible.Length - 1) / _pageSize));
        var selected = _selection?.Snapshot;
        for (var i = 0; i < _rows.Count; i++)
        {
            var index = _page * _pageSize + i;
            Text(_rows[i], index >= visible.Length ? "-" :
                (selected?.Song.Song == visible[index].Song ? "> " : "") + (_favorites.Contains(visible[index].Song) ? "[*] " : "") +
                SongTitle(visible[index], 44) + " / " + Limit(visible[index].Artist, 24));
        }
        Text(_filter, _favoritesOnly ? "Favorites only" : "All songs");
        Text(_pageLabel, visible.Length == 0 ? (_favoritesOnly ? "No published favorites." : "No complete LOCAL songs are registered.") : $"Page {_page + 1}/{PageCount()} | {visible.Length} song(s)");
        Text(_details, selected is null ? "No selection. LOCAL IDs are independent of Steam Workshop IDs." :
            $"{SongTitle(selected.Song, 40)} / {Limit(selected.Song.Artist, 20)}\n" +
            $"{Limit(selected.Song.Song.Namespace, 24)}:{Limit(selected.Song.Song.Id, 28)} | revision {selected.Song.Revision}\n" +
            $"Audio {selected.Song.Audio.Format} v{selected.Song.Audio.FormatVersion}; cover {selected.Song.Cover.Format} v{selected.Song.Cover.FormatVersion}");
        Text(_chart, selected is null ? "Chart: none" : "Chart: " + Limit(selected.Chart.Name, 36));
        Text(_favorite, selected is not null && _favorites.Contains(selected.Song.Song) ? "Remove favorite" : "Add favorite");
        var playLabel = _queuedPlay is not null ? "Preparing..." : selected is null ? "Select a chart" : !selected.Chart.HasPlaybackContent || PlaySupport()?.Success != true ? "Browse only"
            : _windowMount == UiMountIds.Overlay ? "Request play" : "Play in song list";
        Text(_play, playLabel);
        Text(_noticeLabel, _notice);
    }

    private void SetNotice(string diagnostic, string? player = null)
    {
        if (_observeResults && player is null) Log("NOTICE", diagnostic);
        _notice = _observeResults ? player ?? "操作未完成，请重试" : Limit(diagnostic, 160);
        Text(_noticeLabel, _notice);
    }
    private static void Text(IUiControlHandle? control, string value) { if (control is not null) control.SetText(value); }
    private void ReleaseSelection(string reason)
    {
        CancelQueuedPlay();
        var selection = _selection; _selection = null;
        if (selection is null) return;
        try { var generation = selection.Snapshot.Generation; selection.Dispose(); Log("SELECTION RELEASED", new { reason, generation }); }
        catch (Exception error) { Log("SELECTION RELEASE FAILED", new { reason, error = error.Message }); }
    }
    private void SceneChanged(GameSceneChanged change)
    {
        _sceneGeneration = change.SceneGeneration;
        // The native mount may have already restored LOCAL before this sampled
        // event. Closing that same page would expose the underlying stock card.
        if (_observeResults && !_returnToSongs && change.PreviousScene == "Level" && change.Scene == "LevelList")
        {
            try { if (_entry?.GetText().Success == true && HasCurrentPlayMount()) return; }
            catch (Exception error) { Log("RETURN MOUNT CHECK FAILED", error.Message); }
        }
        CloseWindow();
        _nextPoll = 0;
        _returnCardChecks = _returnToSongs && change.Scene == "LevelList" ? 20 : 0;
        _nextCardCheck = 0;
        if (_observeResults)
        {
            LeaveCatalog();
            _showSongs = false;
            _notice = "";
            if (change.Scene is "MainMenu" or "FakeMainMenu")
            {
                _returnToSongs = _restorePlayedChart = false;
                _playedChart = null;
            }
        }
        else if (CatalogMount(change.Scene) is null) LeaveCatalog();
    }
    private void LeaveCatalog()
    {
        _chooseFirst = true;
        if (_selection is null) return;
        var snapshot = _selection.Snapshot;
        _restoreSong = snapshot.Song;
        _restorePending = _selection.IsCurrent && _preferences.LastSong == snapshot.Song.Song;
        ReleaseSelection("left-catalog");
    }
    private void CloseWindow()
    {
        CancelQueuedPlay();
        var previous = _window;
        _window = null; _windowMount = null; _rows.Clear();
        _entry = _favoriteTab = null;
        _chooseFirst = true;
        _status = _pageLabel = _details = _chart = _favorite = _filter = _play = _noticeLabel = null;
        try { previous?.Dispose(); } catch (Exception error) { Log("WINDOW RELEASE FAILED", error.Message); }
    }
    private void CancelQueuedPlay()
    {
        if (_queuedPlay is null) return;
        _queuedPlay = null;
        _notice = _observeResults ? "已取消开局" : "Play cancelled. Select a current chart in the song list.";
    }
    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        var pending = _pendingResult;
        _pendingResult = null;
        ReleaseResult(pending?.Handle);
        ReleaseSelection("scope-ended");
        CloseWindow();
    }
    private void Log(string label, object? value)
    {
        try { _context.Log.Log(LogLevel.Info, "LocalCatalogProbe " + label + " " + Limit(JsonSerializer.Serialize(value), 1800)); } catch { }
    }
    private static string Describe(OperationError? error) => error is null ? "Operation unavailable." : error.KnownCode + ": " + Limit(error.Message, 190);
    private static string Limit(string? value, int length)
    {
        if (value is null) return "";
        if (value.Length <= length) return value;
        if (length > 0 && char.IsHighSurrogate(value[length - 1])) --length;
        return value[..length] + "...";
    }
    private static T Need<T>(Result<T> result) => result.Success && result.Value is not null ? result.Value : throw new InvalidOperationException(Describe(result.Error));
    private sealed record PendingResult(ILocalRunResultHandle Handle, LocalContentId Song, long SongRevision, string ChartId, string? ScoreKey);
    private sealed record ProbeSettings(bool Enabled = false, bool PublishValidationFixture = false);
    private sealed record Preferences
    {
        public LocalContentId? LastSong { get; init; }
        public string? LastChart { get; init; }
        public LocalContentId[] Favorites { get; init; } = Array.Empty<LocalContentId>();
    }
}
