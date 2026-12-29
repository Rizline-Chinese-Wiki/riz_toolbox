using RizToolbox.Sdk;

#if SHARED_VOLUME_HOST
namespace ReloadCheck;

internal sealed class SharedVolumeHost : IPluginDataService
{
    private readonly ModContext _context;
    private SharedVolumeHost(ModContext context) => _context = context;

    // The first mod opens the stock settings page. Resolve its optional override
    // service only when the second mod calls back with its low layer in place.
    internal static void Publish(ModContext context)
    {
        VolumeCheck.RequireFixture(context, VolumeCheck.Host);
        if (!context.Mods.Publish<IPluginDataService>(VolumeCheck.Service, new(1, 0), new SharedVolumeHost(context)).Success)
            throw new InvalidOperationException("Could not publish the shared volume check.");
    }

    public OperationResult<ServiceData> Invoke(ServiceRequest request)
    {
        if (request is not { Operation: VolumeCheck.Operation, Arguments: null })
            return OperationResult<ServiceData>.Fail(ErrorCode.InvalidArgument, "Unexpected volume check request.");
        new VolumeCheck(_context).WithLayer(2);
        return OperationResult<ServiceData>.Ok(new("released"));
    }
}
#else
namespace SharedVolume;

public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext context)
    {
        VolumeCheck.RequireFixture(context, VolumeCheck.Client);
        var view = context.Mods.Lookup<IPluginDataService>(new(VolumeCheck.Service, new(1, 0), new(2, 0)));
        if (view is not { Available: true, Descriptor.ProviderId: VolumeCheck.Host, Service: { } host })
            throw new InvalidOperationException("The shared volume provider is unavailable.");
        var check = new VolumeCheck(context);
        check.WithLayer(1, () =>
        {
            var reply = host.Invoke(new(VolumeCheck.Operation));
            if (!reply.Success || reply.Value?.Value != "released")
                throw new InvalidOperationException("The upper volume layer was not verified.");
        });
        context.Log.Log(LogLevel.Info,
            $"shared-volume-{VolumeCheck.Test} generation={check.Scene.SceneGeneration} checked=4 layers=2 holders=0");
    }
}
#endif

// Both SDK packages compile this helper independently. No values or lease
// references cross the service boundary. Both leases end in the same call stack.
internal sealed class VolumeCheck
{
    internal const string Test = "__TEST_SESSION__";
    internal const string Host = "fixture.live-reload", Client = "fixture.shared-volume";
    internal const string Service = "fixture.shared-volume.check", Operation = "check-" + Test;
    private const string Target = "rizline.audio.uise-volume";
    private static readonly string[] Ids =
        { Target, "rizline.audio.hitfx-volume", "rizline.audio.master-volume", "rizline.audio.music-volume" };
    private readonly ModContext _context;
    private readonly IReadOnlyList<GameFloatSettingValue> _original;
    internal GameLifecycleSnapshot Scene { get; }

    internal static void RequireFixture(ModContext context, string owner)
    {
        context.MainThread.VerifyAccess();
        if (context.Id != owner || !Guid.TryParseExact(Test, "N", out _) ||
            !Environment.GetCommandLineArgs().Contains("--riztoolbox-settings-fixture=" + Test))
            throw new InvalidOperationException("Requires the matching isolated settings fixture.");
    }

    internal VolumeCheck(ModContext context)
    {
        _context = context;
        Scene = ReadScene();
        var read = context.Optional<IGameSettingsReadService>(GameSettingsCapabilityIds.Read).Service;
        var rows = read?.GetSettings().Value;
        if (rows?.Count != Ids.Length || rows.Any(x => !x.Descriptor.ReadAvailable || !x.Descriptor.OverrideAvailable ||
            !float.IsFinite(x.Value) || x.Descriptor.Minimum is not float min || x.Descriptor.Maximum is not float max ||
            !float.IsFinite(min) || !float.IsFinite(max) || x.Value < min || x.Value > max))
            throw new InvalidOperationException("Expected four live settings sliders.");
        _original = rows;
    }

    private GameLifecycleSnapshot ReadScene() =>
        _context.Lifecycle.GetSnapshot().Value is { ScenesAvailable: true, Scene: "LevelList", RunId: null } scene
            ? scene : throw new InvalidOperationException("Expected the song list outside gameplay.");

    internal void WithLayer(int layers, Action? nested = null)
    {
        var overrides = _context.Optional<IGameSettingsOverrideService>(GameSettingsCapabilityIds.Override).Service
            ?? throw new InvalidOperationException("The live setting override service is unavailable.");
        var value = _original.Single(x => x.Descriptor.Id == Target).Value;
        Verify(layers - 1);
        using (var lease = overrides.Override(new(Target, value, layers == 1 ? 10 : 20)).Value
            ?? throw new InvalidOperationException("The same-value volume lease was refused."))
        {
            if (!lease.IsActive || lease.OwnerId != _context.Id || lease.SettingId != Target)
                throw new InvalidOperationException("Unexpected volume lease ownership.");
            Verify(layers);
            if (nested != null) { nested(); Verify(layers); }
        }
        Verify(layers - 1);
    }

    private void Verify(int layers)
    {
        var scene = ReadScene();
        if (scene.SessionId != Scene.SessionId || scene.SceneGeneration != Scene.SceneGeneration)
            throw new InvalidOperationException("The settings scene changed during verification.");
        var rows = _context.Developer.ReadVolumes().Value;
        if (rows?.Count != Ids.Length) throw new InvalidOperationException("Incomplete developer volume snapshot.");
        foreach (var id in Ids)
        {
            var original = _original.Single(x => x.Descriptor.Id == id).Value;
            var row = rows.Single(x => x.Id == id);
            int count = id == Target ? layers : 0;
            bool Has(string owner, int priority, bool winner) => row.Holders.Any(h => h.Owner == owner &&
                h.Priority == priority && h.Winner == winner && h.Strategy == MutationStrategy.PriorityOverride &&
                Same(h.Candidate, original));
            if (!Same(row.Current, original) || !Same(row.Baseline, original) || !Same(row.Effective, original) ||
                row.Holders.Count != count || count >= 1 && !Has(Client, 10, count == 1) || count == 2 && !Has(Host, 20, true))
                throw new InvalidOperationException("A volume or its priority layers changed unexpectedly.");
        }
    }

    private static bool Same(float? actual, float expected) =>
        actual is float value && BitConverter.SingleToInt32Bits(value) == BitConverter.SingleToInt32Bits(expected);
}
