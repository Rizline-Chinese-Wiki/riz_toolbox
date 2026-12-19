using RizToolbox.Runtime;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    public bool SupportsSongButtons => HasGamePageProfile;
    private long _songCanvasGeneration;
    private (int Scene, int Canvas)? _lastSongCanvas;

    private UiMountInfo DescribeSongSelectMount()
    {
        const string ownership = "Borrowed LevelList card Canvas. Only the new descendants belong to this window.";
        try
        {
            if (SceneName == "LevelList")
            {
                using var canvas = SongSelectCanvas();
                var key = (RequireOfficialScene(), InstanceId(canvas));
                if (_lastSongCanvas != key) { _lastSongCanvas = key; ++_songCanvasGeneration; }
                return new(UiMountIds.SongSelect, true, "LevelList", null, _songCanvasGeneration, ownership);
            }
            _lastSongCanvas = null;
            return new(UiMountIds.SongSelect, false, null, "Open the song list first.", _songCanvasGeneration,
                ownership, ErrorCode.TargetMissing);
        }
        catch (Exception error)
        {
            _lastSongCanvas = null;
            return new(UiMountIds.SongSelect, false, null, error.Message, _songCanvasGeneration, ownership,
                error is NotSupportedException or MissingMemberException ? ErrorCode.UnsupportedSignature : ErrorCode.TargetMissing);
        }
    }

    // Disc changes can replace the card without changing the Unity scene.
    // Borrow the same live component chain used by the original Play command.
    private NativeRuntime.RootHandle SongSelectCanvas()
    {
        if (_canvasProjectionUnsupported is not null) throw new UnsupportedSignatureException(_canvasProjectionUnsupported);
        if (!HasGamePageProfile) throw new NotSupportedException("No verified song-list profile for this game.");
        var scene = RequireOfficialScene();
        var metadata = _officialChartMetadata ??= new OfficialChartMetadata(this);
        using var list = HoldOfficialObject(_api.ReadStatic<IntPtr>(metadata.LevelList, "instance"), "LevelList", metadata.LevelList, unity: true);
        if (!_api.Unbox<bool>(_api.CallStatic(metadata.LevelList, "get_LoadOver")))
            throw UnavailableOfficialChart("The song list is still loading.");
        using var loop = HoldOfficialObject(_api.Read<IntPtr>(list.Target, "levelLoopList"), "level loop", metadata.Loop, unity: true);
        using var card = HoldOfficialObject(_api.Read<IntPtr>(loop.Target, "levelCardControl"), "level card", metadata.Card, unity: true);
        RequireOfficialCardOwners(list, loop, card);
        using var listObject = HoldOfficialOwner(list, scene);
        using var loopObject = HoldOfficialOwner(loop, scene);
        using var cardObject = HoldOfficialOwner(card, scene);
        var canvas = ParentCanvas(card.Target);
        try
        {
            using var canvasObject = HoldOfficialOwner(canvas, scene);
            if (RequireOfficialScene() != scene || !_api.Unbox<bool>(_api.CallStatic(metadata.LevelList, "get_LoadOver"))
                || _api.ReadStatic<IntPtr>(metadata.LevelList, "instance") != list.Target
                || _api.Read<IntPtr>(list.Target, "levelLoopList") != loop.Target
                || _api.Read<IntPtr>(loop.Target, "levelCardControl") != card.Target)
                throw new TargetExpiredException("The original song card changed while mounting the window.");
            RequireOfficialCardOwners(list, loop, card);
            return canvas;
        }
        catch { canvas.Dispose(); throw; }
    }

    // DiscTabControl.Awake uses the serialized blank DiscTabItem. Cloning an
    // item already added by Awake could also carry a stock disc selection.
    private (NativeRuntime.RootHandle Go, NativeRuntime.RootHandle Button, NativeRuntime.RootHandle Text)
        InstantiateDiscTab(NativeRuntime.RootHandle canvas, string title)
    {
        var scene = RequireOfficialScene();
        var metadata = _officialChartMetadata ??= new OfficialChartMetadata(this);
        var tabsType = C("Assembly-CSharp.dll", "", "DiscTabControl");
        var buttonType = C("UnityEngine.UI.dll", "UnityEngine.UI", "Button");
        var transform = C("UnityEngine.CoreModule.dll", "UnityEngine", "Transform");
        _api.RequireInstanceFieldLayout(metadata.LevelList, "discTabControl", "DiscTabControl", 0x20);
        _api.RequireInstanceFieldLayout(tabsType, "discTabItemPrefab", "UnityEngine.UI.Button", 0x28);
        _api.RequireInstanceFieldLayout(tabsType, "discTabItemParent", "UnityEngine.Transform", 0x30);
        using var list = HoldOfficialObject(_api.ReadStatic<IntPtr>(metadata.LevelList, "instance"), "LevelList", metadata.LevelList, unity: true);
        using var tabs = HoldOfficialObject(_api.Read<IntPtr>(list.Target, "discTabControl"), "disc selector", tabsType, unity: true);
        using var tabsObject = HoldOfficialOwner(tabs, scene);
        using var prefab = HoldOfficialObject(_api.Read<IntPtr>(tabs.Target, "discTabItemPrefab"), "DiscTabItem", buttonType, unity: true);
        using var parent = HoldOfficialObject(_api.Read<IntPtr>(tabs.Target, "discTabItemParent"), "Discs", unity: true);
        _api.RequireAssignable(transform, _api.ObjectClass(parent.Target));
        using var parentObject = HoldOfficialObject(_api.Call(parent.Target, "get_gameObject"), "disc tab parent", unity: true);
        using var original = HoldOfficialObject(_api.Call(prefab.Target, "get_gameObject"), "disc tab asset", unity: true);
        using var current = ParentCanvas(tabs.Target);
        if (current.Target != canvas.Target || ObjectScene(parentObject) != scene || ObjectScene(original) != 0
            || ObjectName(original) != "DiscTabItem" || ObjectName(parentObject) != "Discs"
            || !_api.Unbox<bool>(_api.Call(parentObject.Target, "get_activeInHierarchy"))
            || _api.Call(parent.Target, "get_parent") != Transform(tabsObject.Target))
            throw new TargetExpiredException("The stock disc selector, item template or parent changed.");

        return CopyBlankTab(prefab, parent, title, () =>
            _api.Read<IntPtr>(tabs.Target, "discTabItemParent") == parent.Target &&
            _api.Read<IntPtr>(list.Target, "discTabControl") == tabs.Target && RequireOfficialScene() == scene);
    }

    // Stock slots share the serialized, unbound template. Never clone a live tab
    // with page listeners, localization updates or an entry in the game's page array.
    private (Root Go, Root Button, Root Text) CopyBlankTab(Root prefab, Root parent, string title, Func<bool> verify)
    {
        var buttonType = C("UnityEngine.UI.dll", "UnityEngine.UI", "Button");
        var textType = C("UnityEngine.UI.dll", "UnityEngine.UI", "Text");
        using var parentObject = HoldOfficialObject(_api.Call(parent.Target, "get_gameObject"), "tab owner", unity: true);
        using var original = HoldOfficialObject(_api.Call(prefab.Target, "get_gameObject"), "tab prefab", unity: true);
        if (ObjectScene(original) != 0 || ObjectName(original) != "DiscTabItem" || !verify())
            throw UnavailableOfficialChart("Missing original tab prefab or destination.");
        var scene = ObjectScene(parentObject);

        void RequireBlank(IntPtr button)
        {
            using var click = HoldOfficialObject(_api.Call(button, "get_onClick"), "DiscTabItem.onClick");
            if (_api.Unbox<int>(_api.Call(click.Target, "GetPersistentEventCount")) != 0)
                throw new UnsupportedSignatureException("A disc tab with a persistent action cannot be shared.");
        }

        RequireBlank(prefab.Target);
        var clone = _api.Method(_object, "Instantiate", 3, true,
            new[] { "UnityEngine.Object", "UnityEngine.Transform", "System.Boolean" });
        NativeRuntime.RootHandle? go = null, button = null, text = null;
        try
        {
            button = HoldOfficialObject(_api.Invoke(clone, IntPtr.Zero, A.Ref(prefab.Target), A.Ref(parent.Target), A.Value(false)),
                "new disc tab", buttonType, unity: true);
            if (button.Target == prefab.Target) throw new InvalidOperationException("Disc tab clone aliased its source.");
            go = HoldOfficialObject(_api.Call(button.Target, "get_gameObject"), "owned tab", unity: true);
            // The settings selector is intentionally inactive until the page opens.
            if (go.Target == original.Target || ObjectScene(go) != scene ||
                _api.Call(button.Target, "get_gameObject") != go.Target ||
                !_api.Unbox<bool>(_api.Call(go.Target, "get_activeSelf")) ||
                _api.Unbox<bool>(_api.Call(go.Target, "get_activeInHierarchy")) !=
                    _api.Unbox<bool>(_api.Call(parentObject.Target, "get_activeInHierarchy")))
                throw new TargetExpiredException("The new button is not under its intended owner.");
            RequireBlank(button.Target);
            text = HoldOfficialObject(GetComponent(go.Target, textType), "disc tab text", textType, unity: true);
            if (_api.Call(Transform(go.Target), "get_parent") != parent.Target || !verify())
                throw new TargetExpiredException("The disc selector changed while adding a tab.");
            _api.Call(text.Target, "set_supportRichText", A.Value(false));
            _api.Call(text.Target, "set_text", _api.Str(title));
            return (go, button, text);
        }
        catch
        {
            text?.Dispose();
            button?.Dispose();
            if (go?.Target == original.Target) go.Dispose();
            else if (go is not null) Destroy(go);
            throw;
        }
    }
}
