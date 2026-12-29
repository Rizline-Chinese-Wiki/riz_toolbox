using RizToolbox.Runtime;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    private SongScoreMetadata? _songScores;

    private sealed class SongScoreRequest
    {
        internal bool IncludeDisplay { get; init; }
        internal OfficialSongScores? Song { get; set; }
    }

    public Result<OfficialSongScores> ReadOfficialSongScores(bool includeDisplay)
    {
        _main.VerifyAccess();
        if (!SupportsSongButtons)
            return Result<OfficialSongScores>.Fail(new(ErrorCode.UnsupportedBuild,
                "Current-song scores require Steam 27110683.", UiInputCapabilityIds.OfficialChartSelection));
        var request = new SongScoreRequest { IncludeDisplay = includeDisplay };
        var observed = UseOfficialChart(OfficialChartUse.Observe, copyScores: request);
        if (!observed.Success) return Result<OfficialSongScores>.Fail(observed.Error!);
        return request.Song is { } copy ? Result<OfficialSongScores>.Ok(copy) :
            Result<OfficialSongScores>.Fail(new(ErrorCode.ObservationUnavailable, "No song scores were captured."));
    }

    // Bind only on the first explicit score request. A change to BestScore must not
    // disable navigation, ordinary chart observations or the original Play button.
    private sealed class SongScoreMetadata
    {
        internal readonly IntPtr Music, Best;

        internal SongScoreMetadata(NativeUiInputBackend owner, OfficialChartMetadata card)
        {
            var api = owner._api;
            Music = owner.C("Assembly-CSharp.dll", "", "MusicInfo");
            Best = owner.C("Assembly-CSharp.dll", "", "BestScore");
            void Field(IntPtr cls, string name, string type, int offset)
                => api.RequireInstanceFieldLayout(cls, name, type, offset);
            Field(card.Level, "id", "System.String", 0x10);
            Field(card.Level, "musicInfo", "MusicInfo", 0x28);
            Field(Music, "musicName", "System.String", 0x18);
            Field(Music, "artist", "System.String", 0x20);
            Field(card.Chart, "level", "System.String", 0x18);
            Field(card.Chart, "difficulty", "System.Single", 0x20);
            Field(card.Chart, "designer", "System.String", 0x28);
            Field(card.Chart, "maxHit", "System.Int32", 0x30);
            Field(card.Chart, "maxScore", "System.Int32", 0x34);
            Field(card.Difference, "bestScore", "BestScore", 0x18);
            Field(Best, "trackAssetId", "System.String", 0x10);
            Field(Best, "difficultyClassName", "System.String", 0x18);
            Field(Best, "score", "System.Int32", 0x20);
            Field(Best, "completeRate", "System.Single", 0x24);
            Field(Best, "isFullCombo", "System.Boolean", 0x28);
            Field(Best, "isClear", "System.Boolean", 0x29);
            Field(Best, "hit", "System.Int32", 0x2C);
            Field(Best, "bad", "System.Int32", 0x30);
            Field(Best, "miss", "System.Int32", 0x34);
            owner.RequireMethod(Best, "get_Empty", true, "BestScore");
        }
    }

    private IntPtr _scoreTextClass;

    private OfficialScoreDisplay CaptureScoreDisplay(OfficialChartMetadata metadata, Root card, int scene)
    {
        if (_scoreTextClass == IntPtr.Zero)
        {
            var text = C("UnityEngine.UI.dll", "UnityEngine.UI", "Text");
            RequireMethod(text, "get_text", false, "System.String");
            RequireMethod(C("UnityEngine.CoreModule.dll", "UnityEngine", "Transform"),
                "IsChildOf", false, "System.Boolean", "UnityEngine.Transform");
            void Label(string field, int offset) =>
                _api.RequireInstanceFieldLayout(metadata.Card, field, "UnityEngine.UI.Text", offset);
            Label("acc", 0x40);
            Label("hitText", 0x48);
            Label("badText", 0x50);
            Label("missText", 0x58);
            Label("scoreText", 0x60);
            _scoreTextClass = text;
        }

        using var parent = HoldOfficialObject(_api.Call(card.Target, "get_transform"), "score card transform", unity: true);
        string Copy(string field)
        {
            using var label = HoldOfficialObject(_api.Read<IntPtr>(card.Target, field), field, _scoreTextClass, unity: true);
            using var owner = HoldOfficialOwner(label, scene);
            using var child = HoldOfficialObject(_api.Call(label.Target, "get_transform"), field + " transform", unity: true);
            if (!_api.Unbox<bool>(_api.CallTyped(child.Target, "IsChildOf", new[] { "UnityEngine.Transform" }, A.Ref(parent.Target))))
                throw UnavailableOfficialChart("The score label does not belong to the selected card.");
            var value = _api.Text(_api.Call(label.Target, "get_text"));
            if (value.Length > 256 || _api.Read<IntPtr>(card.Target, field) != label.Target ||
                !IsCurrentOfficialOwner(label, owner, scene))
                throw new TargetExpiredException("The selected card's score label is no longer available.");
            return value;
        }
        return new(Copy("scoreText"), Copy("hitText"), Copy("badText"), Copy("missText"), Copy("acc"));
    }

    private OfficialSongScores CaptureSongScores(OfficialChartMetadata card, OfficialChartSelectionSnapshot selection,
        Root level, Root charts, int selected)
    {
        var meta = _songScores ??= new(this, card);
        var count = _api.Read<int>(charts.Target, "_size");
        if (count is < 1 or > 32) throw UnavailableOfficialChart("Unexpected chart count on the song card.");
        var songId = _api.ReadString(level.Target, "id");
        using var music = HoldOfficialObject(_api.Read<IntPtr>(level.Target, "musicInfo"), "music information", meta.Music);
        var title = _api.ReadString(music.Target, "musicName");
        var artist = _api.ReadString(music.Target, "artist");
        using var empty = HoldOfficialObject(_api.CallStatic(meta.Best, "get_Empty"), "empty score sentinel", meta.Best);
        var rows = new OfficialChartScore[count];
        for (var i = 0; i < count; i++)
        {
            using var entry = HoldOfficialObject(_api.Invoke(card.ChartItem, charts.Target, A.Value(i)),
                "chart difference", card.Difference);
            using var chart = HoldOfficialObject(_api.Read<IntPtr>(entry.Target, "chartInfo"), "chart information", card.Chart);
            var id = _api.ReadString(chart.Target, "id");
            var info = new ChartInfo(id, songId, title, _api.ReadString(chart.Target, "level"),
                _api.Read<float>(chart.Target, "difficulty"))
            {
                Artist = artist, Designer = _api.ReadString(chart.Target, "designer"),
                MaxHit = _api.Read<int>(chart.Target, "maxHit"), MaxScore = _api.Read<int>(chart.Target, "maxScore")
            };
            var pointer = _api.Read<IntPtr>(entry.Target, "bestScore");
            ScoreRecord? score = null;
            if (pointer != IntPtr.Zero && pointer != empty.Target)
            {
                using var best = HoldOfficialObject(pointer, "chart best score", meta.Best);
                score = GameDataService.CopyScore(_api, id, best.Target);
            }
            if (_api.Read<IntPtr>(entry.Target, "bestScore") != pointer ||
                _api.Read<IntPtr>(entry.Target, "chartInfo") != chart.Target || _api.ReadString(chart.Target, "id") != id)
                throw new TargetExpiredException("The chart or score changed during observation.");
            rows[i] = new(info, score);
        }
        if (_api.Read<IntPtr>(level.Target, "musicInfo") != music.Target ||
            _api.ReadString(level.Target, "id") != songId || _api.Read<int>(charts.Target, "_size") != count)
            throw new TargetExpiredException("The song changed during observation.");
        return CompleteSongScores(selection, selected, rows);
    }

    internal static OfficialSongScores CompleteSongScores(OfficialChartSelectionSnapshot selection, int selected,
        IReadOnlyList<OfficialChartScore> rows)
    {
        if (rows.Count is < 1 or > 32 || (uint)selected >= (uint)rows.Count ||
            rows[selected].Chart.Id != selection.ChartId)
            throw new TargetExpiredException("The selected chart does not belong to the observed card.");
        var song = rows[selected].Chart.SongId;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (chart, best) in rows)
        {
            if (string.IsNullOrWhiteSpace(song) || chart.SongId != song || string.IsNullOrWhiteSpace(chart.Id) ||
                !seen.Add(chart.Id) || best is not null && (best.ChartId != chart.Id || !double.IsFinite(best.RawCompletion)))
                throw new TargetExpiredException("Inconsistent chart or score identities on the song card.");
        }
        return new(selection, Array.AsReadOnly(rows.ToArray()));
    }
}
