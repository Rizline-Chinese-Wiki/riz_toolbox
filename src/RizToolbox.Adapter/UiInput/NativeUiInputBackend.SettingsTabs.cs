using RizToolbox.Runtime;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    // Call only for a new, inactive copy. A selected stock tab or card may have
    // been disabled by its owner. Never inherit that state or its listeners.
    private void PrepareStockButton(IntPtr button, IntPtr type)
    {
        using var click = _api.NewExact(_api.NestedClass(type, "ButtonClickedEvent"), Array.Empty<string>());
        _api.Call(button, "set_onClick", A.Ref(click.Target));
        _api.Call(button, "set_interactable", A.Value(true));
        if (_api.Call(button, "get_onClick") != click.Target ||
            _api.Unbox<int>(_api.Call(click.Target, "GetPersistentEventCount")) != 0 ||
            !_api.Unbox<bool>(_api.Call(button, "get_interactable")))
            throw new UnsupportedSignatureException("The stock button copy did not accept a clean, interactive action.");
    }

    private Root StockTabSource(Root list)
    {
        var meta = _officialChartMetadata!;
        var disc = C("Assembly-CSharp.dll", "", "DiscTabControl");
        var button = C("UnityEngine.UI.dll", "UnityEngine.UI", "Button");
        _api.RequireInstanceFieldLayout(meta.LevelList, "discTabControl", "DiscTabControl", 0x20);
        _api.RequireInstanceFieldLayout(disc, "discTabItemPrefab", "UnityEngine.UI.Button", 0x28);
        using var tabs = HoldOfficialObject(_api.Read<IntPtr>(list.Target, "discTabControl"),
            "disc selector", disc, unity: true);
        return HoldOfficialObject(_api.Read<IntPtr>(tabs.Target, "discTabItemPrefab"),
            "disc tab template", button, unity: true);
    }

    private Root StockChild(Root parent, string name)
    {
        var child = HoldOfficialObject(_api.CallTyped(parent.Target, "Find", new[] { "System.String" },
            _api.Str(name)), name, unity: true);
        try
        {
            if (_api.Call(child.Target, "get_parent") != parent.Target ||
                !UniqueNamedOfficialChild(parent.Target, child.Target, name))
                throw UnavailableOfficialChart("Ambiguous original control " + name);
            return child;
        }
        catch { child.Dispose(); throw; }
    }

    // LevelListSettingsControl.pages and pageTabButtons remain the game's four
    // original entries. This extra button opens an independent original popup.
    private (Root Go, Root Button, Root Text) InstantiateSettingsTab(Root canvas, string title)
    {
        if (!HasGamePageProfile) throw new NotSupportedException("No stock Settings layout for this build.");
        var scene = RequireOfficialScene();
        var meta = _officialChartMetadata ??= new OfficialChartMetadata(this);
        var control = C("Assembly-CSharp.dll", "", "LevelListSettingsControl");
        _api.RequireInstanceFieldLayout(meta.LevelList, "settingsControl", "LevelListSettingsControl", 0x28);
        using var list = HoldOfficialObject(_api.ReadStatic<IntPtr>(meta.LevelList, "instance"),
            "song list", meta.LevelList, unity: true);
        using var listObject = HoldOfficialOwner(list, scene);
        using var settings = HoldOfficialObject(_api.Read<IntPtr>(list.Target, "settingsControl"),
            "settings control", control, unity: true);
        using var source = StockTabSource(list);
        bool Current() => RequireOfficialScene() == scene &&
            _api.ReadStatic<IntPtr>(meta.LevelList, "instance") == list.Target &&
            _api.Read<IntPtr>(list.Target, "settingsControl") == settings.Target;
        return WithSettingsSelector(canvas, settings, scene, Current,
            (parent, verify) => CopyBlankTab(source, parent, title, verify));
    }

    private T WithSettingsSelector<T>(Root canvas, Root settings, int scene, Func<bool> current,
        Func<Root, Func<bool>, T> use)
    {
        using var root = HoldOfficialObject(Transform(settings.Target), "settings transform", unity: true);
        using var window = StockChild(root, "Window");
        using var bar = StockChild(window, "TopBar");
        using var selector = StockChild(bar, "SettingSelector");
        using var parent = StockChild(selector, "Setting");
        using var go = HoldOfficialObject(_api.Call(parent.Target, "get_gameObject"), "settings tabs", unity: true);
        var layout = C("UnityEngine.UI.dll", "UnityEngine.UI", "HorizontalLayoutGroup");
        using var group = HoldOfficialObject(GetComponent(go.Target, layout), "settings tab layout", layout, unity: true);
        foreach (var name in new[] { "GameplayTabItem", "DisplayTabItem", "VisualTabItem", "SoundTabItem" })
        {
            using var sibling = StockChild(parent, name);
        }
        bool Verify() => current() && Alive(group.Target) && Alive(settings.Target) && ObjectScene(go) == scene &&
            _api.Call(root.Target, "get_parent") == Transform(canvas.Target) &&
            _api.Call(window.Target, "get_parent") == root.Target &&
            _api.Call(bar.Target, "get_parent") == window.Target &&
            _api.Call(selector.Target, "get_parent") == bar.Target &&
            _api.Call(parent.Target, "get_parent") == selector.Target;
        if (!Verify()) throw new TargetExpiredException("The game settings selector changed.");
        return use(parent, Verify);
    }
}
