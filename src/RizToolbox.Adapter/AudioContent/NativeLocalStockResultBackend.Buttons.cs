using RizToolbox.Runtime;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace RizToolbox.Adapter.AudioContent;

internal sealed partial class NativeLocalStockResultBackend
{
    private Root Reference(IntPtr method, IntPtr owner, IntPtr expected, string role, params A[] args)
    {
        Root? root = null;
        try
        {
            _api.InvokeReferenceWithPublication(method, owner, p => root = _api.Root(Require(p, expected, role)), args);
            return root ?? throw new InvalidOperationException("LevelOver reference was not published: " + role);
        }
        catch { root?.Dispose(); throw; }
    }

    private Root Component(IntPtr obj, IntPtr cls)
        => Reference(Method(_gameObject, "GetComponent", "UnityEngine.Component", 0x1538A80, false, "System.Type"),
            obj, cls, "result component", A.Ref(_api.Type(cls)));

    private IntPtr Indexer(IntPtr collection, string returns)
    {
        var method = _api.Method(_api.ObjectClass(collection), "get_Item", 1, false, new[] { "System.Int32" });
        if (_api.DescribeReturnType(method) != returns)
            throw new UnsupportedSignatureException("LevelOver indexer changed: " + returns);
        return method;
    }

    // Only submit a stock, unmodified persistent callback. The button must
    // still lead to the exact receiver registered before LevelOver.Start.
    private void RequireListener(IntPtr click, IntPtr target, string method)
    {
        if (ReadListener(click, method, 0, 1) != target)
            throw new InvalidOperationException("The LevelOver listener target changed: " + method);
    }

    private IntPtr ReadListener(IntPtr click, string method, int index, int count, bool enables = false)
    {
        var group = Field(click, "m_PersistentCalls", Unity("PersistentCallGroup", "UnityEngine.Events"));
        var calls = _api.ReadWithPublication<IntPtr>(group, "m_Calls");
        var version = _api.ReadWithPublication<int>(calls, "_version");
        var invokers = Field(click, "m_Calls", Unity("InvokableCallList", "UnityEngine.Events"));
        var runtime = _api.ReadWithPublication<IntPtr>(invokers, "m_RuntimeCalls");
        if (_api.ReadWithPublication<int>(calls, "_size") != count || _api.ReadWithPublication<int>(runtime, "_size") != 0)
            throw new InvalidOperationException("Unexpected listeners on the LevelOver control: " + method);

        using var listener = Reference(Indexer(calls, "UnityEngine.Events.PersistentCall"), calls,
            Unity("PersistentCall", "UnityEngine.Events"), "result listener", A.Value(index));
        var item = listener.Target;
        const int voidMode = 1, boolMode = 6, runtimeOnly = 2;
        var target = _api.ReadWithPublication<IntPtr>(item, "m_Target");
        if (target == IntPtr.Zero
            || _api.TextWithPublication(_api.ReadWithPublication<IntPtr>(item, "m_MethodName")) != method
            || (int)_api.ReadWithPublication<UnityEngine.Events.PersistentListenerMode>(item, "m_Mode") != (enables ? boolMode : voidMode)
            || enables && !_api.ReadWithPublication<bool>(Field(item, "m_Arguments", Unity("ArgumentCache", "UnityEngine.Events")), "m_BoolArgument")
            || (int)_api.ReadWithPublication<UnityEngine.Events.UnityEventCallState>(item, "m_CallState") != runtimeOnly
            || _api.ReadWithPublication<IntPtr>(group, "m_Calls") != calls
            || _api.ReadWithPublication<int>(calls, "_version") != version)
            throw new InvalidOperationException("The LevelOver listener changed: " + method);
        return target;
    }

    // BackButton goes through the game's shared BackInvoker. A newer popup
    // can take precedence, so never send Back until this page is first again.
    private bool OwnsBack()
    {
        using var sceneObject = Reference(_getObject, _bound, _gameObject, "SceneControl");
        using var action = Component(sceneObject.Target, Game("BackAction"));
        var eventClass = Unity("UnityEvent", "UnityEngine.Events");
        var back = Field(action.Target, "back", eventClass);
        RequireListener(back, _bound, "Back");
        var bar = Game("BottomBar");
        var instance = Require(_api.ReadStatic<IntPtr>(bar, "instance"), bar, "BottomBar");
        var gate = Require(_api.ReadStatic<IntPtr>(bar, "<BackLock>k__BackingField"), Game("MultiLock"), "BackLock");
        if (!Alive(instance) || _api.ReadWithPublication<int>(gate, "count") != 0) return false;
        var order = _api.ReadWithPublication<IntPtr>(instance, "_onBackIndexList");
        var map = _api.ReadWithPublication<IntPtr>(instance, "_onBackEventMap");
        var key = _api.ReadWithPublication<int>(action.Target, "_onBackIndex");
        if (key <= 0 || _api.ReadWithPublication<int>(order, "_size") == 0
            || _api.InvokeValueWithPublication<int>(Indexer(order, "System.Int32"), order, A.Value(0)) != key) return false;
        using var current = Reference(Indexer(map, "UnityEngine.Events.UnityEvent"), map, eventClass, "current Back", A.Value(key));
        return current.Target == back;
    }

    public bool TryPress(LocalRunHostResultAction action)
    {
        if (!Alive(_bound) || _buttons is null || !Alive(_buttons.Target) || _unloadOperation is not null)
            throw new InvalidOperationException("The LOCAL shortcut canvas is no longer live.");
        var canvas = _buttons.Target;
        var canvasGroup = _api.Class("UnityEngine.UIModule.dll", "UnityEngine", "CanvasGroup");
        using var group = Component(canvas, canvasGroup);
        if (!_api.InvokeValueWithPublication<bool>(Method(canvasGroup, "get_blocksRaycasts", "System.Boolean", 0x17586E0),
            group.Target)) return false;

        var retry = action == LocalRunHostResultAction.Retry;
        var rect = Unity("RectTransform");
        using var parent = Reference(Method(_gameObject, "get_transform", "UnityEngine.Transform", 0x1539140),
            canvas, rect, "BottomCanvas");
        using var child = Reference(Method(Unity("Transform"), "Find", "UnityEngine.Transform", 0x1560450, false, "System.String"),
            parent.Target, rect, "shortcut button", _api.Str(retry ? "ShortcutHint/RetryButton" : "ShortcutHint/BackButton"));
        using var obj = Reference(_getObject, child.Target, _gameObject, "button object");
        var button = Ui("Button");
        using var item = Component(obj.Target, button);
        var click = Field(item.Target, "m_OnClick", _api.NestedClass(button, "ButtonClickedEvent"));
        if (retry) RequireListener(click, _bound, "Retry");
        else
        {
            using var invoker = Component(obj.Target, Game("BackInvoker"));
            RequireListener(click, invoker.Target, "InvokeBack");
            if (!OwnsBack()) return false;
        }
        if (!_api.InvokeValueWithPublication<bool>(Method(Unity("Behaviour"), "get_isActiveAndEnabled", "System.Boolean", 0x1535100), item.Target)
            || !_api.InvokeValueWithPublication<bool>(Method(Ui("Selectable"), "IsInteractable", "System.Boolean", 0x177E890), item.Target))
            return false;
        _api.InvokeVoidWithPublication(Method(button, "Press", "System.Void", 0x15D6F80), item.Target);
        return true;
    }
}
