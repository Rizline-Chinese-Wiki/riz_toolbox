using RizToolbox.Adapter.UiInput;
using RizToolbox.Sdk;
using Route = RizToolbox.Adapter.UiInput.NativeUiInputBackend.OfficialResultBackRoute;

internal static class OfficialResultBackRegression
{
    internal static IEnumerable<(string Name, Action Run)> Cases
    {
        get
        {
            yield return ("stock result Back dispatches the original once for the same exact route", () =>
            {
                var route = new Route(7, (IntPtr)1, (IntPtr)2, (IntPtr)3);
                var reads = 0;
                var dispatch = 0;
                NativeUiInputBackend.CompleteOfficialResultBack(route, () => { ++reads; return route; }, () => ++dispatch);
                if (reads != 1 || dispatch != 1) throw new InvalidOperationException("Back did not dispatch once after rereading the route.");
            });
            yield return ("stock result Back rejects each changed scene or rooted owner before dispatch", () =>
            {
                var route = new Route(7, (IntPtr)1, (IntPtr)2, (IntPtr)3);
                var changed = new[] { route with { Scene = 8 }, route with { Controller = (IntPtr)8 },
                    route with { Result = (IntPtr)8 }, route with { Metadata = (IntPtr)8 } };
                foreach (var reopened in changed)
                {
                    var dispatched = false;
                    try { NativeUiInputBackend.CompleteOfficialResultBack(route, () => reopened, () => dispatched = true); }
                    catch (UiBackendException error) when (error.Code == ErrorCode.TargetExpired && !dispatched) { continue; }
                    throw new InvalidOperationException("A different result route reached Back.");
                }
            });
        }
    }
}
