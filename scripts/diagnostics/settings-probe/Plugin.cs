using RizToolbox.Sdk;

namespace ReloadCheck;

// Built inside an extracted author kit by Test-ManagedReload -WithSettings.
// Only a read-only subscription is requested. Never log the user's values.
public sealed class Plugin : IRizPlugin
{
    public PluginManifest Manifest => new("fixture.live-reload", new(0, 1, 0), new(1, 8, 0),
        MaxSdkExclusive: new(2, 0, 0), RequiredCapabilities: new[] { GameSettingsCapabilityIds.Changes });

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

        double next = 0;
        IDisposable? poll = null;
        poll = context.Events.Subscribe<FrameUpdate>(frame =>
        {
            if (frame.ElapsedSeconds < next) return;
            next = frame.ElapsedSeconds + .25;
            var current = settings.GetSnapshot().Value;
            if (current is null || current.ObservedAtUtc <= initial.ObservedAtUtc) return;
            Check(current);
            if (current.SessionId != initial.SessionId || current.Revision != revision)
                throw new InvalidOperationException("Notification and current settings disagree.");
            context.Log.Log(LogLevel.Info, $"__ACTIVATION__ settings={current.Values.Count} provider={current.SessionId} revision={revision}");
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
