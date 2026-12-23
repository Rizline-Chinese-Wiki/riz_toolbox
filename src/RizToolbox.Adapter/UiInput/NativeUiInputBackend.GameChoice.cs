using RizToolbox.Core.Diagnostics;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    private bool HasGamePageProfile => HasStockNavigationProfile &&
        _officialChartBuild?.GameAssemblySha256 == NativeFirstInstallImageProfile.Steam27110683;

    private StockChoice? _closingChoice;

    public IStockChoiceWindow OpenChoice(UiChoicePrompt prompt) => OpenStockPopup(prompt, null);

    public IStockChoiceWindow OpenMenu(UiMenuPrompt menu) =>
        OpenStockPopup(new(menu.Id, menu.Title, string.Join("\n", menu.Items)), menu);

    private StockChoice OpenStockPopup(UiChoicePrompt prompt, UiMenuPrompt? menu)
    {
        _main.VerifyAccess();
        if (_disposed || !HasGamePageProfile) throw new NotSupportedException("No verified native popup profile.");
        DrainClosingChoice();
        if (_closingChoice is not null)
            throw new UiBackendException(ErrorCode.Conflict, "The previous game popup has not closed.");
        if (menu is not null)
        {
            if (IsMainMenuScene(SceneName)) { using var owner = MainSettingsCanvas(); }
            else RequireOfficialScene();
        }
        return new StockChoice(this, prompt, menu);
    }

    public void DrainClosingChoice()
    {
        if (_closingChoice is not { } closing) return;
        try
        {
            if (!closing.TryRelease()) return;
            _closingChoice = null;
        }
        catch (Exception error)
        {
            // Do not disturb an unrelated window or call Submit again after an
            // uncertain dispatch. The game can always close its own popup.
            closing.Abandon();
            _closingChoice = null;
            _log?.TryLog(LogLevel.Warning, "Game popup cleanup was not confirmed.", error);
        }
    }

    // WindowCanvasControl owns the actual Canvas, keyboard/gamepad hints, button
    // events and destruction animation. No managed delegate escapes into IL2CPP.
    private sealed partial class StockChoice : IStockChoiceWindow
    {
        private readonly NativeUiInputBackend _owner;
        private NativeRuntime Api => _owner._api;
        private readonly IntPtr _type, _text;
        private readonly string _id;
        private Root? _popup;
        private bool _disposed, _dismissAttempted;

        internal StockChoice(NativeUiInputBackend owner, UiChoicePrompt prompt, UiMenuPrompt? menu = null)
        {
            _owner = owner;
            _id = prompt.Id;
            var factory = owner.C("Assembly-CSharp.dll", "", "WindowCanvasControl");
            _type = owner.C("Assembly-CSharp.dll", "", "WindowControl");
            _text = owner.C("UnityEngine.UI.dll", "UnityEngine.UI", "Text");
            var signature = new[] { "System.String", "System.String", "System.Action<System.Int32>", "System.Int32" };
            owner.RequireMethod(factory, "PopupWindow", false, "WindowControl", signature);
            owner.RequireMethod(_type, "get_HasActiveWindow", true, "System.Boolean");
            owner.RequireMethod(_type, "Submit", false, "System.Void", "System.Int32");
            Api.RequireStaticFieldLayout(factory, "Instance", "WindowCanvasControl", 0);
            Api.RequireStaticFieldLayout(_type, "Windows", "System.Collections.Generic.Stack<WindowControl>", 0);
            Api.RequireInstanceFieldLayout(_type, "titleText", "UnityEngine.UI.Text", 0x20);
            Api.RequireInstanceFieldLayout(_type, "tipTextText", "UnityEngine.UI.Text", 0x28);
            Api.RequireInstanceFieldLayout(_type, "choice", "System.Int32", 0x38);
            Api.RequireInstanceFieldLayout(_type, "Submitted", "System.Boolean", 0x50);
            Api.RequireInstanceFieldLayout(_type, "canSubmit", "System.Boolean", 0x51);
            using var instance = owner.HoldOfficialObject(Api.ReadStatic<IntPtr>(factory, "Instance"),
                "game window service", factory, unity: true);
            var (_, getItem) = owner.BindOfficialList(factory, "windows", "WindowControl", 0x20);
            using var templates = Api.Root(Api.Read<IntPtr>(instance.Target, "windows"));
            if (Api.Read<int>(templates.Target, "_size") != 4)
                throw new UnsupportedSignatureException("Game popup template count changed.");
            using var template = owner.HoldOfficialObject(Api.Invoke(getItem, templates.Target, A.Value(1)),
                "game two-choice window", _type, unity: true);
            using var prefab = owner.HoldOfficialObject(Api.Call(template.Target, "get_gameObject"), "window asset", unity: true);
            if (owner.ObjectName(prefab) != "WindowCanvas (1)" || owner.ObjectScene(prefab) != 0)
                throw new UnsupportedSignatureException("The two-choice game template changed.");
            if (Api.Unbox<bool>(Api.CallStatic(_type, "get_HasActiveWindow")))
                throw new UiBackendException(ErrorCode.Conflict, "Another game window is active.");
            try
            {
                var popup = Api.CallTyped(instance.Target, "PopupWindow", signature,
                    Api.Str(prompt.Title), Api.Str(prompt.Message), A.Ref(IntPtr.Zero), A.Value(1));
                if (popup == template.Target) throw new UnsupportedSignatureException("Popup did not create a new window.");
                _popup = owner.HoldOfficialObject(popup, "active game choice", _type, unity: true);
                using var title = Label("titleText");
                using var body = Label("tipTextText");
                Api.Call(title.Target, "set_supportRichText", A.Value(false));
                Api.Call(body.Target, "set_supportRichText", A.Value(false));
                if (ReadPrompt() != prompt) throw new InvalidOperationException("Game popup did not retain its title and message.");
                if (menu is not null) MountMenu(body, menu);
            }
            catch { Dispose(); throw; }
        }

        private Root Label(string field)
            => _owner.HoldOfficialObject(Api.Read<IntPtr>(_popup!.Target, field), field, _text, unity: true);

        public UiChoicePrompt ReadPrompt()
        {
            if (!Alive || Submitted is not null) throw new TargetExpiredException("The game popup is no longer visible.");
            using var title = Label("titleText");
            using var body = Label("tipTextText");
            return new(_id, Api.Text(Api.Call(title.Target, "get_text")), _menu is null
                ? Api.Text(Api.Call(body.Target, "get_text")) : string.Join("\n", _menu.Items));
        }

        // Submitted and choice belong to the same rooted managed instance even
        // after DestroyThis has finished removing its native scene object.
        private bool DidSubmit => _popup is not null && Api.Read<bool>(_popup.Target, "Submitted");
        public bool Alive => !_disposed && _popup is not null && (DidSubmit || _owner.Alive(_popup.Target));
        public UiChoiceAnswer? Submitted => !DidSubmit || _dismissAttempted ? null :
            Api.Read<int>(_popup!.Target, "choice") switch
            {
                0 => UiChoiceAnswer.Cancel,
                1 => UiChoiceAnswer.Confirm,
                _ => throw new UnsupportedSignatureException("Unknown game popup choice.")
            };

        public Result Dismiss()
        {
            if (_popup is null || _dismissAttempted && DidSubmit) return Result.Ok();
            if (DidSubmit) return Result.Fail(new(ErrorCode.Conflict, "A player answer is pending dispatch."));
            if (_dismissAttempted || !_owner.Alive(_popup.Target))
                throw new TargetExpiredException("The game popup no longer admits an action.");
            if (!Api.Read<bool>(_popup.Target, "canSubmit") || !IsOnlyWindow())
                return Result.Fail(new(ErrorCode.NotReady, "The original popup is opening or covered.", Retryable: true));
            _dismissAttempted = true;
            Api.Call(_popup.Target, "Submit", A.Value(0));
            if (!DidSubmit) throw new InvalidOperationException("The original popup did not acknowledge dismissal.");
            return Result.Ok();
        }

        private bool IsOnlyWindow()
        {
            using var stack = Api.Root(Api.ReadStatic<IntPtr>(_type, "Windows"));
            if (Api.Read<int>(stack.Target, "_size") != 1) return false;
            using var items = Api.Root(Api.Read<IntPtr>(stack.Target, "_array"));
            return Api.ArrayItems(items.Target).FirstOrDefault() == _popup!.Target;
        }

        // A mod may be unloaded before WindowControl.Start enables submission.
        // Retain only this native popup, with no owner callback, until it can close.
        internal bool TryRelease()
        {
            if (_popup is null) return true;
            if (!DidSubmit && _owner.Alive(_popup.Target) && !Dismiss().Success) return false;
            Abandon();
            return true;
        }
        internal void Abandon()
        {
            var popup = _popup;
            _popup = null;
            popup?.Dispose();
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseMenu();
            try
            {
                if (!TryRelease()) _owner._closingChoice = this;
            }
            catch { Abandon(); throw; }
        }

        public bool HitTest(UiPoint screen) => Alive && !DidSubmit;
        public void Focus() { } // Original WindowControl owns focus.
        public void Layout(UiLayout layout) { }
        public UiViewport Viewport => throw new NotSupportedException("The game owns popup layout.");
        public IUiNativeControl Add(UiControlKind kind, UiControlDefinition definition, int characterLimit)
            => throw new NotSupportedException("The game supplies both choice buttons.");
    }
}
