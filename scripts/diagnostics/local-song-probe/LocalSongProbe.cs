using System.Security.Cryptography;
using System.Text.Json;
using RizToolbox.Sdk;

namespace RizToolbox.Diagnostics;

// Compiled into the author kit's generated test song by Test-LocalCatalog.ps1.
// Only a launch that supplied this per-test tag may dispatch one LOCAL request.
internal sealed class LocalSongProbe
{
    private readonly IPluginContext _context;
    private readonly ILocalCatalogSelection _selection;
    private readonly IGameLifecycleService _lifecycle;
    private readonly IGameNavigationService _navigation;
    private readonly IScoreService _scores;
    private readonly string _tag;
    private ILocalRunResultHandle? _result;
    private string? _before, _session, _last;
    private double _next, _ready, _received;
    private bool _continued, _opened, _sent, _done;

    internal LocalSongProbe(IPluginContext context, ILocalCatalogSelection selection, string tag)
    {
        if (!Environment.GetCommandLineArgs().Contains("--riztoolbox-local-fixture=" + tag))
            throw new InvalidOperationException("This plugin is only for its isolated test session.");
        _tag = tag;
        _context = context;
        _selection = selection;
        _lifecycle = context.GetService<IGameLifecycleService>(GameLifecycleCapabilityIds.Lifecycle).Service!;
        _navigation = context.GetService<IGameNavigationService>(UiInputCapabilityIds.Navigation).Service!;
        _scores = context.GetService<IScoreService>(CapabilityIds.Scores).Service!;
        var supported = context.GetService<ILocalCatalogSelectionService>(
            AudioContentCapabilityIds.LocalCatalogSelection).Service!.CheckPlaySupport();
        if (!supported.Success)
        {
            context.Log.Log(LogLevel.Info, tag + " finished refused " + supported.Error?.Message);
            return;
        }
        context.Own(context.Events.Subscribe<FrameUpdate>(Update));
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

    private string? ScoreDigest()
    {
        var scores = _scores.GetBestScoresSnapshot();
        if (!scores.Success || scores.Value is null) return null;
        var ordered = scores.Value.OrderBy(x => x.ChartId, StringComparer.Ordinal).ToArray();
        return ordered.Length + "/" + Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(ordered)));
    }

    private void Update(FrameUpdate frame)
    {
        if (_done || frame.ElapsedSeconds < _next) return;
        _next = frame.ElapsedSeconds + .25;
        try
        {
            if (_lifecycle.GetSnapshot().Value is not { ScenesAvailable: true } state) return;
            _session ??= state.SessionId;
            if (_session != state.SessionId) { Finish("session changed"); return; }
            if (_sent) { CheckResult(frame.ElapsedSeconds); return; }
            if (!_selection.IsCurrent) { Finish("selection expired"); return; }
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
            if (state.Scene != "LevelList" || !state.RunsAvailable || state.RunId is not null) return;
            if (_ready == 0) _ready = frame.ElapsedSeconds + 3;
            if (frame.ElapsedSeconds < _ready) return;
            _before = ScoreDigest();
            if (_before is null) { Report("waiting for score read"); return; }
            if (_lifecycle.GetSnapshot().Value is not { } current || current.SceneGeneration != state.SceneGeneration
                || current.SessionId != _session || current.RunId is not null || !_selection.IsCurrent) return;
            _sent = true;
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
        var expected = _selection.Snapshot;
        if (actual.Song != expected.Song.Song || actual.SongRevision != expected.Song.Revision
            || actual.ChartId != expected.Chart.Id || string.IsNullOrEmpty(actual.LocalSessionId) || actual.RunGeneration <= 0)
        { Finish("unexpected result identity"); return; }
        if (_received == 0)
        {
            _received = seconds;
            var r = actual.Result;
            Report($"captured {actual.LocalSessionId} {actual.RunGeneration} {r.Score} {r.MaxPerfect}/{r.Perfect}/{r.Bad}/{r.Miss}");
            return;
        }
        if (seconds - _received < 2) return;
        var after = ScoreDigest();
        if (after is null) return;
        Finish((after == _before ? "matched" : "changed") + " after=" + after);
    }
}
