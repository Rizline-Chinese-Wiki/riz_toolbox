using System.Text.Json;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.AudioContent;

internal sealed partial class NativeLocalStockResultBackend
{
    // The existing result commands also load official assets or leave for a
    // stock scene. Let the page own its effects, and LOCAL own the scene change.
    private sealed record ResultExit(LocalRunSessionIdentity Run, int Scene, LocalRunHostResultAction Action,
        IntPtr Tween, IntPtr Group, IntPtr GetAlpha, float Before, float Duration, long Started);
    private ResultExit? _exit;
    private bool _departing;

    private IntPtr ExitObject(int scene, IntPtr component, string type, string name)
    {
        Require(component, Game(type), type);
        if (!Alive(component)) throw new InvalidOperationException("Expired result exit control: " + type);
        using var obj = Reference(_getObject, component, _gameObject, name);
        if (_api.InvokeSceneHandleWithPublication(_sceneOf, obj.Target) != scene
            || ReadString(_objectName, obj.Target) != name)
            throw new InvalidOperationException("Result exit control changed scene or role: " + type);
        return obj.Target;
    }

    private IntPtr ExitEvent(int scene, bool retry)
    {
        string field = retry ? "onRetry" : "onBack";
        _api.RequireInstanceFieldLayout(_controller, field, "UnityEngine.Events.UnityEvent", retry ? 0x28 : 0x20);
        var callback = Field(_bound, field, Unity("UnityEvent", "UnityEngine.Events"));
        // On Back the stock sound object survives the scene, then deletes
        // itself. Only admit the original pair of behaviour toggles together.
        if (!retry)
        {
            var sound = ReadListener(callback, "Play", 0, 4);
            var keep = ReadListener(callback, "set_enabled", 1, 4, enables: true);
            var release = ReadListener(callback, "set_enabled", 2, 4, enables: true);
            var obj = ExitObject(scene, sound, "AddressableAudioPlayer", "BackSoundPlayer");
            if (ExitObject(scene, keep, "DontDestroyOnLoad", "BackSoundPlayer") != obj
                || ExitObject(scene, release, "DestroyThis", "BackSoundPlayer") != obj
                || _api.ReadWithPublication<float>(release, "destroyAfterSec") != 3f)
                throw new InvalidOperationException("The original Back sound cannot be retired.");
        }
        var outro = retry ? ReadListener(callback, "Play", 0, 1) : ReadListener(callback, "Play", 3, 4);
        ExitObject(scene, outro, "TweenOneShootControl", "Outro");
        return callback;
    }

    public void BeginExit(int scene, LocalRunSessionIdentity run, LocalRunHostResultAction? action)
    {
        if (_departing || _buttons is null || !Alive(_buttons.Target) || !Alive(_bound) || scene == 0
            || ResultScene() != scene || ControllerScene(_bound.ToInt64()) != scene || _unloadOperation is not null)
            throw new InvalidOperationException("The result exit must belong to one live page.");
        _departing = true;
        _menu.SetResultPageInput(_bound.ToInt64(), enabled: false);
        StopMusic();
        if (action is not (LocalRunHostResultAction.Retry or LocalRunHostResultAction.Return)) return;
        try
        {
            var retry = action == LocalRunHostResultAction.Retry;
            var evt = ExitEvent(scene, retry);
            var invoke = Method(Unity("UnityEvent", "UnityEngine.Events"), "Invoke", "System.Void", 0x1564410);
            var tweenType = Game("TweenInfo");
            var tween = Field(_bound, "shortcutHintOutro", tweenType);
            var playTween = Method(tweenType, "Play", "System.Void", 0x3956F0);
            var groupType = _api.Class("UnityEngine.UIModule.dll", "UnityEngine", "CanvasGroup");
            var getAlpha = Method(groupType, "get_alpha", "System.Single", 0x1758720);
            var group = Field(tween, "targetComponent", groupType);
            using var canvas = Reference(_getObject, group, _gameObject, "shortcut group");
            var duration = _api.ReadWithPublication<float>(tween, "duration");
            var before = _api.InvokeValueWithPublication<float>(getAlpha, group);
            if (canvas.Target != _buttons.Target || !Alive(tween) || !Alive(group) || !float.IsFinite(before)
                || before is < 0 or > 1 || duration != 0.3f || _api.ReadWithPublication<float>(tween, "delay") != 0
                || _api.ReadWithPublication<float>(tween, "target") != 0)
                throw new InvalidOperationException("The original shortcut fade has changed.");
            if (retry)
            {
                var soundType = Game("AddressableAudioPlayer");
                _api.RequireInstanceFieldLayout(_controller, "playButtonSE", "AddressableAudioPlayer", 0x108);
                var sound = Field(_bound, "playButtonSE", soundType);
                ExitObject(scene, sound, "AddressableAudioPlayer", "StartLevel");
                _api.InvokeVoidWithPublication(Method(soundType, "Play", "System.Void", 0x36AEA0), sound);
            }
            _api.InvokeVoidWithPublication(invoke, evt);
            _api.InvokeVoidWithPublication(playTween, tween);
            _exit = new(run, scene, action.Value, tween, group, getAlpha, before, duration, Environment.TickCount64);
        }
        catch (Exception error)
        {
            // Effects are optional and never retried. Input and BGM were
            // already retired before entering any scene-owned callback.
            _log.TryLog(LogLevel.Warning, "LOCAL result exit effects unavailable. Continuing scene cleanup.", error);
        }
    }

    public bool ExitComplete
    {
        get
        {
            if (!_departing) throw new InvalidOperationException("The result exit has not started.");
            if (_exit is not { } exit) return true;
            try
            {
                if (!Alive(exit.Group) || !Alive(exit.Tween)
                    || _api.ReadWithPublication<IntPtr>(_bound, "shortcutHintOutro") != exit.Tween
                    || _api.ReadWithPublication<IntPtr>(exit.Tween, "targetComponent") != exit.Group)
                    throw new InvalidOperationException("The result shortcut group was replaced.");
                var alpha = _api.InvokeValueWithPublication<float>(exit.GetAlpha, exit.Group);
                var elapsed = Environment.TickCount64 - exit.Started;
                // Read Unity's actual fade instead of sleeping on the game thread.
                // Even a stopped animation cannot keep the player on this page.
                if (!float.IsFinite(alpha) || alpha is < 0 or > 1)
                    throw new InvalidOperationException("Invalid shortcut opacity.");
                if (alpha > 0.001f)
                {
                    if (elapsed < 1500) return false;
                    throw new TimeoutException("The result shortcut fade did not finish.");
                }
                _log.TryLog(LogLevel.Info, "LocalResultOutro " + JsonSerializer.Serialize(new {
                    localSessionId = exit.Run.SessionId, exit.Run.RunGeneration, scene = exit.Scene,
                    action = exit.Action.ToString(), duration = exit.Duration, before = exit.Before, after = alpha,
                    elapsedMs = elapsed
                }));
            }
            catch (Exception error)
            {
                _log.TryLog(LogLevel.Warning, "LOCAL could not confirm the original result fade. Closing the page.", error);
            }
            _exit = null;
            return true;
        }
    }
}
