using RizToolbox.Core;
using RizToolbox.Core.Input;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

internal static class PlayKeysPackageChecks
{
    internal static int Run(string directory)
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        using var loaded = PluginPackageLoader.LoadDirectory(directory, new Logger());
        Check(loaded.Diagnostics.Count == 0, "PlayKeys package validation failed.");
        var plugin = loaded.Plugins.Single();
        var id = plugin.Manifest.Id;
        Check(id == "sample.play-keys", "Unexpected mod ID.");
        using var f = new Fixture(values:true);
        var registry = new CapabilityRegistry(new("test","test","test","test"));
        var log = new Logger();
        var events = new EventHub(log);
        using var broker = new InputActionBroker(f.Main,log);
        using var host = new PluginHost(registry,f.Main,events,log);
        registry.RegisterScoped<IInputActionService>(UiInputCapabilityIds.Actions,c => new Keys(broker,c.PluginId));
        registry.RegisterScoped<IGameplayControlService>(GameplayCapabilityIds.Controls,f.Service.ControlsForPlugin);
        Check(host.Register(plugin).Success,"PlayKeys registration failed.");
        long time = 0;
        void Frame()
        {
            f.SampleControls();
            events.Publish(new FrameUpdate(++time));
        }
        void Key(string name) => broker.Dispatch(new[] { new InputBinding(InputDeviceKind.Keyboard,name) },InputActionContext.Gameplay);
        void Press(string key, GameplayControlAction action)
        {
            int before=f.Backend.Dispatches.Count;
            Key(key); Key(key);
            Check(f.Backend.Dispatches.Count == before,"Action ran inside the key callback.");
            f.Service.PumpControlCommand();
            f.Service.PumpControlCommand();
            Frame();
            Check(f.Backend.Dispatches.Count == before + 1 && f.Backend.Dispatches.Last() == action,
                $"Expected exactly one {action} dispatch.");
            Check(f.Controls.GetState().Value?.CurrentOwner is null,"A completed hotkey retained control.");
        }

        for (int i=0;i<20;i++)
        {
            Check(host.Enable(id).Success,"Cannot enable PlayKeys.");
            Frame();
            Check(broker.GetBindings().Count==2,"Expected one binding per key.");
            int before=f.Backend.Dispatches.Count;
            using (broker.PushFocus("tester","modal",true,()=>true)) Key("F6");
            Key("F7"); // Original retry is available only in the pause menu.
            f.Service.PumpControlCommand();
            Check(before==f.Backend.Dispatches.Count,"Modal input or playing retry reached the game.");
            Press("F6",GameplayControlAction.Pause);
            Press("F6",GameplayControlAction.Resume);
            Press("F6",GameplayControlAction.Pause);
            Press("F7",GameplayControlAction.Retry);
            // The original controller would start a new run. Use a fresh observed identity
            // before testing that disabling the owner withdraws a queued key.
            f.Backend.Paused = false;
            f.Backend.Playing = true;
            f.Lifecycle = f.Lifecycle! with { RunId = "next-" + i };
            Frame();
            Key("F6");
            Check(host.Disable(id).Success,"Disable failed.");
            f.Service.PumpControlCommand();
            Check(f.Backend.Dispatches.Count==before+4 && broker.GetBindings().Count==0,"Unloaded mod left work behind.");
        }
        Console.WriteLine("PASS Creator PlayKeys: 20 scopes, 80 queued dispatches, modal focus, repeat and shutdown.");
        return 0;
    }

    private sealed class Keys : IInputActionService
    {
        private readonly InputActionBroker _broker;
        private readonly string _id;
        internal Keys(InputActionBroker broker,string id) => (_broker,_id)=(broker,id);
        public IReadOnlyList<InputDeviceInfo> GetDevices() =>
            new[] { new InputDeviceInfo(InputDeviceKind.Keyboard,InputSupport.RuntimeAvailable,"fixture",null) };
        public IReadOnlyList<InputBindingOwner> GetBindings() => _broker.GetBindings();
        public IReadOnlyList<InputFocusInfo> GetFocusStack() => _broker.GetFocusStack();
        public Result<IInputActionHandle> Register(InputActionDefinition definition, Action<InputActionEvent> callback)
            => _broker.Register(_id,_id,definition,callback,()=>true);
    }
}
