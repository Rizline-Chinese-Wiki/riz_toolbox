using System.Globalization;
using RizToolbox.Sdk;

namespace RizToolbox.BasicPlugins;

public sealed partial class SongScoresPlugin
{
    private IUiControlHandle? _rowField;
    private string? _selectedId, _actionHint;

    // The input is bounded by the existing configuration schema. Unknown operators
    // stay literal so that track names with punctuation remain searchable.
    private int[] MatchRows(string filter)
    {
        IEnumerable<int> matches = Enumerable.Range(0, _rows.Length);
        var order = "sort:title";
        foreach (var term in filter.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var key = term.ToLowerInvariant();
            if (key is "sort:title" or "sort:rating" or "sort:score" or "sort:completion")
                order = key;
            else
                matches = matches.Where(i => Matches(_rows[i], key));
        }
        // LINQ's stable order retains the title, song and chart ID tie-breakers.
        return (order switch
        {
            "sort:rating" => matches.OrderByDescending(i => _rows[i].Rating),
            "sort:score" => matches.OrderByDescending(i => _rows[i].Score?.Score),
            "sort:completion" => matches.OrderByDescending(i => _rows[i].Score?.RawCompletion),
            _ => matches
        }).ToArray();
    }

    private static bool Matches(SongScoreRow row, string key)
    {
        const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
        return key switch
        {
            "is:favorite" => row.Favorite == true,
            "is:recorded" => row.Score is not null,
            "is:unrecorded" => row.Score is null,
            "is:fc" => row.Score?.IsFullCombo == true,
            "is:clear" => row.Score is { IsClear: true } or { IsFullCombo: true },
            "is:uncleared" => row.Score is { IsClear: false, IsFullCombo: false },
            "diff:ez" or "diff:hd" or "diff:in" or "diff:at" or "diff:sp" =>
                row.Difficulty.AsSpan().Equals(key.AsSpan(5), ignoreCase) ||
                (row.Id.StartsWith("chart.", StringComparison.Ordinal) &&
                 row.Id.AsSpan(row.Id.LastIndexOf('.') + 1).Equals(key.AsSpan(5), ignoreCase)),
            _ => row.Title.Contains(key, ignoreCase) || row.Id.Contains(key, ignoreCase) ||
                 row.SongId.Contains(key, ignoreCase) || row.Artist.Contains(key, ignoreCase) ||
                 row.Designer.Contains(key, ignoreCase)
        };
    }

    private void AddChartActions(IUiWindowHandle ui)
    {
        _rowField = PluginRuntime.Need(ui.AddTextField(new("row", "1", new(365, 650, 60, 44)),
            characterLimit: 2), UiInputCapabilityIds.Windows, "row");
        Button(ui, "select", "Select row", new(435, 650, 150, 44), () => DispatchChart(false));
        Button(ui, "play", "Play EZ", new(595, 650, 125, 44), () => DispatchChart(true));
    }

    private string NavigationHint() => _actionHint is not null ? "\n" + _actionHint :
        _rowField is not null ? "\nSelect an EASY row on this disc, then press Play EZ." :
            "\nFilter by artist or designer, is:fc, diff:ez, sort:score";

    private void ClearChoice()
    {
        _selectedId = _actionHint = null;
        _lastStatus = null;
    }

    private void DispatchChart(bool play)
    {
        var runtime = _runtime!;
        var expected = _selectedId;
        // Consume intent even on failure. No automatic replay when a new card,
        // scene or provider appears, or when a native dispatch is ambiguous.
        ClearChoice();
        if (!runtime.IsActive || _rowField is null || runtime.Scene != "LevelList" ||
            _window?.IsAlive != true || _lastRows is null || _refreshRequested) return;
        var text = PluginRuntime.Need(_rowField.GetText(), UiInputCapabilityIds.Windows, "row");
        var start = EffectivePage * _settings.RowsPerPage;
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var row) ||
            row < 1 || row > _settings.RowsPerPage || start + row > _matches.Length)
        {
            _actionHint = "Enter the number of a row on this page.";
            return;
        }
        var item = _rows[_matches[start + row - 1]];
        if (!OfficialChartNavigation.IsEasyId(item.Id))
        {
            _actionHint = "Stock selection currently supports official EASY charts only.";
            return;
        }
        if (play && expected != item.Id)
        {
            _actionHint = "Select this row first.";
            return;
        }
        var navigation = runtime.Service<IGameNavigationService>(runtime.Context, UiInputCapabilityIds.Navigation, "navigation");
        if (navigation is null) return;
        if (play)
        {
            var selection = runtime.Service<IOfficialChartSelectionService>(runtime.Context,
                UiInputCapabilityIds.OfficialChartSelection, "current-card");
            if (selection is null) return;
            var card = PluginRuntime.Need(selection.ReadCurrent(), UiInputCapabilityIds.OfficialChartSelection);
            if (card.ChartId != item.Id)
            {
                _actionHint = "The stock card has changed or is still loading. Select the row again.";
                return;
            }
        }
        var result = play ? navigation.PlaySelectedOfficialEasy(item.Id) : navigation.SelectOfficialEasy(item.Id);
        if (!result.Success)
        {
            runtime.Fail("chart-action", result.Error, UiInputCapabilityIds.Navigation, item.Id);
            return;
        }
        runtime.Clear("chart-action");
        if (!play) _selectedId = item.Id;
        _actionHint = play ? "Stock Play accepted. Waiting for the game." : $"Requested {item.Title} (EZ). Check the card before Play.";
    }
}
