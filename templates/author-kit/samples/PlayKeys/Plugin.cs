using RizToolbox.Sdk;

namespace PlayKeys;

public sealed class Plugin : IRizPlugin
{
    public PluginManifest Manifest => new("sample.play-keys", new(0, 1, 0), new(1, 8, 0), new(2, 0, 0),
        RequiredCapabilities: new[] { "riz.gameplay.controls", "riz.input.actions" });
    public void Enable(IPluginContext context)
    {
        var service = context.GetService<IGameplayControlService>(GameplayCapabilityIds.Controls).Service!;
        var actions = context.GetService<IInputActionService>(UiInputCapabilityIds.Actions).Service!;
        // The action service can become available before the first keyboard
        // sample. Bind once after hardware appears, without faulting at startup.
        bool bound = false;
        double checkAt = 0;
        context.Events.Subscribe<FrameUpdate>(frame =>
        {
            if (bound || frame.ElapsedSeconds < checkAt) return;
            checkAt = frame.ElapsedSeconds + 1;
            if (!actions.GetDevices().Any(x => x.Device == InputDeviceKind.Keyboard && x.Support == InputSupport.RuntimeAvailable))
                return;
            bound = true;
            Bind("toggle", "F6", null);
            Bind("retry", "F7", GameplayControlAction.Retry);
        });

        void Bind(string name, string key, GameplayControlAction? specific)
        {
            var handle = actions.Register(new(name, new(InputDeviceKind.Keyboard, key)), _ =>
            {
                if (actions.GetFocusStack().Any(x => x.Modal || x.TextEditing)) return;
                var current = service.GetState();
                if (!current.Success || current.Value is not { ObservedRunId: string id } state) return;
                var action = specific ?? (state.Paused ? GameplayControlAction.Resume : GameplayControlAction.Pause);
                var ready = state.Operations.SingleOrDefault(x => x.Action == action);
                if (ready is not { Supported: true, StateReadiness.Success: true })
                {
                    context.Log.Log(LogLevel.Info, ready?.StateReadiness?.Error?.Message ?? ready?.Error?.Message ?? $"{action} unavailable.");
                    return;
                }
                var acquired = service.Acquire(allowExperimental: true);
                if (!acquired.Success || acquired.Value is null)
                { context.Log.Log(LogLevel.Warning, acquired.Error?.Message ?? "Controls in use."); return; }
                using var lease = acquired.Value;
                if (lease.ControllerGeneration != state.ControllerGeneration || lease.ObservedRunId != id) return;
                var result = lease.Execute(new GameplayControlRequest(action, state.ControllerGeneration, id));
                if (!result.Success) context.Log.Log(LogLevel.Warning, result.Error?.Message ?? $"{action} refused.");
            });
            if (!handle.Success || handle.Value is null)
            {
                context.Log.Log(LogLevel.Warning, $"{key} unavailable: {handle.Error?.Message}");
                return;
            }
            context.Log.Log(LogLevel.Info, $"Bound {name} to {key}.");
            context.Own(handle.Value);
        }
    }
    public void Disable() { }
}
