using RizToolbox.Sdk;

namespace PlayKeys;

public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext context)
    {
        var service = context.Gameplay;
        var actions = context.Input;
        (IGameplayControlCommand Command, string LogPrefix)? pending = null;
        // The action service can become available before the first keyboard
        // sample. Bind once after hardware appears, without faulting at startup.
        bool bound = false;
        double checkAt = 0;
        context.Events.Subscribe<FrameUpdate>(frame =>
        {
            if (pending is { } finished && finished.Command.Completion.IsCompletedSuccessfully)
            {
                pending = null;
                var outcome = finished.Command.Snapshot;
                // A command receipt does not establish a later UI change or a new run.
                context.Log.Log(LogLevel.Info, $"{finished.LogPrefix} stage=completed state={outcome.State} " +
                    $"dispatched={Flag(outcome.Receipt?.Modification.Dispatched)} " +
                    $"immediate={Flag(outcome.Receipt?.ImmediatePostconditionObserved)} error={Code(outcome.Error)}");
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
            void Ignore(string reason, OperationError? error = null) =>
                context.Log.Log(LogLevel.Info, $"PlayKeys key={key} action={specific?.ToString() ?? "Toggle"} " +
                    $"run=- request=- stage=ignored reason={reason} error={Code(error)}");

            var handle = actions.Register(new(name, new(InputDeviceKind.Keyboard, key)), _ =>
            {
                if (pending is not null) { Ignore("Pending"); return; }
                if (actions.GetFocusStack().Any(x => x.Modal || x.TextEditing)) { Ignore("Focus"); return; }
                var read = service.GetState();
                if (!read.Success) { Ignore("StateUnavailable", read.Error); return; }
                if (read.Value is not { ObservedRunId: not null } state) { Ignore("NoRun"); return; }
                var action = specific ?? (state.Paused ? GameplayControlAction.Resume : GameplayControlAction.Pause);
                var request = service.Request(action, state, allowExperimental:true);
                var prefix = $"PlayKeys key={key} action={action} run={state.ObservedRunId} request=";
                if (!request.Success)
                {
                    context.Log.Log(LogLevel.Info, $"{prefix}- stage=rejected error={Code(request.Error)}");
                    context.Log.Log(LogLevel.Info, request.Error!.Message);
                    return;
                }
                // Keep the original target even if Retry changes runs before the next frame.
                var command = request.Value!;
                prefix += command.Snapshot.Id.ToString("N");
                pending = (command, prefix);
                context.Log.Log(LogLevel.Info, $"{prefix} stage=accepted");
            });
            if (!handle.Success || handle.Value is null)
            {
                context.Log.Log(LogLevel.Warning, $"{key} unavailable: {handle.Error?.Message}");
                return;
            }
            context.Log.Log(LogLevel.Info, $"Bound {name} to {key}.");
            context.Own(handle.Value);
        }

        static string Flag(bool? value) => value?.ToString() ?? "-";
        static string Code(OperationError? error) => error?.KnownCode.ToString() ?? "-";
    }
}
