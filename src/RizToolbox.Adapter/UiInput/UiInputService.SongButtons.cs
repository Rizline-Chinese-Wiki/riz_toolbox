using RizToolbox.Core.Input;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class UiInputService
{
    private readonly Dictionary<string, SongButton> _songButtons = new(StringComparer.Ordinal);

    internal sealed partial class View
    {
        public OperationResult<IReadOnlyList<MenuButtonSnapshot>> ReadMenuButtons(bool includeOtherMods = false)
        {
            if (Check() is { } error) return OperationResult<IReadOnlyList<MenuButtonSnapshot>>.Fail(error);
            if (includeOtherMods && !_context.GetCapability(DeveloperCapabilityIds.Inspect).Available)
                return OperationResult<IReadOnlyList<MenuButtonSnapshot>>.Fail(ErrorCode.CapabilityUnavailable,
                    "Reading other mods' buttons requires a Developer session.", DeveloperCapabilityIds.Inspect);
            // Read the existing managed ledger only. The normal window tick retires dead controls.
            var rows = _owner._songButtons.Values
                .Where(item => item.Active && (includeOtherMods || item.PluginId == PluginId))
                .Select(item => item.Snapshot()).ToArray();
            return OperationResult<IReadOnlyList<MenuButtonSnapshot>>.Ok(Array.AsReadOnly(rows));
        }

        public OperationResult<IDisposable> AddSongSelectButton(string id, string title, Action clicked)
            => RegisterTab(id, title, clicked, settings: false);
        public OperationResult<IDisposable> AddSettingsButton(string id, string title, Action clicked)
            => RegisterTab(id, title, clicked, settings: true);

        // Keep a semantic settings button separate from a regular MainMenu window.
        // If the game has no usable selector, never create an overlay in its place.
        internal Result<IUiWindowHandle> OpenTab(string id, string title, string mount)
            => Open(new(id, mount, title, new(new(0, 0, 1920, 1080))), null, null,
                mainSettings: mount == UiMountIds.MainMenu);

        private OperationResult<IDisposable> RegisterTab(string id, string title, Action clicked, bool settings)
        {
            if (Check() is { } error) return OperationResult<IDisposable>.Fail(error);
            if (!UiLocalIds.IsValid(id) || title is null || !Window.ValidTabTitle(title) || clicked is null)
                return OperationResult<IDisposable>.Fail(ErrorCode.InvalidArgument, "Expected a local ID, short tab title and action.");
            if (!_owner._backend.SupportsSongButtons)
                return OperationResult<IDisposable>.Fail(ErrorCode.OperationUnsupported, "No verified song tab for this build.");
            if (!_context.GetCapability(GameCapabilityIds.Scenes).Available)
                return OperationResult<IDisposable>.Fail(ErrorCode.CapabilityUnavailable,
                    "Declare riz.scenes in plugin.json.", GameCapabilityIds.Scenes);
            var key = UiLocalIds.Qualify(PluginId, id);
            if (_owner._songButtons.ContainsKey(key) || _owner._windows.ContainsKey(key))
                return OperationResult<IDisposable>.Fail(ErrorCode.Conflict, "Song button ID already in use.");
            if (_owner._songButtons.Count >= 8)
                return OperationResult<IDisposable>.Fail(ErrorCode.QuotaExceeded, "The song tab limit is reached.");
            var item = Own(new SongButton(_owner, this, key, id, title, clicked, settings));
            _owner._songButtons.Add(key, item);
            try
            {
                item.Start(_context.Events);
                return OperationResult<IDisposable>.Ok(item);
            }
            catch (Exception ex)
            {
                item.Dispose();
                return OperationResult<IDisposable>.Fail(FailureCode(ex), ex.Message);
            }
        }
    }

    private sealed class SongButton : IDisposable
    {
        private const string Button = "tab";
        private readonly UiInputService _owner;
        private readonly View _view;
        private readonly string _key, _id, _title;
        private readonly Action _clicked;
        private IDisposable? _scenes, _frames;
        private Window? _window;
        private readonly bool _settings;
        private string? _mount;
        private bool _disposed;
        private ErrorCode? _reported;
        private double _next;

        internal string PluginId => _view.PluginId;
        internal bool Active => !_disposed && _view.Active;
        internal MenuButtonSnapshot Snapshot()
        {
            var state = _mount is null ? MenuButtonState.OutsideScene :
                _window?.HasControl(Button) == true ? MenuButtonState.Attached :
                double.IsPositiveInfinity(_next) ? MenuButtonState.Unavailable : MenuButtonState.Waiting;
            return new(PluginId, _id, _title, _settings ? MenuButtonLocation.Settings : MenuButtonLocation.SongSelect,
                _mount, state, _reported);
        }

        internal SongButton(UiInputService owner, View view, string key, string id, string title, Action clicked, bool settings)
            => (_owner, _view, _key, _id, _title, _clicked, _settings) = (owner, view, key, id, title, clicked, settings);

        private string? Mount(string scene) => scene switch
        {
            "LevelList" => UiMountIds.SongSelect,
            "MainMenu" or "FakeMainMenu" when _settings => UiMountIds.MainMenu,
            _ => null
        };

        internal void Start(IEventBus events)
        {
            var scene = _owner._backend.SceneIdentity;
            _mount = Mount(scene[(scene.IndexOf(':') + 1)..]);
            _scenes = events.Subscribe<GameSceneChanged>(change =>
            {
                _mount = Mount(change.Scene);
                _reported = null;
                _next = 0;
                ReleaseTab();
            });
            _frames = events.Subscribe<FrameUpdate>(TryAttach);
        }

        private void TryAttach(FrameUpdate frame)
        {
            // Live controls are already monitored by Window.Tick. This check is managed only.
            if (_disposed || _mount is not { } mount || _window?.HasControl(Button) == true || frame.ElapsedSeconds < _next ||
                !_view.Active) return;
            _next = frame.ElapsedSeconds + .5;
            ReleaseTab();
            _owner.SynchronizeScene();
            var result = _view.OpenTab(_id, _title, mount);
            if (!result.Success) { Failed(result.Error!); return; }
            var window = (Window)result.Value!;
            try
            {
                var definition = new UiControlDefinition(Button, _title, new(0, 0, 1, 1))
                    { UseDiscTab = !_settings, UseSettingsTab = _settings };
                var control = window.AddButton(definition, () =>
                {
                    // Only disc navigation competes with a mounted song list. The game's
                    // settings tab can open a modal, still subject to normal focus checks.
                    if (!_disposed && _view.Active && ReferenceEquals(window, _window) && (_settings || _owner._songs is null))
                        _clicked();
                });
                if (!control.Success) { Failed(control.Error!); return; }
                if (_disposed || _mount != mount || !_view.Active) return;
                _window = window;
                var previous = _reported;
                _reported = null;
                if (previous.HasValue)
                    _owner.Report(LogLevel.Info, $"Stock tab {_key} attached at {mount} after {previous}.");
            }
            finally { if (!ReferenceEquals(window, _window)) _owner.Cleanup(window); }
        }

        private void Failed(OperationError error)
        {
            if (error.Code is ErrorCode.UnsupportedSignature or ErrorCode.UnsupportedBuild or
                ErrorCode.OperationUnsupported or ErrorCode.InvalidArgument) _next = double.PositiveInfinity;
            if (_reported == error.Code) return;
            _reported = error.Code;
            if (error.Code is ErrorCode.TargetMissing or ErrorCode.NotReady)
                _owner.Report(LogLevel.Info, $"Stock tab {_key} waiting ({error.Code}): {error.Message}");
            else
                _owner.Report(LogLevel.Warning, $"Stock tab {_key} unavailable ({error.Code}): {error.Message}");
        }

        private void ReleaseTab()
        {
            var previous = _window;
            _window = null;
            if (previous is not null) _owner.Cleanup(previous);
        }

        public void Dispose()
        {
            _owner._main.VerifyAccess();
            if (_disposed) return;
            _disposed = true;
            _owner._songButtons.Remove(_key);
            _view.Forget(this);
            _scenes?.Dispose();
            _frames?.Dispose();
            ReleaseTab();
        }
    }
}
