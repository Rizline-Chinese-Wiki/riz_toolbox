using RizToolbox.Adapter.Visual;
using RizToolbox.Runtime;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend : IStockResultBackend
{
    public bool SupportsResultSections => !_disposed && HasGamePageProfile;

    // LevelOver in Steam 27110683. Keep the original buttons, localizer, keyboard bindings
    // and right-aligned shortcut group intact. Only the label is copied into our own slot.
    public IDisposable MountResultText(string text)
    {
        _main.VerifyAccess();
        if (!SupportsResultSections || SceneName != "LevelOver")
            throw new NotSupportedException("The original LevelOver page is not active.");

        var scene = _api.Unbox<int>(_api.CallStatic(_sceneManager, "GetActiveScene"));
        var go = C("UnityEngine.CoreModule.dll", "UnityEngine", "GameObject");
        using var hint = HoldOfficialObject(_api.CallStatic(go, "Find", _api.Str("/BottomCanvas/ShortcutHint")),
            "LevelOver shortcuts", go, unity: true);
        if (scene == 0 || ObjectScene(hint) != scene)
            throw new InvalidOperationException("Shortcut hints belong to another scene.");

        Root Child(string path)
        {
            var pointer = _api.CallTyped(Transform(hint.Target), "Find", new[] { "System.String" }, _api.Str(path));
            using var child = HoldOfficialObject(pointer, path, unity: true);
            return HoldOfficialObject(_api.Call(child.Target, "get_gameObject"), path, go, unity: true);
        }
        Vec2 Pos(Root item) => _api.Unbox<Vec2>(_api.Call(Transform(item.Target), "get_anchoredPosition"));
        NativeRect Rect(Root item) => _api.Unbox<NativeRect>(_api.Call(Transform(item.Target), "get_rect"));

        using var back = Child("BackButton");
        using var retry = Child("RetryButton");
        using var hints = Child("Content");
        using var source = Child("RetryButton/Text");
        var retryPos = Pos(retry);
        var gap = retryPos.X - Pos(back).X - Rect(back).Width;
        var start = retryPos.X + Rect(retry).Width + gap;
        var width = Rect(hint).Width + Pos(hints).X - Rect(hints).Width - gap - start;
        var height = Rect(retry).Height;
        if (!float.IsFinite(start + width + height + retryPos.Y) || gap < 0 || start < 0 || width < 180 || height <= 0)
            throw new InvalidOperationException("Insufficient space between result controls.");

        var slot = NewRect("RizToolbox.ResultSections", Transform(hint.Target));
        try
        {
            _api.Call(slot.Target, "SetActive", A.Value(false));
            Place(slot.Target, start, height * .5f - retryPos.Y, width, height);
            var instantiate = _api.Method(_object, "Instantiate", 3, true,
                new[] { "UnityEngine.Object", "UnityEngine.Transform", "System.Boolean" });
            var obj = _api.Invoke(instantiate, IntPtr.Zero, A.Ref(source.Target), A.Ref(Transform(slot.Target)), A.Value(false));
            if (obj == source.Target) throw new InvalidOperationException("Result label clone aliases its template.");
            using var label = HoldOfficialObject(obj, "result label", go, unity: true);
            var localization = C("Assembly-CSharp.dll", "", "MultiLanguageTextLoader");
            using var loader = HoldOfficialObject(GetComponent(label.Target, localization), "cloned text loader", localization, unity: true);
            _api.Call(loader.Target, "set_enabled", A.Value(false));
            var textClass = C("UnityEngine.UI.dll", "UnityEngine.UI", "Text");
            using var component = HoldOfficialObject(GetComponent(label.Target, textClass), "result text", textClass, unity: true);
            _api.Call(component.Target, "set_raycastTarget", A.Value(false));
            _api.Call(component.Target, "set_supportRichText", A.Value(false));
            _api.Call(component.Target, "set_alignment", A.Value(UnityEngine.TextAnchor.MiddleLeft));
            _api.Call(component.Target, "set_resizeTextForBestFit", A.Value(true));
            _api.Call(component.Target, "set_text", _api.Str(text));
            Place(label.Target, 0, 0, width, height);
            _api.Call(slot.Target, "SetActive", A.Value(true));
            VerifyStockLabel(component, UnityEngine.TextAnchor.MiddleLeft, text);
            return new ResultSlot(this, slot);
        }
        catch { Destroy(slot); throw; }
    }

    private sealed class ResultSlot : IDisposable
    {
        private readonly NativeUiInputBackend _owner;
        private Root? _slot;
        internal ResultSlot(NativeUiInputBackend owner, Root slot) => (_owner, _slot) = (owner, slot);
        public void Dispose() => _owner.Destroy(Interlocked.Exchange(ref _slot, null));
    }
}
