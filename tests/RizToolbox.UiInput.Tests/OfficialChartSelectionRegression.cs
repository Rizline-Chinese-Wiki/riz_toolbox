using RizToolbox.Adapter.Modules;
using RizToolbox.Adapter.UiInput;
using RizToolbox.Core;
using RizToolbox.Sdk;

internal static class OfficialChartSelectionRegression
{
    internal static readonly (string Name, Action Run)[] Cases =
    {
        ("Settings navigation requires both original ordered callback targets", SettingsCallbacks),
        ("Settings navigation rejects a changed route and clicks at most once", SettingsDispatch),
        ("Official chart read is a caller-driven scoped service and does not dispatch navigation", ScopedRead),
        ("Official chart read keeps the chart and exact stock Play state without Play focus", UnfocusedChart),
        ("Official chart read needs no EventSystem for the chart and removes stale button focus", AbsentOrChangedEventSystem),
        ("Official chart read leaves Play absent for missing, hidden, ambiguous or foreign buttons", UnverifiedButtons),
        ("Official chart read only downgrades expected optional button failures", OptionalButtonFailures),
        ("Official chart read requires the exact enabled persistent PlayLevel listener", StockListener),
        ("Official chart read rejects scene, owner or chart drift even without optional button evidence", StableIdentity),
        ("Official Play submit requires the one active interactable stock button already selected", SubmitTarget),
        ("Ordinary keyboard Submit retains active EventSystem, focus and navigation requirements", SubmitEventSystem),
        ("Named chart Press needs one ready stock button and never checks keyboard selection", NamedStockPress),
        ("Official Play submit calls once only after the route and chart are revalidated", SubmitRevalidation),
        ("Official Play probe uses the stock 0.1 second preview threshold", PreviewThreshold),
        ("Official Play compares expected chart and card identity and independently requires live focus", SubmitExpectedChart),
        ("Scoped Official Play forwards the exact observed snapshot and keeps legacy navigation", ScopedExpectedSubmit),
        ("Scoped Official Play refuses invalid, stale, worker and blocked calls before dispatch", ScopedExpectedSubmitGuards)
    };
    private const string NormalPlay = "Content/Levels/PlayButton";
    private const string DiscOPlay = "Content/LevelsForDiscO/PlayButton";
    private static readonly NativeUiInputBackend.OfficialSelectionIdentity Identity = new(8, new(4), new(5), new(6), new(7), 0);
    private static readonly NativeUiInputBackend.OfficialButtonFocus Focus = new(new(1), new(2));
    private static readonly NativeUiInputBackend.OfficialPlayButtonObservation Button = new(new(3), -43, true, true, new(30));
    private static readonly OfficialChartSelectionSnapshot Chart = new("chart.PastelLines.RekuMochizuki.0.EZ", 8, -41, -42, PlayButton: null);

    private static void SettingsCallbacks()
    {
        var open = new NativeUiInputBackend.OfficialPlayListener(new(7), "TweenInfo, Assembly-CSharp", "Play", 1, 2);
        var audio = new NativeUiInputBackend.OfficialPlayListener(new(8), "AddressableAudioPlayer, Assembly-CSharp", "Play", 1, 2);
        void Verify(NativeUiInputBackend.OfficialPlayListener a, NativeUiInputBackend.OfficialPlayListener b)
            => NativeUiInputBackend.RequireSettingsCallbacks(new(7), new(8), a, b);
        Verify(open, audio);
        Reject(ErrorCode.UnsupportedSignature, () => Verify(audio, open));
        Reject(ErrorCode.UnsupportedSignature, () => Verify(open with { Target = new(9) }, audio));
        Reject(ErrorCode.UnsupportedSignature, () => Verify(open with { Method = "Over" }, audio));
        Reject(ErrorCode.UnsupportedSignature, () => Verify(open, audio with { State = 0 }));
        Reject(ErrorCode.UnsupportedSignature, () => Verify(open, audio with { Mode = 2 }));
        Reject(ErrorCode.UnsupportedSignature, () => Verify(open, audio with { Type = open.Type }));
    }

    private static void SettingsDispatch()
    {
        var route = new NativeUiInputBackend.SettingsButtonRoute(new(1), 3, new(4), new(5), new(6), new(7), new(8), 9);
        int clicks = 0;
        void Dispatch(NativeUiInputBackend.SettingsButtonRoute current)
            => NativeUiInputBackend.CompleteOfficialPlaySubmit(route, () => current, () => { }, () => clicks++);
        Reject(ErrorCode.TargetExpired, () => Dispatch(route with { InstanceId = 8 }));
        Reject(ErrorCode.TargetExpired, () => Dispatch(route with { OpenTween = new(4) }));
        Reject(ErrorCode.TargetExpired, () => Dispatch(route with { Page = new(9) }));
        Reject(ErrorCode.TargetExpired, () => Dispatch(route with { Version = 10 }));
        Dispatch(route);
        if (clicks != 1) throw new InvalidOperationException("Unexpected Settings dispatch.");
    }

    private static void SubmitEventSystem()
    {
        NativeUiInputBackend.RequireSubmitEventSystem(true, true, true, false);
        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireSubmitEventSystem(true, false, true, false));
        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireSubmitEventSystem(false, true, true, false));
        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireSubmitEventSystem(true, true, false, false));
        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireSubmitEventSystem(true, true, true, true));
    }

    private static void NamedStockPress()
    {
        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireOfficialPlaySubmitButton(Focus, Button, null));
        var target = NativeUiInputBackend.RequireOfficialPlayPressButton(Button, null);
        Require(target == Button && NativeUiInputBackend.RequireOfficialPlayPressButton(null, Button) == Button);
        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireOfficialPlayPressButton(null, null));
        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireOfficialPlayPressButton(Button, Button with { Button = new(20) }));
        foreach (var refused in new[] { Button with { Active = false }, Button with { Interactable = false }, Button with { Button = IntPtr.Zero } })
            Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireOfficialPlayPressButton(refused, null));

        var route = new NativeUiInputBackend.OfficialPlayPressRoute(target, new(21));
        var presses = 0;
        void Press() => ++presses;
        Reject(ErrorCode.TargetExpired, () => NativeUiInputBackend.CompleteOfficialPlaySubmit(route,
            () => route with { ClickEvent = new(22) }, () => { }, Press));
        Reject(ErrorCode.TargetExpired, () => NativeUiInputBackend.CompleteOfficialPlaySubmit(route, () => route,
            () => NativeUiInputBackend.RequireOfficialSelectionIdentity(Identity, Identity with { ChartIndex = 1 }), Press));
        Require(presses == 0);
        NativeUiInputBackend.CompleteOfficialPlaySubmit(route, () => route, () => { }, Press);
        Require(presses == 1);
    }

    private static void ScopedRead()
    {
        using var main = new MainThreadDispatcher();
        var log = new CaptureLog();
        var events = new EventHub(log);
        var backend = new Backend { SceneIdentity = "8:LevelList" };
        var registry = new CapabilityRegistry(new("test", "test", "test", "test"));
        using var modules = new ModuleManager(registry, new UiDemandSymbols(), log, "test", "test");
        var module = new UiInputModule(() => backend, main, log, events);
        modules.Add(module, RizToolbox.Adapter.RizlineAdapter.IsDemandManaged(module));
        modules.SetCapabilityDemand(new[] { UiInputCapabilityIds.OfficialChartSelection });
        modules.Tick(1);
        using var host = new PluginHost(registry, main, events, log);
        IOfficialChartSelectionService? reader = null;
        host.Register(new Plugin("test.official-chart", context =>
            reader = context.GetService<IOfficialChartSelectionService>(UiInputCapabilityIds.OfficialChartSelection).Service));
        Require(host.Enable("test.official-chart").Success && reader is not null);

        events.Publish(new FrameUpdate(1));
        Require(backend.OfficialSelectionReads == 0);
        Require(reader!.ReadCurrent().Error?.Code == ErrorCode.NavigationUnavailable);
        var stock = Chart with { PlayButton = new(-43, true, false, false) };
        backend.OfficialSelection = () => Result<OfficialChartSelectionSnapshot>.Ok(stock);
        Require(reader.ReadCurrent().Value == stock);
        Require(Task.Run(reader.ReadCurrent).GetAwaiter().GetResult().Error?.Code == ErrorCode.WrongThread);
        Require(backend.OfficialSelectionReads == 2 && backend.NavigationCalls == 0);
        host.Disable("test.official-chart");
        Require(reader.ReadCurrent().Error?.Code == ErrorCode.ScopeExpired);
        Require(backend.OfficialSelectionReads == 2);
    }

    private static void UnfocusedChart()
    {
        var paths = new List<string>();
        var unfocused = Read(() => Focus, path => { paths.Add(path); return path == NormalPlay ? Button : null; });
        Require(unfocused == (Chart with { PlayButton = new(-43, true, true, false) }));
        Require(paths.SequenceEqual(new[] { NormalPlay, DiscOPlay }));

        var noSelectedObject = Read(() => Focus with { SelectedGameObject = IntPtr.Zero },
            path => path == DiscOPlay ? Button with { Interactable = false } : null);
        Require(noSelectedObject == (Chart with { PlayButton = new(-43, true, false, false) }));

        var focused = Read(() => Focus with { SelectedGameObject = Button.GameObject },
            path => path == NormalPlay ? Button with { Active = false } : null);
        Require(focused == (Chart with { PlayButton = new(-43, false, true, true) }));
    }

    private static void AbsentOrChangedEventSystem()
    {
        var buttonReads = 0;
        Require(Read(() => null, _ => { ++buttonReads; return Button; }) == Chart);
        Require(buttonReads == 0);

        var focusReads = 0;
        Require(Read(() => ++focusReads == 1 ? Focus : Focus with { EventSystem = new(10) },
            path => path == NormalPlay ? Button : null) == Chart);
        Require(focusReads == 2);
    }

    private static void UnverifiedButtons()
    {
        Require(Read(() => Focus, _ => null) == Chart);
        Require(Read(() => Focus, path => path == NormalPlay ? Button : Button with { GameObject = new(11) }) == Chart);

        var foreign = new NativeUiInputBackend.OfficialPlayListener(new(100), "LevelCardControl, Assembly-CSharp", "PlayLevel", 1, 2);
        Require(Read(() => Focus, path => {
            if (path == NormalPlay) return null;
            NativeUiInputBackend.RequireOfficialPlayListener(Identity.Card, foreign);
            return Button;
        }) == Chart);
    }

    private static void OptionalButtonFailures()
    {
        Require(Read(() => Focus, _ => throw new MissingMethodException("Optional stock Play method is absent.")) == Chart);
        Require(Read(() => Focus, _ => throw new UiBackendException(ErrorCode.TargetExpired, "Stock Play changed.")) == Chart);
        Reject(ErrorCode.WrongThread, () => Read(() => throw new UiBackendException(ErrorCode.WrongThread, "Dispatcher refused access."), _ => Button));

        var nativeFailure = new InvalidOperationException("Native Play observation failed.");
        try { Read(() => Focus, _ => throw nativeFailure); }
        catch (InvalidOperationException error) when (ReferenceEquals(error, nativeFailure)) { return; }
        throw new InvalidOperationException("Expected the unexpected native observation failure to propagate.");
    }

    private static void StockListener()
    {
        var card = new IntPtr(200);
        var stock = new NativeUiInputBackend.OfficialPlayListener(card, "LevelCardControl, Assembly-CSharp", "PlayLevel", 1, 2);
        NativeUiInputBackend.RequireOfficialPlayListener(card, stock);
        foreach (var different in new[] {
            stock with { Target = new(201) }, stock with { Type = "WorkshopLevelCardControl, Assembly-CSharp" },
            stock with { Method = "SetChartIndex" }, stock with { Mode = 3 }, stock with { State = 0 } })
            Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireOfficialPlayListener(card, different));
    }

    private static void StableIdentity()
    {
        NativeUiInputBackend.RequireOfficialSelectionIdentity(Identity, Identity);
        foreach (var different in new[] {
            Identity with { Scene = 9 }, Identity with { LevelList = new(14) }, Identity with { LevelLoop = new(15) },
            Identity with { Card = new(16) }, Identity with { Level = new(17) }, Identity with { ChartIndex = 1 } })
            Reject(ErrorCode.TargetExpired, () => NativeUiInputBackend.CompleteOfficialChartRead(Chart, Identity, () => different, () => null, _ => null));

        var latest = Identity;
        Reject(ErrorCode.TargetExpired, () => NativeUiInputBackend.CompleteOfficialChartRead(Chart, Identity, () => latest, () => Focus,
            path => { latest = latest with { ChartIndex = 1 }; return path == NormalPlay ? Button : null; }));
    }

    private static void SubmitTarget()
    {
        var selected = Focus with { SelectedGameObject = Button.GameObject };
        Require(NativeUiInputBackend.RequireOfficialPlaySubmitButton(selected, Button, null) == Button);
        Require(NativeUiInputBackend.RequireOfficialPlaySubmitButton(selected, null, Button) == Button);
        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireOfficialPlaySubmitButton(selected, null, null));
        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireOfficialPlaySubmitButton(selected, Button, Button));
        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireOfficialPlaySubmitButton(Focus, Button, null));
        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireOfficialPlaySubmitButton(
            selected with { EventSystem = IntPtr.Zero }, Button, null));
        foreach (var button in new[] { Button with { Active = false }, Button with { Interactable = false },
            Button with { Button = IntPtr.Zero } })
            Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireOfficialPlaySubmitButton(selected, button, null));
    }

    private static void PreviewThreshold()
    {
        foreach (var seconds in new[] { float.NaN, float.NegativeInfinity, -1f, 0f, MathF.BitDecrement(0.1f), float.PositiveInfinity })
            Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.RequireOfficialPlayPreviewLength(seconds));
        NativeUiInputBackend.RequireOfficialPlayPreviewLength(0.1f);
        NativeUiInputBackend.RequireOfficialPlayPreviewLength(12.5f);
    }

    private static void SubmitRevalidation()
    {
        var route = new NativeUiInputBackend.OfficialPlaySubmitRoute(Focus with { SelectedGameObject = Button.GameObject },
            Button, new(11), new(12), new(13), new(14));
        var calls = 0;
        var verified = false;
        void Submit() { Require(verified); calls++; }

        foreach (var changed in new[] {
            route with { Focus = route.Focus with { EventSystem = new(20) } },
            route with { Focus = route.Focus with { SelectedGameObject = new(21) } },
            route with { Button = route.Button with { Button = new(22) } },
            route with { InputModule = new(23) }, route with { ActionReference = new(24) },
            route with { SubmitAction = new(25) }, route with { ClickEvent = new(26) } })
            Reject(ErrorCode.TargetExpired, () => NativeUiInputBackend.CompleteOfficialPlaySubmit(route,
                () => changed, () => verified = true, Submit));
        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.CompleteOfficialPlaySubmit(route,
            () => throw new UiBackendException(ErrorCode.NavigationUnavailable, "Submit action disabled."), () => verified = true, Submit));
        Require(!verified && calls == 0);
        Reject(ErrorCode.TargetExpired, () => NativeUiInputBackend.CompleteOfficialPlaySubmit(route, () => route,
            () => NativeUiInputBackend.RequireOfficialSelectionIdentity(Identity, Identity with { ChartIndex = 1 }), Submit));
        Require(calls == 0);

        NativeUiInputBackend.CompleteOfficialPlaySubmit(route, () => route, () => verified = true, Submit);
        Require(calls == 1);
    }

    private static void SubmitExpectedChart()
    {
        var hint = Chart with { PlayButton = new(-99, true, true, true) };
        var acceptedHint = Chart with { PlayButton = new(-43, true, false, false) };
        NativeUiInputBackend.RequireExpectedOfficialChart(hint, Chart);
        NativeUiInputBackend.RequireExpectedOfficialChart(Chart, acceptedHint);

        var route = new NativeUiInputBackend.OfficialPlaySubmitRoute(Focus with { SelectedGameObject = Button.GameObject },
            Button, new(11), new(12), new(13), new(14));
        var submits = 0;
        void Verify(OfficialChartSelectionSnapshot current) => NativeUiInputBackend.RequireExpectedOfficialChart(hint, current);
        foreach (var mismatch in new[] {
            Chart with { ChartId = "chart.different" },
            Chart with { ChartId = Chart.ChartId.ToUpperInvariant() },
            Chart with { SceneHandle = Chart.SceneHandle + 1 },
            Chart with { LevelListInstanceId = Chart.LevelListInstanceId - 1 },
            Chart with { LevelCardInstanceId = Chart.LevelCardInstanceId - 1 } })
            Reject(ErrorCode.TargetExpired, () => NativeUiInputBackend.CompleteOfficialPlaySubmit(
                route, () => route, () => Verify(mismatch), () => submits++));

        Reject(ErrorCode.NavigationUnavailable, () => NativeUiInputBackend.CompleteOfficialPlaySubmit(route,
            () => route with { Button = NativeUiInputBackend.RequireOfficialPlaySubmitButton(Focus, Button, null) },
            () => Verify(Chart), () => submits++));
        Require(submits == 0);
        NativeUiInputBackend.CompleteOfficialPlaySubmit(route, () => route, () => Verify(Chart), () => submits++);
        Require(submits == 1);
    }

    private static void ScopedExpectedSubmit()
    {
        using var f = new Fixture();
        var navigation = f.Nav("a");
        var observed = Chart with { PlayButton = new(-93, true, true, false) };
        var received = new List<OfficialChartSelectionSnapshot>();
        var response = Result.Fail(new(ErrorCode.TargetExpired, "The observed card changed.", UiInputCapabilityIds.Navigation));
        f.Backend.OfficialPlaySubmission = expected =>
        {
            received.Add(expected);
            return response;
        };

        Require(navigation.SubmitOfficialPlay(observed).Error?.Code == ErrorCode.TargetExpired);
        Require(received.Count == 1 && ReferenceEquals(received[0], observed));
        response = Result.Ok();
        Require(navigation.SubmitOfficialPlay(observed).Success);
        Require(received.Count == 2 && ReferenceEquals(received[1], observed));
        Require(f.Backend.NavigationCalls == 0 && f.Backend.OfficialSelectionReads == 0);

        Require(navigation.Navigate(NativeUiInputBackend.ActivateSelected).Success);
        Require(f.Backend.NavigationCalls == 1 && received.Count == 2);
        IGameNavigationService legacy = new LegacyNavigation();
        Require(legacy.Navigate(NativeUiInputBackend.ActivateSelected).Success);
        Require(legacy.SubmitOfficialPlay(observed).Error?.Code == ErrorCode.OperationUnsupported);
    }

    private static void ScopedExpectedSubmitGuards()
    {
        using var f = new Fixture();
        var calls = 0;
        f.Backend.OfficialPlaySubmission = _ => { calls++; return Result.Ok(); };
        var navigation = f.Nav("a");
        foreach (var invalid in new[] { null!, Chart with { ChartId = null! }, Chart with { ChartId = "" }, Chart with { ChartId = " \t" } })
            Require(navigation.SubmitOfficialPlay(invalid).Error?.Code == ErrorCode.InvalidArgument);
        Require(Task.Run(() => navigation.SubmitOfficialPlay(Chart)).GetAwaiter().GetResult().Error?.Code == ErrorCode.WrongThread);

        var overlay = new UiWindowDefinition("blocker", UiMountIds.Overlay, "Control fixture", new(new(0, 0, 500, 400)));
        using (var modal = f.Ui("b").CreateWindow(overlay with { Modal = true }).Value!)
            Require(navigation.SubmitOfficialPlay(Chart).Error?.Code == ErrorCode.NavigationUnavailable);
        using (var window = f.Ui("b").CreateWindow(overlay).Value!)
        {
            using var field = window.AddTextField(new("text", "Draft", new(0, 0, 180, 40))).Value!;
            Require(field.Focus().Success);
            Require(navigation.SubmitOfficialPlay(Chart).Error?.Code == ErrorCode.NavigationUnavailable);
        }

        Require(f.Host.Disable("a").Success);
        Require(navigation.SubmitOfficialPlay(Chart).Error?.Code == ErrorCode.ScopeExpired);
        Require(calls == 0 && f.Backend.NavigationCalls == 0 && f.Backend.OfficialSelectionReads == 0);
        Require(f.Nav("b").SubmitOfficialPlay(Chart).Success && calls == 1);
    }

    private sealed class LegacyNavigation : IGameNavigationService
    {
        public IReadOnlyList<GameNavigationTarget> GetTargets() => Array.Empty<GameNavigationTarget>();
        public Result Navigate(string targetId) => Result.Ok();
    }

    private static OfficialChartSelectionSnapshot Read(Func<NativeUiInputBackend.OfficialButtonFocus?> readFocus,
        Func<string, NativeUiInputBackend.OfficialPlayButtonObservation?> readButton)
        => NativeUiInputBackend.CompleteOfficialChartRead(Chart, Identity, () => Identity, readFocus, readButton);

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Official chart selection regression failed.");
    }

    private static void Reject(ErrorCode code, Action action)
    {
        try { action(); }
        catch (UiBackendException error) when (error.Code == code) { return; }
        throw new InvalidOperationException("Expected " + code);
    }
}
