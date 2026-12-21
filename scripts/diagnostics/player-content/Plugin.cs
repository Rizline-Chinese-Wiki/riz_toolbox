using RizToolbox.Sdk;

namespace PlayerFlow;

// An ordinary Creator project. Only the runner's isolated, tagged sessions
// may navigate or propose changes. File installation stays outside the game.
public sealed class Plugin : RizMod
{
    private const string Tag = "__TEST_SESSION__";
    private const string Sample = "fixture.inbox-sample";
    private ModContext _ctx = null!;
    private IEnumerator<string>? _steps;

    public override void OnEnable(ModContext ctx)
    {
        if (!Environment.GetCommandLineArgs().Contains("--riztoolbox-settings-fixture=" + Tag)) return;
        _ctx = ctx;
        _steps = Run().GetEnumerator();
        double next = 0;
        ctx.Events.Subscribe<FrameUpdate>(frame =>
        {
            if (_steps == null || frame.ElapsedSeconds < next) return;
            next = frame.ElapsedSeconds + .2;
            try
            {
                if (!_steps.MoveNext()) OnDisable();
            }
            catch (Exception error)
            {
                Say("FAILED " + error.Message);
                OnDisable();
                throw;
            }
        });
    }

    public override void OnDisable() { _steps?.Dispose(); _steps = null; }
    private void Say(string text) => _ctx.Log.Log(LogLevel.Info, Tag + " " + text);
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }
    private static T Done<T>(Task<OperationResult<T>> task) where T : class
    {
        var reply = task.GetAwaiter().GetResult();
        return reply.Success && reply.Value != null ? reply.Value :
            throw new InvalidOperationException(reply.Error?.Message ?? "No response.");
    }

    private IEnumerable<string> Run()
    {
        var inbox = _ctx.Packages;
        var query = inbox.QueryAsync();
        while (!query.IsCompleted) yield return "inbox";
        var catalog = Done(query);
        var installed = catalog.ManagedMods.SingleOrDefault(x => x.Id == Sample);
        var change = installed?.Version.ToString() switch
        {
            null => PackageChange.Import,
            "0.1.0" => PackageChange.Update,
            "0.2.0" => PackageChange.Remove,
            _ => throw new InvalidOperationException("Unexpected test package version.")
        };
        Check(catalog.Pending.Count == 0 && catalog.Skipped == 0, "Unclean inbox.");
        var zip = change == PackageChange.Remove ? null :
            catalog.Archives.Single(x => x.Name == (change == PackageChange.Import ? "first.zip" : "second.zip"));

        // A first proposal must be reversible, and a duplicate must not be queued.
        var proposal = inbox.RequestAsync(change, zip, installed);
        while (!proposal.IsCompleted) yield return "request";
        var previous = Done(proposal);
        var duplicate = inbox.RequestAsync(change, zip, installed);
        while (!duplicate.IsCompleted) yield return "duplicate";
        Check(duplicate.Result.Error?.KnownCode == ErrorCode.Conflict, "Duplicate proposal was not refused.");
        var withdraw = inbox.WithdrawAsync(previous);
        while (!withdraw.IsCompleted) yield return "withdraw";
        Check(Done(withdraw) == previous, "Wrong proposal withdrawn.");
        proposal = inbox.RequestAsync(change, zip, installed);
        while (!proposal.IsCompleted) yield return "retry";
        var accepted = Done(proposal);
        query = inbox.QueryAsync();
        while (!query.IsCompleted) yield return "readback";
        var after = Done(query);
        Check(accepted.Id != previous.Id && accepted.RequestedBy == _ctx.Id && after.Pending.Single() == accepted &&
            after.ManagedMods.SequenceEqual(catalog.ManagedMods), "Request changed installation or did not persist.");
        Say($"pending {change} {accepted.Id:N}");
        if (change == PackageChange.Remove)
        {
            var own = catalog.ManagedMods.Single(m => m.Id == _ctx.Id);
            var release = inbox.RequestAsync(PackageChange.Remove, null, own);
            while (!release.IsCompleted) yield return "retire";
            Check(Done(release).Target == own, "Missing fixture release request.");
        }
        if (change == PackageChange.Import)
        {
            foreach (string step in Menu()) yield return step;
        }
        Say("complete " + change);
    }

    private string? Scene()
    {
        var state = _ctx.Lifecycle.GetSnapshot().Value;
        Check(state?.RunId == null, "No chart should start during content review.");
        return state?.ScenesAvailable == true ? state.Scene : null;
    }

    private IEnumerable<string> Menu()
    {
        bool continued = false;
        while (Scene() is not ("MainMenu" or "FakeMainMenu"))
        {
            if (!continued && Scene() == "GameStart")
                continued = _ctx.Navigation.Navigate("game.title.continue").Success;
            yield return "title";
        }

        var service = new ServiceQuery("basic.theme.library", new(1, 0), new(2, 0));
        for (int i = 0; i < 100; ++i)
        {
            var view = _ctx.Mods.Lookup<IPluginDataService>(service);
            if (view is { Available: true, Descriptor.ProviderId: "basic.theme", Service: { } library } &&
                library.Invoke(new("list")).Value is { Value: "flow-pink", Fields.Count: 2 })
            {
                var keys = _ctx.GameResources.GetTargets().Value;
                var key = keys?.FirstOrDefault(t => t.Key.StartsWith("game.menu/button/", StringComparison.Ordinal))?.Key;
                var handle = key == null ? null : _ctx.Targets.Resolve<ResourceColor>(new(key)).Target;
                if (handle != null && Matches(handle, new(1, 0, 1)))
                {
                    Say("theme pink " + key);
                    Check(library.Invoke(new("select", new Dictionary<string, string> { ["id"] = "flow-cyan" }))
                        .Value?.Value == "flow-cyan", "Theme selection refused.");
                    for (int wait = 0; wait < 75 && !Matches(handle, new(0, 1, 1)); ++wait) yield return "cyan";
                    Check(Matches(handle, new(0, 1, 1)) && library.Invoke(new("list")).Value?.Value == "flow-cyan",
                        "Selected theme not applied to the original button.");
                    Say("theme cyan " + key);
                    // Wait for the external host command to disable the theme mod.
                    while (_ctx.Mods.Lookup<IPluginDataService>(service).Available) yield return "withdraw";
                    for (int wait = 0; wait < 50 && !Matches(handle, null); ++wait) yield return "restore";
                    Check(Matches(handle, null), "Game color did not return to its baseline.");
                    Say("theme restored " + key);
                    break;
                }
            }
            if (i == 99) throw new InvalidOperationException("Timed out waiting for the theme and original menu button.");
            yield return "menu";
        }
        var open = _ctx.Navigation.Navigate("game.main-menu.open-official-level-list");
        Check(open.Success, "Navigation refused. " + open.Error?.Message);
        while (Scene() != "LevelList") yield return "navigation";
        for (int i = 0; i < 20; i++) yield return "transition";
        var song = _ctx.LocalCatalog.Read().Value?.Songs.Single(s =>
            s.Song.Namespace == "sample.local-library" && s.Song.Id == "tide-signal")
            ?? throw new InvalidOperationException("Tide Signal is absent.");
        var browser = _ctx.Mods.Lookup<ILocalSongBrowser>(LocalSongBrowser.Query);
        Check(browser.Descriptor?.ProviderId == LocalSongBrowser.Provider, "Missing LOCAL browser.");
        var stale = browser.Service!.ShowChart(song.Song, song.Revision + 1, "easy");
        Check(stale.Error?.KnownCode == ErrorCode.TargetExpired, "Stale chart not rejected.");
        var shown = browser.Service.ShowChart(song.Song, song.Revision, "easy");
        Check(shown.Success, "Current chart refused. " + shown.Error?.Message);
        Check(Scene() == "LevelList", "Unexpected scene after chart selection.");
        Say("chart tide-signal easy");
    }

    private bool Matches(TargetHandle<ResourceColor> handle, ResourceColor? expected)
    {
        var state = _ctx.Mutations.Describe(new MutationKey<ResourceColor>(handle, "color")).Value;
        if (state is not { Valid: true, LastError: null }) return false;
        if (expected == null && state.Holders.Count != 0 ||
            expected != null && !state.Holders.Any(h => h.Owner == "basic.theme" && h.Winner)) return false;
        using var lease = _ctx.Targets.Acquire(handle).Value;
        var actual = lease?.Read().Value;
        return actual != null && actual == state.Effective && actual == (expected ?? state.Baseline);
    }
}
