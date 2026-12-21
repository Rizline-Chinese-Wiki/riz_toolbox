using RizToolbox.Sdk;

namespace ReloadCheck;

// Compiled by the extracted Creator kit as a second, independent SDK mod.
// No direct reference to the panel, game types or a particular hotkey callback.
internal sealed class PanelProbe
{
    private static readonly string[] Pages =
        { "session", "mods", "capabilities", "modules", "ui", "events", "performance", "dependencies", "modifications" };
    private readonly IPluginContext _context;
    private readonly IPluginServices _peers;
    private readonly IInputActionService _input;
    private readonly ServiceQuery _query = new("riz.developer-panel.navigation", new(1, 0), new(2, 0));
    private int _next;
    private bool _sent;
    private double? _started;
    internal long Generation { get; private set; }

    internal PanelProbe(IPluginContext context)
    {
        _context = context;
        _peers = context.GetService<IPluginServices>(InterPluginCapabilityIds.Services).Service!;
        _input = context.GetService<IInputActionService>(UiInputCapabilityIds.Actions).Service!;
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
