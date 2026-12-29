using System.Diagnostics;
using RizToolbox.Sdk;

namespace PlayKeys;

public sealed class Plugin : RizMod
{
    private const int RetrySeconds = 60;
    // A new controller may start after a long stall, before the next FrameUpdate.
    private static int? RetryElapsedMilliseconds(long requested, long observed)
    {
        long ticks = observed - requested;
        if (ticks < 0 || ticks > RetrySeconds * Stopwatch.Frequency) return null;
        return (int)(ticks * 1000 / Stopwatch.Frequency);
    }

    public override void OnEnable(ModContext context)
    {
        var service = context.Gameplay;
        var actions = context.Input;
        (IGameplayControlCommand Command, string LogPrefix)? pending = null;
        IGameLifecycleService? lifecycle = null;
        (GameLifecycleSnapshot Start, string Prefix, long Requested)? retry = null;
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
                if (outcome.State != GameplayControlCommandState.Succeeded) retry = null;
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
                long requested = action == GameplayControlAction.Retry ? Stopwatch.GetTimestamp() : 0;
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
                var id = command.Snapshot.Id.ToString("N");
                prefix += id;
                pending = (command, prefix);
                context.Log.Log(LogLevel.Info, $"{prefix} stage=accepted");
                retry = null;
                if (action == GameplayControlAction.Retry) TrackRetry(state, id, requested);
            });
            if (!handle.Success || handle.Value is null)
            {
                context.Log.Log(LogLevel.Warning, $"{key} unavailable: {handle.Error?.Message}");
                return;
            }
            context.Log.Log(LogLevel.Info, $"Bound {name} to {key}.");
            context.Own(handle.Value);
        }

        void TrackRetry(GameplayControlSnapshot state, string id, long requested)
        {
            // Subscribe lazily once per activation. InitialSnapshot is the baseline, never a new start.
            GameLifecycleSnapshot? start = null;
            if (lifecycle is not null) start = lifecycle.GetSnapshot().Value;
            else if (context.Optional<IGameLifecycleService>(GameLifecycleCapabilityIds.Lifecycle).Service is { } events &&
                     events.Subscribe(Observe).Value is { } subscription)
            {
                lifecycle = events;
                start = subscription.InitialSnapshot;
            }
            string prefix = $"PlayKeysRetry request={id} run={state.ObservedRunId}";
            string origin = "session=- revision=- chart=-";
            if (start is { RunsAvailable: true, Revision: > 0, Phase: not RunLifecyclePhase.ObservationLost } &&
                start.RunId == state.ObservedRunId && ValidId(start.RunId) && ValidId(start.SessionId))
            {
                origin = $"session={start.SessionId} revision={start.Revision} chart={Chart(start.ChartId)}";
                retry = (start, prefix, requested);
            }
            context.Log.Log(LogLevel.Info, $"{prefix} stage=bound paused={state.Paused} levelOver={state.LevelOver} {origin}");
        }

        void Observe(GameLifecycleChange change)
        {
            if (retry is not { } watch) return;
            var next = change.Snapshot;
            // The old controller can disappear during a retry while the run observer remains active.
            // Input can arrive before this mod's FrameUpdate on the first frame after a stall.
            // Use the request clock for both expiration and latency.
            if (RetryElapsedMilliseconds(watch.Requested, Stopwatch.GetTimestamp()) is not { } delayMs ||
                !next.RunsAvailable ||
                next.SessionId != watch.Start.SessionId || next.Revision <= watch.Start.Revision)
            {
                retry = null;
                return;
            }
            if (change.Kind != GameLifecycleChangeKind.RunStarted) return;
            // An event replay can carry this session ID without advancing the live game.
            // Only the lifecycle service can corroborate a new run for this request.
            if (lifecycle?.GetSnapshot().Value is not { RunsAvailable: true } current ||
                current.SessionId != next.SessionId || current.Revision < next.Revision) return;
            retry = null; // Consume the first real start even if the chart differs or identity is incomplete.
            if (current.RunId != next.RunId || current.ChartId != next.ChartId) return;
            if (next.RunId == watch.Start.RunId || !ValidId(next.RunId)) return;
            context.Log.Log(LogLevel.Info, $"{watch.Prefix} stage=observed session={next.SessionId} " +
                $"revision={next.Revision} nextRun={next.RunId} nextRunMs={delayMs} chart={Chart(next.ChartId)}");
        }

        static bool ValidId(string? id) => Guid.TryParseExact(id, "N", out var guid) && guid.ToString("N") == id;
        // Keep the full provider/song/difficulty identity. Never log arbitrary paths or free text.
        static string Chart(string? id)
        {
            static bool Part(string value) => value.Length is > 0 and <= 128 && value is not ("." or "..") &&
                value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-' or '.');
            if (id is null) return "-";
            if (id.StartsWith("chart.", StringComparison.Ordinal) && id.Length > 6 && Part(id)) return id;
            const string local = "riztoolbox.local/";
            if (id.Length > local.Length + 3 * 128 + 1 + "/chart/".Length ||
                !id.StartsWith(local, StringComparison.Ordinal)) return "-";
            var parts = id[local.Length..].Split('/');
            return parts.Length == 4 && parts[2] == "chart" && Part(parts[0]) && Part(parts[1]) && Part(parts[3]) ? id : "-";
        }
        static string Flag(bool? value) => value?.ToString() ?? "-";
        static string Code(OperationError? error) => error?.KnownCode.ToString() ?? "-";
    }
}
