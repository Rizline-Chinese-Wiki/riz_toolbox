using System.Security.Cryptography;
using System.Text.Json;
using RizToolbox.Sdk;

namespace RizToolbox.Diagnostics;

// Compiled into the author kit's generated test song by Test-LocalCatalog.ps1.
// Only a launch that supplied this per-test tag may dispatch one LOCAL request.
internal sealed class LocalSongProbe
{
    private readonly IPluginContext _context;
    private readonly GameLifecycleSnapshot? _arrival;
    private GameLifecycleSnapshot? _verifiedReturn;
    private ILocalCatalogSelection? _selection;
    private readonly string _chartId, _song, _difficulty;
    private readonly IGameLifecycleService _lifecycle;
    private readonly IGameNavigationService _navigation;
    private readonly IDataSnapshotService _data;
    private readonly IOfficialChartSelectionService? _officialCard;
    private readonly string _tag;
    private ILocalRunResultHandle? _result;
    private readonly string _action;
    private readonly bool _allowResume;
    private readonly bool _testPauseRetry;
    private readonly bool _testQueuedRetry;
    private (IGameplayControlCommand Command, Guid Id, GameplayControlRequest Target, long Sent)? _pendingMenu;
    private readonly bool _testPractice;
    private string? _practiceRun;
    private (string? Run, string? Phase) _lastPracticeSample;
    private IOwnedUiService? _practiceUi;
    private (string? Run, string? Phase) _lastText;
    private long _practiceResumeAt;
    private int _menuStep;
    private long _menuDue, _resumeStart, _lastResumeFrame;
    private int _resumeFrames, _slowResumeFrames;
    private double _longestResumeGap, _resumeGapAt, _resumeWindowMs;
    private LocalRunResultSnapshot? _first;
    private string? _runId;
    private long _runScene;
    private bool _returning;
    private long _returned, _lastListSample;
    private int _returnSamples;
    private string? _before, _session, _last;
    private double _next, _ready, _received;
    private readonly bool _testLoop, _testDeferredResultMusic;
    private int _resumeAttempts;
    private bool _continued, _opened, _sent, _done, _resumeRequested, _running;

    // Reuse the one-song probe without resetting its fields or accumulating
    // selections, callbacks and result handles on the plugin's root scope.
    internal static void Rotate(IPluginContext context, string tag, int songs, bool cycleDifficulties = false)
    {
        if (context is not IScopedPluginContext parent || songs is < 2 or > 40)
            throw new ArgumentException("Use 2 to 40 songs on a scoped host.");
        if (cycleDifficulties && songs < 3) throw new ArgumentException("Need two visits to the multi-chart song.");
        var index = 0;
        var scope = parent.CreateScope("song-0");
        var active = new LocalSongProbe(scope, null, tag, packedFolder: true);
        context.Own(context.Events.Subscribe<FrameUpdate>(_ =>
        {
            if (active._verifiedReturn is not { } list) return;
            active._verifiedReturn = null;
            try
            {
                scope.Dispose();
                if (++index == songs) return;
                scope = parent.CreateScope($"song-{index}");
                active = new LocalSongProbe(scope, null, tag, packedFolder: index % 2 == 0,
                    // Revisit the same published song on Hard, then Easy. The short song stays on Easy.
                    denseTail: cycleDifficulties && index % 4 == 2, arrival: list, baseline: active._before);
            }
            catch (Exception error) { active.Finish("switch failed " + error.Message); }
        }));
    }

    internal LocalSongProbe(IPluginContext context, ILocalCatalogSelection? selection, string tag,
        bool packedFolder = false, bool denseTail = false, bool allowResume = true,
        GameLifecycleSnapshot? arrival = null, string? baseline = null)
    {
        if (!Environment.GetCommandLineArgs().Contains("--riztoolbox-local-fixture=" + tag))
            throw new InvalidOperationException("This plugin is only for its isolated test session.");
        _tag = tag;
        _arrival = arrival;
        _before = baseline;
        _allowResume = allowResume;
        _testPauseRetry = Environment.GetCommandLineArgs().Contains("--riztoolbox-local-pause-retry");
        _testQueuedRetry = Environment.GetCommandLineArgs().Contains("--riztoolbox-local-queued-retry");
        if (_testQueuedRetry && !_testPauseRetry)
            throw new InvalidOperationException("Queued controls require a LOCAL pause retry.");
        _testPractice = Environment.GetCommandLineArgs().Contains("--riztoolbox-practice-pause");
        _testLoop = Environment.GetCommandLineArgs().Contains("--riztoolbox-local-result-loop");
        _testDeferredResultMusic = Environment.GetCommandLineArgs().Contains("--riztoolbox-local-result-deferred");
        const string option = "--riztoolbox-local-result=";
        _action = Environment.GetCommandLineArgs().Single(arg => arg.StartsWith(option, StringComparison.Ordinal))[option.Length..];
        if (_action is not ("Observe" or "Return" or "RetryAndReturn" or "PauseBack"))
            throw new InvalidOperationException("Unexpected LOCAL test action.");
        if (_testDeferredResultMusic && (!_testLoop || _action != "Return" || selection is null))
            throw new InvalidOperationException("Deferred result music requires the generated fixture and a loop test with Return.");
        _context = context;
        _selection = selection;
        var provider = selection is null ? "sample.local-library" : context.PluginId;
        if (packedFolder && selection is not null || denseTail && !packedFolder)
            throw new InvalidOperationException("A packed difficulty needs its independent folder provider.");
        _song = packedFolder ? "tide-signal-long" : "tide-signal";
        _difficulty = denseTail ? "hard" : "easy";
        _chartId = $"riztoolbox.local/{provider}/{_song}/chart/{_difficulty}";
        _lifecycle = context.GetService<IGameLifecycleService>(GameLifecycleCapabilityIds.Lifecycle).Service!;
        _navigation = context.GetService<IGameNavigationService>(UiInputCapabilityIds.Navigation).Service!;
        _data = context.GetService<IDataSnapshotService>(DataCapabilityIds.Read).Service!;
        if (Environment.GetCommandLineArgs().Contains("--riztoolbox-test-score-card"))
            _officialCard = context.GetService<IOfficialChartSelectionService>(UiInputCapabilityIds.OfficialChartSelection).Service
                ?? throw new InvalidOperationException("Official chart selection is unavailable.");
        var supported = context.GetService<ILocalCatalogSelectionService>(
            AudioContentCapabilityIds.LocalCatalogSelection).Service!.CheckPlaySupport();
        if (!supported.Success)
        {
            context.Log.Log(LogLevel.Info, tag + " finished refused " + supported.Error?.Message);
            return;
        }
        // The isolated game runs in a hidden window. Reuse the ordinary
        // scope-bound service, without changing focus or simulating any hits.
        var lookup = context.GetService<IBackgroundPlayService>(BackgroundPlayCapability.Id);
        var background = lookup.Service?.EnableForScope();
        if (background is not { Success: true })
        {
            Finish("background unavailable " + (lookup.Error?.Message ?? background?.Error?.Message));
            return;
        }
        if (_testPractice)
        {
            var ui = context.GetService<IOwnedUiService>(UiInputCapabilityIds.Windows).Service
                ?? throw new InvalidOperationException("The SDK display service is missing.");
            var live = ui.AddHudSection("combo", PracticeSample);
            var pause = ui.AddPauseSection("combo", PracticeSample);
            var result = ui.AddResultSection("miss", r => $"Miss {r.Miss}");
            if (!live.Success || !pause.Success || !result.Success)
                throw new InvalidOperationException("The independent SDK display could not register its sections.");
            _practiceUi = ui;
        }
        context.Own(context.Events.Subscribe<FrameUpdate>(Update));
    }

    // Exercise both stock label templates with a second owner. Do not request
    // any controls here, and only record transitions, not every HUD update.
    private string? PracticeSample(GameStateSnapshot sample)
    {
        if (_done || !_running || sample.Scene != "Level" || sample.RunId is not { } id ||
            id != _runId || sample.SessionId != _session || sample.SceneGeneration != _runScene ||
            sample.ChartId != _chartId || sample.Live is not { } stats) return null;
        var phase = sample.Paused == true ? "paused" : _practiceRun == id ? "resumed" : "playing";
        if (_lastPracticeSample != (id, phase))
        {
            _lastPracticeSample = (id, phase);
            Report($"practice sample {id} {phase}");
        }
        return $"Combo {stats.Combo}";
    }

    // A formatter only supplies text. Check the completed UI pass separately,
    // including the inactive surface, without requesting Developer access.
    private void ObserveText(string id, string phase)
    {
        if (_practiceUi is null || _lastText == (id, phase)) return;
        var sections = _practiceUi.ReadTextSections();
        if (!sections.Success || sections.Value is not { Count: 3 } rows ||
            rows.Any(x => x.PluginId != _context.PluginId))
            throw new InvalidOperationException("Missing or foreign SDK text sections.");
        var target = phase switch
        {
            "playing" or "resumed" => UiTextLocation.GameplayHud,
            "paused" => UiTextLocation.PauseMenu,
            "popup" => UiTextLocation.LocalResult,
            _ => (UiTextLocation?)null
        };
        foreach (var area in new[] { UiTextLocation.GameplayHud, UiTextLocation.PauseMenu,
                     phase == "popup" ? UiTextLocation.LocalResult : UiTextLocation.Result })
        {
            var row = rows.SingleOrDefault(x => x.Location == area);
            var key = area is UiTextLocation.Result or UiTextLocation.LocalResult ? "miss" : "combo";
            var expected = area == target ? UiTextState.Attached : UiTextState.Waiting;
            var lines = area == target ? 1 : 0;
            if (row != new UiTextSectionSnapshot(_context.PluginId, key, area, expected, lines, lines, null))
                return; // The lifecycle and native UI are refreshed on different ticks.
        }
        _lastText = (id, phase);
        Report($"section status {id} {phase} {target?.ToString() ?? "cleared"}");
    }

    private void Report(string message)
    {
        if (message == _last) return;
        _last = message;
        _context.Log.Log(LogLevel.Info, _tag + " " + message);
    }

    private void Finish(string message)
    {
        _done = true;
        Report("finished " + message);
    }

    private double _cardDeadline;

    // Read both the original labels and the catalog on each visit. A successful
    // score digest alone cannot tell us whether the UI was restored after LOCAL.
    private string? ListScores(double now, out string? comparison)
    {
        comparison = null;
        if (_officialCard is null) return ScoreDigest(out _);
        var read = _officialCard.ReadSongScores(includeDisplay: true);
        if (read.Success && read.Value is { } card)
        {
            var scores = ScoreDigest(out comparison, card);
            if (scores is not null)
            {
                _cardDeadline = 0;
                return scores;
            }
        }
        if (_cardDeadline == 0) _cardDeadline = now + 12;
        if (now >= _cardDeadline)
            Finish((_returning ? "restored" : "initial") + " official score card unavailable " +
                (read.Error?.Message ?? "fresh score catalog unavailable"));
        return null;
    }

    private string? ScoreDigest(out string? comparison, OfficialSongScores? card = null)
    {
        comparison = null;
        // Refresh on both sides of the LOCAL run. Count all official charts,
        // including an account's untouched slots, in the comparison.
        var fresh = _data.Refresh();
        if (!fresh.Success || fresh.Value is not { IsStale: false, ChartCount: > 0 } header) return null;
        var charts = Copy<ChartInfo>(header.ChartCount, request => _data.GetCharts(request));
        var records = Copy<ScoreRecord>(header.BestScoreCount, request => _data.GetBestScores(request));
        if (charts is null || records is null) return null;
        var byId = records.ToDictionary(s => s.ChartId, StringComparer.Ordinal);
        var slots = charts.OrderBy(c => c.Id, StringComparer.Ordinal)
            .Select(c => new { c.Id, Best = byId.GetValueOrDefault(c.Id) }).ToArray();
        if (slots.Count(x => x.Best is not null) != byId.Count) return null;
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(slots)));
        if (card is not null) comparison = VerifyCard(card, charts, byId);
        return $"{slots.Length}/{records.Count}/{records.Count(x => x.Score > 0)}/{hash}";

        List<T>? Copy<T>(int total, Func<DataPageRequest, Result<DataPage<T>>> read)
        {
            var rows = new List<T>(total);
            do
            {
                var result = read(new(header.Token, Offset: rows.Count));
                if (!result.Success || result.Value is not { } page || page.Header.Token != header.Token ||
                    page.Header.IsStale || page.TotalCount != total || page.Offset != rows.Count ||
                    page.Items.Count > total - rows.Count || total != 0 && page.Items.Count == 0) return null;
                rows.AddRange(page.Items);
            } while (rows.Count < total);
            return rows;
        }
    }

    private static string VerifyCard(OfficialSongScores card, List<ChartInfo> charts, Dictionary<string, ScoreRecord> records)
    {
        var active = card.Charts.Single(r => r.Chart.Id == card.Selection.ChartId);
        var expected = charts.Where(c => c.SongId == active.Chart.SongId)
            .ToDictionary(c => c.Id, StringComparer.Ordinal);
        foreach (var row in card.Charts)
            if (!expected.Remove(row.Chart.Id, out var chart) || chart.SongId != row.Chart.SongId ||
                chart.MaxScore != row.Chart.MaxScore || chart.MaxHit != row.Chart.MaxHit ||
                records.GetValueOrDefault(row.Chart.Id) != row.Best)
                throw new InvalidOperationException("The score card and the fresh catalog disagree.");
        if (expected.Count != 0) throw new InvalidOperationException("Missing difficulty on original card.");

        var display = card.Display ?? throw new InvalidOperationException("Missing original card text.");
        if (string.IsNullOrWhiteSpace(display.Completion)) throw new InvalidOperationException("Empty completion label.");
        CheckLabel("score", display.Score, active.Best?.Score ?? 0, active.Chart.MaxScore);
        CheckLabel("hit", display.Hit, active.Best?.HitCount ?? 0, active.Chart.MaxHit);
        CheckLabel("bad", display.Bad, active.Best?.BadCount ?? 0, null);
        CheckLabel("miss", display.Miss, active.Best?.MissCount ?? 0, null);
        // Only aggregate counts and record presence leave this comparison.
        return JsonSerializer.Serialize(new {
            charts = card.Charts.Count, recorded = card.Charts.Count(c => c.Best is not null),
            selected = active.Best is null ? "unplayed" : active.Best.Score > 0 ? "positive" : "zero",
            labels = 4
        });
    }

    private static void CheckLabel(string role, string label, long expected, long? maximum)
    {
        var digits = System.Text.RegularExpressions.Regex.Replace(label, "<[^>]+>", "").Split('/');
        static bool Match(string text, long value) => long.TryParse(text.Trim(),
            System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)
            && n == value;
        if (digits.Length != (maximum.HasValue ? 2 : 1) || !Match(digits[0], expected) ||
            (maximum.HasValue && !Match(digits[1], maximum.Value)))
        {
            // Expose formatting only, never the player's score or rich text.
            var shape = new string(string.Join("/", digits).Take(48).Select(c =>
                char.IsDigit(c) ? '#' : "/., %".Contains(c) ? c : '?').ToArray());
            throw new InvalidOperationException($"Original {role} label differs from the current chart ({shape}).");
        }
    }

    private void Update(FrameUpdate frame)
    {
        if (!_done && _pendingMenu is { } pending)
        {
            // Read only the immutable receipt while the old controller may be unloading.
            ReadMenuReceipt(pending.Command, pending.Id, pending.Target, pending.Sent);
            return;
        }
        if (_testPauseRetry && _menuStep == 2 && _resumeWindowMs < 3600)
        {
            // Leave the original three-second countdown and its first playable
            // frames alone. Querying controller readiness here stalls the frame
            // we're measuring. This is host tick spacing, not GPU frame time.
            var tick = System.Diagnostics.Stopwatch.GetTimestamp();
            var gap = (tick - _lastResumeFrame) * 1000d / System.Diagnostics.Stopwatch.Frequency;
            _resumeWindowMs = (tick - _resumeStart) * 1000d / System.Diagnostics.Stopwatch.Frequency;
            if (gap > _longestResumeGap) { _longestResumeGap = gap; _resumeGapAt = _resumeWindowMs; }
            _resumeFrames++;
            if (gap >= 50) _slowResumeFrames++;
            _lastResumeFrame = tick;
            return;
        }
        if (_done || frame.ElapsedSeconds < _next) return;
        _next = frame.ElapsedSeconds + .25;
        try
        {
            if (_lifecycle.GetSnapshot().Value is not { ScenesAvailable: true } state) return;
            _session ??= state.SessionId;
            if (_session != state.SessionId) { Finish("session changed"); return; }
            if (_sent)
            {
                if (_returning)
                {
                    // The lifecycle snapshot may retain the last completed run
                    // after LevelList loads. Never accept another or a live run.
                    if (state.Scene != "LevelList" || state.SceneGeneration <= _runScene || !state.RunsAvailable
                        || state.RunId is not null && (state.RunId != _runId || state.Phase != RunLifecyclePhase.Finished))
                    { _returned = 0; _returnSamples = 0; return; }
                    // Unity destruction and owner retirement continue on later
                    // frames. A single slow frame is not a stable stay on the list.
                    // Restart the observation if teardown blocked the frame pump.
                    // This also lets the once-per-second host snapshot catch up.
                    var now = Environment.TickCount64;
                    if (_returnSamples == 0 || now - _lastListSample > 1000)
                    { _returned = now; _returnSamples = 0; }
                    _lastListSample = now;
                    // Leave a full second for the periodic retirement snapshot after
                    // the last slow cleanup frame. The verifier still requires it.
                    if (++_returnSamples < 17 || now - _returned < 4000) return;
                    var scores = ListScores(frame.ElapsedSeconds, out var restored);
                    if (scores is null) return;
                    if (_testPractice) ObserveText(_runId!, "list");
                    Report("returned LevelList " + state.SceneGeneration);
                    if (restored is not null) Report("restored-card " + restored);
                    if (scores == _before) _verifiedReturn = state;
                    Finish((scores == _before ? "matched" : "changed") + " after=" + scores);
                    return;
                }
                if (!_running && _result is not null && state.Scene == "Level" && state.RunId is { } id
                    && state.ChartId == _chartId && _runId != id && state.SceneGeneration > _runScene)
                {
                    _running = true;
                    _runId = id;
                    _runScene = state.SceneGeneration;
                    Report((_testPauseRetry && _first is not null && _menuStep < 4 ? "interrupted " : "running ") + id);
                }
                if (_action == "PauseBack" && _menuStep < 2 || _testPauseRetry && _first is not null && _menuStep < 5)
                {
                    if (_running && _result is not null) ExercisePauseMenu(state);
                    return;
                }
                if (_testPractice && _running && _received == 0 && _lastPracticeSample is ({ } sampled, { } phase)
                    && sampled == _runId && state.RunId == sampled && state.SceneGeneration == _runScene
                    && state.Paused == (phase == "paused"))
                    ObserveText(sampled, phase);
                CheckResult(frame.ElapsedSeconds);
                if (_action != "PauseBack" && !_done && _running && _result is not null && _received == 0) ResumeIfPaused(state);
                return;
            }
            if (_arrival is not null && !AtList(state)) { Finish("unexpected scene between songs"); return; }
            if (_selection is { IsCurrent: false }) { Finish("selection expired"); return; }
            if (state.Scene == "GameStart" && !_continued)
            {
                _continued = _navigation.Navigate("game.title.continue").Success;
                Report("title " + _continued);
                return;
            }
            if (state.Scene is "MainMenu" or "FakeMainMenu" && !_opened)
            {
                _opened = _navigation.Navigate("game.main-menu.open-official-level-list").Success;
                Report("menu " + _opened);
                return;
            }
            if (!AtList(state)) return;
            if (_selection is null)
            {
                // This variant owns no content. Resolve only the separately
                // installed folder provider's demo, never a similarly named song.
                var catalog = _context.GetService<ILocalCatalogProviderService>(AudioContentCapabilityIds.LocalCatalog).Service!;
                var song = catalog.Read().Value?.Songs.SingleOrDefault(x =>
                    x.Song == new LocalContentId("sample.local-library", _song));
                if (song is null) { Report("waiting for folder import"); return; }
                var service = _context.GetService<ILocalCatalogSelectionService>(AudioContentCapabilityIds.LocalCatalogSelection).Service!;
                if (_song == "tide-signal-long" && (song.Charts.Count != 2
                    || !song.Charts.Any(c => c.Id == "easy" && c.HasPlaybackContent
                        && c.Playback is { DifficultyIndex: 0, MaxHit: 14 })
                    || !song.Charts.Any(c => c.Id == "hard" && c.HasPlaybackContent
                        && c.Playback is { DifficultyIndex: 1, MaxHit: 112 })))
                { Finish("wrong packed difficulties"); return; }
                var chart = song.Charts.Single(c => c.Id == _difficulty);
                if (!LocalScoreRecord.IsKey(chart.ScoreKey) || song.Charts.Count(c => c.ScoreKey == chart.ScoreKey) != 1)
                { Finish("missing or shared score key"); return; }
                var selected = service.SelectRevision(song, _difficulty);
                if (!selected.Success || selected.Value is null) { Finish("selection refused " + selected.Error?.Message); return; }
                _selection = _context.Own(selected.Value);
                if (!_selection.IsCurrent || _selection.Snapshot.Song.Revision != song.Revision
                    || _selection.Snapshot.Song.Song != song.Song || _selection.Snapshot.Chart.Id != _difficulty
                    || _selection.Snapshot.Chart.ScoreKey != chart.ScoreKey)
                { Finish("wrong folder revision"); return; }
                Report("selected");
            }
            if (_ready == 0) _ready = frame.ElapsedSeconds + 3;
            if (frame.ElapsedSeconds < _ready) return;
            var digest = ListScores(frame.ElapsedSeconds, out var initial);
            if (digest is null) return;
            _before ??= digest;
            if (_before != digest) { Finish("official scores changed between songs"); return; }
            if (_lifecycle.GetSnapshot().Value is not { } current || current.SceneGeneration != state.SceneGeneration
                || current.SessionId != _session || !AtList(current) || !_selection.IsCurrent) return;
            _sent = true;
            if (initial is not null) Report("official-card " + initial);
            Report("dispatch before=" + _before);
            var response = _selection.RequestPlayWithResult();
            if (!response.Success || response.Value is null)
            {
                Finish("refused " + response.Error?.Code + " " + response.Error?.Message);
                return;
            }
            _result = _context.Own(response.Value);
            Report("accepted");
        }
        catch (Exception error) { Finish(error.GetType().Name + " " + error.Message); }
    }

    // Only the just-verified list may still refer to the previous finished run.
    private bool AtList(GameLifecycleSnapshot state) =>
        state.Scene == "LevelList" && state.RunsAvailable &&
        (_arrival is null ? state.RunId is null :
            state.SessionId == _arrival.SessionId && state.SceneGeneration == _arrival.SceneGeneration &&
            (state.RunId is null || state.RunId == _arrival.RunId && state.Phase == RunLifecyclePhase.Finished));

    // Exercise the original pause entry, resume countdown, Retry or Back through
    // the public SDK. No note input and no calls into the native adapter.
    private void ExercisePauseMenu(GameLifecycleSnapshot state)
    {
        var now = Environment.TickCount64;
        if (_menuDue == 0) { _menuDue = now + 1300; return; }
        if (now < _menuDue) return;
        if (_menuStep == 4)
        {
            if (state.Scene == "Level" && state.RunId is { } fresh && fresh != _runId
                && state.SceneGeneration > _runScene && state.ChartId == _chartId)
            {
                if (_result!.Read().Error?.Code != ErrorCode.TargetExpired)
                { Finish("interrupted attempt retained result control"); return; }
                var followed = _result.ObservePlayerRetry();
                if (!followed.Success || followed.Value is null)
                { Finish("retry observer refused " + followed.Error?.Message); return; }
                _result.Dispose();
                _result = _context.Own(followed.Value);
                _runId = fresh;
                _runScene = state.SceneGeneration;
                _menuStep++;
                Report("running " + fresh);
                return;
            }
            if (now - _menuDue > 60000) Finish("no new LOCAL run after the pause retry");
            return;
        }

        if (now - _menuDue > 12000) { Finish("pause menu readiness timeout " + _menuStep); return; }
        if (state.RunId is not { } id || id != _runId || state.Scene != "Level"
            || state.SceneGeneration != _runScene || state.ChartId != _chartId) return;
        var action = _menuStep switch
        {
            0 or 2 => GameplayControlAction.Pause,
            1 when _action == "PauseBack" => GameplayControlAction.Back,
            1 => GameplayControlAction.Resume,
            _ => GameplayControlAction.Retry
        };
        if (_context.GetService<IGameplayControlService>(GameplayCapabilityIds.Controls).Service is not { } controls)
        { Finish("pause controls unavailable"); return; }
        var lookup = System.Diagnostics.Stopwatch.GetTimestamp();
        var sample = controls.GetState();
        if (sample.Value is not { LevelOver: false } run || run.ObservedRunId != id) return;
        if (run.Operations.SingleOrDefault(x => x.Action == action)
            is not { Supported: true, StateReadiness.Success: true }) return;
        if (_testQueuedRetry)
        {
            QueueMenuRequest(controls, action, run, state, id, lookup);
            return;
        }
        var acquired = controls.Acquire(allowExperimental: true);
        if (acquired.Value is not { } lease) { Finish("menu lease refused " + acquired.Error?.Message); return; }
        using (lease)
        {
            if (lease.ControllerGeneration != run.ControllerGeneration || lease.ObservedRunId != id)
            { Finish("menu controller changed"); return; }
            var sent = System.Diagnostics.Stopwatch.GetTimestamp();
            var response = lease.Execute(new GameplayControlRequest(action, run.ControllerGeneration, id));
            var returned = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!response.Success) { Finish("menu command refused " + response.Error?.Message); return; }
            Report("menu " + JsonSerializer.Serialize(new { step = _menuStep, action = action.ToString(), run = id,
                prepareMs = (sent - lookup) * 1000d / System.Diagnostics.Stopwatch.Frequency,
                dispatchMs = (returned - sent) * 1000d / System.Diagnostics.Stopwatch.Frequency,
                maxGapMs = _longestResumeGap, gapAtMs = _resumeGapAt, windowMs = _resumeWindowMs,
                ticks = _resumeFrames, gapsOver50Ms = _slowResumeFrames }));
            AdvanceMenu(action);
        }
    }

    private void AdvanceMenu(GameplayControlAction action)
    {
        _menuDue = Environment.TickCount64 + (_menuStep == 1 ? 3600 : 1250);
        if (action == GameplayControlAction.Resume)
            _resumeStart = _lastResumeFrame = System.Diagnostics.Stopwatch.GetTimestamp();
        _menuStep++;
    }

    // This uses the same public request as PlayKeys after its focus/input checks.
    // No keyboard event is injected or inferred from these records.
    private void QueueMenuRequest(IGameplayControlService controls, GameplayControlAction action,
        GameplayControlSnapshot run, GameLifecycleSnapshot state, string id, long lookup)
    {
        if (run.LocalAttempt is not { } attempt || _first is null || attempt.SessionId != state.SessionId ||
            attempt.SceneGeneration != state.SceneGeneration || attempt.ObservedRunId != id ||
            attempt.LocalSessionId != _first.LocalSessionId || attempt.RunGeneration != _first.RunGeneration + 1 ||
            attempt.Song != _first.Song || attempt.SongRevision != _first.SongRevision || attempt.ChartId != _first.ChartId)
        { Finish("menu request has no matching LOCAL attempt"); return; }

        var sent = System.Diagnostics.Stopwatch.GetTimestamp();
        var submitted = controls.Request(action, run, allowExperimental: true);
        var accepted = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!submitted.Success || submitted.Value is not { } command)
        { Finish("menu request refused " + submitted.Error?.KnownCode); return; }
        var target = new GameplayControlRequest(action, run.ControllerGeneration, id) { RequiredLocalAttempt = attempt };
        var snapshot = command.Snapshot;
        if (snapshot.Id == Guid.Empty || snapshot.Request != target)
        { command.Cancel(); Finish("menu request identity changed"); return; }
        _pendingMenu = (command, snapshot.Id, target, sent);
        Report("menu " + JsonSerializer.Serialize(new { step = _menuStep, action = action.ToString(), run = id,
            request = snapshot.Id.ToString("N"), prepareMs = (sent - lookup) * 1000d / System.Diagnostics.Stopwatch.Frequency,
            enqueueMs = (accepted - sent) * 1000d / System.Diagnostics.Stopwatch.Frequency,
            maxGapMs = _longestResumeGap, gapAtMs = _resumeGapAt, windowMs = _resumeWindowMs,
            ticks = _resumeFrames, gapsOver50Ms = _slowResumeFrames }));
    }

    private void ReadMenuReceipt(IGameplayControlCommand command, Guid id, GameplayControlRequest target, long sent)
    {
        var elapsed = (System.Diagnostics.Stopwatch.GetTimestamp() - sent) * 1000d / System.Diagnostics.Stopwatch.Frequency;
        if (!command.Completion.IsCompleted)
        {
            if (elapsed > 60000) { command.Cancel(); Finish("menu request timed out"); }
            return;
        }
        _pendingMenu = null;
        var completed = command.Snapshot;
        if (!command.Completion.IsCompletedSuccessfully || completed.Id != id || completed.Request != target ||
            completed.State != GameplayControlCommandState.Succeeded || completed.Error is not null ||
            completed.Receipt?.Modification is not { Dispatched: true } mod || mod.Owner != _context.PluginId ||
            mod.ControllerGeneration != target.ControllerGeneration || mod.ObservedRunId != target.ObservedRunId ||
            mod.Action != target.Action || mod.Request != target)
        { Finish($"menu request did not dispatch {completed.State} {completed.Error?.KnownCode}"); return; }
        var attempt = target.RequiredLocalAttempt!;
        Report("menu-receipt " + JsonSerializer.Serialize(new { step = _menuStep, action = mod.Action.ToString(),
            run = mod.ObservedRunId, request = id.ToString("N"), controller = mod.ControllerGeneration,
            localSessionId = attempt.LocalSessionId, runGeneration = attempt.RunGeneration,
            state = completed.State.ToString(), dispatched = mod.Dispatched, observedMs = elapsed }));
        AdvanceMenu(mod.Action);
    }

    private void ResumeIfPaused(GameLifecycleSnapshot state)
    {
        // A hidden window can be unfocused even before the first Level frame.
        // Never issue two commands for one pause. The stock countdown can
        // enter a second, distinct pause if Unity hasn't observed activation.
        if (state.Scene != "Level" || state.RunId is not { } id || id != _runId
            || state.SceneGeneration != _runScene || state.ChartId != _chartId) return;
        if (state.Paused == false) _resumeRequested = false;
        if (_resumeRequested || state.Paused != true) return;
        if (_testPractice && _practiceRun == id && Environment.TickCount64 < _practiceResumeAt) return;
        if (_resumeAttempts >= 2) { Finish("paused again after two stock resumes"); return; }
        if (!_allowResume)
            throw new InvalidOperationException("LOCAL paused before the isolated late playback request.");
        var service = _context.GetService<IGameplayControlService>(GameplayCapabilityIds.Controls);
        if (service.Service is not { } controls) { Finish("controls unavailable " + service.Error?.Message); return; }
        var sample = controls.GetState();
        if (sample.Value is not { Paused: true, LevelOver: false } run || run.ObservedRunId != id) return;
        if (_testPractice && _practiceRun != id)
        {
            // The fixture never requests Pause in this mode. A loss of focus
            // or an unrelated owner's command must not count as practice.
            var pauses = run.Modifications.Where(m => m.ObservedRunId == id &&
                m.Action == GameplayControlAction.Pause && m.Dispatched).ToArray();
            if (run.LocalAttempt is not { } attempt || attempt.SessionId != state.SessionId ||
                attempt.ObservedRunId != id || attempt.SceneGeneration != state.SceneGeneration ||
                pauses.Length != 1 || pauses[0].Owner != "riz.practice-tools" ||
                pauses[0].ControllerGeneration != run.ControllerGeneration ||
                pauses[0].Request?.RequiredLocalAttempt != attempt)
            {
                Finish("missing practice-owned pause on the current LOCAL attempt");
                return;
            }
            _practiceRun = id;
            _practiceResumeAt = Environment.TickCount64 + 1250;
            Report($"practice owner {id} {state.Revision}");
            return;
        }
        var ready = run.Operations.SingleOrDefault(x => x.Action == GameplayControlAction.Resume);
        if (ready is not { Supported: true, StateReadiness.Success: true })
        {
            Report("resume waiting " + (ready?.StateReadiness?.Error?.Message ?? ready?.Error?.Message));
            return;
        }
        _resumeRequested = true;
        var acquired = controls.Acquire(allowExperimental: true);
        if (acquired.Value is not { } lease) { Finish("resume lease refused " + acquired.Error?.Message); return; }
        using (lease)
        {
            if (lease.ControllerGeneration != run.ControllerGeneration || lease.ObservedRunId != id)
            { Finish("resume controller changed"); return; }
            var response = lease.Execute(new GameplayControlRequest(GameplayControlAction.Resume, run.ControllerGeneration, id));
            if (!response.Success) { Finish("resume refused " + response.Error?.Message); return; }
            Report($"resume requested {id} {++_resumeAttempts}");
        }
    }

    private void CheckResult(double seconds)
    {
        if (_result is null) return;
        var sample = _result.Read();
        if (!sample.Success || sample.Value is not { } actual)
        {
            if (sample.Error?.Code != ErrorCode.NotReady)
                Finish("unobserved " + sample.Error?.Code + " " + sample.Error?.Message);
            return;
        }
        var expected = _selection!.Snapshot;
        if (actual.Song != expected.Song.Song || actual.SongRevision != expected.Song.Revision
            || actual.ChartId != expected.Chart.Id || string.IsNullOrEmpty(actual.LocalSessionId) || actual.RunGeneration <= 0)
        { Finish("unexpected result identity"); return; }
        if (_received == 0)
        {
            if (!_running || _first is not null && (actual.RunGeneration <= _first.RunGeneration
                || actual.LocalSessionId != _first.LocalSessionId))
            { Finish("result without a fresh LOCAL start"); return; }
            _received = seconds;
            var r = actual.Result;
            Report("captured " + JsonSerializer.Serialize(new {
                localSessionId = actual.LocalSessionId, actual.Song, actual.SongRevision, actual.ChartId, actual.RunGeneration,
                r.Score, r.RawCompletion, r.Perfect, r.MaxPerfect, r.Bad, r.Miss, r.Crashed, r.Skipped,
                endReason = r.EndReason.ToString()
            }));
            // Never call RequestReturn here. The stock Back button is the
            // only command under test, and the captured result stays readable.
            if (_action == "PauseBack")
            {
                if (!r.Skipped || r.Crashed || r.EndReason != RunEndReason.Skipped)
                { Finish("expected the original skipped result after Back"); return; }
                _returning = true;
            }
            return;
        }
        if (_testPractice) ObserveText(_runId!, "popup");
        // The dense fixture can reach LevelOver while the song is still playing.
        // Only its automated Return waits for the song tail and the result loop.
        var waitForTail = _testDeferredResultMusic
            || (_testLoop && _difficulty == "hard" && actual.Result.EndReason == RunEndReason.Failed);
        if (seconds - _received < (waitForTail ? 30 : _testLoop ? 9 : 2)) return;
        var after = ScoreDigest(out _);
        if (after is null) return;
        if (after != _before) { Finish("changed after=" + after); return; }
        if (_action == "Observe") { Finish("matched after=" + after); return; }
        if (_action == "RetryAndReturn" && _first is null)
        {
            var request = _result.RequestRetry();
            if (!request.Success && request.Error is { KnownCode: ErrorCode.NotReady, Retryable: true }
                && seconds - _received < 30) return;
            if (!request.Success || request.Value is null)
            { Finish("retry refused " + request.Error?.Code + " " + request.Error?.Message); return; }
            _first = actual;
            _result.Dispose();
            _result = _context.Own(request.Value);
            _running = _resumeRequested = false;
            _resumeAttempts = 0;
            _received = 0;
            Report($"retry {actual.LocalSessionId}/{actual.RunGeneration}");
            return;
        }
        var response = _result.RequestReturn();
        if (!response.Success && response.Error is { KnownCode: ErrorCode.NotReady, Retryable: true }
            && seconds - _received < (waitForTail ? 45 : 30)) return;
        if (!response.Success)
        { Finish("return refused " + response.Error?.Code + " " + response.Error?.Message); return; }
        _returning = true;
        Report($"return {actual.LocalSessionId}/{actual.RunGeneration}");
    }
}
