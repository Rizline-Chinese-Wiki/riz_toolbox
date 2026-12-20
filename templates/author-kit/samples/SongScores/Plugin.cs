using System.Globalization;
using RizToolbox.Sdk;

namespace SongScores;

// Player installs the very same SDK-only archive built by Creator.
public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext ctx)
    {
        var mode = ctx.Settings.AddChoice("display", "查分显示", "all",
            new("all", "全部难度"), new("current", "当前难度"), new("unfinished", "未通关或无记录"));
        if (!mode.Success && mode.Error!.Code != ErrorCode.CapabilityUnavailable)
            ctx.Log.Log(LogLevel.Warning, mode.Error.Message);
        var button = ctx.Menu.AddSongSelectButton("scores", "查分", () => Show(ctx, mode.Value?.Value ?? "all"));
        if (!button.Success) ctx.Log.Log(LogLevel.Warning, button.Error!.Message);
    }

    private static void Show(ModContext ctx, string mode)
    {
        // One read of the visible card, only after an activation. No old record is cached.
        var current = ctx.Selection.ReadSongScores();
        var prompt = current.Success && current.Value is { } song
            ? Summary(song, mode)
            : new UiChoicePrompt("records", "查分", "暂时无法读取这张曲卡，请等选曲页加载完成后重试。");
        if (!current.Success) ctx.Log.Log(LogLevel.Warning, current.Error!.Message);
        IUiChoiceHandle? currentPopup = null;
        var popup = ctx.UI.ShowChoice(prompt, _ => currentPopup?.Dispose());
        currentPopup = popup.Value;
        if (!popup.Success) ctx.Log.Log(LogLevel.Warning, popup.Error!.Message);
    }

    private static UiChoicePrompt Summary(OfficialSongScores song, string mode)
    {
        var current = song.Charts.Single(row => row.Chart.Id == song.Selection.ChartId);
        var title = Plain(current.Chart.Title, 23);
        var heading = title.Length == 0 ? "最佳成绩" : title + " · 最佳成绩";
        IReadOnlyList<OfficialChartScore> rows = mode switch
        {
            "current" => new[] { current },
            "unfinished" => song.Charts.Where(c => c.Best is not { IsClear: true } and not { IsFullCombo: true }).ToArray(),
            _ => song.Charts
        };
        if (rows.Count == 0) return new UiChoicePrompt("records", heading, "已读取的难度均已通关。");
        // Leave a line for the count when a larger list exceeds this stock popup.
        int extra = Math.Max(0, rows.Count - 4);
        if (extra > 0) rows = rows.OrderByDescending(c => c.Chart.Id == current.Chart.Id).Take(4).ToArray();
        var lines = rows.Select(row =>
        {
            var marker = row.Chart.Id == song.Selection.ChartId ? "▸ " : "   ";
            var difficulty = Plain(row.Chart.DifficultyName, 12);
            var prefix = marker + (difficulty.Length == 0 ? "谱面" : difficulty) + "    ";
            if (row.Best is not { } best) return prefix + "暂无记录";
            var status = best.IsFullCombo ? "    FC" : best.IsClear ? "    已通关" : "";
            return prefix + best.Score.ToString("N0", CultureInfo.InvariantCulture) + status;
        }).ToList();
        if (extra > 0) lines.Add($"另有 {extra} 个难度未显示");
        else if (current.Best is { } selected && rows.Any(row => row.Chart.Id == current.Chart.Id))
            lines.Add($"Hit {selected.HitCount}    Bad {selected.BadCount}    Miss {selected.MissCount}");
        return new UiChoicePrompt("records", heading, string.Join("\n", lines));
    }

    private static string Plain(string text, int length)
    {
        var clean = new string(text.Where(c => !char.IsControl(c) && c is not ('<' or '>')).ToArray()).Trim();
        if (clean.Length <= length) return clean;
        var end = char.IsHighSurrogate(clean[length - 1]) ? length - 1 : length;
        return clean[..end] + "…";
    }
}
