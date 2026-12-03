using System.Diagnostics;
using System.Text.Json;
using RizToolbox.Examples;
using RizToolbox.Sdk;

namespace LiveN2;

public sealed class StockPlaybackProbe : IRizPlugin
{
    // Package manifests use three components. The CLR assembly version adds a revision.
    private static readonly Version AssemblyVersion = typeof(StockPlaybackProbe).Assembly.GetName().Version!;
    public PluginManifest Manifest { get; } = new("probe.r14.official-control",
        new(AssemblyVersion.Major, AssemblyVersion.Minor, AssemblyVersion.Build), new(1, 5, 0),
        new(2, 0, 0), RequiredCapabilities: new[]
            { GameplayCapabilityIds.Clock, GameplayCapabilityIds.Controls, StorageCapabilityIds.Storage });

    public void Enable(IPluginContext context)
    {
        var clockLookup = context.GetService<IGameplayClockService>(GameplayCapabilityIds.Clock);
        var controlLookup = context.GetService<IGameplayControlService>(GameplayCapabilityIds.Controls);
        var storageLookup = context.GetService<IPluginStorageService>(StorageCapabilityIds.Storage);
        var clock = clockLookup.Service ?? throw new InvalidOperationException(clockLookup.Error?.Message ?? "Gameplay clock is unavailable.");
        var controls = controlLookup.Service ?? throw new InvalidOperationException(controlLookup.Error?.Message ?? "Gameplay controls are unavailable.");
        var storage = storageLookup.Service ?? throw new InvalidOperationException(storageLookup.Error?.Message ?? "Plugin storage is unavailable.");
        var lifetime = ((IScopedPluginContext)context).Lifetime;
        var mailbox = context.Own(new ModuleControlMailbox(storage, () => controls, lifetime, Log));
        var firstPause = FirstReadyPause.FromArguments(Environment.GetCommandLineArgs(), Log);

        RunStarted? run = null;
        long? lastRevision = null;
        double nextPoll = 0;
        double nextClockPair = 0;
        double recoverySeconds = 0;
        double clockAllowedAt = 0;
        int remainingSamples = 0;

        context.Events.Subscribe<RunStarted>(started =>
        {
            run = started;
            lastRevision = null;
            nextPoll = 0;
            firstPause?.OnStart(started, DateTimeOffset.UtcNow);
        });
        context.Events.Subscribe<RunFinished>(finished =>
        {
            if (finished.RunId == run?.RunId) { run = null; firstPause?.Stop("Run finished."); }
        });
        context.Events.Subscribe<GameSceneChanged>(changed =>
        {
            if (run is not null && changed.SceneGeneration != run.SceneGeneration)
            { run = null; firstPause?.Stop("Scene changed."); }
        });
        context.Events.Subscribe<FrameUpdate>(frame =>
        {
            // Anchor recovery to the first frame the game actually gets back.
            // The timestamp on the expensive frame predates its synchronous Read.
            if (recoverySeconds > 0)
            {
                clockAllowedAt = frame.ElapsedSeconds + recoverySeconds;
                recoverySeconds = 0;
            }
            if (frame.ElapsedSeconds < nextPoll) return;
            nextPoll = frame.ElapsedSeconds + 1;
            var controlResult = controls.GetState(lifetime);
            var state = controlResult.Value;
            var commandsBeforePoll = mailbox.CompletedCommandCount;
            mailbox.Tick(new GameplayControlObservationSnapshot(state?.ObservationRevision ?? 0, state,
                state?.Operations ?? Array.Empty<GameplayControlAvailability>(), controlResult.Error));
            // Any new command makes the pre-command observation unsuitable for a readback.
            if (mailbox.CompletedCommandCount == commandsBeforePoll && frame.ElapsedSeconds >= clockAllowedAt
                && run is { } observed && state is not null && state.ObservedRunId == observed.RunId
                && !state.LevelOver && !state.Crashed) Sample(frame, observed, state);
        });
        var subscription = controls.Subscribe(ObserveOperations, lifetime);
        if (!subscription.Success || subscription.Value is null)
            throw new InvalidOperationException(subscription.Error?.Message ?? "Gameplay control observation could not start.");
        ObserveOperations(subscription.Value.InitialSnapshot);
        context.Log.Log(LogLevel.Info, "N2StockPlayback probe active for new runs.");

        void ObserveOperations(GameplayControlObservationSnapshot observation)
        {
            firstPause?.Observe(observation, controls, lifetime, static () => DateTimeOffset.UtcNow);
            if (observation.ProbeError is { } failure)
                Log("PROBE ERROR", new { observation.Revision, errorCode = failure.Code.ToString(), error = Bounded(failure.Message) });
            foreach (var operation in observation.Operations)
            {
                if (operation.Action is GameplayControlAction.Retry or GameplayControlAction.Skip) continue;
                Log("OPERATION", new
                {
                    runId = observation.State?.ObservedRunId, generation = observation.State?.ControllerGeneration,
                    observation.Revision, action = operation.Action.ToString(), operation.Supported,
                    ready = operation.StateReadiness?.Success, readinessError = Bounded(operation.StateReadiness?.Error?.Message),
                    units = operation.ValueUnits.Select(unit => unit.ToString()),
                    errorCode = operation.Error?.Code.ToString(), error = Bounded(operation.Error?.Message),
                    evidence = Bounded(operation.Evidence)
                });
            }
        }

        void Sample(FrameUpdate frame, RunStarted observed, GameplayControlSnapshot state)
        {
            // Media time can move while the available controls and their revision stay the same.
            // Record two neighbouring seconds every five seconds, and immediately on a state change.
            if (lastRevision != state.ObservationRevision || frame.ElapsedSeconds >= nextClockPair)
            {
                lastRevision = state.ObservationRevision;
                remainingSamples = 2;
                nextClockPair = frame.ElapsedSeconds + 5;
            }
            if (remainingSamples == 0) return;
            remainingSamples--;

            var timer = Stopwatch.StartNew();
            var read = clock.Read(lifetime);
            timer.Stop();
            if (timer.Elapsed.TotalMilliseconds >= 500)
            {
                remainingSamples = 0;
                recoverySeconds = Math.Max(5, 4 * timer.Elapsed.TotalSeconds);
            }
            var snapshot = read.Value;
            var sameRunAndGeneration = read.Success && snapshot is not null
                && snapshot.ObservedRunId == observed.RunId && snapshot.ControllerGeneration == state.ControllerGeneration;
            var playback = snapshot?.Playback;
            var sample = sameRunAndGeneration && playback?.Available == true ? playback.Sample : null;
            var error = read.Error ?? playback?.Error;
            Log("SAMPLE", new
            {
                sessionId = observed.SessionId, runId = observed.RunId, chartId = observed.ChartId,
                sceneGeneration = observed.SceneGeneration, observationRevision = state.ObservationRevision,
                hostTick = state.HostTickSequence, controlGeneration = state.ControllerGeneration,
                clockRunId = snapshot?.ObservedRunId, clockGeneration = snapshot?.ControllerGeneration, sameRunAndGeneration,
                hostSeconds = frame.ElapsedSeconds, readMilliseconds = timer.Elapsed.TotalMilliseconds,
                paused = state.Paused, playing = state.Playing,
                state.LoadOver, state.TimeReady, state.CanDoOperation,
                progressSeconds = sameRunAndGeneration ? Seconds(snapshot?.Mapping?.ProgressTimeInSeconds) : null,
                appliedOffsetSeconds = sameRunAndGeneration ? Seconds(snapshot?.Mapping?.AppliedOffsetSeconds) : null,
                chartDelaySeconds = sameRunAndGeneration ? Seconds(snapshot?.Mapping?.ChartDelaySeconds) : null,
                unityDspSeconds = sameRunAndGeneration ? Seconds(snapshot?.AudioDspTime) : null,
                playbackAvailable = sample is not null, clockRevision = sample?.ClockRevision,
                playbackPhase = sample?.Phase.ToString(), sourceDspSeconds = sample?.DspSeconds,
                mediaSeconds = sample?.MediaSeconds, playbackRate = sample?.PlaybackRate,
                errorCode = error?.Code.ToString(), error = Bounded(error?.Message)
            });
        }

        void Log(string label, object? value) =>
            context.Log.Log(LogLevel.Info, "N2StockPlayback " + label + " " + JsonSerializer.Serialize(value));
    }

    private static string? Bounded(string? text) => text is { Length: > 280 } ? text[..280] : text;

    private static double? Seconds(GameplayClockReading? reading) =>
        reading is { Available: true, Unit: GameplayClockUnit.Seconds, Value: double value } && double.IsFinite(value)
            ? value : null;

    public void Disable() { }
}
