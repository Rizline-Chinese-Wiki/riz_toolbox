using RizToolbox.Runtime;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    // SettingCanvas is a separate persistent root in level2. It does not belong
    // to mainButtonCanvasGroup. Resolve it only on mount, never on every Tick.
    private Root MainSettingsCanvas()
    {
        // Opening Settings hides MainMenuControl. Its activity is meaningful for
        // navigation buttons only. The persistent SettingCanvas owns this tab.
        var identity = SceneIdentity;
        if (!IsMainMenuScene(SceneName))
            throw new TargetExpiredException("The main settings scene changed.");
        var gameObject = C("UnityEngine.CoreModule.dll", "UnityEngine", "GameObject");
        var find = _api.Method(gameObject, "Find", 1, true, new[] { "System.String" });
        using var root = HoldOfficialObject(_api.Invoke(find, IntPtr.Zero, _api.Str("/SettingCanvas")),
            "main settings canvas", gameObject, unity: true);
        var persistent = C("Assembly-CSharp.dll", "", "DontDestroyOnLoad");
        using var marker = HoldOfficialObject(GetComponent(root.Target, persistent), "settings lifetime",
            persistent, unity: true);
        using var canvas = HoldOfficialObject(GetComponent(root.Target, _canvasType), "settings canvas", _canvasType, unity: true);
        if (identity != SceneIdentity || ObjectName(root) != "SettingCanvas" ||
            _api.Call(Transform(root.Target), "get_parent") != IntPtr.Zero ||
            _api.Call(marker.Target, "get_gameObject") != root.Target ||
            _api.Call(canvas.Target, "get_gameObject") != root.Target)
            throw new TargetExpiredException("Expected the original settings root.");
        return ParentCanvas(canvas.Target);
    }

    private (Root Go, Root Button, Root Text) InstantiateMainSettingsTab(Root canvas, string title)
        => WithMainSettings(canvas, (source, loader, parent, current) =>
            CopyTab(source, parent, title, current, loader));

    // Unlike LevelList, the main menu has no DiscTabItem prefab. Borrow the
    // same stock GameplayTabItem style for the entry and its popup choices.
    private T WithMainSettings<T>(Root canvas, Func<Root, Root, Root, Func<bool>, T> use)
    {
        var identity = SceneIdentity;
        using var currentCanvas = MainSettingsCanvas();
        if (currentCanvas.Target != canvas.Target)
            throw new TargetExpiredException("The main settings canvas changed.");
        using var canvasGo = HoldOfficialObject(_api.Call(canvas.Target, "get_gameObject"), "settings root", unity: true);
        using var transform = HoldOfficialObject(Transform(canvasGo.Target), "settings canvas transform", unity: true);
        using var root = StockChild(transform, "Settings");
        using var go = HoldOfficialObject(_api.Call(root.Target, "get_gameObject"), "settings object", unity: true);
        var control = C("Assembly-CSharp.dll", "", "LevelListSettingsControl");
        using var settings = HoldOfficialObject(GetComponent(go.Target, control), "settings control", control, unity: true);
        bool Current()
        {
            if (identity != SceneIdentity || !Active(canvas.Target) || !Alive(settings.Target)) return false;
            return _api.Call(canvas.Target, "get_gameObject") == canvasGo.Target &&
                GetComponent(canvasGo.Target, _canvasType) == canvas.Target &&
                _api.Call(transform.Target, "get_parent") == IntPtr.Zero &&
                GetComponent(go.Target, control) == settings.Target;
        }
        return WithSettingsSelector(canvas, settings, ObjectScene(canvasGo), Current, (parent, verify) =>
        {
            using var tab = StockChild(parent, "GameplayTabItem");
            using var tabGo = HoldOfficialObject(_api.Call(tab.Target, "get_gameObject"), "stock tab", unity: true);
            var buttonType = C("UnityEngine.UI.dll", "UnityEngine.UI", "Button");
            var labelType = C("UnityEngine.UI.dll", "UnityEngine.UI", "Text");
            var loaderType = C("Assembly-CSharp.dll", "", "MultiLanguageTextLoader");
            using var source = HoldOfficialObject(GetComponent(tabGo.Target, buttonType), "settings button", buttonType, unity: true);
            using var label = HoldOfficialObject(GetComponent(tabGo.Target, labelType), "settings label", labelType, unity: true);
            using var loader = HoldOfficialObject(GetComponent(tabGo.Target, loaderType), "settings localization", loaderType, unity: true);
            bool Valid() => verify() && _api.Call(tab.Target, "get_parent") == parent.Target &&
                _api.Call(source.Target, "get_targetGraphic") == label.Target &&
                GetComponent(tabGo.Target, loaderType) == loader.Target &&
                _api.Unbox<bool>(_api.Call(tabGo.Target, "get_activeSelf"));
            if (!Valid()) throw new TargetExpiredException("The main settings tab changed.");
            return use(source, loader, parent, Valid);
        });
    }

    // Before the clone can run Awake/OnEnable, replace its private event and
    // remove only its own translator. Never change a live page's title/listeners.
    private void PrepareMainTab(Root source, Root loader, Root click, Root button, Root go, Root staging, Root text)
    {
        var kind = _api.ObjectClass(loader.Target);
        using var translation = HoldOfficialObject(GetComponent(go.Target, kind), "cloned translator", kind, unity: true);
        using var copyClick = HoldOfficialObject(_api.Call(button.Target, "get_onClick"), "cloned onClick");
        if (translation.Target == loader.Target || _api.Call(translation.Target, "get_gameObject") != go.Target ||
            _api.Call(Transform(go.Target), "get_parent") != Transform(staging.Target) ||
            _api.Unbox<bool>(_api.Call(go.Target, "get_activeInHierarchy")) ||
            _api.Call(button.Target, "get_targetGraphic") != text.Target ||
            _api.Call(source.Target, "get_targetGraphic") == text.Target || copyClick.Target == click.Target ||
            _api.ObjectClass(copyClick.Target) != _api.ObjectClass(click.Target))
            throw new TargetExpiredException("The new settings button is not an isolated, inactive clone.");

        PrepareStockButton(button.Target, _api.ObjectClass(button.Target));
        var remove = _api.Method(_object, "DestroyImmediate", 2, true, new[] { "UnityEngine.Object", "System.Boolean" });
        _api.Invoke(remove, IntPtr.Zero, A.Ref(translation.Target), A.Value(false));
        if (Alive(translation.Target) || Alive(GetComponent(go.Target, kind)) || !Alive(loader.Target) ||
            _api.Call(button.Target, "get_onClick") == click.Target ||
            _api.Call(source.Target, "get_onClick") != click.Target)
            throw new TargetExpiredException("The cloned settings action and label could not be separated.");
    }
}
