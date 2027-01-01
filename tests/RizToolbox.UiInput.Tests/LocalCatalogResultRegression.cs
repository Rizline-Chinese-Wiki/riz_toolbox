using RizToolbox.Adapter.UiInput;
using RizToolbox.Adapter.AudioContent;
using RizToolbox.Examples;
using RizToolbox.Sdk;

internal static partial class LocalCatalogScreenRegression
{
    internal static void ManagerLocalCards(string packages) =>
        WithResultBrowser(browser => browser.TestManager(packages), storage: true);

    internal static void IndependentScoreCards() => WithResultBrowser(browser =>
    {
        using var song = browser.PublishMany(3);
        using var other = browser.Publish("second", "Many", "chart-1", "Chart 1");
        var row = song.Snapshot;
        var key = row.Charts[1].ScoreKey!;
        Verify(key?.Length == 64 && key != row.Charts[0].ScoreKey && key != other.Snapshot.Charts[0].ScoreKey,
            "identical assets do not combine providers, songs or difficulties");
        var api = browser.BrowserService();
        Verify(!api.ShowChart(row.Song, row.Revision, row.Charts[1].Id).Success && browser.Play.Attempts == 0,
            "management cannot select without the stock song mount");
        browser.Visit("LevelList");
        browser.WaitForRecords(key!);
        Verify(api.ReadScore(key!).Success && api.ReadScore(key!).Value is null &&
            api.ReadScore("unknown").Error?.Code == ErrorCode.InvalidArgument, "missing records are distinct from invalid keys");
        Verify(api.ShowChart(row.Song, row.Revision, row.Charts[1].Id).Success && browser.View.ChartIndex == 1 &&
            browser.Selected.Song == row && browser.Play.Attempts == 0, "open an exact chart without starting play");
        Verify(!api.ShowChart(row.Song, row.Revision+1, row.Charts[0].Id).Success && browser.View.ChartIndex == 1,
            "a stale request preserves the selection");
        void Finish(long score, int miss, RunEndReason reason = RunEndReason.Completed)
        {
            browser.PlayAfterFrame();
            browser.Visit("Level");
            browser.Play.Capture(new(null, null, score, 1, 4, 1, 0, miss, reason == RunEndReason.Failed, reason == RunEndReason.Skipped)
                { EndReason = reason });
            browser.Play.Retire();
            browser.Visit("LevelList");
        }
        Finish(800, 1);
        Verify(browser.View.LocalRecord is { Clears: 1, Best.Score: 800, Best.Miss: 1, Latest.Score: 800 }, "first clear");
        Finish(700, 2);
        Finish(800, 3);
        Finish(900, 7, RunEndReason.Failed);
        var expected = browser.View.LocalRecord;
        Verify(expected is { Clears: 3, Best.Score: 800, Best.Miss: 1, Latest.Score: 900,
            Latest.EndReason: RunEndReason.Failed } && api.ReadScore(key!).Value == expected, "preserve one best run and a distinct latest failure");
        Finish(999, 8, RunEndReason.Skipped);
        browser.PublishUnrelatedResult();
        browser.Poll();
        Verify(browser.View.LocalRecord == expected && browser.View.LastResult?.Skipped == true, "skips and official callbacks do not write LOCAL scores");
        Verify(api.ShowChart(row.Song, row.Revision, row.Charts[2].Id).Success && browser.View.LocalRecord is null, "separate second difficulty");
        Finish(422, 5);
        Verify(api.ShowChart(row.Song, row.Revision, row.Charts[1].Id).Success && browser.View.LocalRecord == expected &&
            browser.View.LastResult is null, "returning from another chart restores its own saved best");
        browser.Restart();
        browser.WaitForRecords(key!);
        var restored = browser.BrowserService();
        Verify(restored.ReadScore(key!).Value == expected && restored.ReadScore(row.Charts[2].ScoreKey!).Value?.Best?.Score == 422,
            "reload keeps independent chart records");
        bool withdrawn = false;
        try { api.ReadScore(key!); }
        catch (InvalidOperationException error) when (error.Message.Contains("ServiceUnavailable", StringComparison.Ordinal))
        { withdrawn = true; }
        Verify(withdrawn, "the old provider is no longer accessible");
        Verify(restored.ShowChart(row.Song, row.Revision, row.Charts[1].Id).Success && browser.View.LocalRecord == expected,
            "restored records are reflected on the card");
        song.Dispose();
        using var same = browser.PublishMany(3);
        Verify(same.Snapshot.Revision != row.Revision && same.Snapshot.Charts[1].ScoreKey == key &&
            !restored.ShowChart(row.Song, row.Revision, row.Charts[1].Id).Success &&
            restored.ShowChart(same.Snapshot.Song, same.Snapshot.Revision, row.Charts[1].Id).Success &&
            browser.View.LocalRecord == expected, "republishing preserves records, never live selection authority");
    }, storage: true);

    internal static void DamagedScoreArchive() => WithResultBrowser(browser =>
    {
        using var song = browser.Publish("sample", "Sample", "easy", "Easy");
        var chart = song.Snapshot.Charts.Single();
        var key = chart.ScoreKey!;
        browser.Visit("LevelList");
        browser.WaitForRecords(key);
        void Finish()
        {
            browser.PlayAfterFrame();
            browser.Visit("Level");
            browser.Play.Capture(new(null, null, 320, 1, 3, 2, 0, 1, false, false) { EndReason = RunEndReason.Completed });
            browser.Play.Retire();
            browser.Visit("LevelList");
        }
        Finish();
        var file = browser.ScoreFile!;
        var clean = File.ReadAllText(file);
        var entry = System.Text.Json.JsonSerializer.Serialize(browser.BrowserService().ReadScore(key).Value);
        foreach (var broken in new[] { "{", "{\"Version\":2,\"Records\":[]}",
            "{\"Version\":1,\"Records\":[" + entry + "," + entry + "]}",
            clean.Replace("\"Clears\":1", "\"Clears\":0", StringComparison.Ordinal) })
        {
            browser.Restart(() => File.WriteAllText(file, broken));
            browser.WaitForRecords(key);
            var current = browser.BrowserService();
            Verify(current.ReadScore(key).Error?.Code == ErrorCode.ContentInvalid, "a corrupt file is not an empty history");
            Finish();
            Verify(File.ReadAllText(file) == broken, "new session results must never overwrite a rejected archive");
            Verify(current.ReadScore(key).Value is { Best.Score: 320, SessionOnly: true, Clears: 1 } view &&
                view == browser.View.LocalRecord, "service and song card both describe an unsaved result");
        }
        browser.Restart(() => File.WriteAllText(file, clean));
        browser.WaitForRecords(key);
        Verify(browser.BrowserService().ReadScore(key).Value is { Best.Score: 320, SessionOnly: false, Clears: 1 },
            "reactivation reads a repaired archive without counting session-only results twice");
    }, storage: true);

    internal static void RunStandardBrowserResultLifecycle() => WithResultBrowser(browser =>
    {
        using var original = browser.Publish("harbor", "Harbor Signal", "easy", "Original Easy");
        using var other = browser.Publish("ridge", "Ridge Echo", "hard", "Ridge Hard");
        browser.Visit("LevelList");
        browser.Click("song-0");
        Verify(browser.Play.Attempts == 0, "selecting an author song does not request a result");

        browser.PlayAfterFrame();
        var observation = browser.Play.Observation;
        Verify(observation.Read().Error is { Code: ErrorCode.NotReady, Retryable: true }, "accepted run has a pending result handle");
        Verify(browser.View.LastResult is null && browser.View.Notice.Contains("开局中"), "do not invent a score at launch");
        browser.PublishUnrelatedResult();
        browser.Poll();
        Verify(browser.View.LastResult is null && observation.Read().Error?.Code == ErrorCode.NotReady,
            "an official result cannot complete a pending LOCAL request");
        browser.Play.Refuse = true;
        browser.PlayAfterFrame();
        Verify(browser.View.LastResult is null && browser.View.Notice.Contains("暂时无法开局")
            && observation.Read().Error?.Code == ErrorCode.NotReady, "a refused request preserves the previous pending handle");
        browser.Play.Refuse = false;

        browser.Visit("Level");
        Verify(browser.LiveWindows == 0, "playing retires the catalog window");
        original.Dispose();
        using var replacement = browser.Publish("harbor", "Harbor Remix", "easy", "Remix Easy");
        Verify(replacement.Snapshot.Revision != original.Snapshot.Revision, "publish a new revision of the launched song");
        browser.Visit("Result");
        Verify(browser.LiveWindows == 0, "leave the game's result scene to the host");

        var captured = new RunFinished(null, null, 681, 0.625, 13, 17, 19, 23, false, false)
            { EndReason = RunEndReason.Completed };
        browser.Play.Capture(captured);
        browser.Play.Retire();
        var receipt = observation.Read().Value;
        Verify(receipt is not null && receipt.Song == original.Snapshot.Song
            && receipt.SongRevision == original.Snapshot.Revision && receipt.ChartId == "easy",
            "the actual result belongs to the requested song revision after retirement");

        browser.Visit("MainMenu");
        Verify(browser.LiveWindows == 0 && observation.Read().Error?.Code == ErrorCode.ScopeExpired,
            "observe the result without adding a window to the title screen");
        browser.Visit("LevelList");
        Verify(receipt?.Result == captured && browser.View.LastResult is null,
            "the original receipt must not be attributed to a replacement revision");
        Verify(observation.Read().Error?.Code == ErrorCode.ScopeExpired, "release the observed handle after copying its result");
        Verify(browser.Play.OpenSessions == 0 && browser.PreparedRequests == 0, "retired capture leaves no host play resources");

        browser.Click("song-0");
        Verify(browser.Selected.Song == replacement.Snapshot && browser.View.LastResult is null,
            "selecting the replacement revision never shows the original score");
        browser.Click("song-1");
        Verify(browser.Selected.Song == other.Snapshot && browser.View.LastResult is null,
            "selecting another song cannot relabel the prior result");

        browser.Play.Refuse = true;
        browser.PlayAfterFrame();
        browser.Poll();
        Verify(browser.View.LastResult is null && browser.View.Notice.Contains("暂时无法开局"),
            "a refused launch does not display a score");
        browser.Play.Refuse = false;
        browser.PlayAfterFrame();
        Verify(browser.Play.Observation.Read().Error?.Code == ErrorCode.NotReady && browser.View.LastResult is null,
            "a new accepted launch has its own pending observation");
        var next = new RunFinished(null, null, 712, 0.5, 31, 37, 41, 43, true, false)
            { EndReason = RunEndReason.Failed };
        browser.Play.Capture(next);
        browser.Play.Retire();
        browser.Poll();
        Verify(browser.Selected.Song == other.Snapshot && browser.View.LastResult == next,
            "the card receives all fields of the second capture under its own identity");
        browser.Click("song-0");
        Verify(browser.View.LastResult is null, "switching to another song hides the score");
        browser.Click("song-1");
        Verify(browser.View.LastResult == next, "switching back restores the matching score");
    });

    internal static void NativeSongPage() => WithResultBrowser(browser =>
    {
        Verify(NativeUiInputBackend.SongCardArtist("RizToolbox", "-", "") == "RizToolbox · 未标等级"
            && NativeUiInputBackend.SongCardArtist("Artist", "11+", "") == "Artist"
            && NativeUiInputBackend.SongCardArtist("Artist", "-", "正在加载") == "正在加载",
            "explain a missing level without changing a rating or hiding a notice");
        for (var count = 1; count <= 128; ++count)
        {
            var offsets = Enumerable.Range(-3, 10);
            for (var selected = 0; selected < count; ++selected)
            {
                var indices = offsets.Select(i => NativeUiInputBackend.SongRowIndex(count, selected, i))
                    .Where(i => i >= 0).ToArray();
                Verify(indices.Length == Math.Min(10, count) && indices.Distinct().Count() == indices.Length &&
                    indices.All(i => i < count) && NativeUiInputBackend.SongRowIndex(count, selected, 0) == selected &&
                    indices.Contains((selected + 1) % count), "every song is reachable without repeated placeholder rows");
            }
        }
        for (var count = 1; count <= 16; ++count)
        {
            for (var selected = 0; selected < count; ++selected)
            {
                var indices = Enumerable.Range(0, 3).Select(i => NativeUiInputBackend.ChartSlot(count, selected, i))
                    .Where(i => i >= 0).ToArray();
                Verify(indices.Length == Math.Min(3, count) && indices.Distinct().Count() == indices.Length &&
                    indices.All(i => i < count) && indices.Contains(selected) && indices.Contains((selected + 1) % count) &&
                    indices.Contains((selected + count - 1) % count), "the three real difficulty controls also reach charts 4..16");
            }
        }
        browser.Visit("LevelList");
        Verify(browser.View.Songs.Count == 0 && !browser.View.CanPlay && browser.View.SelectedIndex == -1 &&
            browser.View.ChartIndex == -1, "empty LOCAL list has no playable card");
        browser.Click("play");
        var songs = Enumerable.Range(1, 13).Select(i => browser.Publish($"track{i:00}", $"海港 {i}", "easy", "Easy")).ToArray();
        browser.Poll();
        Verify(browser.LiveWindows == 1 && browser.View.Songs.Count == 13 && browser.Selected.Song == songs[0].Snapshot,
            "the stock view sees newly published songs");
        for (var i = 1; i < 14; ++i)
        {
            browser.Send(new(UiSongCommandKind.Select, 1));
            Verify(browser.Selected.Song == songs[i % 13].Snapshot, "the next row advances and wraps");
        }
        var first = browser.Page;
        browser.Click("play");
        browser.Poll();
        browser.Click("back");
        browser.Poll();
        Verify(browser.Play.Attempts == 0 && first.Disposed && browser.LiveWindows == 1 && browser.Has("open-local") &&
            !browser.Has("favorites-filter"), "switching to the stock disc retires pending play and restores the stock view");
        browser.Click("open-local");
        browser.Click("song-1");
        browser.Click("play");
        browser.Poll();
        var old = browser.Page;
        browser.ReplaceCard();
        browser.Poll();
        Verify(browser.Play.Attempts == 0, "a replaced disc canvas cannot receive a queued play");
        browser.Poll();
        Verify(old.Disposed && browser.LiveWindows == 1 && !browser.Page.Disposed, "remount the page once for the new canvas");
        browser.CardReady(false);
        Verify(browser.LiveWindows == 0, "retire the page while the stock list is unavailable");
        browser.CardReady(true);
        Verify(browser.LiveWindows == 1 && browser.View.Songs.Count == 13, "restore on the ready stock list");
        browser.Visit("MainMenu");
        Verify(browser.LiveWindows == 0, "stock title is unobstructed");
        foreach (var song in songs) song.Dispose();
    });

    internal static void MultiChartCard() => WithResultBrowser(browser =>
    {
        using var first = browser.Publish("first", "First", "easy", "Easy");
        using var song = browser.PublishMany(16);
        browser.Visit("LevelList");
        browser.Click("song-1");
        for (var i = 1; i <= 16; ++i)
        {
            browser.Send(new(UiSongCommandKind.Chart, 2));
            Verify(browser.View.ChartIndex == i % 16 && browser.View.CanPlay, "the original three slots step through all sixteen charts");
        }
        browser.Send(new(UiSongCommandKind.Chart, 0));
        Verify(browser.View.ChartIndex == 15, "previous wraps to the final chart");
        Verify(typeof(RizlineUIAction).FullName == "RizlineUIAction" && Enum.GetUnderlyingType(typeof(RizlineUIAction)) == typeof(int),
            "the actual shortcut carrier must match the native enum name and underlying ABI");
        UiSongCommand? Action(int action) => NativeUiInputBackend.ResolveStockShortcut(browser.View, (RizlineUIAction)action);
        Verify(Action(1)?.Kind == UiSongCommandKind.Play && Action(17)?.Kind == UiSongCommandKind.Favorite &&
            Action(3) == new UiSongCommand(UiSongCommandKind.Chart, 14) && Action(4) == new UiSongCommand(UiSongCommandKind.Chart, 0) &&
            Action(5) == new UiSongCommand(UiSongCommandKind.Select, 0) && Action(6) == new UiSongCommand(UiSongCommandKind.Select, 0) &&
            Action(2) is null && Action(7) is null, "use game chart, song, confirm and favorite actions without capturing Back or disc changes");
        Verify(NativeUiInputBackend.ResolveStockShortcut(browser.View with { CanPlay = false }, RizlineUIAction.Confirm) is null,
            "stock Confirm cannot bypass playback admission");
        browser.Click("play");
        browser.Poll();
        browser.Send(new(UiSongCommandKind.Chart, 0));
        browser.Poll();
        Verify(browser.Play.Attempts == 0 && browser.View.ChartIndex == 14, "a chart change cancels pending launch");
        browser.PlayAfterFrame();
        var observed = browser.Play.Observation;
        browser.Visit("Level");
        var captured = new RunFinished(null, null, 624, 1, 1, 0, 0, 0, false, false);
        browser.Play.Capture(captured);
        browser.Play.Retire();
        Verify(observed.Read().Value is { ChartId: "chart-14" } result && result.Song == song.Snapshot.Song,
            "the provider received chart 15, not the visual slot number");
        browser.CardReady(false);
        browser.Visit("LevelList");
        Verify(browser.LiveWindows == 0, "wait for the actual LevelList card without a fallback");
        browser.CardReady(false, 0.016);
        browser.CardReady(true, 0.060);
        Verify(browser.LiveWindows == 1 && browser.Play.Attempts == 1,
            "restore on the first available mount check without waiting a second or launching again");
        Verify(browser.Selected.Song == song.Snapshot && browser.View.ChartIndex == 14 && browser.View.LastResult == captured,
            "the matching card and result return even without optional persistence");
        browser.Send(new(UiSongCommandKind.Chart, 2));
        Verify(browser.View.ChartIndex == 15 && browser.View.LastResult is null, "other difficulties cannot inherit this result");
        browser.Send(new(UiSongCommandKind.Chart, 0));
        Verify(browser.View.LastResult == captured, "the result still belongs to chart 15");
        browser.Send(new(UiSongCommandKind.Chart, 99));
        browser.Send(new(UiSongCommandKind.Select, -4));
        Verify(browser.View.ChartIndex == 14 && browser.Play.Attempts == 1, "reject non-existent native slots");

        StockSongPage ReturnBeforeSceneEvent()
        {
            browser.PlayAfterFrame();
            browser.Visit("Level");
            captured = captured with { Score = captured.Score + 1 };
            browser.Play.Capture(captured);
            browser.Play.Retire();
            browser.EnterNativeScene("LevelList");
            browser.Poll();
            Verify(browser.Selected.Song == song.Snapshot && browser.View.ChartIndex == 14 &&
                browser.View.LastResult == captured, "the live card can return before the sampled scene event");
            return browser.Page;
        }

        // Do not use Visit("LevelList") here. Its simulated click would hide a lost page.
        var restored = ReturnBeforeSceneEvent();
        browser.ReportScene("LevelList");
        Verify(!restored.Disposed && ReferenceEquals(restored, browser.Page) && browser.LiveWindows == 1 &&
            browser.View.ChartIndex == 14 && browser.View.LastResult == captured && browser.Play.Attempts == 2,
            "late notification keeps the same page without briefly restoring the official card");

        var replaced = ReturnBeforeSceneEvent();
        browser.ReplaceCard();
        browser.ReportScene("LevelList");
        Verify(replaced.Disposed && browser.OfficialPage && browser.Play.Attempts == 3,
            "a replacement canvas cannot inherit the old LOCAL page");

        Verify(browser.BrowserService().ShowChart(song.Snapshot.Song, song.Snapshot.Revision, "chart-14").Success,
            "the player can still explicitly select the same LOCAL chart on the new canvas");
        var exited = ReturnBeforeSceneEvent();
        browser.Click("back");
        browser.ReportScene("LevelList");
        browser.Poll();
        Verify(exited.Disposed && browser.OfficialPage && browser.Play.Attempts == 4,
            "a late event cannot undo the player's explicit return to the official list");
    });

    internal static void QueuedBrowserPlay() => WithResultBrowser(browser =>
    {
        using var original = browser.Publish("harbor", "Harbor Signal", "easy", "Original Easy");
        using var other = browser.Publish("ridge", "Ridge Echo", "hard", "Ridge Hard");
        browser.Visit("LevelList");
        browser.Click("song-0");
        browser.Click("play"); browser.Click("play");
        browser.Poll();
        Verify(browser.Play.Attempts == 0 && !browser.View.CanPlay &&
            browser.View.Notice.Contains("Harbor Signal / Original Easy"), "show the requested chart before dispatch");
        browser.Click("song-1"); browser.Poll();
        Verify(browser.Play.Attempts == 0 && browser.View.CanPlay,
            "selecting another song cannot redirect a pending click");
        browser.Click("play"); browser.Poll(); browser.Visit("MainMenu"); browser.Visit("LevelList");
        Verify(browser.Play.Attempts == 0, "leaving the song list cancels the pending click");
        browser.Click("song-0"); browser.Click("play"); browser.Poll();
        original.Dispose();
        using var revised = browser.Publish("harbor", "Replaced", "easy", "Replaced Easy");
        browser.Poll();
        Verify(browser.Play.Attempts == 0 && browser.PreparedRequests == 0, "withdrawal cannot launch a replacement revision");
        browser.Poll(); browser.Click("song-1"); browser.Click("play"); browser.Disable(); browser.Poll(); browser.Poll();
        Verify(browser.Play.Attempts == 0 && browser.PreparedRequests == 0, "disabling the browser cancels pending play");
    });

    internal static void RunStandardBrowserPlayerRetries() => WithResultBrowser(browser =>
    {
        using var song = browser.PublishMany(2);
        var row = song.Snapshot;
        var easy = row.Charts[0];
        var hard = row.Charts[1];
        var easyKey = easy.ScoreKey!;
        var hardKey = hard.ScoreKey!;
        browser.Visit("LevelList");
        browser.WaitForRecords(hardKey);
        var api = browser.BrowserService();
        Verify(easyKey != hardKey && api.ReadScore(easyKey) is { Success: true, Value: null } &&
            api.ReadScore(hardKey) is { Success: true, Value: null }, "both difficulties start without records");
        // Start on the second chart so a retry that falls back to the first cannot pass.
        Verify(api.ShowChart(row.Song, row.Revision, hard.Id).Success && browser.View.ChartIndex == 1,
            "select the non-default difficulty before retrying");
        browser.PlayAfterFrame();
        browser.Visit("Level");
        var original = browser.Play.Observation;
        browser.Play.Capture(new RunFinished(null, null, 811, 1, 10, 0, 0, 0, false, false)
            { EndReason = RunEndReason.Completed });
        browser.Play.PlayerRetry();
        browser.Visit("RizToolbox.LocalRetry");
        Verify(browser.LiveWindows == 0 && original.Read().Error?.Code == ErrorCode.ScopeExpired,
            "follow a result-menu retry without displaying the catalog or keeping the previous handle");
        browser.Visit("Level");
        var interrupted = browser.Play.Observation;
        browser.Play.PlayerRetry();
        // The screen need not have sampled the temporary scene between levels.
        browser.Poll();
        Verify(interrupted.Read().Error?.Code == ErrorCode.ScopeExpired && browser.LiveWindows == 0,
            "release a cancelled pause attempt without waiting for another result");
        var final = new RunFinished(null, null, 555, 0.75, 41, 0, 1, 6, false, false)
            { EndReason = RunEndReason.Completed };
        browser.Play.Capture(final);
        browser.Play.Retire();
        browser.Visit("LevelList");
        Verify(browser.View.LastResult == final, "the card shows the final retry only");
        var hardRecord = browser.View.LocalRecord;
        Verify(hardRecord is { SessionOnly: false, Clears: 2, Best.Score: 811, Best.Miss: 0,
                Latest.Score: 555, Latest.Miss: 6, Latest.EndReason: RunEndReason.Completed } &&
            hardRecord.ScoreKey == hardKey && api.ReadScore(hardKey).Value == hardRecord,
            "a completed retry precursor is counted once while the pause retry contributes nothing");
        Verify(browser.Play.Attempts == 1 && browser.Play.Observation.Read().Error?.Code == ErrorCode.ScopeExpired,
            "the browser never requests an additional launch when following a player retry");

        Verify(api.ShowChart(row.Song, row.Revision, easy.Id).Success && browser.View.ChartIndex == 0 &&
            browser.View.LastResult is null && browser.View.LocalRecord is null &&
            api.ReadScore(easyKey) is { Success: true, Value: null }, "the retry leaves the other difficulty untouched");
        void FinishEasy(long score, int miss, RunEndReason reason)
        {
            browser.PlayAfterFrame();
            browser.Visit("Level");
            browser.Play.Capture(new(null, null, score, 1, 4, 1, 0, miss, reason == RunEndReason.Failed, false)
                { EndReason = reason });
            browser.Play.Retire();
            browser.Visit("LevelList");
        }
        FinishEasy(422, 5, RunEndReason.Completed);
        FinishEasy(900, 7, RunEndReason.Failed);
        var easyRecord = browser.View.LocalRecord;
        Verify(easyRecord is { SessionOnly: false, Clears: 1, Best.Score: 422, Best.Miss: 5,
                Latest.Score: 900, Latest.Miss: 7, Latest.EndReason: RunEndReason.Failed } &&
            easyRecord.ScoreKey == easyKey && api.ReadScore(easyKey).Value == easyRecord &&
            api.ReadScore(hardKey).Value == hardRecord, "a higher failed score only updates the selected chart's latest run");

        browser.Restart();
        browser.WaitForRecords(hardKey);
        var restored = browser.BrowserService();
        Verify(restored.ReadScore(easyKey).Value == easyRecord && restored.ReadScore(hardKey).Value == hardRecord,
            "both complete score records survive browser reactivation");
        Verify(restored.ShowChart(row.Song, row.Revision, easy.Id).Success && browser.View.ChartIndex == 0 &&
            browser.View.LocalRecord == easyRecord && browser.View.LastResult is null, "restore the failed run and its earlier best");
        Verify(restored.ShowChart(row.Song, row.Revision, hard.Id).Success && browser.View.ChartIndex == 1 &&
            browser.View.LocalRecord == hardRecord && browser.View.LastResult is null && browser.Play.Attempts == 3,
            "switch back to the retry record without launching another run");
    }, storage: true);

    internal static void RunStandardBrowserResultCleanup() => WithResultBrowser(browser =>
    {
        using var song = browser.Publish("harbor", "Harbor Signal", "easy", "Original Easy");
        browser.Visit("LevelList");
        browser.Click("song-0");
        browser.PlayAfterFrame();
        var closed = browser.Play.Observation;
        browser.Play.Retire();
        browser.Poll();
        Verify(browser.View.Notice.Contains("本局未记录成绩") && browser.View.LastResult is null
            && closed.Read().Error?.Code == ErrorCode.ScopeExpired, "show a completed observation error and release the handle");

        const int launches = LocalRunSessionRegistry.MaximumProcessSessions + 4;
        LocalRunResultObservation? previous = null;
        for (var index = 0; index < launches; index++)
        {
            browser.PlayAfterFrame();
            Verify(browser.Play.Accepted == index + 2 && browser.Play.OpenSessions == 1,
                "accept each explicit replay without exhausting the result-handle quota");
            if (previous is not null)
                Verify(previous.Read().Error?.Code == ErrorCode.ScopeExpired, "replacing an unpolled result releases the old observation");
            previous = browser.Play.Observation;
            if (index + 1 < launches) browser.Play.Retire();
        }

        var pending = browser.Play.Observation;
        Verify(pending.Read().Error?.Code == ErrorCode.NotReady && browser.PreparedRequests == 1,
            "the final accepted launch still owns its result observation and prepared request");
        browser.Disable();
        Verify(browser.LiveWindows == 0 && pending.Read().Error?.Code == ErrorCode.ScopeExpired && song.IsPublished,
            "disabling the browser releases its window and result while the separate author stays published");
        Verify(browser.Play.OpenSessions == 1 && browser.PreparedRequests == 1,
            "ending the browser's observation leaves the active host run retained");
        browser.Play.Retire();
        Verify(browser.Play.OpenSessions == 0 && browser.PreparedRequests == 0, "ending the host run releases its prepared request");
    });

    internal static void DistinguishCopies() => WithResultBrowser(browser =>
    {
        using var song = browser.Publish("signal", "Signal", "easy", "Easy");
        using var copy = browser.Publish("signal-2", "Signal", "easy", "Easy");
        using var other = browser.Publish("single", "Another song", "easy", "Easy");
        browser.Visit("LevelList");
        Verify(browser.View.Songs.Select(s => s.Title).SequenceEqual(new[] { "[signal] Signal", "[signal-2] Signal", "Another song" }),
            "unchanged song titles stay compact while copies show their IDs");
        browser.Click("song-1");
        browser.Click("favorite");
        browser.Click("favorites-filter");
        Verify(browser.View.Songs.Single() is { Title: "[signal-2] Signal", Favorite: true } &&
            browser.Selected.Song == copy.Snapshot, "only the chosen copy was favorited and its label survived filtering");
        browser.Click("play");
        browser.Poll();
        Verify(browser.View.Notice.Contains("[signal-2]", StringComparison.Ordinal),
            "preparation identifies the copy");
        browser.Poll();
        var observed = browser.Play.Observation;
        browser.Visit("Level");
        song.Dispose();
        browser.Play.Capture(new RunFinished(null, null, 812, 0.8, 1, 2, 3, 4, false, false)
            { EndReason = RunEndReason.Completed });
        browser.Play.Retire();
        Verify(observed.Read().Value?.Song == copy.Snapshot.Song, "dispatch and result belong to the copy");
        browser.Visit("LevelList");
        Verify(browser.View.LastResult?.Score == 812 && browser.Selected.Song == copy.Snapshot && browser.Selected.Title == "Signal",
            "retiring the other copy leaves the exact song and score with no redundant prefix");
    }, storage: true);

    internal static void LongCopyLabels() => WithResultBrowser(browser =>
    {
        const string tail = "a-very-long-common-ending";
        using var first = browser.Publish("a-" + tail, "Repeated", "easy", "Easy");
        using var second = browser.Publish("b-" + tail, "Repeated", "easy", "Easy");
        using var third = browser.Publish("c-" + tail + "-2", "Repeated", "easy", "Easy");
        browser.Visit("LevelList");
        Verify(browser.View.Songs[0].Title != browser.View.Songs[1].Title
            && browser.View.Songs[2].Title.Contains("-2] Repeated", StringComparison.Ordinal),
            "long IDs keep the copy suffix and equal endings are disambiguated");
    });

    private static void WithResultBrowser(Action<ResultBrowser> test, bool storage = false)
    {
        var root = Directory.CreateTempSubdirectory("RizToolbox.CatalogResult.");
        try
        {
            using var fixture = new Fixture(root.FullName);
            var provider = fixture.Contexts["a"];
            using var services = new RizToolbox.Core.Services.InterPluginServiceRegistry(fixture.Main, fixture.Log);
            fixture.Registry.RegisterScoped<IPluginServices>(InterPluginCapabilityIds.Services, c => services.ForPlugin(c));
            string? scoreFile = null;
            if (storage)
            {
                var manager = new RizToolbox.Core.Storage.PluginStorageManager(root.FullName);
                scoreFile = Path.Combine(manager.GetDataDirectory(LocalSongBrowser.Provider), "local-scores.json");
                fixture.Registry.RegisterScoped<IPluginStorageService>(StorageCapabilityIds.Storage, manager.ForPlugin);
            }
            var assetRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "LocalSong");
            using var content = new LocalContentService(fixture.Main, new(owner => owner == provider.PluginId ? assetRoot : null, _ => null));
            content.SetChartParser(new Parser());
            using var play = new ResultDispatch(fixture.Main);
            using var catalog = new LocalCatalogService(fixture.Main, content, fixture.Log, play);
            fixture.Registry.RegisterScoped<ILocalCatalogProviderService>(AudioContentCapabilityIds.LocalCatalog, catalog.ForPlugin);
            fixture.Registry.RegisterScoped<ILocalCatalogSelectionService>(AudioContentCapabilityIds.LocalCatalogSelection, catalog.SelectionForPlugin);
            using var assets = content.BatchForPlugin(provider).RegisterBatch(new[]
            {
                new LocalContentRequest("audio", LocalContentKind.Audio, "wav.pcm16", 1, new(ContentFileArea.Package, "song.wav")),
                new LocalContentRequest("cover", LocalContentKind.Cover, "png.rgba8", 1, new(ContentFileArea.Package, "cover.png")),
                new LocalContentRequest("chart", LocalContentKind.Chart, "rizline.chart.json", 0, new(ContentFileArea.Package, "chart.json"))
            }).Value!;
            Verify(assets is { IsPublished: true }, "register author assets before launching the browser");
            var browser = new LocalCatalogBrowserPlugin();
            Verify(fixture.Host.Register(browser).Success && fixture.Host.Enable(browser.Manifest.Id).Success,
                "start the standalone LOCAL browser");
            test(new ResultBrowser(fixture, catalog, catalog.ForPlugin(provider), provider.PluginId, browser.Manifest.Id, play) { ScoreFile = scoreFile });
        }
        finally { root.Delete(true); }
    }

    private sealed class ResultBrowser
    {
        private readonly Fixture _fixture;
        private readonly LocalCatalogService _catalog;
        private readonly ILocalCatalogProviderService _provider;
        private readonly string _authorId, _browserId;
        private long _sceneGeneration = 1;
        private double _seconds;
        private string _scene = "MainMenu";

        internal ResultBrowser(Fixture fixture, LocalCatalogService catalog, ILocalCatalogProviderService provider,
            string authorId, string browserId, ResultDispatch play)
            => (_fixture, _catalog, _provider, _authorId, _browserId, Play) = (fixture, catalog, provider, authorId, browserId, play);

        internal string? ScoreFile { get; init; }
        internal ResultDispatch Play { get; }
        internal int PreparedRequests => _catalog.PreparedRequestCount;
        internal ILocalSongBrowser BrowserService()
        {
            var provider = _fixture.Contexts[_authorId];
            var registry = provider.GetService<IPluginServices>(InterPluginCapabilityIds.Services).Service!;
            var view = registry.Lookup<ILocalSongBrowser>(LocalSongBrowser.Query);
            Verify(view.Descriptor?.ProviderId == _browserId && view.Service is not null, "publish an SDK-only browser service");
            return view.Service!;
        }

        internal void WaitForRecords(string key)
        {
            var api = BrowserService();
            Verify(SpinWait.SpinUntil(() =>
            {
                Poll();
                return api.ReadScore(key).Error?.Code != ErrorCode.NotReady;
            }, TimeSpan.FromSeconds(5)), "finish the asynchronous LOCAL score read");
        }

        internal void TestManager(string packages)
        {
            var f = _fixture;
            var manager = f.InstallManagement(out var game);
            using var loaded = RizToolbox.Hosting.PluginPackageLoader.LoadDirectory(packages, f.Log);
            Verify(loaded.Diagnostics.Count == 0, "load the independent Creator manager");
            var plugin = loaded.Plugins.Single();
            using var song = PublishMany(16);
            var row = song.Snapshot;
            var key = row.Charts[4].ScoreKey!;
            Visit("LevelList");
            WaitForRecords(key);
            Verify(BrowserService().ShowChart(row.Song, row.Revision, "chart-4").Success, "start on the second chart page");
            PlayAfterFrame();
            Visit("Level");
            Play.Capture(new(null, null, 813, 1, 4, 1, 0, 2, false, false) { EndReason = RunEndReason.Completed });
            Play.Retire();
            Visit("LevelList");
            game.Generation = _sceneGeneration;
            Verify(BrowserService().ShowChart(row.Song, row.Revision, "chart-0").Success, "leave the recorded chart");
            var window = f.Backend.Last;
            Verify(f.Host.Register(plugin).Success && f.Host.Enable(plugin.Manifest.Id).Success, "enable the installed manager");
            void Frame()
            {
                manager.Pump();
                f.Service.Tick();
                f.Events.Publish(new FrameUpdate(_seconds += .1));
            }
            Frame();
            var tab = f.Backend.Windows.Where(w => w.Alive).SelectMany(w => w.Controls)
                .Single(c => c.Alive && c.Definition.UseSettingsTab && c.Text == "模组");
            tab.UsesNativeActivation = true;
            FakeGameChoice Visible(string title)
            {
                var popup = f.Backend.Choice;
                if (popup is not { Alive: true } || !popup.ReadPrompt().Title.StartsWith(title, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Expected active {title}, got {popup?.ReadPrompt().Title}. " +
                        string.Join(" ", f.Log.Messages.TakeLast(5)));
                return popup;
            }
            void Answer(string title, int? index = null, bool cancel = false)
            {
                var popup = Visible(title);
                if (index.HasValue) popup.MenuSelection = index;
                popup.Submitted = cancel ? UiChoiceAnswer.Cancel : UiChoiceAnswer.Confirm;
                Frame(); Frame(); Frame();
                Verify(popup.Disposals == 1, "release popup once");
            }
            void MoveSettings(string scene)
            {
                var old = tab;
                game.Scene = scene;
                game.Generation = _sceneGeneration + 1;
                Visit(scene);
                Frame();
                tab = f.Backend.Windows.Where(w => w.Alive).SelectMany(w => w.Controls)
                    .Single(c => c.Alive && c.Definition.UseSettingsTab && c.Text == "模组");
                tab.UsesNativeActivation = true;
                Verify(!old.Alive && !ReferenceEquals(tab, old) && f.Backend.Choice is not { Alive: true },
                    "release the previous scene's menu and any open popup");
            }
            void Open()
            {
                tab.QueueActivations();
                Frame();
                Answer("模组", 1);
                Answer("本地内容", 0);
                Answer("Many    1/6", 3);
                Answer("Many    2/6", 1);
                Visible("Many · Chart 4");
                var actions = game.Scene == "LevelList" ? new[] { "谱面详情", "本地成绩", "在选曲页定位" }
                    : new[] { "谱面详情", "本地成绩" };
                Verify(f.Backend.LastMenu!.Items.SequenceEqual(actions),
                    "offer only the SDK-supported actions for the chosen difficulty");
            }
            Open();
            Answer("Many · Chart 4", 0);
            Verify(Visible("谱面详情").ReadPrompt().Message.Contains("1000"), "show author metadata");
            Answer("谱面详情");
            Answer("Many · Chart 4", 1);
            var score = Visible("本地成绩").ReadPrompt().Message;
            Verify(score.Contains("813") && score.Contains("Miss 2") && score.Contains("通关 1 次"), "show the recorded difficulty");
            Poll();
            Verify(BrowserService().ShowChart(row.Song, row.Revision, "chart-4").Error?.Code == ErrorCode.Conflict &&
                window.Page is { Disposed: false, Shown.ChartIndex: 0 }, "a prolonged popup keeps the song card and blocks live selection");
            Answer("本地成绩");
            Answer("Many · Chart 4", cancel: true);
            Answer("Many    2/6", 1);
            Answer("Many · Chart 4", 2);
            Verify(window.Page is { Disposed: false, Shown.ChartIndex: 4, Shown.LocalRecord.Best.Score: 813 } &&
                f.Backend.Choice is not { Alive: true } && Play.Attempts == 1, "locate the exact card without auto-playing it");
            foreach (var scene in new[] { "MainMenu", "FakeMainMenu" })
            {
                MoveSettings(scene);
                Open();
                Answer("Many · Chart 4", 1);
                Verify(Visible("本地成绩").ReadPrompt().Message == score && Play.Attempts == 1,
                    "read the same recording without offering or triggering in-game navigation");
            }
            MoveSettings("LevelList");
            Open();
            Disable();
            Verify(f.Host.Enable(_browserId).Success, "reload the service beneath an open prompt");
            Answer("Many · Chart 4", 2);
            Verify(Visible("本地内容").ReadPrompt().Message.Contains("重载"), "reject stale provider generation");
            Answer("本地内容");
            Answer("本地内容", 0);
            song.Dispose();
            using var first = Publish("long-local-song-test-one", "Duplicate", "easy", "Easy");
            using var second = Publish("long-local-song-test-one-2", "Duplicate", "easy", "Easy");
            Answer("Many    1/6", 0);
            Verify(Visible("本地内容").ReadPrompt().Message.Contains("移除"), "reject stale song revision");
            Answer("本地内容");
            Visible("本地内容");
            var copies = f.Backend.LastMenu!.Items;
            Verify(copies.Count == 2 && copies[0] != copies[1] && copies[1].Contains("-2]"), "keep import suffixes in the manager");
            Answer("本地内容", 1);
            Verify(f.Backend.LastMenu!.Items.Single() == "Easy", "avoid repeating identical difficulty labels");
            Answer("Duplicate", 0);
            Answer("Duplicate · Easy", 0);
            Verify(Visible("谱面详情").ReadPrompt().Message.Contains(second.Snapshot.Song.Id), "display the full content identity");
            Verify(f.Host.Disable(plugin.Manifest.Id).Success && BrowserService().ReadScore(key).Error?.Code != ErrorCode.ServiceUnavailable
                && Play.Attempts == 1, "independent manager cleanup cannot start a run or withdraw the library");
            Console.WriteLine("PASS Creator ModManager + LOCAL browser: difficulty, history, focus, locate, both main menus, reload, removal.");
        }

        internal void Restart(Action? whileDisabled = null)
        {
            Disable();
            whileDisabled?.Invoke();
            Verify(_fixture.Host.Enable(_browserId).Success, "restart the browser");
            Visit("LevelList");
        }
        internal int LiveWindows => _fixture.Backend.LiveWindows;
        internal StockSongPage Page => _fixture.Backend.Last.Page is { Disposed: false } page ? page
            : throw new InvalidOperationException("Stock list missing or expired.");
        internal UiSongList View => Page.Shown;
        internal UiSongRow Selected => View.Songs[View.SelectedIndex];

        internal ILocalSongRegistration Publish(string id, string title, string chartId, string chartName)
        {
            var chart = new LocalSongChartRequest(chartId, chartName, new(_authorId, "chart"))
                { Playback = new(0, 1, 1000, chartName, "Test", new(1, 1, 1)) };
            var receipt = _provider.RegisterSong(new(id, title, "Fixture composer",
                new(_authorId, "audio"), new(_authorId, "cover"), new[] { chart }));
            return receipt.Value ?? throw new InvalidOperationException(receipt.Error?.Message);
        }

        internal ILocalSongRegistration PublishMany(int count)
        {
            var charts = Enumerable.Range(0, count).Select(i =>
                new LocalSongChartRequest($"chart-{i}", $"Chart {i}", new(_authorId, "chart"))
                { Playback = new(i % 3, 1, 1000, "5", "Test", new(1, 1, 1)) }).ToArray();
            var receipt = _provider.RegisterSong(new("many", "Many", "Composer", new(_authorId, "audio"), new(_authorId, "cover"), charts));
            return receipt.Value ?? throw new InvalidOperationException(receipt.Error?.Message);
        }

        internal bool Has(string id) => _fixture.Backend.Last.Controls.Any(c => c.Alive && c.Id == id);
        internal void Send(UiSongCommand command)
        {
            Page.Pending = command;
            _fixture.Service.Tick();
        }
        internal void ReplaceCard() { ++_fixture.Backend.SongCanvasGeneration; }
        internal void CardReady(bool value, double elapsed = 2)
        {
            _fixture.Backend.SongSelectReady = value;
            _fixture.Events.Publish(new FrameUpdate(_seconds += elapsed));
        }
        internal NativeControl Control(string id) => _fixture.Backend.Last.Controls.Single(control => control.Alive && control.Id == id);

        internal void Click(string id)
        {
            if (id == "play") { Send(new(UiSongCommandKind.Play)); return; }
            if (id == "favorite") { Send(new(UiSongCommandKind.Favorite)); return; }
            if (id == "back") { Send(new(UiSongCommandKind.Return)); return; }
            if (id.StartsWith("song-", StringComparison.Ordinal))
            {
                var index = int.Parse(id.AsSpan(5));
                var offset = Enumerable.Range(-3, 10).Single(i =>
                    NativeUiInputBackend.SongRowIndex(View.Songs.Count, View.SelectedIndex, i) == index);
                Send(new(UiSongCommandKind.Select, offset));
                return;
            }
            var control = Control(id);
            control.UsesNativeActivation = true;
            control.QueueActivations();
            _fixture.Service.Tick();
        }

        internal void Poll() => _fixture.Events.Publish(new FrameUpdate(_seconds += 2));

        internal void PlayAfterFrame()
        {
            var before = Play.Attempts;
            Click("play");
            Poll();
            Verify(Play.Attempts == before, "wait a frame for the preparation notice");
            Poll();
            Verify(Play.Attempts == before + 1, "dispatch the pending play once");
        }

        internal bool OfficialPage => LiveWindows == 1 && Has("open-local") && !Has("favorites-filter") &&
            _fixture.Backend.Last.Page is not { Disposed: false };

        internal void EnterNativeScene(string scene)
        {
            _fixture.Backend.SceneIdentity = $"{++_sceneGeneration}:{scene}";
            _fixture.Service.Tick();
        }

        internal void ReportScene(string scene)
        {
            _fixture.Events.Publish(new GameSceneChanged(_scene, scene) { SceneGeneration = _sceneGeneration });
            _scene = scene;
            Poll();
        }

        internal void Visit(string scene)
        {
            EnterNativeScene(scene);
            ReportScene(scene);
            if (scene == "LevelList" && Has("open-local") && _fixture.Backend.Last.Page is not { Disposed: false }) Click("open-local");
        }

        internal void PublishUnrelatedResult() => _fixture.Events.Publish(
            new RunFinished("official-run", "official-chart", 999_999, 1, 99, 99, 0, 0, false, false)
                { AssociatedWithObservedStart = true, EndReason = RunEndReason.Completed });

        internal void Disable() => Verify(_fixture.Host.Disable(_browserId).Success, "disable the standalone browser");
    }

    private sealed class ResultDispatch : ILocalRunPlayDispatcher, IDisposable
    {
        private readonly LocalRunSessionRegistry _sessions;
        private LocalRunSessionRegistry.SessionHandle? _active;
        private LocalRunResultObservation? _observation;
        private long _metadataIdentity;

        internal ResultDispatch(IMainThreadDispatcher main) => _sessions = new(main);
        internal int Attempts { get; private set; }
        internal int Accepted { get; private set; }
        internal bool Refuse { get; set; }
        internal int OpenSessions => _sessions.UnretiredSessionCount;
        internal LocalRunResultObservation Observation => _observation
            ?? throw new InvalidOperationException("The browser did not request an observation of its accepted LOCAL run.");

        public Result RequestPlay(LocalPlayRequest request, CancellationToken cancellationToken)
        {
            Attempts++;
            cancellationToken.ThrowIfCancellationRequested();
            LocalChartPlaybackMetadataValidation.Require(request);
            if (Refuse) return Result.Fail(new(ErrorCode.NotReady, "waiting for song card", Retryable: true));
            Verify(_active is null, "finish the previously accepted fixture run before starting another");
            var selection = request.Selection;
            var retained = request.Retain();
            _metadataIdentity += 4;
            try
            {
                _active = _sessions.RegisterPrepared(new(selection.Song.Song, selection.Song.Revision, selection.Chart.Id),
                    _metadataIdentity, retained, request.ResultObservation);
            }
            catch { retained.Dispose(); throw; }
            _observation = request.ResultObservation;
            var commit = _sessions.BeginCommit(_active);
            _sessions.BindPendingController(commit, _metadataIdentity + 1, new FixtureRoot());
            _sessions.Commit(commit);
            Accepted++;
            return Result.Ok();
        }

        internal void PlayerRetry()
        {
            var prior = _sessions.Read(_active!).Identity;
            var retry = Observation.StartPlayerRetry() ?? throw new InvalidOperationException("Missing player retry.");
            Retire();
            _metadataIdentity += 4;
            _observation = retry;
            _active = _sessions.RegisterPrepared(new(prior.Song, prior.SongRevision, prior.ChartId),
                _metadataIdentity, new FixtureRoot(), retry);
            var commit = _sessions.BeginCommit(_active);
            _sessions.BindPendingController(commit, _metadataIdentity + 1, new FixtureRoot());
            _sessions.Commit(commit);
        }

        internal void Capture(RunFinished result)
        {
            var run = _active ?? throw new InvalidOperationException("No fixture run to capture.");
            var claim = _sessions.TryClaimResult(run);
            Verify(claim.Kind == LocalRunResultClaimKind.InvokeOnce, "capture once on the accepted fixture run");
            _sessions.CompleteResult(claim.Claim!, _metadataIdentity + 2, _metadataIdentity, result, new FixtureRoot());
        }

        internal void Retire()
        {
            if (_active is not { } run) return;
            _sessions.BeginReturn(run);
            var verified = _sessions.VerifyConsumersEnded(run, new FixtureConsumersEnded());
            Verify(verified is not null && _sessions.Close(run, verified), "retire the fixture's prepared run");
            _active = null;
        }

        public void Dispose() => Retire();

        private sealed class FixtureRoot : IDisposable { public void Dispose() { } }
        private sealed class FixtureConsumersEnded : ILocalRunConsumersEndedVerifier
        {
            public bool Verify(LocalRunRetirementRequest request, out string evidence)
            {
                evidence = "Controlled fixture owners ended.";
                return true;
            }
        }
    }
}
