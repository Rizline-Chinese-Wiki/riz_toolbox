using RizToolbox.Adapter;
using RizToolbox.Adapter.Settings;
using RizToolbox.Core;
using RizToolbox.Sdk;

// Native getters/setters are controlled. Both providers use their production
// ownership paths and receive the very same plugin scope, as in the adapter.
internal static class SharedScopeRestoration
{
    internal static void Cycles() => Exercise(false);
    internal static void FailedActivation() => Exercise(true);

    private static readonly ResourceColor Low = new(.2f, .3f, .4f);
    private static readonly ResourceColor High = new(.7f, .6f, .5f);

    private static void Exercise(bool fail)
    {
        using var main = new MainThreadDispatcher();
        var logger = new TestLogger();
        var backend = new FakeBackend();
        var image = new Image();
        using var settings = new GameSettingsService(main, logger, backend);
        using var resources = new GameResourceService(main, logger, image);
        using var host = new PluginHost(new(new("test", "test", "test", "test")), main, new EventHub(logger), logger);
        Require(settings.Refresh().Success && resources.Refresh(true) == 1, "Initial discovery failed.");
        var leases = new List<IGameSettingLease>();

        void Install(string id, int priority, float volume, ResourceColor color)
        {
            var plugin = new Probe(id, context =>
            {
                var setting = settings.OverrideForPlugin(context).Override(new("music", volume, priority));
                Require(setting.Success, setting.Error?.Message);
                leases.Add(setting.Value!);
                var tint = resources.ForPlugin(context).OverrideColor(new(Image.Key, color, priority));
                Require(tint.Success, tint.Error?.Message);
                if (fail && color == High)
                    throw new InvalidOperationException("Stop after acquiring both layers");
            });
            Require(host.Register(plugin).Success, "Plugin registration failed.");
        }

        void Verify(float volume, ResourceColor color)
        {
            Require(backend.Values["music"] == volume && image.Color == color, "Mismatched setting or UI layer.");
            Require(image.Live == 1, "Duplicate or missing UI root.");
        }

        Install("low", 10, .2f, Low);
        Install("high", 20, .4f, High);
        for (int i = 0; i < (fail ? 1 : 20); i++)
        {
            leases.Clear();
            var baseline = backend.Values["music"];
            var original = image.Color;
            Require(host.Enable("low").Success, "Low activation failed.");
            Verify(.2f, Low);
            Require(host.Enable("high").Success != fail && leases.Count == 2, "Unexpected second activation.");
            if (fail)
            {
                Verify(.2f, Low);
                Require(!leases[1].IsActive && leases[0].IsActive, "Failed activation leaked or revoked a neighbor.");
                Require(host.Disable("low").Success, "Low stop failed.");
            }
            else
            {
                Verify(.4f, High);
                // An external edit must become the new baseline, even when the
                // settings UI disappears before either plugin is stopped.
                baseline = backend.Values["music"] = .5f + .01f * i;
                original = image.Color = new(.1f, .2f, baseline);
                Require(settings.Refresh().Success && resources.Refresh(true) == 1, "External change refresh failed.");
                Verify(.4f, High);
                backend.UiReady = false;
                Require(!settings.RefreshRanges().Success, "Missing settings UI allowed a new override.");
                bool highFirst = i % 2 == 0;
                Require(host.Disable(highFirst ? "high" : "low").Success, "First stop failed.");
                Verify(highFirst ? .2f : .4f, highFirst ? Low : High);
                Require(host.Disable(highFirst ? "low" : "high").Success, "Second stop failed.");
                backend.UiReady = true;
                Require(settings.RefreshRanges().Success, "Settings UI did not recover.");
            }
            Verify(baseline, original);
            Require(leases.All(x => !x.IsActive && x.SetValue(.1f).Error?.Code == ErrorCode.ScopeExpired),
                "A stopped scope still controls the setting.");
            Require(host.GetResourceCounts().All(x => x.Scopes == 0 && x.RetainedOwnedResources == 0 && x.CachedServiceViews == 0),
                "Stopped plugin retained resources.");
        }
        resources.Dispose();
        Require(image.Live == 0, "UI provider leaked a root.");
    }

    private static void Require(bool ok, string? message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private sealed class Image : IGameColorBackend
    {
        internal const string Key = "game.ui/image/fixture/color";
        internal ResourceColor Color = new(1, 1, 1);
        internal int Live;

        public IEnumerable<GameColorCandidate> Discover(int maximumScanned)
        {
            yield return new("fixture", "game.ui/image/fixture", new(Scene: "Menu", Active: true),
                new[] { Key }, () => Color, value => Color = value, () => true, () => true, () => new Root(this));
        }

        private sealed class Root : IDisposable
        {
            private readonly Image _image;
            internal Root(Image image) { _image = image; image.Live++; }
            public void Dispose() => _image.Live--;
        }
    }
}
