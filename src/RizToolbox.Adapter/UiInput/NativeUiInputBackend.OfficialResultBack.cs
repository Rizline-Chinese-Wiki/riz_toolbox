using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    internal const string ReturnOfficialLevelList = "game.level-over.return-official-level-list";

    private Result NavigateOfficialResultBack()
    {
        try
        {
            if (_officialChartBuild is not { GameAssemblySha256: OfficialInputFingerprint, UnityVersion: "2022.3.62f2" }
                || !OperatingSystem.IsWindows() || IntPtr.Size != 8)
                throw new UiBackendException(ErrorCode.UnsupportedBuild, "This command requires the pinned Steam Windows x64 build.");
            if (_readingOfficialChart) throw new UiBackendException(ErrorCode.Conflict, "An official navigation operation is already in progress.");
            _readingOfficialChart = true;
            try { ReturnFromStockResult(); }
            finally { _readingOfficialChart = false; }
            return Result.Ok();
        }
        catch (UiBackendException error) { return Fail(error.Code, error.Message, error.Code == ErrorCode.NavigationUnavailable); }
        catch (TargetExpiredException error) { return Fail(ErrorCode.TargetExpired, error.Message); }
        catch (Exception error) when (error is MissingMemberException or UnsupportedSignatureException)
        { return Fail(ErrorCode.UnsupportedSignature, error.Message); }
        catch (Exception error) { return Fail(ErrorCode.InternalError, error.Message); }
        static Result Fail(ErrorCode code, string message, bool retryable = false)
            => Result.Fail(new(code, message, UiInputCapabilityIds.Navigation, ReturnOfficialLevelList, retryable));
    }

    private void ReturnFromStockResult()
    {
        IntPtr GameClass(string name) => C("Assembly-CSharp.dll", "", name);
        var scene = RequireOfficialResultScene();
        var controllerClass = GameClass("LevelOverControl");
        var resultClass = GameClass("InsideLevelResult");
        var metadataClass = GameClass("LevelMetadata");
        var managerClass = GameClass("GameManager");
        var transitionClass = C("Assembly-CSharp.dll", "Rizline", "SceneManager");
        var touchBlocker = GameClass("TouchBlocker");
        var window = GameClass("WindowControl");
        _api.RequireInstanceFieldLayout(controllerClass, "leave", "System.Boolean", 0x150);
        _api.RequireInstanceFieldLayout(controllerClass, "levelOverInfo", "InsideLevelResult", 0x168);
        _api.RequireInstanceFieldLayout(controllerClass, "onBack", "UnityEngine.Events.UnityEvent", 0x20);
        _api.RequireInstanceFieldLayout(controllerClass, "shortcutHintOutro", "TweenInfo", 0x48);
        _api.RequireInstanceFieldLayout(resultClass, "metadata", "ILevelMetadata", 0x10);
        RequireField(managerClass, "Instance", "GameManager");
        RequireField(managerClass, "sceneManager", "Rizline.SceneManager");
        RequireField(transitionClass, "_lock", "System.Boolean");
        RequireMethod(touchBlocker, "get_Blocked", true, "System.Boolean");
        RequireMethod(window, "get_HasActiveWindow", true, "System.Boolean");
        RequireMethod(_resources, "FindObjectsOfTypeAll", true, "UnityEngine.Object[]", "System.Type");

        using var controller = FindOfficialResultController(controllerClass, scene);
        using var page = HoldOfficialObject(_api.Call(controller.Target, "get_gameObject"), "stock result page", unity: true);
        using var result = HoldOfficialObject(_api.Read<IntPtr>(controller.Target, "levelOverInfo"), "stock result", resultClass);
        using var metadata = HoldOfficialObject(_api.Read<IntPtr>(result.Target, "metadata"), "official result metadata", metadataClass);
        using var onBack = HoldOfficialObject(_api.Read<IntPtr>(controller.Target, "onBack"), "stock Back event");
        using var outro = HoldOfficialObject(_api.Read<IntPtr>(controller.Target, "shortcutHintOutro"), "stock result outro");
        using var manager = HoldOfficialObject(_api.ReadStatic<IntPtr>(managerClass, "Instance"), "game manager", managerClass, unity: true);
        using var transition = HoldOfficialObject(_api.Read<IntPtr>(manager.Target, "sceneManager"), "game scene manager", transitionClass, unity: true);
        var from = StockProbeMethod(metadataClass, "get_From", "System.String", Array.Empty<string>(), 0x3774e0, 0x30,
            "5aae17fc0a30b70924d2f73280c28e5bac173f9fbdc439ba39b0382b74b32cc6");
        var captured = new OfficialResultBackRoute(scene, controller.Target, result.Target, metadata.Target);
        var back = ExactHookBroker.ResolveStockResultBack(_api, GameplayClockNativeProfile.RequireMappedModule(), OfficialInputFingerprint);
        CompleteOfficialResultBack(captured, ReadRoute, () =>
        {
            try { _api.Invoke(back.MethodInfo, controller.Target); }
            catch (Exception error)
            {
                throw new UiBackendException(ErrorCode.InternalError,
                    "The original stock Back action did not return normally. Verify the scene before retrying. " + error.Message);
            }
            if (_api.Unbox<int>(_api.CallStatic(_sceneManager, "GetActiveScene")) == scene && Alive(controller.Target)
                && !_api.Read<bool>(controller.Target, "leave"))
                throw new UiBackendException(ErrorCode.InvalidGameState, "The original stock Back action did not start leaving the result page.");
        });

        OfficialResultBackRoute ReadRoute()
        {
            if (_disposed) throw new UiBackendException(ErrorCode.ScopeExpired, "The native UI backend has expired.");
            if (_focusSource().Any(x => x.Modal || x.TextEditing)
                || _api.Unbox<bool>(_api.CallStatic(touchBlocker, "get_Blocked"))
                || _api.Unbox<bool>(_api.CallStatic(window, "get_HasActiveWindow"))
                || _api.Read<bool>(transition.Target, "_lock") || _api.Read<bool>(controller.Target, "leave"))
                throw UnavailableOfficialChart("The result page is busy or game or framework input is blocked.");
            if (_api.Text(_api.Invoke(from, metadata.Target)) != "LevelList")
                throw new UiBackendException(ErrorCode.OperationUnsupported, "The stock result does not return to the official LevelList.");
            using var active = FindOfficialResultController(controllerClass, scene);
            if (RequireOfficialResultScene() != scene || active.Target != controller.Target
                || _api.Call(controller.Target, "get_gameObject") != page.Target || !IsCurrentOfficialOwner(controller, page, scene)
                || _api.Read<IntPtr>(controller.Target, "onBack") != onBack.Target
                || _api.Read<IntPtr>(controller.Target, "shortcutHintOutro") != outro.Target
                || _api.ReadStatic<IntPtr>(managerClass, "Instance") != manager.Target
                || _api.Read<IntPtr>(manager.Target, "sceneManager") != transition.Target
                || _api.Read<bool>(transition.Target, "_lock") || _api.Read<bool>(controller.Target, "leave"))
                throw new TargetExpiredException("The stock result page or scene owner changed before Back.");
            return new(scene, active.Target, _api.Read<IntPtr>(controller.Target, "levelOverInfo"), _api.Read<IntPtr>(result.Target, "metadata"));
        }
    }

    private int RequireOfficialResultScene()
    {
        var scene = _api.Unbox<int>(_api.CallStatic(_sceneManager, "GetActiveScene"));
        if (!_api.Unbox<bool>(_api.CallStatic(_scene, "IsValidInternal", A.Value(scene)))
            || !_api.Unbox<bool>(_api.CallStatic(_scene, "GetIsLoadedInternal", A.Value(scene)))
            || _api.Text(_api.CallStatic(_scene, "GetNameInternal", A.Value(scene))) != "LevelOver")
            throw UnavailableOfficialChart("The active loaded scene is not the stock LevelOver scene.");
        return scene;
    }

    private NativeRuntime.RootHandle FindOfficialResultController(IntPtr type, int scene)
    {
        using var array = HoldOfficialObject(_api.CallStatic(_resources, "FindObjectsOfTypeAll", A.Ref(_api.Type(type))), "result pages");
        NativeRuntime.RootHandle? selected = null;
        try
        {
            var pointers = _api.ArrayItems(array.Target).Take(17).ToArray();
            if (pointers.Length > 16) throw UnavailableOfficialChart("The stock result page count is outside its expected bound.");
            foreach (var pointer in pointers)
            {
                if (pointer == IntPtr.Zero) continue;
                using var candidate = _api.Root(pointer);
                if (_api.ObjectClass(candidate.Target) != type || !Alive(candidate.Target)
                    || !_api.Unbox<bool>(_api.Call(candidate.Target, "get_isActiveAndEnabled"))) continue;
                using var owner = HoldOfficialObject(_api.Call(candidate.Target, "get_gameObject"), "stock result page", unity: true);
                if (ObjectScene(owner) != scene) continue;
                if (selected is not null) throw UnavailableOfficialChart("More than one active stock result page owns the current scene.");
                selected = _api.Root(candidate.Target);
            }
            var result = selected ?? throw UnavailableOfficialChart("The active stock result page is unavailable.");
            selected = null;
            return result;
        }
        finally { selected?.Dispose(); }
    }

    internal readonly record struct OfficialResultBackRoute(int Scene, IntPtr Controller, IntPtr Result, IntPtr Metadata);

    internal static void CompleteOfficialResultBack(OfficialResultBackRoute captured, Func<OfficialResultBackRoute> readRoute, Action dispatch)
    {
        if (readRoute() != captured)
            throw new UiBackendException(ErrorCode.TargetExpired, "The stock result or official metadata changed before Back.");
        dispatch();
    }
}
