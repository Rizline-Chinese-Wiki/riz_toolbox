using RizToolbox.Sdk;

namespace ReloadCheck;

// Compiled by the extracted Creator kit as a second, independent SDK mod.
// No direct reference to the panel, game types or a particular hotkey callback.
internal sealed class PanelProbe
{
    // Visit the nine tabs first, then the volume detail inside modifications.
    private static readonly string[] Pages =
        { "session", "mods", "capabilities", "modules", "ui", "events", "performance", "dependencies", "modifications", "volumes" };
    private readonly ModContext _context;
    private readonly IPluginServices _peers;
    private readonly IInputActionService _input;
    private readonly ServiceQuery _query = new("riz.developer-panel.navigation", new(1, 0), new(2, 0));
    private int _next;
    private bool _sent, _volumeRead;
    private double? _started;
    internal long Generation { get; private set; }

    internal PanelProbe(ModContext context)
    {
        _context = context;
        _peers = context.Mods;
        _input = context.Input;
    }

    internal bool Advance(double now)
    {
        _started ??= now;
        var view = _peers.Lookup<IPluginDataService>(_query);
        var bindings = _input.GetBindings().Where(x => x.PluginId == "riz.developer-panel" &&
            x.Binding is { Device: InputDeviceKind.Keyboard, Control: "F10" }).ToArray();
        if (view is not { Available: true, Descriptor.ProviderId: "riz.developer-panel", Service: { } panel } ||
            bindings.Length != 1)
        {
            if (now - _started < 12 && Generation == 0 && bindings.Length <= 1) return false;
            throw new InvalidOperationException($"Missing panel or F10 registration. Available={view.Available} F10={bindings.Length}.");
        }
        if (Generation == 0) Generation = view.Descriptor.Generation;
        if (Generation != view.Descriptor.Generation) throw new InvalidOperationException("Panel changed during navigation.");
        ServiceData Send(ServiceRequest request)
        {
            var reply = panel.Invoke(request);
            return reply.Success && reply.Value is { } value ? value :
                throw new InvalidOperationException($"Panel {request.Operation} failed: {reply.Error?.Message}");
        }
        if (now - _started > 25) throw new TimeoutException($"Panel did not confirm {Pages[_next]}.");
        if (!_sent)
        {
            if (Send(new("status")).Value != "closed") throw new InvalidOperationException("Panel already open.");
            if (panel.Invoke(new("show", new Dictionary<string, string> { ["page"] = "unknown" })).Error?.Code != ErrorCode.InvalidArgument)
                throw new InvalidOperationException("Invalid page accepted.");
        }
        else
        {
            var status = Send(new("status"));
            if (status.Fields?["page"] != Pages[_next]) throw new InvalidOperationException("Unexpected panel page.");
            if (status.Value == "pending") return false;
            if (status.Value != "ready") throw new InvalidOperationException("Panel closed before draw.");
            if (Pages[_next] == "ui")
            {
                var read = _context.Menu.ReadButtons(includeOtherMods: true);
                if (!read.Success) throw new InvalidOperationException($"Reading menu buttons failed: {read.Error?.Code}");
                var tab = read.Value!.SingleOrDefault(x => x.PluginId == "riz.developer-panel" && x.Id == "developer");
                if (tab is { State: MenuButtonState.Waiting }) return false;
                if (tab is not { Location: MenuButtonLocation.Settings, MountId: UiMountIds.SongSelect,
                    State: MenuButtonState.Attached, FailureCode: null })
                    throw new InvalidOperationException($"Expected the panel's attached LevelList settings button, got {tab}.");
                _context.Log.Log(LogLevel.Info, $"PanelProbe settings {Generation} {tab.PluginId}/{tab.Id} {tab.State}");
            }
            if (Pages[_next] == "volumes")
            {
                if (status.Fields?["volumeCount"] != "4" || _volumeRead)
                    throw new InvalidOperationException("Expected one complete volume page.");
                _volumeRead = true;
                var result = _context.Developer.ReadVolumes();
                var expected = new[] { "hitfx-volume", "master-volume", "music-volume", "uise-volume" };
                if (!result.Success || result.Value is not { Count: 4 } rows ||
                    !rows.Select(row => row.Id).SequenceEqual(expected.Select(id => "rizline.audio." + id)) ||
                    rows.Any(row => !float.IsFinite(row.Current) || row.Baseline != row.Current ||
                        row.Effective != row.Current || row.Holders is not { Count: 0 }))
                    throw new InvalidOperationException("Expected four idle volume channels with matching baseline and effective values.");
            }
            _context.Log.Log(LogLevel.Info, $"PanelProbe ready {Generation} {Pages[_next]}");
            if (++_next == Pages.Length)
            {
                if (Send(new("close")).Value != "closed" || Send(new("status")).Value != "closed")
                    throw new InvalidOperationException("Panel did not close.");
                return true;
            }
        }
        var accepted = Send(new("show", new Dictionary<string, string> { ["page"] = Pages[_next] }));
        if (accepted.Value != "pending" || accepted.Fields?["page"] != Pages[_next])
            throw new InvalidOperationException($"Unexpected first response for {Pages[_next]}.");
        _sent = true;
        return false;
    }
}
