using RizToolbox.Sdk;

namespace PlayKeys;

public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext context)
    {
        var service = context.Gameplay;
        var actions = context.Input;
        IGameplayControlCommand? pending = null;
        // The action service can become available before the first keyboard
        // sample. Bind once after hardware appears, without faulting at startup.
        bool bound = false;
        double checkAt = 0;
        context.Events.Subscribe<FrameUpdate>(frame =>
        {
            if (pending is { Completion.IsCompletedSuccessfully: true } finished)
            {
                pending = null;
                var outcome = finished.Snapshot;
                if (outcome.Error is { } error) context.Log.Log(LogLevel.Warning, error.Message);
            }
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
                if (pending != null || actions.GetFocusStack().Any(x => x.Modal || x.TextEditing)) return;
                if (service.GetState().Value is not { ObservedRunId: not null } state) return;
                var action = specific ?? (state.Paused ? GameplayControlAction.Resume : GameplayControlAction.Pause);
                var request = service.Request(action, state, allowExperimental:true);
                if (request.Success) pending = request.Value;
                else context.Log.Log(LogLevel.Info, request.Error!.Message);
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
}
