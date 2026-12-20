using RizToolbox.Core.Diagnostics;
using RizToolbox.Runtime;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    internal static int MoveMenu(int index, int count, bool up, bool down)
        => up == down ? index : (index + (up ? count - 1 : 1)) % count;

    // Rows select; only the game's own WindowControl.Submit can confirm.
    private sealed partial class StockChoice
    {
        private readonly List<(Root Go, Root Button, Root Text, IDisposable? Click)> _rows = new();
        private UiMenuPrompt? _menu;
        private IntPtr _pressed, _time;
        private Root? _input;
        private int _selected, _frame;

        public int? MenuSelection => _menu is null ? null : _selected;

        private void MountMenu(Root body, UiMenuPrompt menu)
        {
            if (IsMainMenuScene(_owner.SceneName))
            {
                using var canvas = _owner.MainSettingsCanvas();
                _owner.WithMainSettings(canvas, (source, loader, _, current) =>
                {
                    MountRows(body, menu, source, loader, current);
                    return true;
                });
                return;
            }
            var scene = _owner.RequireOfficialScene();
            var meta = _owner._officialChartMetadata ??= new OfficialChartMetadata(_owner);
            using var list = _owner.HoldOfficialObject(Api.ReadStatic<IntPtr>(meta.LevelList, "instance"),
                "song list", meta.LevelList, unity: true);
            using var listObject = _owner.HoldOfficialOwner(list, scene);
            using var source = _owner.StockTabSource(list);
            MountRows(body, menu, source, null, () => _owner.RequireOfficialScene() == scene &&
                Api.ReadStatic<IntPtr>(meta.LevelList, "instance") == list.Target);
        }

        private void MountRows(Root body, UiMenuPrompt menu, Root source, Root? loader, Func<bool> current)
        {
            using var parent = _owner.HoldOfficialObject(_owner.Transform(body.Target), "menu body", unity: true);
            // WindowControl can push itself during Start, after the factory has returned.
            bool Current() => Alive && !DidSubmit &&
                (!Api.Unbox<bool>(Api.CallStatic(_type, "get_HasActiveWindow")) || IsOnlyWindow()) &&
                Api.Read<IntPtr>(_popup!.Target, "tipTextText") == body.Target && current();

            var input = _owner.C("Assembly-CSharp.dll", "", "InputActionControl");
            var signature = new[] { "RizlineUIAction" };
            try { _pressed = Api.Method(input, "WasPressedThisFrame", 1, true, signature); }
            catch (MissingMethodException)
            {
                _pressed = Api.Method(input, "WasPressedThisFrame", 1, false, signature);
                Api.RequireStaticFieldLayout(input, "instance", "InputActionControl", 0);
                _input = _owner.HoldOfficialObject(Api.ReadStatic<IntPtr>(input, "instance"),
                    "UI input", input, unity: true);
            }
            if (Api.DescribeReturnType(_pressed) != "System.Boolean")
                throw new UnsupportedSignatureException("Stock action query changed.");
            _time = _owner.C("UnityEngine.CoreModule.dll", "UnityEngine", "Time");
            _owner.RequireMethod(_time, "get_frameCount", true, "System.Int32");
            _frame = Frame();
            _menu = menu;
            _selected = menu.Selected;
            Api.Call(body.Target, "set_text", Api.Str(""));
            Api.Call(body.Target, "set_raycastTarget", A.Value(false));

            // The template's message is 700x250. Leave its bottom 65 units
            // clear of the original Cancel/OK controls and their device hints.
            var height = .72f / menu.Items.Count;
            for (var row = 0; row < menu.Items.Count; row++)
            {
                int index = row;
                var (go, button, text) = _owner.CopyTab(source, parent, Caption(index), Current, loader);
                _rows.Add((go, button, text, null));
                var rect = _owner.Transform(go.Target);
                Api.Call(rect, "set_anchorMin", A.Value(new Vec2(.01f, .98f - (index + 1) * height)));
                Api.Call(rect, "set_anchorMax", A.Value(new Vec2(.79f, .98f - index * height)));
                Api.Call(rect, "set_sizeDelta", A.Value(new Vec2(0, 0)));
                Api.Call(rect, "set_anchoredPosition", A.Value(new Vec2(0, 0)));
                Api.Call(text.Target, "set_resizeTextForBestFit", A.Value(true));
                Api.Call(text.Target, "set_resizeTextMinSize", A.Value(12));
                Api.Call(text.Target, "set_resizeTextMaxSize", A.Value(30));
                var click = _owner.RegisterButtonActivation(button.Target, () =>
                {
                    if (Ready() && _owner.Active(button.Target) &&
                        Api.Unbox<bool>(Api.Call(button.Target, "IsInteractable"))) Select(index);
                });
                _rows[index] = (go, button, text, click);
            }
            if (!Current()) throw new TargetExpiredException("The game menu changed while mounting.");
        }

        private string Caption(int index) => (index == _selected ? "> " : "") + _menu!.Items[index];
        private int Frame() => Api.Unbox<int>(Api.CallStatic(_time, "get_frameCount"));
        private bool Pressed(RizlineUIAction action)
            => Api.Unbox<bool>(Api.Invoke(_pressed, _input?.Target ?? IntPtr.Zero, A.Value(action)));
        private bool Ready() => Alive && !DidSubmit && !_dismissAttempted &&
            Api.Read<bool>(_popup!.Target, "canSubmit") && IsOnlyWindow();

        private void Select(int index)
        {
            if (index == _selected) return;
            var previous = _selected;
            _selected = index;
            Api.Call(_rows[previous].Text.Target, "set_text", Api.Str(Caption(previous)));
            Api.Call(_rows[index].Text.Target, "set_text", Api.Str(Caption(index)));
        }

        public void UpdateMenu()
        {
            if (_menu is null || !Ready()) return;
            int frame = Frame();
            if (_frame == frame) return;
            _frame = frame;
            if (_input is not null && !_owner.Alive(_input.Target))
                throw new TargetExpiredException("Original UI input is no longer available.");
            Select(MoveMenu(_selected, _rows.Count, Pressed(RizlineUIAction.Up), Pressed(RizlineUIAction.Down)));
        }

        private void ReleaseMenu()
        {
            void Release(Action action)
            {
                try { action(); }
                catch (Exception ex) { _owner._log?.TryLog(LogLevel.Warning, "Stock menu cleanup failed.", ex); }
            }
            foreach (var row in _rows)
            {
                if (row.Click is { } click) Release(click.Dispose);
                Release(row.Text.Dispose);
                Release(row.Button.Dispose);
                Release(() => _owner.Destroy(row.Go));
            }
            _rows.Clear();
            _menu = null;
            if (_input is not null) Release(_input.Dispose);
            _input = null;
        }
    }
}
