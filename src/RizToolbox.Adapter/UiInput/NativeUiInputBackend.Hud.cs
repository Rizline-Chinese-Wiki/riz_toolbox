using RizToolbox.Adapter.Visual;
using RizToolbox.Runtime;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend : IStockHudBackend
{
    private readonly Func<Root?>? _observedController;
    public bool SupportsHudSections => !_disposed && HasGamePageProfile && _observedController is not null;

    // Keep the text in the left margin, outside the centered note panel.
    internal static (float X, float Y, float Width, float Height) HudBounds(float width, float height,
        float panelWidth, float rowHeight, float margin, float? canvasWidth = null, float? canvasHeight = null)
    {
        var visibleWidth = Math.Min(width, canvasWidth ?? width);
        var visibleHeight = Math.Min(height, canvasHeight ?? height);
        var available = (visibleWidth - panelWidth) * .5f - 2 * margin;
        if (!float.IsFinite(width + height + visibleHeight + available + rowHeight + margin) ||
            panelWidth <= 0 || margin <= 0 || available < 240 || rowHeight is < 18 or > 52 ||
            visibleHeight < margin * 2 + rowHeight * 8)
            throw new InvalidOperationException("Insufficient space outside the original gameplay panel.");
        return (margin + (width - visibleWidth) / 2, margin + (height - visibleHeight) / 2,
            Math.Min(available, 480), rowHeight * 4);
    }

    internal static (float X, float Y, float Width, float Height) PauseBounds(
        float titleWidth, float titleHeight, float artistHeight, float artistY, float titleX, float buttonsWidth)
    {
        // Both the cover and the title are centered relative to the pause
        // illustration. The button column has its own layout and navigation.
        if (!float.IsFinite(titleWidth + titleHeight + artistHeight + artistY + titleX + buttonsWidth) ||
            titleWidth is < 240 or > 640 || titleHeight is < 30 or > 120 || artistHeight is < 24 or > 72 ||
            artistY is >= 0 or < -140 || buttonsWidth <= 0 || titleX - titleWidth / 2 < buttonsWidth / 2 + 24)
            throw new InvalidOperationException("The pause title no longer clears the navigation column.");
        return (0, titleHeight / 2 - artistY + artistHeight * .75f, titleWidth, Math.Min(artistHeight, 36) * 4);
    }

    public IStockHudLabel? TryMountHudText(string text, bool paused)
    {
        _main.VerifyAccess();
        if (!SupportsHudSections || SceneName != "Level")
            throw new NotSupportedException("The normal gameplay HUD is unavailable.");
        using var controller = _observedController!() ?? throw new InvalidOperationException("Controller retired.");
        var normal = C("Assembly-CSharp.dll", "", "NormalModeInLevelController");
        if (_api.ObjectClass(controller.Target) != normal || !Alive(controller.Target) ||
            !_api.Unbox<bool>(_api.Call(controller.Target, "get_isActiveAndEnabled")))
            throw new InvalidOperationException("Expected the observed normal controller.");

        var pause = C("Assembly-CSharp.dll", "", "PauseUIControl");
        using var menu = HoldOfficialObject(_api.Read<IntPtr>(controller.Target, "pauseUIControl"), "pause menu", pause, unity: true);
        // The lifecycle observer can still describe the previous surface
        // on this frame. Do not create or modify a label on either canvas.
        if (_api.Read<bool>(menu.Target, "_pausing") != paused) return null;
        if (paused) return MountPausedText(controller, menu, text);

        // sharedassets4 has *two* sibling Canvases. Walk from the actual score
        // label, then cross-check its opposite number and the controller root.
        var tmp = C("Unity.TextMeshPro.dll", "TMPro", "TextMeshProUGUI");
        Root Score(string field)
        {
            if (_api.DescribeFieldType(normal, field) is not ("TMPro.TextMeshProUGUI" or "TMPro.TMP_Text"))
                throw new NotSupportedException("Changed score display field: " + field);
            return HoldOfficialObject(_api.Read<IntPtr>(controller.Target, field), field, tmp, unity: true);
        }
        using var left = Score("textValueLeft");
        using var right = Score("textValueRight");
        using var value = HoldOfficialObject(Transform(left.Target), "left score", unity: true);
        using var textLeft = HudParent(value, "TextValueLeft");
        using var displayLeft = HudParent(textLeft, "ScoreDisplayLeft");
        using var top = HudParent(displayLeft, "TopInformation");
        using var panel = HudParent(top, "Panel");
        using var canvas = HudParent(panel, "Canvas");
        using var rightValue = StockChild(top, "ScoreDisplayRight");
        using var textRight = StockChild(rightValue, "TextValueRight");
        using var rightLabel = StockChild(textRight, "Value");
        if (ObjectName(value) != "Value" || rightLabel.Target != Transform(right.Target) ||
            _api.Call(canvas.Target, "get_parent") != Transform(controller.Target))
            throw new InvalidOperationException("The score fields do not share the active HUD.");
        using var details = StockChild(canvas, "DetailedInformation");
        using var song = StockChild(details, "Songinfo");
        using var artist = StockChild(song, "Artist");
        var area = HudRect(details);
        var viewport = HudRect(canvas);
        var scale = _api.Unbox<NativeVector3>(_api.Call(panel.Target, "get_localScale"));
        var bounds = HudBounds(area.Width, area.Height, HudRect(panel).Width * scale.X,
            HudRect(artist).Height, -Position(artist).X, viewport.Width, viewport.Height);
        return CloneHudText(controller, details, artist, text, bounds, false);
    }

    private Root HudParent(Root child, string expected)
    {
        var parent = HoldOfficialObject(_api.Call(child.Target, "get_parent"), expected, unity: true);
        try
        {
            if (ObjectName(parent) != expected) throw new InvalidOperationException("Changed HUD path: " + expected);
            return parent;
        }
        catch { parent.Dispose(); throw; }
    }

    private NativeRect HudRect(Root item) => _api.Unbox<NativeRect>(_api.Call(item.Target, "get_rect"));
    private Vec2 Position(Root item) => _api.Unbox<Vec2>(_api.Call(item.Target, "get_anchoredPosition"));

    private IStockHudLabel MountPausedText(Root controller, Root menu, string text)
    {
        using var root = HoldOfficialObject(Transform(menu.Target), "pause panel", unity: true);
        using var content = HudParent(root, "Content");
        using var canvas = HudParent(content, "Canvas");
        if (ObjectName(root) != "PauseUI" || _api.Call(canvas.Target, "get_parent") != Transform(controller.Target))
            throw new InvalidOperationException("The pause menu does not belong to the current controller.");
        using var illustration = StockChild(root, "Illustration");
        using var title = StockChild(illustration, "Title");
        using var artist = StockChild(title, "Artist");
        using var buttons = StockChild(root, "Buttons");
        var size = HudRect(title);
        var bounds = PauseBounds(size.Width, size.Height, HudRect(artist).Height,
            Position(artist).Y, Position(title).X, HudRect(buttons).Width);
        return CloneHudText(controller, title, artist, text, bounds, true);
    }

    private IStockHudLabel CloneHudText(Root controller, Root parent, Root artist, string text,
        (float X, float Y, float Width, float Height) bounds, bool paused)
    {
        var go = C("UnityEngine.CoreModule.dll", "UnityEngine", "GameObject");
        var textType = C("UnityEngine.UI.dll", "UnityEngine.UI", "Text");
        using var source = HoldOfficialObject(_api.Call(artist.Target, "get_gameObject"), "HUD artist", go, unity: true);
        using var original = HoldOfficialObject(GetComponent(source.Target, textType), "original artist text", textType, unity: true);
        if (_api.Unbox<int>(_api.Call(artist.Target, "get_childCount")) != 0 ||
            !_api.Unbox<bool>(_api.Call(original.Target, "get_isActiveAndEnabled")))
            throw new InvalidOperationException("The game's detail labels are hidden or changed.");

        var slot = NewRect(paused ? "RizToolbox.PauseSections" : "RizToolbox.HudSections", parent.Target);
        try
        {
            _api.Call(slot.Target, "SetActive", A.Value(false));
            Place(slot.Target, bounds.X, bounds.Y, bounds.Width, bounds.Height);
            var instantiate = _api.Method(_object, "Instantiate", 3, true,
                new[] { "UnityEngine.Object", "UnityEngine.Transform", "System.Boolean" });
            var clone = _api.Invoke(instantiate, IntPtr.Zero, A.Ref(source.Target), A.Ref(Transform(slot.Target)), A.Value(false));
            if (clone == source.Target) throw new InvalidOperationException("HUD label aliases its template.");
            using var label = HoldOfficialObject(clone, "HUD artist clone", go, unity: true);
            var component = HoldOfficialObject(GetComponent(label.Target, textType), "HUD text", textType, unity: true);
            try
            {
                _api.Call(component.Target, "set_raycastTarget", A.Value(false));
                _api.Call(component.Target, "set_supportRichText", A.Value(false));
                var anchor = paused ? UnityEngine.TextAnchor.UpperCenter : UnityEngine.TextAnchor.UpperLeft;
                _api.Call(component.Target, "set_alignment", A.Value(anchor));
                _api.Call(component.Target, "set_resizeTextForBestFit", A.Value(true));
                _api.Call(component.Target, "set_resizeTextMinSize", A.Value(12));
                _api.Call(component.Target, "set_resizeTextMaxSize", A.Value((int)(bounds.Height / 4)));
                _api.Call(component.Target, "set_text", _api.Str(text));
                Place(label.Target, 0, 0, bounds.Width, bounds.Height);
                _api.Call(slot.Target, "SetActive", A.Value(true));
                VerifyStockLabel(component, anchor, text);
                return new HudLabel(this, slot, component, InstanceId(controller), text, paused);
            }
            catch { component.Dispose(); throw; }
        }
        catch { Destroy(slot); throw; }
    }

    // A formatter can finish before Unity even creates the label. Read the
    // clone back once, after OnEnable, while the mount still owns cleanup.
    private void VerifyStockLabel(Root component, UnityEngine.TextAnchor anchor, string text)
    {
        if (_api.Unbox<UnityEngine.TextAnchor>(_api.Call(component.Target, "get_alignment")) != anchor ||
            _api.Text(_api.Call(component.Target, "get_text")) != text)
            throw new InvalidOperationException("The stock label did not retain its alignment and text.");
    }

    private sealed class HudLabel : IStockHudLabel
    {
        private readonly NativeUiInputBackend _owner;
        private readonly int _controller;
        private Root? _slot, _label;
        private string _last;
        private readonly bool _paused;
        internal HudLabel(NativeUiInputBackend owner, Root slot, Root label, int controller, string text, bool paused)
            => (_owner, _slot, _label, _controller, _last, _paused) = (owner, slot, label, controller, text, paused);
        public bool Present(string text)
        {
            _owner._main.VerifyAccess();
            if (_label is null || _slot is null || !_owner.Alive(_label.Target) || !_owner.Alive(_slot.Target) ||
                !_owner._api.Unbox<bool>(_owner._api.Call(_label.Target, "get_isActiveAndEnabled"))) return false;
            using var current = _owner._observedController!();
            if (current is null || !_owner.Alive(current.Target) || _owner.InstanceId(current) != _controller) return false;
            var menu = _owner._api.Read<IntPtr>(current.Target, "pauseUIControl");
            if (menu == IntPtr.Zero || !_owner.Alive(menu) || _owner._api.Read<bool>(menu, "_pausing") != _paused)
                return false;
            if (text != _last) _owner._api.Call(_label.Target, "set_text", _owner._api.Str(text));
            _last = text;
            return true;
        }
        public void Dispose()
        {
            try { Interlocked.Exchange(ref _label, null)?.Dispose(); }
            finally { _owner.Destroy(Interlocked.Exchange(ref _slot, null)); }
        }
    }
}
