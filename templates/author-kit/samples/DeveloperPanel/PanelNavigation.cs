using RizToolbox.Sdk;

namespace DeveloperPanel;

public sealed partial class Plugin
{
    // Stable page names for links from other SDK mods. Only successful writes to
    // the live window confirm a page. Accepting a request alone is insufficient.
    private static readonly string[] PageIds =
        { "session", "mods", "capabilities", "modules", "ui", "events", "performance", "dependencies", "modifications" };
    private int _presentedTab = -1;

    private void PublishNavigation(ModContext ctx)
    {
        var services = ctx.Optional<IPluginServices>(InterPluginCapabilityIds.Services).Service;
        if (services is null) return;
        var result = services.Publish<IPluginDataService>("riz.developer-panel.navigation", new(1, 0), new Navigation(this));
        if (!result.Success) ctx.Log.Log(LogLevel.Warning, result.Error!.Message);
    }

    private sealed class Navigation : IPluginDataService
    {
        private readonly Plugin _owner;
        internal Navigation(Plugin owner) => _owner = owner;
        public OperationResult<ServiceData> Invoke(ServiceRequest request) => _owner.Navigate(request);
    }

    private OperationResult<ServiceData> Navigate(ServiceRequest request)
    {
        OperationResult<ServiceData> Status()
        {
            var state = !_open ? "closed" : _window?.IsAlive == true && _presentedTab == _tab ? "ready" : "pending";
            return OperationResult<ServiceData>.Ok(new(state, new Dictionary<string, string> { ["page"] = PageIds[_tab] }));
        }

        int tab = request is { Operation: "show", Arguments: { Count: 1 } args } &&
            args.TryGetValue("page", out var page) ? Array.IndexOf(PageIds, page) : -1;
        if (tab < 0 && request is not { Operation: "status" or "close", Arguments: null or { Count: 0 } })
            return OperationResult<ServiceData>.Fail(ErrorCode.InvalidArgument, "Unknown panel command, page or arguments.");
        if (request.Operation == "status") return Status();
        if (_queued != null || _activation != null || _replacement != null ||
            _input.GetFocusStack().Any(x => x.Modal || x.TextEditing))
            return OperationResult<ServiceData>.Fail(ErrorCode.Conflict, "Finish the current dialog or text edit first.", retryable: true);

        if (tab < 0)
        {
            if (_open) Toggle();
        }
        else
        {
            if (!_open) Toggle();
            if (_tab != tab || Exploring || _detail != null) SelectTab(tab);
        }
        return Status();
    }
}
