using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    internal const string OpenOfficialSettings = "game.level-list.open-settings";

    // LevelList in Steam 27110683. Button 4255 sends two void Play calls, in
    // order, to the level-list opening tween and the button's own sound.
    internal readonly record struct SettingsButtonRoute(IntPtr Button, int InstanceId, IntPtr Click,
        IntPtr Page, IntPtr OpenTween, IntPtr Sound, IntPtr Listeners, int Version);

    internal static void RequireSettingsCallbacks(IntPtr tween, IntPtr sound, OfficialPlayListener open, OfficialPlayListener audio)
    {
        if (tween == IntPtr.Zero || sound == IntPtr.Zero || tween == sound
            || open != new OfficialPlayListener(tween, "TweenInfo, Assembly-CSharp", "Play", 1, 2)
            || audio != new OfficialPlayListener(sound, "AddressableAudioPlayer, Assembly-CSharp", "Play", 1, 2))
            throw new UiBackendException(ErrorCode.UnsupportedSignature, "The stock Settings button listeners changed.");
    }

    private void UseOfficialSettings(int scene, NativeRuntime.RootHandle list, NativeRuntime.RootHandle listObject,
        NativeRuntime.RootHandle loop, NativeRuntime.RootHandle card, NativeRuntime.RootHandle cardObject,
        Action verifyChart, bool dispatch)
    {
        if (_officialChartBuild?.GameAssemblySha256 != NativeFirstInstallImageProfile.Steam27110683)
            throw new UiBackendException(ErrorCode.UnsupportedBuild, "Settings navigation requires Steam 27110683.");
        var ui = _officialPlayMetadata ??= new OfficialPlayButtonMetadata(this);
        var input = _officialPlayInputMetadata ??= new OfficialPlayInputMetadata(this);
        RequireField(_officialChartMetadata!.LevelList, "settingsControl", "LevelListSettingsControl");
        var pageClass = C("Assembly-CSharp.dll", "", "LevelListSettingsControl");
        var tweenClass = C("Assembly-CSharp.dll", "", "TweenInfo");
        var soundClass = C("Assembly-CSharp.dll", "", "AddressableAudioPlayer");

        var captured = ReadRoute();
        if (!dispatch) { verifyChart(); return; }
        DispatchStockButton(captured.Button, captured.Click, captured, ReadRoute, verifyChart);

        SettingsButtonRoute ReadRoute()
        {
            RequireOfficialInputAvailable(loop, card);
            using var page = HoldOfficialObject(_api.Read<IntPtr>(list.Target, "settingsControl"),
                "official settings page", pageClass, unity: true);
            using var pageObject = HoldOfficialObject(_api.Call(page.Target, "get_gameObject"), "settings page owner", unity: true);
            if (ObjectScene(pageObject) != scene || ObjectName(pageObject) != "Settings"
                || _api.Unbox<bool>(_api.Call(pageObject.Target, "get_activeSelf")))
                throw UnavailableOfficialChart("The settings page is already open or belongs to another scene.");

            using var root = HoldOfficialObject(Transform(cardObject.Target), "card Transform", unity: true);
            using var content = Child(root, "Content");
            using var configs = Child(content, "Configs");
            using var settings = Child(configs, "Settings");
            using var obj = HoldOfficialObject(_api.Call(settings.Target, "get_gameObject"), "Settings button object", unity: true);
            using var button = HoldOfficialObject(GetComponent(obj.Target, ui.Button), "Settings Button", ui.Button, unity: true);
            if (!IsCurrentOfficialOwner(button, obj, scene) || _api.Call(button.Target, "get_gameObject") != obj.Target
                || !_api.Unbox<bool>(_api.Call(button.Target, "IsInteractable"))
                || !VisibleOfficialPlayPath(settings, IntPtr.Zero, ui.CanvasGroup))
                throw UnavailableOfficialChart("The stock Settings button is inactive, hidden or unavailable.");

            using var listRoot = HoldOfficialObject(Transform(listObject.Target), "LevelList Transform", unity: true);
            using var open = Child(listRoot, "OpenSettings");
            using var sound = Child(settings, "SEPlayer");
            using var openingTarget = ComponentOn(open, tweenClass);
            using var soundTarget = ComponentOn(sound, soundClass);
            using var click = HoldOfficialPlayClick(button, input);
            using var group = HoldOfficialObject(_api.Read<IntPtr>(click.Target, "m_PersistentCalls"),
                "Settings click group", ui.PersistentGroup);
            using var calls = HoldOfficialObject(_api.Read<IntPtr>(group.Target, "m_Calls"), "Settings listeners", ui.PersistentList);
            var version = _api.Read<int>(calls.Target, "_version");
            if (_api.Read<int>(calls.Target, "_size") != 2)
                throw new UiBackendException(ErrorCode.UnsupportedSignature, "Expected exactly two Settings listeners.");
            using var first = HoldOfficialObject(_api.Invoke(ui.PersistentItem, calls.Target, A.Value(0)), "open listener", ui.PersistentCall);
            using var second = HoldOfficialObject(_api.Invoke(ui.PersistentItem, calls.Target, A.Value(1)), "sound listener", ui.PersistentCall);
            RequireSettingsCallbacks(openingTarget.Target, soundTarget.Target, ReadOfficialPlayListener(first), ReadOfficialPlayListener(second));
            if (version != _api.Read<int>(calls.Target, "_version") || _api.Read<IntPtr>(button.Target, "m_OnClick") != click.Target
                || _api.Read<IntPtr>(list.Target, "settingsControl") != page.Target)
                throw new TargetExpiredException("The settings button changed during observation.");
            return new(button.Target, InstanceId(button), click.Target, page.Target, openingTarget.Target, soundTarget.Target, calls.Target, version);
        }

        NativeRuntime.RootHandle Child(NativeRuntime.RootHandle parent, string name)
        {
            var child = HoldOfficialObject(_api.Invoke(ui.Find, parent.Target, _api.Str(name)), name, unity: true);
            try
            {
                if (_api.Call(child.Target, "get_parent") != parent.Target || !UniqueNamedOfficialChild(parent.Target, child.Target, name))
                    throw UnavailableOfficialChart("Ambiguous Settings path at " + name);
                return child;
            }
            catch { child.Dispose(); throw; }
        }

        NativeRuntime.RootHandle ComponentOn(NativeRuntime.RootHandle transform, IntPtr type)
        {
            using var owner = HoldOfficialObject(_api.Call(transform.Target, "get_gameObject"), "Settings listener owner", unity: true);
            if (ObjectScene(owner) != scene) throw UnavailableOfficialChart("Settings listener belongs to another scene.");
            return HoldOfficialObject(GetComponent(owner.Target, type), "Settings listener target", type, unity: true);
        }
    }
}
