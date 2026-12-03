using RizToolbox.Runtime;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    // Serialized level1 GameStartButton (Button path ID 147), in dispatch order.
    private static readonly TitleListener[] StockTitleListeners =
    {
        new("SceneManager, Assembly-CSharp", "SetLoadOverEvent", 2, "GameManager", "SceneManager", "TouchToStartAnimation", "EventTrigger"),
        new("SceneManager, Assembly-CSharp", "SetLoadOverEvent", 2, "GameManager", "SceneManager", "AudioSource", "EventTrigger"),
        new("SceneManager, Assembly-CSharp", "DontDestroyOnLoadScene", 2, "GameManager", "SceneManager", "CameraObject", "GameObject"),
        new("SceneManager, Assembly-CSharp", "DontDestroyOnLoadScene", 2, "GameManager", "SceneManager", "AudioSource", "GameObject"),
        new("SceneManager, Assembly-CSharp", "StartNextScenePrepared", 4, "GameManager", "SceneManager", Float: 1.7f),
        new("SceneManager, Assembly-CSharp", "DontDestroyOnLoadScene", 2, "GameManager", "SceneManager", "TouchToStartAnimation", "GameObject"),
        new("BlockTouchService, Assembly-CSharp", "BlockTouch", 4, "GameStartButton", "BlockTouchService", Float: 1.7f),
        new("BlockTouchService, Assembly-CSharp", "BlockBack", 4, "GameStartButton", "BlockTouchService", Float: 2.3f),
        new("UnityEngine.UI.Selectable, UnityEngine.UI", "set_interactable", 6, "GameStartButton", "Button"),
        new("TweenOneShootControl, Assembly-CSharp", "Play", 1, "OutAnim", "TweenOneShootControl"),
        new("UnityEngine.Behaviour, UnityEngine", "set_enabled", 6, "Canvas", "DontDestroyOnLoad", Bool: true),
        new("UnityEngine.Behaviour, UnityEngine", "set_enabled", 6, "Canvas", "DestroyThis", Bool: true),
        new("GameStartParticleControl, Assembly-CSharp", "PlayExitAnim", 1, "BG Particle System", "GameStartParticleControl")
    };

    private readonly record struct TitleListener(string Type, string Method, int Mode, string Owner, string Class,
        string? ArgumentOwner = null, string? ArgumentClass = null, float Float = 0f, bool Bool = false);

    private void OpenStockTitle()
    {
        var scene = RequireOfficialScene("GameStart");
        IntPtr Game(string name) => C("Assembly-CSharp.dll", "", name);
        IntPtr Core(string space, string name) => C("UnityEngine.CoreModule.dll", space, name);
        void Field(IntPtr type, string name, string signature, int offset) => _api.RequireInstanceFieldLayout(type, name, signature, offset);
        var starts = Game("GameStart");
        var barClass = Game("GameStartNowBarControl");
        var managerClass = Game("GameManager");
        var transitionClass = C("Assembly-CSharp.dll", "Rizline", "SceneManager");
        var gameObject = Core("UnityEngine", "GameObject");
        var stockButton = _officialPlayMetadata ??= new OfficialPlayButtonMetadata(this);
        var window = Game("WindowControl");
        var inputBlock = Game("TouchBlocker");
        RequireMethod(window, "get_HasActiveWindow", true, "System.Boolean");
        RequireMethod(inputBlock, "get_Blocked", true, "System.Boolean");
        Field(starts, "nowBarControl", "GameStartNowBarControl", 0x28);
        Field(starts, "gameStartButton", "UnityEngine.UI.Button", 0x38);
        Field(barClass, "gameStartButton", "UnityEngine.GameObject", 0x40);
        Field(transitionClass, "_lock", "System.Boolean", 0x30);
        Field(transitionClass, "_nextScene", "System.String", 0x38);
        Field(transitionClass, "_async", "UnityEngine.AsyncOperation", 0x58);
        void GuardInput()
        {
            if (_focusSource().Any(focus => focus.Modal || focus.TextEditing)
                || _api.Unbox<bool>(_api.CallStatic(window, "get_HasActiveWindow")))
                throw new UiBackendException(ErrorCode.InvalidGameState,
                    "A window requires manual interaction before the stock title can continue.");
            if (_api.Unbox<bool>(_api.CallStatic(inputBlock, "get_Blocked")))
                throw UnavailableOfficialChart("The stock title input is still blocked.");
        }
        GuardInput();
        using var manager = HoldOfficialObject(_api.ReadStatic<IntPtr>(managerClass, "Instance"), "stock game manager", managerClass, unity: true);
        using var transition = HoldOfficialObject(_api.Read<IntPtr>(manager.Target, "sceneManager"), "stock title scene manager", transitionClass, unity: true);
        var resources = Core("UnityEngine", "Resources");
        RequireMethod(resources, "FindObjectsOfTypeAll", true, "UnityEngine.Object[]", "System.Type");
        using var startType = HoldOfficialObject(_api.Type(starts), "stock title Type");
        using var all = HoldOfficialObject(_api.CallStatic(resources, "FindObjectsOfTypeAll", A.Ref(startType.Target)), "stock title controls");
        var candidates = _api.ArrayItems(all.Target).Take(17).ToArray();
        if (candidates.Length > 16) throw UnavailableOfficialChart("The stock title controls exceed the discovery bound.");
        var match = IntPtr.Zero;
        foreach (var pointer in candidates)
        {
            if (pointer == IntPtr.Zero || !Alive(pointer)) continue;
            using var candidate = HoldOfficialObject(pointer, "title controller", starts, unity: true);
            using var owner = HoldOfficialObject(_api.Call(candidate.Target, "get_gameObject"), "title owner", gameObject, unity: true);
            if (!IsCurrentOfficialOwner(candidate, owner, scene)) continue;
            if (match != IntPtr.Zero || ObjectName(owner) != "GameStart")
                throw new UiBackendException(ErrorCode.InvalidGameState, "The stock title controller is ambiguous.");
            match = candidate.Target;
        }
        using var start = HoldOfficialObject(match, "active GameStart controller", starts, unity: true);
        using var startOwner = HoldOfficialOwner(start, scene);
        using var bar = HoldOfficialObject(_api.Read<IntPtr>(start.Target, "nowBarControl"), "stock title progress", barClass, unity: true);
        using var barOwner = HoldOfficialObject(_api.Call(bar.Target, "get_gameObject"), "title progress owner", gameObject, unity: true);
        using var button = HoldOfficialObject(_api.Read<IntPtr>(start.Target, "gameStartButton"), "stock Start button", stockButton.Button, unity: true);
        using var buttonOwner = HoldOfficialOwner(button, scene);
        void Ready()
        {
            if (RequireOfficialScene("GameStart") != scene || !IsCurrentOfficialOwner(start, startOwner, scene)
                || ObjectScene(barOwner) != scene || ObjectName(barOwner) != "NowBar" || !IsCurrentOfficialOwner(button, buttonOwner, scene)
                || ObjectName(buttonOwner) != "GameStartButton" || !_api.Unbox<bool>(_api.Call(button.Target, "IsInteractable"))
                || _api.Read<IntPtr>(bar.Target, "gameStartButton") != buttonOwner.Target || _api.Read<bool>(transition.Target, "_lock")
                || _api.Read<IntPtr>(transition.Target, "_async") == IntPtr.Zero || _api.ReadString(transition.Target, "_nextScene") != "MainMenu")
                throw UnavailableOfficialChart("The stock Start button or its prepared MainMenu transition is still unavailable.");
        }
        Ready();
        using var click = HoldOfficialObject(_api.Read<IntPtr>(button.Target, "m_OnClick"), "stock title callback", stockButton.ClickEvent);
        using var persistent = HoldOfficialObject(_api.Read<IntPtr>(click.Target, "m_PersistentCalls"), "title listener group", stockButton.PersistentGroup);
        using var calls = HoldOfficialObject(_api.Read<IntPtr>(persistent.Target, "m_Calls"), "title listeners", stockButton.PersistentList);
        var version = _api.Read<int>(calls.Target, "_version");
        if (_api.Read<int>(calls.Target, "_size") != StockTitleListeners.Length)
            throw BadTitleListeners();

        var eventBase = Core("UnityEngine.Events", "UnityEventBase");
        var callList = Core("UnityEngine.Events", "InvokableCallList");
        var arguments = Core("UnityEngine.Events", "ArgumentCache");
        Field(eventBase, "m_Calls", "UnityEngine.Events.InvokableCallList", 0x10);
        Field(eventBase, "m_CallsDirty", "System.Boolean", 0x20);
        Field(stockButton.PersistentCall, "m_Arguments", "UnityEngine.Events.ArgumentCache", 0x30);
        Field(arguments, "m_ObjectArgument", "UnityEngine.Object", 0x10);
        Field(arguments, "m_FloatArgument", "System.Single", 0x24);
        Field(arguments, "m_BoolArgument", "System.Boolean", 0x30);
        using var invokables = HoldOfficialObject(_api.Read<IntPtr>(click.Target, "m_Calls"), "title invokable callbacks", callList);
        var caches = new[] { ("m_PersistentCalls", 0x10), ("m_RuntimeCalls", 0x18), ("m_ExecutingCalls", 0x20) }
            .Select(row => (row.Item1, BindOfficialList(callList, row.Item1, "UnityEngine.Events.BaseInvokableCall", row.Item2).List)).ToArray();

        for (var index = 0; index < StockTitleListeners.Length; index++)
        {
            var expected = StockTitleListeners[index];
            using var listener = HoldOfficialObject(_api.Invoke(stockButton.PersistentItem, calls.Target, A.Value(index)), "title listener", stockButton.PersistentCall);
            var actual = ReadOfficialPlayListener(listener);
            if (actual.Type != expected.Type || actual.Method != expected.Method || actual.Mode != expected.Mode || actual.State != 2
                || !MatchObject(actual.Target, expected.Class, expected.Owner)) throw BadTitleListeners();
            using var args = HoldOfficialObject(_api.Read<IntPtr>(listener.Target, "m_Arguments"), "title listener argument", arguments);
            if (expected.Mode == 2 && !MatchObject(_api.Read<IntPtr>(args.Target, "m_ObjectArgument"), expected.ArgumentClass!, expected.ArgumentOwner!)
                || expected.Mode == 4 && _api.Read<float>(args.Target, "m_FloatArgument") != expected.Float
                || expected.Mode == 6 && _api.Read<bool>(args.Target, "m_BoolArgument") != expected.Bool)
                throw BadTitleListeners();
        }
        var trigger = StockProbeMethod(starts, "TriggerGameStart", "System.Void", Array.Empty<string>(), 0x3e7260, 0x60,
            "6b2227e36a769696251e7adad50ae3e680be13eac2356e974997f683d14fd1ce");
        _ = StockProbeMethod(transitionClass, "StartNextScenePrepared", "System.Void", new[] { "System.Single" }, 0x401fb0, 0x60,
            "fa681242d3e71b2a8cae12c479b019242fc4f6ead1146ace33f21454ce3462a6");
        _ = StockProbeMethod(Core("UnityEngine.Events", "UnityEvent"), "Invoke", "System.Void", Array.Empty<string>(), 0x15642e0, 0x280,
            "042b18fd63a88c541ffab02cd1f0c660f8c18eb1e7369f6603c1402f876629fa");
        GuardInput();
        Ready();
        if (_api.ReadStatic<IntPtr>(managerClass, "Instance") != manager.Target || _api.Read<IntPtr>(manager.Target, "sceneManager") != transition.Target
            || _api.Read<IntPtr>(start.Target, "nowBarControl") != bar.Target || _api.Read<IntPtr>(start.Target, "gameStartButton") != button.Target
            || GetComponent(buttonOwner.Target, stockButton.Button) != button.Target || _api.Read<IntPtr>(button.Target, "m_OnClick") != click.Target
            || _api.Read<IntPtr>(click.Target, "m_PersistentCalls") != persistent.Target || _api.Read<IntPtr>(persistent.Target, "m_Calls") != calls.Target
            || _api.Read<IntPtr>(click.Target, "m_Calls") != invokables.Target || !_api.Read<bool>(click.Target, "m_CallsDirty")
            || _api.Read<int>(calls.Target, "_version") != version)
            throw BadTitleListeners();
        foreach (var (field, type) in caches)
        {
            using var list = HoldOfficialObject(_api.Read<IntPtr>(invokables.Target, field), "title invokable list", type);
            if (_api.Read<int>(list.Target, "_size") != 0) throw BadTitleListeners();
        }
        _api.Invoke(trigger, start.Target);

        bool MatchObject(IntPtr pointer, string cls, string owner)
        {
            if (pointer == IntPtr.Zero) return false;
            var type = cls switch { "GameObject" => gameObject, "SceneManager" => transitionClass, "Button" => stockButton.Button, _ => Game(cls) };
            using var value = HoldOfficialObject(pointer, "title listener object", type, unity: true);
            if (cls == "SceneManager" && value.Target != transition.Target || cls == "Button" && value.Target != button.Target) return false;
            using var obj = cls == "GameObject" ? _api.Root(value.Target)
                : HoldOfficialObject(_api.Call(value.Target, "get_gameObject"), "title listener owner", gameObject, unity: true);
            return ObjectName(obj) == owner && (cls == "SceneManager" ? GetComponent(obj.Target, managerClass) == manager.Target : ObjectScene(obj) == scene);
        }
    }

    private static UiBackendException BadTitleListeners()
        => new(ErrorCode.UnsupportedSignature, "The stock Start button has an unexpected listener or callback cache.");
}
