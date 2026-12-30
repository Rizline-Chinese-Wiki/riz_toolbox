using RizToolbox.Sdk;

namespace ModManager;

public sealed partial class Plugin
{
    // Optional peer integration. No filesystem access or dependency on
    // the other plugin's assembly, and no stale provider after a reload.
    private ServiceResolution<IPluginDataService>? ThemeService()
    {
        var services = _context.Optional<IPluginServices>(InterPluginCapabilityIds.Services);
        var lookup = services.Service?.Lookup<IPluginDataService>(new("basic.theme.library",new(1,0),new(2,0)));
        return lookup is { Available:true, Descriptor.ProviderId:"basic.theme" } ? lookup : null;
    }

    private void Content()
    {
        if (ThemeService() is null) { Local(0); return; }
        Actions("本地内容", new (string, Action)[]
        {
            ("本地曲目", () => Local(0)),
            ("切换主题", () => Themes(0))
        }, Home);
    }

    private void Themes(int page)
    {
        var service = ThemeService();
        var result = service?.Service?.Invoke(new("list"));
        if (result?.Value?.Fields is not { Count:>0 } entries)
        {
            Info("切换主题",result?.Error?.Code==ErrorCode.NotReady ? "主题正在加载，请稍后重试。" :
                "请先从安装器导入主题 ZIP 并启用「自定义主题」。",Home);
            return;
        }
        var rows = entries.OrderBy(x=>x.Value,StringComparer.Ordinal).ThenBy(x=>x.Key,StringComparer.Ordinal).ToArray();
        Page("切换主题",rows,page,item=>(item.Key==result.Value.Value ? "当前  " : "")+item.Value+" · "+item.Key,
            Themes, item=>
            {
                var live=ThemeService();
                if (live?.Service is null || live.Descriptor?.Generation!=service!.Descriptor!.Generation)
                {
                    Info("切换主题","主题模组已停用或重载，请重新打开主题列表。",Home);
                    return;
                }
                var selected=live.Service.Invoke(new("select",new Dictionary<string,string>{{"id",item.Key}}));
                if (!selected.Success) { Error(selected.Error!); return; }
                Info("已选择主题", Short(item.Value,40)+"\n匹配的场景将使用此主题。",Home);
            });
    }

    private void Local(int page)
    {
        var catalog = _context.Optional<ILocalCatalogProviderService>(AudioContentCapabilityIds.LocalCatalog);
        var snapshot = catalog.Service?.Read().Value;
        var songs = snapshot?.Songs;
        if (songs is not { Count: > 0 })
        {
            Info("本地内容", songs is null ? "本地目录不可用，请检查曲库模组。" :
                "暂时没有本地曲目。\n可从安装器导入曲包 ZIP。", Home);
            return;
        }
        var prefixes = snapshot!.TitlePrefixes();
        Page("本地内容", songs, page, song => $"{prefixes.GetValueOrDefault(song.Song)}{song.Title} · {song.Artist}",
            Local, song => LocalCharts(song, page, 0));
    }

    private ServiceResolution<ILocalSongBrowser>? Browser()
    {
        var peers = _context.Optional<IPluginServices>(InterPluginCapabilityIds.Services).Service;
        var view = peers?.Lookup<ILocalSongBrowser>(LocalSongBrowser.Query);
        return view is { Available: true, Descriptor.ProviderId: LocalSongBrowser.Provider } ? view : null;
    }

    private bool IsCurrent(LocalSongSnapshot song)
    {
        var catalog = _context.Optional<ILocalCatalogProviderService>(AudioContentCapabilityIds.LocalCatalog).Service;
        if (catalog?.Read().Value?.Songs.Any(row => row.Song == song.Song && row.Revision == song.Revision) == true) return true;
        Info("本地内容", "这首歌已经更新或移除，请重新选择。", () => Local(0));
        return false;
    }

    private void LocalCharts(LocalSongSnapshot song, int songPage, int page)
    {
        if (!IsCurrent(song)) return;
        string Label(LocalSongChartSnapshot chart) => chart.Playback is not { } data ? $"{chart.Name}    仅浏览"
            : string.Equals(chart.Name, data.DifficultyText, StringComparison.OrdinalIgnoreCase)
                ? chart.Name : $"{chart.Name}    {data.DifficultyText}";
        var labels = song.Charts.GroupBy(chart => Short(Label(chart), 38), StringComparer.OrdinalIgnoreCase)
            .SelectMany(group => group.Select((chart, i) => (chart.Id, Text: group.Count() > 1
                ? $"#{i + 1}  {Label(chart)}" : Label(chart)))).ToDictionary(x => x.Id, x => x.Text);
        Page(Short(song.Title, 31), song.Charts, page, chart => labels[chart.Id],
            next => LocalCharts(song, songPage, next), chart => ChartActions(song, chart, songPage, page), () => Local(songPage));
    }

    private void ChartActions(LocalSongSnapshot song, LocalSongChartSnapshot chart, int songPage, int page)
    {
        if (!IsCurrent(song)) return;
        var current = Browser();
        var actions = new List<(string, Action)> { ("谱面详情", Details) };
        if (current?.Service is not null)
        {
            actions.Add(("本地成绩", Scores));
            if (CanLocate()) actions.Add(("在选曲页定位", Locate));
        }
        Actions(Short(song.Title, 24) + " · " + Short(chart.Name, 16), actions,
            () => LocalCharts(song, songPage, page));

        void Back() => ChartActions(song, chart, songPage, page);
        void Details()
        {
            if (!IsCurrent(song)) return;
            var details = chart.Playback is { } data
                ? $"谱师    {Short(data.Designer, 34)}\n难度    {Short(data.DifficultyText, 12)}    理论分    {data.MaxScore}"
                : "未提供游玩信息";
            Info("谱面详情", $"{Short(song.Title, 28)} · {Short(song.Artist, 24)}\n{details}\n" +
                $"来源    {song.Song.Namespace} / {song.Song.Id}\n谱面 ID    {chart.Id}\n" +
                (chart.HasPlaybackContent ? "开局条件以选曲页为准" : "当前谱面仅供浏览"), Back);
        }

        ILocalSongBrowser? LiveBrowser()
        {
            if (!IsCurrent(song)) return null;
            var live = Browser();
            if (live?.Service is not null && live.Descriptor?.Generation == current?.Descriptor?.Generation)
                return live.Service;
            Info("本地内容", "本地谱入口已停用或重载，请重新打开列表。", () => Local(songPage));
            return null;
        }

        void Scores()
        {
            if (LiveBrowser() is not { } live) return;
            var score = chart.ScoreKey is { } key ? live.ReadScore(key) : null;
            var message = score?.Value is { } record && record.ScoreKey == chart.ScoreKey
                ? ScoreText(record)
                : score?.Error?.Code == ErrorCode.NotReady ? "正在读取本地成绩，请稍后再试。"
                : score?.Error?.Code == ErrorCode.ContentInvalid ? "本地记录读取失败，原文件已保留。"
                : score?.Error is not null ? "本地成绩暂不可用。" : "这张谱面还没有本地记录。";
            Info("本地成绩", Short(song.Title, 25) + " · " + Short(chart.Name, 16) + "\n" + message, Back);
        }

        bool CanLocate() => _context.Game.GetSnapshot().Value is { Scene: "LevelList", RunId: null, IsPlaying: false };

        // Recheck both scene and provider after the original popup releases focus.
        void Locate() => Schedule(() =>
        {
            if (!CanLocate() || LiveBrowser() is not { } live) return null;
            var result = live.ShowChart(song.Song, song.Revision, chart.Id);
            if (!result.Success)
                Info("本地内容", "暂时无法定位这张谱面，请回到选曲页重新打开本地谱。", () => Local(songPage));
            return null;
        });
    }

    private static string ScoreText(LocalScoreRecord record)
    {
        static string Line(LocalScore score) => $"{score.Score}    Bad {score.Bad}    Miss {score.Miss}";
        var best = record.Best is { } score ? Line(score) : "尚未通关";
        var latest = record.Latest.EndReason == RunEndReason.Completed ? "通关" : "失败";
        return $"最佳    {best}\n最近（{latest}）    {Line(record.Latest)}\n通关 {record.Clears} 次    {(record.SessionOnly ? "仅本次运行" : "仅本地记录")}";
    }
}
