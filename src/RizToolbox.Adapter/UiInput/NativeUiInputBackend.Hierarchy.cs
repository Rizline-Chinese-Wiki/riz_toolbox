using RizToolbox.Runtime;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend : IUiHierarchyBackend
{
    public IUiHierarchyItem OpenUiHierarchy()
    {
        _main.VerifyAccess();
        if (_disposed || !_developerDiagnostics || !HasGamePageProfile)
            throw new UiBackendException(ErrorCode.OperationUnsupported, "需要已适配的开发会话。");
        var scene = SceneName;
        var handle = RequireOfficialScene(scene);

        Root CanvasTransform(Func<Root> locate)
        {
            using var component = locate();
            return HoldOfficialObject(Transform(component.Target), "stock canvas", unity: true);
        }

        Root CanvasAt(string name, string child)
        {
            var go = C("UnityEngine.CoreModule.dll", "UnityEngine", "GameObject");
            using var root = HoldOfficialObject(_api.CallStatic(go, "Find", _api.Str("/" + name)),
                name, go, unity: true);
            using var canvas = HoldOfficialObject(GetComponent(root.Target, _canvasType), name, _canvasType, unity: true);
            using var transform = HoldOfficialObject(Transform(root.Target), name, unity: true);
            if (ObjectScene(root) != handle || ObjectName(root) != name ||
                _api.Call(transform.Target, "get_parent") != IntPtr.Zero)
                throw new TargetExpiredException("The original canvas belongs to another scene.");
            using var anchor = StockChild(transform, child);
            return _api.Root(transform.Target);
        }

        Root GameplayCanvas(int index)
        {
            using var controller = _observedController?.Invoke() ??
                throw new UiBackendException(ErrorCode.NotReady, "尚未观察到当前局的控制器。");
            if (_api.ObjectClass(controller.Target) != C("Assembly-CSharp.dll", "", "NormalModeInLevelController") ||
                !Active(controller.Target))
                throw new TargetExpiredException("The normal gameplay controller is unavailable.");
            using var go = HoldOfficialObject(_api.Call(controller.Target, "get_gameObject"), "controller", unity: true);
            if (ObjectScene(go) != handle) throw new TargetExpiredException("Current gameplay scene changed.");
            using var parent = HoldOfficialObject(Transform(controller.Target), "controller transform", unity: true);
            using var transform = InspectChild(parent, index);
            if (ObjectName(transform) != "Canvas") throw new TargetExpiredException("Gameplay canvas changed.");
            using var anchor = StockChild(transform, index == 0 ? "DetailedInformation" : "Content");
            return _api.Root(transform.Target);
        }

        // The only roots are verified stock UI anchors. Do not enumerate global
        // Unity objects, the persistent debug overlay or unrelated scene roots.
        if (IsMainMenuScene(scene))
            return new SceneBranch(this, scene, () => CanvasTransform(MenuCanvas), () => CanvasTransform(MainSettingsCanvas));
        if (scene is "LevelList" or "LevelOver")
            return new SceneBranch(this, scene, () => CanvasAt("Canvas", scene == "LevelList" ? "Settings" : "Result"),
                () => CanvasAt("BottomCanvas", "ShortcutHint"));
        if (scene == "Level")
            return new SceneBranch(this, scene, () => GameplayCanvas(0), () => GameplayCanvas(1));
        throw new UiBackendException(ErrorCode.OperationUnsupported, "当前场景尚未适配原版层级。");
    }

    private Root InspectChild(Root parent, int index)
    {
        var child = HoldOfficialObject(_api.CallTyped(parent.Target, "GetChild", new[] { "System.Int32" },
            A.Value(index)), "UI child", unity: true);
        try
        {
            if (_api.Call(child.Target, "get_parent") != parent.Target)
                throw new TargetExpiredException("Child was reparented.");
            return child;
        }
        catch { child.Dispose(); throw; }
    }

    private sealed class SceneBranch : IUiHierarchyItem
    {
        private readonly NativeUiInputBackend _owner;
        private readonly Func<Root>[] _roots;
        private readonly string _scene;

        internal SceneBranch(NativeUiInputBackend owner, string scene, params Func<Root>[] roots)
            => (_owner, _scene, _roots) = (owner, scene, roots);

        public int Identity => 0;
        public int ChildCount => _roots.Length;
        public IUiHierarchyItem Child(int index) => new StockItem(_owner, _roots[index]());
        public DeveloperUiNode Describe() => new(_scene, "Scene", true, null, ChildCount);
        public void Dispose() { }
    }

    private sealed class StockItem : IUiHierarchyItem
    {
        private readonly NativeUiInputBackend _owner;
        private readonly Root _transform;
        internal StockItem(NativeUiInputBackend owner, Root transform) => (_owner, _transform) = (owner, transform);
        public int Identity => _owner.InstanceId(_transform);
        public int ChildCount => _owner._api.Unbox<int>(_owner._api.Call(_transform.Target, "get_childCount"));
        public IUiHierarchyItem Child(int index) => new StockItem(_owner, _owner.InspectChild(_transform, index));
        public DeveloperUiNode Describe() => _owner.DescribeUiItem(_transform, ChildCount);
        public void Dispose() => _transform.Dispose();
    }

    private DeveloperUiNode DescribeUiItem(Root transform, int children)
    {
        using var go = HoldOfficialObject(_api.Call(transform.Target, "get_gameObject"), "UI owner", unity: true);
        var name = ObjectName(go);
        if (name.Length > 96) name = name[..95] + "…";
        bool active = _api.Unbox<bool>(_api.Call(go.Target, "get_activeInHierarchy"));
        DeveloperUiNode Row(string component, bool? enabled = null) => new(name, component, active, enabled, children);
        bool Has(IntPtr type) => GetComponent(go.Target, type) != IntPtr.Zero;
        IntPtr Ui(string key) => C("UnityEngine.UI.dll", "UnityEngine.UI", key);
        if (Has(_canvasType)) return Row("Canvas");
        var input = GetComponent(go.Target, Ui("Selectable"));
        if (input != IntPtr.Zero)
        {
            using var control = HoldOfficialObject(input, "Selectable", unity: true);
            var type = _api.ObjectClass(control.Target);
            var role = type == Ui("Button") ? "Button" : type == Ui("Slider") ? "Slider" :
                type == Ui("Toggle") ? "Toggle" : "Selectable";
            return Row(role, Active(control.Target) && _api.Unbox<bool>(_api.Call(control.Target, "IsInteractable")));
        }
        if (Has(Ui("Text"))) return Row("Text");
        if (Has(C("Unity.TextMeshPro.dll", "TMPro", "TMP_Text"))) return Row("TMP");
        if (Has(Ui("Image"))) return Row("Image");
        return Row("Transform");
    }
}
