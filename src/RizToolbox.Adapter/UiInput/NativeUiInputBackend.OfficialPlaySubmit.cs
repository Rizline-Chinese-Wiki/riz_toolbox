using RizToolbox.Runtime;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    internal const string SubmitSelectedOfficialPlay = "game.level-list.submit-selected-play";
    private const string EventSystemType = "UnityEngine.EventSystems.EventSystem";
    private const string EventDataType = "UnityEngine.EventSystems.BaseEventData";
    private const string PointerDataType = "UnityEngine.EventSystems.PointerEventData";
    private const string ActionReferenceType = "UnityEngine.InputSystem.InputActionReference";
    private const string ActionType = "UnityEngine.InputSystem.InputAction";
    private const float StockMinimumPreviewSeconds = 0.1f;
    private OfficialPlayInputMetadata? _officialPlayInputMetadata;
    private OfficialPlaySubmitMetadata? _officialSubmitMetadata;

    internal readonly record struct OfficialPlaySubmitRoute(OfficialButtonFocus Focus, OfficialPlayButtonObservation Button,
        IntPtr InputModule, IntPtr ActionReference, IntPtr SubmitAction, IntPtr ClickEvent);
    internal readonly record struct OfficialPlayPressRoute(OfficialPlayButtonObservation Button, IntPtr ClickEvent);

    private void UseOfficialPlaySubmit(NativeRuntime.RootHandle loop, NativeRuntime.RootHandle card,
        Func<string, OfficialPlayButtonObservation?> readButton, Action verifyChart, bool submit, bool namedChartCommand = false)
    {
        if (namedChartCommand)
        {
            UseOfficialPlayPress(loop, card, readButton, verifyChart);
            return;
        }
        var input = _officialPlayInputMetadata ??= new OfficialPlayInputMetadata(this);
        var metadata = _officialSubmitMetadata ??= new OfficialPlaySubmitMetadata(this);
        var captured = ReadRoute();
        if (!submit)
        {
            verifyChart();
            return;
        }

        using var events = HoldOfficialObject(captured.Focus.EventSystem, "current EventSystem", _eventSystem, unity: true);
        using var button = HoldOfficialObject(captured.Button.Button, "selected stock Button", input.Button, unity: true);
        using var data = _api.NewExact(metadata.EventData, new[] { EventSystemType }, A.Ref(events.Target));
        CompleteOfficialPlaySubmit(captured, ReadRoute, verifyChart, () =>
        {
            try { _api.Invoke(metadata.OnSubmit, button.Target, A.Ref(data.Target)); }
            catch (Exception error)
            {
                throw new UiBackendException(ErrorCode.InternalError,
                    "The original Play submit did not return normally. Verify the game state before trying again. " + error.Message);
            }
        });

        OfficialPlaySubmitRoute ReadRoute()
        {
            RequireOfficialInputAvailable(loop, card);

            using var currentEvents = HoldOfficialObject(_api.CallStatic(_eventSystem, "get_current"), "current EventSystem",
                _eventSystem, unity: true);
            RequireSubmitEventSystem(
                _api.Unbox<bool>(_api.Call(currentEvents.Target, "get_isActiveAndEnabled")),
                _api.Unbox<bool>(_api.Call(currentEvents.Target, "get_isFocused")),
                _api.Unbox<bool>(_api.Call(currentEvents.Target, "get_sendNavigationEvents")),
                _api.Unbox<bool>(_api.Call(currentEvents.Target, "get_alreadySelecting")));

            using var module = HoldOfficialObject(_api.Call(currentEvents.Target, "get_currentInputModule"), "current InputSystem UI module",
                metadata.InputModule, unity: true);
            if (!_api.Unbox<bool>(_api.Call(module.Target, "get_isActiveAndEnabled"))
                || _api.Call(module.Target, "get_eventSystem") != currentEvents.Target)
                throw UnavailableOfficialChart("The current InputSystem UI module cannot submit for this EventSystem.");

            using var submitReference = HoldOfficialObject(_api.Call(module.Target, "get_submit"), "stock Submit action reference",
                metadata.ActionReference, unity: true);
            using var action = HoldOfficialObject(_api.Call(submitReference.Target, "get_action"), "stock Submit action", metadata.SubmitAction);
            if (!_api.Unbox<bool>(_api.Call(action.Target, "get_enabled")))
                throw UnavailableOfficialChart("The game's Submit action is disabled.");

            var focus = new OfficialButtonFocus(currentEvents.Target, _api.Call(currentEvents.Target, "get_currentSelectedGameObject"));
            var normal = readButton(NormalPlayPath);
            var discO = readButton(DiscOPlayPath);
            var selected = RequireOfficialPlaySubmitButton(focus, normal, discO);
            using var selectedButton = HoldOfficialObject(selected.Button, "selected stock Button", input.Button, unity: true);
            using var buttonObject = HoldOfficialObject(selected.GameObject, "selected stock Play object", metadata.GameObject, unity: true);
            // The public GetComponents(Type) overload is stripped from this player.
            // Reject other EventSystem handlers, including handlers that can consume update-selected before Submit.
            using var handlers = HoldOfficialObject(_api.Invoke(metadata.GetComponents, buttonObject.Target,
                A.Ref(_api.Type(metadata.EventHandler)), A.Value(false), A.Value(false), A.Value(true), A.Value(false), A.Ref(IntPtr.Zero)),
                "current Play event handler array");
            var recipients = _api.ArrayItems(handlers.Target).Take(2).ToArray();
            if (recipients.Length != 1 || recipients[0] != selectedButton.Target)
                throw UnavailableOfficialChart("The selected Play object must have only the stock Button EventSystem handler.");

            using var click = HoldOfficialPlayClick(selectedButton, input);

            if (_api.CallStatic(_eventSystem, "get_current") != currentEvents.Target
                || _api.Call(currentEvents.Target, "get_currentInputModule") != module.Target
                || _api.Call(currentEvents.Target, "get_currentSelectedGameObject") != focus.SelectedGameObject
                || _api.Call(module.Target, "get_submit") != submitReference.Target
                || _api.Call(submitReference.Target, "get_action") != action.Target)
                throw new UiBackendException(ErrorCode.TargetExpired, "The current stock Submit route changed during verification.");
            return new(focus, selected, module.Target, submitReference.Target, action.Target, click.Target);
        }
    }

    private void UseOfficialPlayPress(NativeRuntime.RootHandle loop, NativeRuntime.RootHandle card,
        Func<string, OfficialPlayButtonObservation?> readButton, Action verifyChart)
    {
        var metadata = _officialPlayInputMetadata ??= new OfficialPlayInputMetadata(this);
        var captured = ReadRoute();
        DispatchStockButton(captured.Button.Button, captured.ClickEvent, captured, ReadRoute, verifyChart);
        if (!_api.Read<bool>(card.Target, "onPlay"))
            throw new UiBackendException(ErrorCode.InvalidGameState,
                "The original stock Button.Press returned without starting the current card's launch. The command issued Play once.");

        OfficialPlayPressRoute ReadRoute()
        {
            RequireOfficialInputAvailable(loop, card);
            VerifyOfficialPlayPreview(card);
            var selected = RequireOfficialPlayPressButton(readButton(NormalPlayPath), readButton(DiscOPlayPath));
            using var target = HoldOfficialObject(selected.Button, "stock Play Button", metadata.Button, unity: true);
            using var clickEvent = HoldOfficialPlayClick(target, metadata);
            return new(selected, clickEvent.Target);
        }
    }

    // Both commands pass through Unity's real button and the existing listener observer.
    // Acquire a fresh event for each dispatch and revalidate the entire route at the last moment.
    private void DispatchStockButton<TRoute>(IntPtr buttonPointer, IntPtr clickPointer, TRoute captured,
        Func<TRoute> ReadRoute, Action verifyChart) where TRoute : struct, IEquatable<TRoute>
    {
        var metadata = _officialPlayInputMetadata!;
        using var button = HoldOfficialObject(buttonPointer, "stock Button", metadata.Button, unity: true);
        using var click = HoldOfficialPlayClick(button, metadata);
        if (click.Target != clickPointer) throw new TargetExpiredException("The stock button click event changed before dispatch.");
        var pointer = C("UnityEngine.UI.dll", "UnityEngine.EventSystems", "PointerEventData");
        using var events = HoldOfficialObject(_api.CallStatic(_eventSystem, "get_current"), "current EventSystem", _eventSystem, unity: true);
        using var data = _api.NewExact(pointer, new[] { EventSystemType }, A.Ref(events.Target));
        if (!_api.IsLeftPointerClick(data))
            throw UnavailableOfficialChart("The stock PointerEventData did not initialize the left button.");
        // The verified stock OnPointerClick forwards a left click to the
        // current Press entry, including the framework's owned-button observer.
        var clickMethod = StockProbeMethod(metadata.Button, "OnPointerClick", "System.Void", new[] { PointerDataType }, 0x15d6d50, 0x28,
            "3caf68053dcfa4d2a37a1a85954d24399aee74faecb5e040559f0f9640805054");
        CompleteOfficialPlaySubmit(captured, ReadRoute, verifyChart, () =>
        {
            if (_api.CallStatic(_eventSystem, "get_current") != events.Target)
                throw new TargetExpiredException("The EventSystem changed before the stock button click.");
            try { _api.Invoke(clickMethod, button.Target, A.Ref(data.Target)); }
            catch (Exception error)
            {
                throw new UiBackendException(ErrorCode.InternalError, "The original stock Button.Press did not return normally. " + error.Message);
            }
        });
    }

    private NativeRuntime.RootHandle HoldOfficialPlayClick(NativeRuntime.RootHandle button, OfficialPlayInputMetadata metadata)
    {
        var click = HoldOfficialObject(_api.Read<IntPtr>(button.Target, "m_OnClick"), "stock button event", _officialPlayMetadata!.ClickEvent);
        try
        {
            using var calls = HoldOfficialObject(_api.Read<IntPtr>(click.Target, "m_Calls"), "stock button invokable calls", metadata.InvokableCalls);
            using var runtimeCalls = HoldOfficialObject(_api.Read<IntPtr>(calls.Target, "m_RuntimeCalls"), "stock button runtime listeners", metadata.RuntimeCalls);
            if (_api.Read<int>(runtimeCalls.Target, "_size") != 0)
                throw UnavailableOfficialChart("The stock button event has additional runtime listeners.");
            return click;
        }
        catch { click.Dispose(); throw; }
    }

    internal static void RequireSubmitEventSystem(bool active, bool focused, bool navigation, bool selecting)
    {
        if (!active) throw UnavailableOfficialChart("The stock EventSystem is inactive.");
        if (!focused) throw UnavailableOfficialChart("The game's EventSystem lacks foreground focus.");
        if (!navigation) throw UnavailableOfficialChart("The stock EventSystem has disabled navigation events.");
        if (selecting) throw UnavailableOfficialChart("The stock EventSystem is changing its selection.");
    }

    private void VerifyOfficialPlayPreview(NativeRuntime.RootHandle card)
    {
        var metadata = _officialChartMetadata!;
        var previewClass = C("Assembly-CSharp.dll", "", "PreviewControl");
        var playerClass = C("Assembly-CSharp.dll", "", "AddressableAudioPlayer");
        var musicClass = C("Assembly-CSharp.dll", "", "MusicInfo");
        _api.RequireInstanceFieldLayout(metadata.Card, "previewControl", "PreviewControl", 0xa8);
        _api.RequireInstanceFieldLayout(metadata.Level, "musicInfo", "MusicInfo", 0x28);
        _api.RequireInstanceFieldLayout(previewClass, "nowAudioSource", "AddressableAudioPlayer", 0x20);
        _api.RequireInstanceFieldLayout(previewClass, "lastMusicInfo", "MusicInfo", 0x38);
        using var level = HoldOfficialObject(_api.Read<IntPtr>(card.Target, "level"), "selected official level");
        _api.RequireAssignable(metadata.Level, _api.ObjectClass(level.Target));
        using var music = HoldOfficialObject(_api.Read<IntPtr>(level.Target, "musicInfo"), "selected official music", musicClass);
        using var preview = HoldOfficialObject(_api.Read<IntPtr>(card.Target, "previewControl"), "stock preview controller", previewClass, unity: true);
        if (_api.Read<IntPtr>(preview.Target, "lastMusicInfo") != music.Target)
            throw UnavailableOfficialChart("The stock preview is still switching to the selected official song.");
        using var player = HoldOfficialObject(_api.Read<IntPtr>(preview.Target, "nowAudioSource"), "stock preview player", playerClass, unity: true);
        var getter = StockProbeMethod(playerClass, "get_ClipLength", "System.Single", Array.Empty<string>(), 0x36b440, 0xb0,
            "2ba84958b55161ae5282b4d5270b02bb68bd1872575985bbe718d6b16cae1fdd");
        var seconds = _api.InvokeValueWithPublication<float>(getter, player.Target);
        if (_api.Read<IntPtr>(card.Target, "level") != level.Target || _api.Read<IntPtr>(level.Target, "musicInfo") != music.Target
            || _api.Read<IntPtr>(card.Target, "previewControl") != preview.Target || _api.Read<IntPtr>(preview.Target, "lastMusicInfo") != music.Target
            || _api.Read<IntPtr>(preview.Target, "nowAudioSource") != player.Target)
            throw UnavailableOfficialChart("The stock preview changed while checking the selected official song.");
        RequireOfficialPlayPreviewLength(seconds);
    }

    internal static void RequireOfficialPlayPreviewLength(float seconds)
    {
        // PlayLevel compares against the stock float at RVA 0x17c4bb4.
        if (!float.IsFinite(seconds) || seconds < StockMinimumPreviewSeconds)
            throw UnavailableOfficialChart(FormattableString.Invariant(
                $"The selected official song's preview is still loading ({seconds:G9} s, stock minimum 0.1 s)."));
    }

    private void RequireOfficialInputAvailable(NativeRuntime.RootHandle loop, NativeRuntime.RootHandle card)
    {
        var metadata = _officialPlayInputMetadata ??= new OfficialPlayInputMetadata(this);
        if (_disposed) throw new UiBackendException(ErrorCode.ScopeExpired, "The native UI backend has expired.");
        if (_focusSource().Any(x => x.Modal || x.TextEditing))
            throw UnavailableOfficialChart("A framework modal window or text editor holds input.");
        if (_api.Unbox<bool>(_api.CallStatic(metadata.Window, "get_HasActiveWindow")))
            throw UnavailableOfficialChart("A stock game window holds input.");
        if (_api.Unbox<bool>(_api.CallStatic(metadata.TouchBlocker, "get_Blocked")))
            throw UnavailableOfficialChart("The stock game's touch blocker is active.");
        if (_api.Read<bool>(card.Target, "onPlay"))
            throw UnavailableOfficialChart("The current stock card is already starting Play.");
        if (_api.Unbox<bool>(_api.Call(loop.Target, "get_Dragging")))
            throw UnavailableOfficialChart("The stock level list is still being dragged.");
        using var manager = HoldOfficialObject(_api.ReadStatic<IntPtr>(metadata.GameManager, "Instance"), "game manager",
            metadata.GameManager, unity: true);
        using var transition = HoldOfficialObject(_api.Read<IntPtr>(manager.Target, "sceneManager"), "game scene manager",
            metadata.SceneManager, unity: true);
        if (_api.Read<bool>(transition.Target, "_lock"))
            throw UnavailableOfficialChart("The game scene transition lock is held.");
    }

    internal static OfficialPlayButtonObservation RequireOfficialPlaySubmitButton(OfficialButtonFocus focus,
        OfficialPlayButtonObservation? normal, OfficialPlayButtonObservation? discO)
    {
        var button = RequireOfficialPlayPressButton(normal, discO);
        if (focus.EventSystem == IntPtr.Zero || button.GameObject != focus.SelectedGameObject)
            throw UnavailableOfficialChart("The current EventSystem does not select the stock Play button for keyboard Submit.");
        return button;
    }

    internal static OfficialPlayButtonObservation RequireOfficialPlayPressButton(OfficialPlayButtonObservation? normal, OfficialPlayButtonObservation? discO)
    {
        if (normal is null && discO is null) throw UnavailableOfficialChart("The current card has no visible stock Play button.");
        if (normal.HasValue && discO.HasValue) throw UnavailableOfficialChart("The current card has more than one visible stock Play button.");
        var button = (normal ?? discO)!.Value;
        if (button.Button == IntPtr.Zero || button.GameObject == IntPtr.Zero)
            throw UnavailableOfficialChart("The visible stock Play button has no verified live component.");
        if (!button.Active) throw UnavailableOfficialChart("The visible stock Play button is inactive or disabled.");
        if (!button.Interactable) throw UnavailableOfficialChart("The visible stock Play button is not interactable.");
        return button;
    }

    internal static void CompleteOfficialPlaySubmit<TRoute>(TRoute captured, Func<TRoute> readRoute, Action verifyChart, Action submit)
        where TRoute : struct, IEquatable<TRoute>
    {
        if (!readRoute().Equals(captured))
            throw new UiBackendException(ErrorCode.TargetExpired, "The stock button route changed before dispatch.");
        verifyChart();
        submit();
    }

    private sealed class OfficialPlaySubmitMetadata
    {
        internal readonly IntPtr EventData, OnSubmit, InputModule, ActionReference, SubmitAction, GameObject, EventHandler, GetComponents;

        internal OfficialPlaySubmitMetadata(NativeUiInputBackend owner)
        {
            var api = owner._api;
            IntPtr UiType(string name) => owner.C("UnityEngine.UI.dll", "UnityEngine.EventSystems", name);
            IntPtr InputType(string name) => owner.C("Unity.InputSystem.dll", "UnityEngine.InputSystem", name);
            void BoolGetter(IntPtr cls, string getter) => owner.RequireMethod(cls, getter, false, "System.Boolean");

            var button = owner.C("UnityEngine.UI.dll", "UnityEngine.UI", "Button");
            EventData = UiType("BaseEventData");
            owner.RequireMethod(EventData, ".ctor", false, "System.Void", EventSystemType);
            owner.RequireMethod(button, "OnSubmit", false, "System.Void", EventDataType);
            OnSubmit = api.Method(button, "OnSubmit", 1, false, new[] { EventDataType });
            foreach (var getter in new[] { "get_isActiveAndEnabled", "get_isFocused", "get_sendNavigationEvents", "get_alreadySelecting" })
                BoolGetter(owner._eventSystem, getter);
            owner.RequireMethod(owner._eventSystem, "get_currentInputModule", false, "UnityEngine.EventSystems.BaseInputModule");
            owner.RequireMethod(owner._eventSystem, "get_currentSelectedGameObject", false, "UnityEngine.GameObject");

            InputModule = owner.C("Unity.InputSystem.dll", "UnityEngine.InputSystem.UI", "InputSystemUIInputModule");
            ActionReference = InputType("InputActionReference"); SubmitAction = InputType("InputAction");
            BoolGetter(InputModule, "get_isActiveAndEnabled");
            owner.RequireMethod(InputModule, "get_eventSystem", false, EventSystemType);
            owner.RequireMethod(InputModule, "get_submit", false, ActionReferenceType);
            owner.RequireMethod(ActionReference, "get_action", false, ActionType);
            BoolGetter(SubmitAction, "get_enabled");

            GameObject = owner.C("UnityEngine.CoreModule.dll", "UnityEngine", "GameObject");
            EventHandler = UiType("IEventSystemHandler");
            var getComponentsParameters = new[] { "System.Type", "System.Boolean", "System.Boolean",
                "System.Boolean", "System.Boolean", "System.Object" };
            owner.RequireMethod(GameObject, "GetComponentsInternal", false, "System.Array", getComponentsParameters);
            GetComponents = api.Method(GameObject, "GetComponentsInternal", getComponentsParameters.Length, false, getComponentsParameters);
        }
    }

    private sealed class OfficialPlayInputMetadata
    {
        internal readonly IntPtr Button, TouchBlocker, Window, GameManager, SceneManager, InvokableCalls, RuntimeCalls;

        internal OfficialPlayInputMetadata(NativeUiInputBackend owner)
        {
            var api = owner._api;
            IntPtr GameType(string name) => owner.C("Assembly-CSharp.dll", "", name);
            Button = owner.C("UnityEngine.UI.dll", "UnityEngine.UI", "Button");
            TouchBlocker = GameType("TouchBlocker"); Window = GameType("WindowControl");
            owner.RequireMethod(TouchBlocker, "get_Blocked", true, "System.Boolean");
            owner.RequireMethod(Window, "get_HasActiveWindow", true, "System.Boolean");
            GameManager = GameType("GameManager"); SceneManager = owner.C("Assembly-CSharp.dll", "Rizline", "SceneManager");
            owner.RequireField(GameManager, "Instance", "GameManager");
            owner.RequireField(GameManager, "sceneManager", "Rizline.SceneManager");
            owner.RequireField(SceneManager, "_lock", "System.Boolean");
            owner.RequireField(owner._officialChartMetadata!.Card, "onPlay", "System.Boolean");
            owner.RequireMethod(owner._officialChartMetadata.Loop, "get_Dragging", false, "System.Boolean");

            var eventBase = owner.C("UnityEngine.CoreModule.dll", "UnityEngine.Events", "UnityEventBase");
            InvokableCalls = owner.C("UnityEngine.CoreModule.dll", "UnityEngine.Events", "InvokableCallList");
            api.RequireInstanceFieldLayout(eventBase, "m_Calls", "UnityEngine.Events.InvokableCallList", 0x10);
            const string runtimeListType = "System.Collections.Generic.List<UnityEngine.Events.BaseInvokableCall>";
            api.RequireInstanceFieldLayout(InvokableCalls, "m_RuntimeCalls", runtimeListType, 0x18);
            RuntimeCalls = api.InspectMetadataFieldClass(InvokableCalls, "m_RuntimeCalls", runtimeListType).FieldClass.Class;
            api.RequireInstanceFieldLayout(RuntimeCalls, "_size", "System.Int32", 0x18);
        }
    }
}
