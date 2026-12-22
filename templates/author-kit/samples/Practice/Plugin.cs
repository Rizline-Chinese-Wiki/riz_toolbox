using RizToolbox.Sdk;

namespace Practice;

/// <summary>Pause an independent practice attempt on the first selected error.
/// The stock pause menu owns the user's choice to resume, retry or leave.</summary>
public sealed class Plugin : RizMod
{
    private ModContext _ctx = null!;
    private IModToggle _miss = null!, _bad = null!, _once = null!;
    private IGameplayControlService _controls = null!;
    private GameplayLocalAttempt? _pausedAttempt;
    private sealed record Trigger(GameplayJudgementObservation Note, string Kind, int Count);
    private Trigger? _pending;
    private (IGameplayControlCommand Command, GameplayLocalAttempt Attempt, Trigger? Trigger)? _request;
    private IDisposable? _pauseText;

    public override void OnEnable(ModContext ctx)
    {
        _ctx = ctx;
        _miss = Toggle("pauseMiss", "本地谱 Miss 后暂停", true);
        _bad = Toggle("pauseBad", "本地谱 Bad 后暂停", false);
        _once = Toggle("once", "每次开局最多自动暂停一次", true);
        _controls = ctx.Gameplay;
        var sub = ctx.Judgements.Subscribe(OnJudgement);
        if (!sub.Success) throw new InvalidOperationException(sub.Error!.Message);
        ctx.Own(sub.Value!);
        ctx.Events.Subscribe<FrameUpdate>(_ => Update());
        ctx.Events.Subscribe<GameSceneChanged>(_ => Clear());
        ctx.Events.Subscribe<GameLifecycleChange>(change =>
        {
            if (change.Kind is GameLifecycleChangeKind.Resumed or GameLifecycleChangeKind.RunEnded
                or GameLifecycleChangeKind.RunStarted || !change.Snapshot.PauseAvailable)
            {
                // A resume can arrive before we consume a completed request.
                // Still account for it under "once", but never label a later pause.
                if (_request is { } pending) _request = (pending.Command, pending.Attempt, null);
                HideReason();
            }
        });
    }

    private IModToggle Toggle(string id, string title, bool initial)
    {
        var option = _ctx.Settings.AddToggle(id, title, initial);
        return option.Success ? option.Value! : throw new InvalidOperationException(option.Error!.Message);
    }

    // Only copy an actual change from one associated original return. A raw judge
    // type or timing sentinel alone says nothing about the accepted counters.
    private void OnJudgement(GameplayJudgementObservation note)
    {
        if (_request is not null || _pending is not null || !note.OriginalReturned ||
            note.RuntimeNote is not { Sequence: > 0 } || note.SceneGeneration <= 0 ||
            note.CountersBefore is not { } a || note.CountersAfter is not { } b ||
            a.Miss < 0 || a.Bad < 0 || b.Miss < a.Miss || b.Bad < a.Bad) return;
        if (_miss.Value && b.Miss > a.Miss) _pending = new(note, "Miss", b.Miss);
        else if (_bad.Value && b.Bad > a.Bad) _pending = new(note, "Bad", b.Bad);
    }

    // Never call into the controller from the game's judgement callback.
    private void Update()
    {
        if (_request is { } request)
        {
            var outcome = request.Command.Snapshot;
            if (outcome.State is GameplayControlCommandState.Queued or GameplayControlCommandState.Executing) return;
            _request = null;
            if (outcome.State is GameplayControlCommandState.Succeeded or GameplayControlCommandState.Unknown)
                _pausedAttempt = outcome.Request.RequiredLocalAttempt;
            if (request.Trigger is { } confirmed && outcome is { State: GameplayControlCommandState.Succeeded,
                    Receipt: { ImmediatePostconditionObserved: true, Modification: { Dispatched: true,
                        Action: GameplayControlAction.Pause } modification } } &&
                modification.Owner == _ctx.Id && modification.ObservedRunId == request.Attempt.ObservedRunId &&
                outcome.Request.RequiredLocalAttempt == request.Attempt)
                ShowReason(request.Attempt, confirmed);
            if (outcome.Error is { } error) _ctx.Log.Log(LogLevel.Warning, error.Message);
            return;
        }
        if (_pending is not { Note: { RuntimeNote: { } note } observed } trigger) return;
        _pending = null;
        if (_controls.GetState().Value is not { LocalAttempt: { } local, Playing:true, Paused:false,
                LevelOver:false, Crashed:false, CurrentOwner:null } state ||
            state.ObservedRunId != note.ObservedRunId || local.ObservedRunId != note.ObservedRunId ||
            local.SessionId != note.SessionId || local.SceneGeneration != observed.SceneGeneration ||
            _once.Value && local == _pausedAttempt ||
            !state.Operations.Any(op => op is { Action:GameplayControlAction.Pause, Supported:true,
                StateReadiness.Success:true })) return;
        // Request carries the exact protected attempt from this sample. The host
        // releases ownership even if the scope is disabled before the next frame.
        var submitted = _controls.Request(GameplayControlAction.Pause, state, allowExperimental:true);
        if (!submitted.Success) { _ctx.Log.Log(LogLevel.Warning, submitted.Error!.Message); return; }
        _request = (submitted.Value!, local, trigger);
    }

    // Only occupy a shared stock pause line while this mod has a confirmed
    // reason. An absent or full UI must never change how the pause is handled.
    private void ShowReason(GameplayLocalAttempt attempt, Trigger trigger)
    {
        HideReason();
        var run = attempt.ObservedRunId;
        _ctx.Log.Log(LogLevel.Info, $"Practice pause confirmed {run} {trigger.Kind} {trigger.Count}");
        if (_ctx.Optional<IOwnedUiService>(UiInputCapabilityIds.Windows) is not { Available: true, Service: { } ui })
            return;
        var text = $"练习工具 · {trigger.Kind} 后自动暂停   本局 {trigger.Kind} {trigger.Count}";
        long? pauseRevision = null;
        var section = ui.AddPauseSection("reason", state =>
        {
            if (state is not { Scene: "Level", Paused: true, IsPlaying: false } ||
                state.SessionId != attempt.SessionId || state.RunId != run ||
                state.SceneGeneration != attempt.SceneGeneration || _pausedAttempt != attempt) return null;
            if (pauseRevision is null)
            {
                pauseRevision = state.Revision;
                _ctx.Log.Log(LogLevel.Info, $"Practice pause text {run} {state.Revision}");
            }
            return state.Revision == pauseRevision ? text : null;
        });
        if (section.Success) _pauseText = section.Value;
        else _ctx.Log.Log(LogLevel.Warning, $"Practice pause text unavailable: {section.Error?.Code}");
    }

    private void HideReason()
    {
        _pauseText?.Dispose();
        _pauseText = null;
    }

    private void Clear()
    {
        _pending = null;
        _pausedAttempt = null;
        _request?.Command.Cancel();
        _request = null;
        HideReason();
    }

    public override void OnDisable() => Clear();
}
