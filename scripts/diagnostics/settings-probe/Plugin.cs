using RizToolbox.Sdk;

namespace ReloadCheck;

// Built inside an extracted author kit by Test-ManagedReload -WithSettings.
// Only read the settings. Never log the user's values. The optional chart
// check uses the same public service as the mod manager, without requesting play.
public sealed class Plugin : IRizPlugin
{
    public PluginManifest Manifest => new("fixture.live-reload", new(0, 1, 0), new(1, 8, 0),
        MaxSdkExclusive: new(2, 0, 0), RequiredCapabilities: new[]
        {
            GameSettingsCapabilityIds.Changes,
#if AT_LEVEL_LIST
            GameLifecycleCapabilityIds.Lifecycle, UiInputCapabilityIds.Navigation,
#if SHOW_LOCAL_CHART
            AudioContentCapabilityIds.LocalCatalog, InterPluginCapabilityIds.Services,
#elif DEVELOPER_PAGES
            UiInputCapabilityIds.Actions, InterPluginCapabilityIds.Services,
#endif
#endif
        });

    public void Enable(IPluginContext context)
    {
        var settings = context.GetService<IGameSettingsChangeService>(GameSettingsCapabilityIds.Changes).Service
            ?? throw new InvalidOperationException("Settings changes unavailable.");
        var initial = settings.GetSnapshot().Value ?? throw new InvalidOperationException("No initial settings.");
        Check(initial);
        var revision = initial.Revision;
        int initialCount = 0;
        var changes = settings.Subscribe(change =>
        {
            Check(change.Snapshot);
            if (change.Snapshot.SessionId != initial.SessionId) throw new InvalidOperationException("Stale provider.");
            if (change.IsInitial)
            {
                if (++initialCount != 1 || change.ChangedIds.Count != 0 || change.Snapshot.Revision != revision)
                    throw new InvalidOperationException("Bad initial settings notification.");
            }
            else if (change.Snapshot.Revision != ++revision || change.ChangedIds.Count == 0)
                throw new InvalidOperationException("Incomplete settings change.");
        });
        if (!changes.Success || initialCount != 1) throw new InvalidOperationException("Missing initial notification.");

#if AT_LEVEL_LIST
        if (!Environment.GetCommandLineArgs().Contains("--riztoolbox-settings-fixture=__TEST_SESSION__"))
            throw new InvalidOperationException("Requires the matching isolated session.");
#if SHOW_LOCAL_CHART
        var catalog = context.GetService<ILocalCatalogProviderService>(AudioContentCapabilityIds.LocalCatalog).Service!;
        var peers = context.GetService<IPluginServices>(InterPluginCapabilityIds.Services).Service!;
#elif DEVELOPER_PAGES
        var panel = new PanelProbe(context);
#endif
        var lifecycle = context.GetService<IGameLifecycleService>(GameLifecycleCapabilityIds.Lifecycle).Service!;
        var navigation = context.GetService<IGameNavigationService>(UiInputCapabilityIds.Navigation).Service!;
        bool continued = false, opened = false;
        long? observedScene = null;
        double ready = 0;
#if OPEN_SETTINGS
        double? requestedAt = null;
        long beforeRevision = 0;
#endif
#endif
        double next = 0;
        IDisposable? poll = null;
        poll = context.Events.Subscribe<FrameUpdate>(frame =>
        {
            if (frame.ElapsedSeconds < next) return;
            next = frame.ElapsedSeconds + .25;
            var location = "";
#if AT_LEVEL_LIST
            if (lifecycle.GetSnapshot().Value is not { ScenesAvailable: true, RunId: null } state) return;
            if (state.Scene == "GameStart" && !continued)
            {
                continued = navigation.Navigate("game.title.continue").Success;
                return;
            }
            if (state.Scene is "MainMenu" or "FakeMainMenu" && !opened)
            {
                opened = navigation.Navigate("game.main-menu.open-official-level-list").Success;
                return;
            }
            if (state.Scene != "LevelList") return;
            if (observedScene != state.SceneGeneration)
            {
                observedScene = state.SceneGeneration;
                ready = frame.ElapsedSeconds + 4;
                return;
            }
            if (frame.ElapsedSeconds < ready) return;
#endif
            var current = settings.GetSnapshot().Value;
            if (current is null || current.ObservedAtUtc <= initial.ObservedAtUtc) return;
            Check(current);
            if (current.SessionId != initial.SessionId || current.Revision != revision)
                throw new InvalidOperationException("Notification and current settings disagree.");
#if AT_LEVEL_LIST
            int writable = current.Values.Count(x => x.Descriptor.OverrideAvailable);
#if DEVELOPER_PAGES
            if (!panel.Advance(frame.ElapsedSeconds)) return;
            location = $" panel={panel.Generation} pages=9 f10=1";
#endif
#if SHOW_LOCAL_CHART
            var song = catalog.Read().Value?.Songs.SingleOrDefault(s =>
                s.Song.Namespace == "sample.local-library" && s.Song.Id == "tide-signal");
            var view = peers.Lookup<ILocalSongBrowser>(LocalSongBrowser.Query);
            if (song is null || view is not { Available: true, Descriptor.ProviderId: LocalSongBrowser.Provider, Service: { } browser })
            {
                if (frame.ElapsedSeconds - ready < 15) return;
                throw new InvalidOperationException("No installed song or published song browser.");
            }
            var stale = browser.ShowChart(song.Song, song.Revision + 1, "easy");
            if (stale.Error?.KnownCode == ErrorCode.NotReady && frame.ElapsedSeconds - ready < 15) return;
            if (stale.Error?.KnownCode != ErrorCode.TargetExpired)
                throw new InvalidOperationException("Expected stale chart refusal. " + stale.Error?.Message);
            var show = browser.ShowChart(song.Song, song.Revision, "easy");
            if (!show.Success) throw new InvalidOperationException("Stock chart view failed. " + show.Error?.Message);
            location = " tide-signal/easy";
#endif
#if OPEN_SETTINGS
            if (requestedAt is null)
            {
                if (writable != 0) throw new InvalidOperationException("The original panel must start closed.");
                beforeRevision = current.Revision;
                requestedAt = frame.ElapsedSeconds;
                var openedPanel = navigation.Navigate("game.level-list.open-settings");
                if (!openedPanel.Success) throw new InvalidOperationException("Settings navigation: " + openedPanel.Error?.Message);
                return;
            }
            if (writable != 4 || current.Revision <= beforeRevision)
            {
                if (frame.ElapsedSeconds - requestedAt > 12)
                    throw new InvalidOperationException("Stock button returned without four sliders: " +
                        current.Values.FirstOrDefault(x => !x.Descriptor.OverrideAvailable)?.Descriptor.OverrideUnavailableReason);
                return;
            }
            location = " opened-once";
#endif
            location += $" LevelList generation={observedScene} writable={writable}";
#endif
            context.Log.Log(LogLevel.Info, $"__ACTIVATION__{location} settings={current.Values.Count} provider={current.SessionId} revision={revision}");
            poll?.Dispose();
        });
    }

    private static void Check(GameSettingsSnapshot snapshot)
    {
        var expected = new[] { "hitfx-volume", "master-volume", "music-volume", "uise-volume" };
        if (!snapshot.Values.Select(row => row.Descriptor.Id).SequenceEqual(expected.Select(id => "rizline.audio." + id))
            || snapshot.Values.Any(row => !row.Descriptor.ReadAvailable || !float.IsFinite(row.Value)
                || row.ObservedAtUtc != snapshot.ObservedAtUtc))
            throw new InvalidOperationException("The live settings snapshot is incomplete.");
    }

    public void Disable() { }
}
