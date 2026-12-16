using RizToolbox.Sdk;

namespace SettingsRestore;

// Compiled against the extracted author kit. Enabled only after the stock page
// is observed. Use a single frame so no user interaction is needed to restore.
public sealed class Plugin : IRizPlugin
{
    private const string Id = "fixture.settings-restore";
    private const string Test = "__TEST_SESSION__";
    public PluginManifest Manifest => new(Id, new(0, 1, 0), new(1, 8, 0), new(2, 0, 0),
        RequiredCapabilities: new[] { GameSettingsCapabilityIds.Read, GameSettingsCapabilityIds.Override, GameLifecycleCapabilityIds.Lifecycle });

    public void Enable(IPluginContext context)
    {
        context.MainThread.VerifyAccess();
        if (!Environment.GetCommandLineArgs().Contains("--riztoolbox-settings-fixture=" + Test))
            throw new InvalidOperationException("Requires a matching isolated test session.");
        var life = context.GetService<IGameLifecycleService>(GameLifecycleCapabilityIds.Lifecycle).Service!;
        var read = context.GetService<IGameSettingsReadService>(GameSettingsCapabilityIds.Read).Service!;
        var write = context.GetService<IGameSettingsOverrideService>(GameSettingsCapabilityIds.Override).Service!;
        if (life.GetSnapshot().Value is not { Scene: "LevelList", RunId: null } scene)
            throw new InvalidOperationException("Expected the stock song list outside gameplay.");
        var before = ReadAll();
        // Never increase or unmute a channel, and do not touch the master volume.
        var row = new[] { "uise", "hitfx", "music" }
            .Select(name => before.Single(r => r.Descriptor.Id == "rizline.audio." + name + "-volume"))
            .FirstOrDefault(r => r.Value >= .03f && r.Descriptor.Minimum <= r.Value - .02f)
            ?? throw new InvalidOperationException("No enabled non-master volume with room to lower it.");
        string id = row.Descriptor.Id;
        var state = write.Describe(id).Value;
        if (state is not { Valid: true, Holders.Count: 0 } || !Same(state.Baseline, row.Value))
            throw new InvalidOperationException("Setting is already owned or has a stale baseline.");

        // Check the setter, its replacement and the release against independent
        // getter calls, never against just the requested override.
        float first = row.Value - .01f, second = row.Value - .02f;
        var attempt = write.Override(new(id, first));
        using (var lease = attempt.Value ?? throw new InvalidOperationException("Setting override refused: " + attempt.Error?.Code))
        {
            if (!lease.IsActive || lease.OwnerId != Id || lease.SettingId != id)
                throw new InvalidOperationException("Unexpected override ownership.");
            Verify(first, true);
            if (!lease.SetValue(second).Success) throw new InvalidOperationException("Setting update failed.");
            Verify(second, true);
        }
        Verify(row.Value, false);
        if (life.GetSnapshot().Value is not { Scene: "LevelList", RunId: null } end
            || end.SessionId != scene.SessionId || end.SceneGeneration != scene.SceneGeneration)
            throw new InvalidOperationException("The scene changed during verification.");
        context.Log.Log(LogLevel.Info, $"restored-{Test} generation={scene.SceneGeneration} checked=4 writes=2 holders=0");

        IReadOnlyList<GameFloatSettingValue> ReadAll()
        {
            var all = read.GetSettings().Value;
            if (all?.Count != 4 || all.Any(x => !x.Descriptor.OverrideAvailable || !float.IsFinite(x.Value)
                || x.Descriptor.Minimum is not float min || x.Descriptor.Maximum is not float max
                || !float.IsFinite(min) || !float.IsFinite(max) || x.Value < min || x.Value > max))
                throw new InvalidOperationException("Missing live slider limits.");
            return all;
        }
        void Verify(float value, bool held)
        {
            var current = ReadAll();
            foreach (var original in before)
            {
                var after = current.Single(x => x.Descriptor.Id == original.Descriptor.Id);
                if (after.Descriptor != original.Descriptor || !Same(after.Value, after.Descriptor.Id == id ? value : original.Value))
                    throw new InvalidOperationException("Volume readback or slider limits changed unexpectedly.");
            }
            var snapshot = write.Describe(id).Value;
            if (snapshot is not { Valid: true, LastError: null } || !Same(snapshot.Baseline, row.Value)
                || !Same(snapshot.Effective, value) || snapshot.Holders.Count != (held ? 1 : 0)
                || held && snapshot.Holders.Single() is not { Owner: Id, Winner: true })
                throw new InvalidOperationException("Override ownership or release did not match the game.");
        }
    }
    private static bool Same(float x, float y) => BitConverter.SingleToInt32Bits(x) == BitConverter.SingleToInt32Bits(y);
    public void Disable() { }
}
