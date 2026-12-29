using RizToolbox.Core.Diagnostics;
using RizToolbox.Runtime;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace UnityEngine.SceneManagement
{
    // NativeAbi requires the exact IL2CPP enum name and underlying type.
    internal enum LoadSceneMode : int { Additive = 1 }
}

namespace RizToolbox.Adapter.AudioContent
{
    /// <summary>Only the overlay scene is new. Keep the active LOCAL Level and
    /// the existing return coordinator as the single owner of the next scene.</summary>
    internal sealed partial class NativeLocalStockResultBackend : ILocalStockResultBackend
    {
        private const int BuildIndex = 7;
        private const string SceneType = "UnityEngine.SceneManagement.Scene";
        private const string AsyncType = "UnityEngine.AsyncOperation";
        private readonly NativeRuntime _api;
        private readonly IntPtr _module;
        private readonly ILogger _log;
        private readonly NativeLocalMenuLedger _menu;
        private readonly NativeLocalRunLaunchCoordinator _launch;
        private readonly LocalRunSessionRegistry.SessionHandle _session;
        private readonly IntPtr _controller, _gameObject, _async, _alive, _destroy, _getObject, _sceneOf;
        private readonly IntPtr _active, _byIndex, _name, _valid, _loaded, _load, _unload, _done;
        private Root? _loadOperation, _unloadOperation, _buttons;
        private IntPtr _bound;

        internal NativeLocalStockResultBackend(NativeRuntime api, IMainThreadDispatcher main,
            AdapterBuildProfile profile, IntPtr module, ILogger log, NativeLocalRunLaunchCoordinator launch,
            LocalRunSessionRegistry.SessionHandle session)
        {
            main.VerifyAccess();
            if (!OperatingSystem.IsWindows() || IntPtr.Size != 8 || module == IntPtr.Zero
                || profile.GameAssemblySha256 != LocalContentBuild.Fingerprint || profile.UnityVersion != "2022.3.62f2"
                || !LocalContentBuild.MatchesImage())
                throw new UnsupportedSignatureException("LevelOver presentation requires the verified Steam 27110683 image.");
            (_api, _module, _log, _menu) = (api, module, log, launch.RequireResultMenu(session));
            (_launch, _session) = (launch, session);
            _controller = Game("LevelOverControl");
            _gameObject = Unity("GameObject");
            _async = Unity("AsyncOperation");
            var obj = Unity("Object");
            var scene = Unity("Scene", "UnityEngine.SceneManagement");
            var scenes = Unity("SceneManager", "UnityEngine.SceneManagement");
            _alive = Method(obj, "op_Implicit", "System.Boolean", 0x1540AE0, true, "UnityEngine.Object");
            _destroy = Method(obj, "Destroy", "System.Void", 0x153E7B0, true, "UnityEngine.Object");
            _getObject = Method(Unity("Component"), "get_gameObject", "UnityEngine.GameObject", 0x1536530);
            _sceneOf = Method(_gameObject, "get_scene", SceneType, 0x15390F0);
            _active = Method(scenes, "GetActiveScene", SceneType, 0x15598C0, true);
            _byIndex = Method(scenes, "GetSceneByBuildIndex", SceneType, 0x15599F0, true, "System.Int32");
            _valid = Method(scene, "IsValidInternal", "System.Boolean", 0x155A9E0, true, "System.Int32");
            _loaded = Method(scene, "GetIsLoadedInternal", "System.Boolean", 0x155A920, true, "System.Int32");
            _name = Method(scene, "GetNameInternal", "System.String", 0x155A960, true, "System.Int32");
            _load = Method(scenes, "LoadSceneAsync", AsyncType, 0x1559E50, true,
                "System.String", "UnityEngine.SceneManagement.LoadSceneMode");
            _unload = Method(scenes, "UnloadSceneAsync", AsyncType, 0x155A420, true, SceneType);
            _done = Method(_async, "get_isDone", "System.Boolean", 0x15344C0);
            _api.RequireInstanceFieldLayout(_controller, "shortcutHintOutro", "TweenInfo", 0x48);
            InspectDisplay();
        }

        private IntPtr Unity(string name, string ns = "UnityEngine") => _api.Class("UnityEngine.CoreModule.dll", ns, name);
        private IntPtr Game(string name) => _api.Class("Assembly-CSharp.dll", "", name);
        private IntPtr Ui(string name) => _api.Class("UnityEngine.UI.dll", "UnityEngine.UI", name);
        private IntPtr Method(IntPtr cls, string name, string returns, long rva, bool isStatic = false, params string[] parameters)
        {
            var m = isStatic ? _api.InspectDeclaredStaticMethod(cls, name, parameters, returns, _module)
                : _api.InspectDeclaredMethod(cls, name, parameters, returns, _module);
            if (m.Entry?.Rva != rva || m.GenericMethod || m.InflatedMethod || (m.Flags & 0x400) != 0)
                throw new UnsupportedSignatureException("LevelOver method changed: " + name);
            return m.MethodInfo;
        }

        private bool Alive(IntPtr target) => target != IntPtr.Zero
            && _api.InvokeValueWithPublication<bool>(_alive, IntPtr.Zero, A.Ref(target));
        private IntPtr Require(IntPtr pointer, IntPtr cls, string role)
        {
            if (pointer == IntPtr.Zero || _api.ObjectClass(pointer) != cls)
                throw new InvalidOperationException("Missing or changed LevelOver object: " + role);
            return pointer;
        }
        private IntPtr Field(IntPtr instance, string field, IntPtr cls)
            => Require(_api.ReadWithPublication<IntPtr>(instance, field), cls, field);

        private string ReadString(IntPtr method, IntPtr receiver, params A[] args)
        {
            string? text = null;
            _api.InvokeReferenceWithPublication(method, receiver, p => text = _api.TextWithPublication(p), args);
            return text ?? "";
        }

        public int CurrentLevel()
        {
            var scene = _api.InvokeSceneHandleWithPublication(_active, IntPtr.Zero);
            return scene != 0 && _api.InvokeValueWithPublication<bool>(_loaded, IntPtr.Zero, A.Value(scene))
                && ReadString(_name, IntPtr.Zero, A.Value(scene)) == "Level" ? scene : 0;
        }

        public int ResultScene()
        {
            var scene = _api.InvokeValueWithPublication<NativeSceneHandle>(_byIndex, IntPtr.Zero, A.Value(BuildIndex)).Handle;
            if (scene == 0 || !_api.InvokeValueWithPublication<bool>(_valid, IntPtr.Zero, A.Value(scene))) return 0;
            if (ReadString(_name, IntPtr.Zero, A.Value(scene)) != "LevelOver")
                throw new InvalidOperationException("Scene 7 is not LevelOver.");
            return scene;
        }

        public int ControllerScene(long receiver)
        {
            var controller = Require(new IntPtr(receiver), _controller, "controller");
            if (!Alive(controller)) throw new InvalidOperationException("The LOCAL result controller has expired.");
            var handle = 0;
            _api.InvokeReferenceWithPublication(_getObject, controller, obj =>
                handle = _api.InvokeSceneHandleWithPublication(_sceneOf, Require(obj, _gameObject, "SceneControl")));
            return handle;
        }

        // An unrecognised handle or a second LevelOver is ambiguous. Only a
        // positively identified different loaded scene may run a foreign Start.
        public bool IsUnrelatedScene(int scene) => scene != 0
            && _api.InvokeValueWithPublication<bool>(_valid, IntPtr.Zero, A.Value(scene))
            && _api.InvokeValueWithPublication<bool>(_loaded, IntPtr.Zero, A.Value(scene))
            && ReadString(_name, IntPtr.Zero, A.Value(scene)) is { Length: > 0 } name
            && name is not ("LevelOver" or "Level" or "DontDestroyOnLoad");

        public IDisposable RetainController(long receiver)
        {
            _bound = Require(new IntPtr(receiver), _controller, "result controller");
            return _api.Root(_bound); // Ownership transfers to the session registry.
        }

        public void Load()
        {
            _menu.PrepareResultPage();
            _api.InvokeReferenceWithPublication(_load, IntPtr.Zero,
                p => _loadOperation = _api.Root(Require(p, _async, "scene load")),
                _api.Str("LevelOver"), A.Value(UnityEngine.SceneManagement.LoadSceneMode.Additive));
            if (_loadOperation is null) throw new InvalidOperationException("LevelOver load returned no operation.");
            _log.TryLog(LogLevel.Info, "LOCAL requested the original LevelOver scene.");
        }

        public bool Loaded => _loadOperation is not null && _api.InvokeValueWithPublication<bool>(_done, _loadOperation.Target)
            && _api.InvokeValueWithPublication<bool>(_loaded, IntPtr.Zero, A.Value(ResultScene()));

        public void Unload(int scene)
        {
            if (!_departing || _exit is not null || _buttons is null || scene == 0 || scene != ResultScene() || !Alive(_bound) || _unloadOperation is not null)
                throw new InvalidOperationException("The LevelOver retirement owner changed.");
            // BottomCanvas is marked DontDestroyOnLoad by the stock scene.
            // Never use Find here: other scenes have a BottomCanvas as well.
            var buttons = _buttons.Target;
            if (!Alive(buttons)) throw new InvalidOperationException("The result buttons were already destroyed.");
            _api.InvokeVoidWithPublication(_destroy, IntPtr.Zero, A.Ref(buttons));
            _api.InvokeReferenceWithPublication(_unload, IntPtr.Zero,
                p => _unloadOperation = _api.Root(Require(p, _async, "scene unload")), A.Value(new NativeSceneHandle(scene)));
            if (_unloadOperation is null) throw new InvalidOperationException("LevelOver unload returned no operation.");
        }
        public bool Unloaded => _unloadOperation is not null && _api.InvokeValueWithPublication<bool>(_done, _unloadOperation.Target)
            && !Alive(_bound) && _buttons is not null && !Alive(_buttons.Target);

        public void Release()
        {
            _buttons!.Dispose();
            _unloadOperation!.Dispose();
            _loadOperation!.Dispose();
            _log.TryLog(LogLevel.Info, "LOCAL retired LevelOver and its shortcut canvas.");
        }
    }
}
