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
    private GameplayJudgementObservation? _pending;
    private IGameplayControlLease? _lease;
    private IGameplayControlCommand? _command;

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
        if (_command is not null || _pending is not null || !note.OriginalReturned ||
            note.RuntimeNote is not { Sequence: > 0 } || note.SceneGeneration <= 0 ||
            note.CountersBefore is not { } a || note.CountersAfter is not { } b ||
            a.Miss < 0 || a.Bad < 0 || b.Miss < a.Miss || b.Bad < a.Bad) return;
        if ((_miss.Value && b.Miss > a.Miss) || (_bad.Value && b.Bad > a.Bad)) _pending = note;
    }

    // Never call into the controller from the game's judgement callback.
    private void Update()
    {
        if (_command is not null)
        {
            var outcome = _command.Snapshot;
            if (outcome.State is GameplayControlCommandState.Queued or GameplayControlCommandState.Executing) return;
            _command = null;
            _lease?.Dispose();
            _lease = null;
            if (outcome.State is GameplayControlCommandState.Succeeded or GameplayControlCommandState.Unknown)
                _pausedAttempt = outcome.Request.RequiredLocalAttempt;
            if (outcome.Error is { } error) _ctx.Log.Log(LogLevel.Warning, error.Message);
            return;
        }
        if (_pending is not { RuntimeNote: { } note } observed) return;
        _pending = null;
        if (_controls.GetState().Value is not { LocalAttempt: { } local, Playing:true, Paused:false,
                LevelOver:false, Crashed:false, CurrentOwner:null } state ||
            state.ObservedRunId != note.ObservedRunId || local.ObservedRunId != note.ObservedRunId ||
            local.SessionId != note.SessionId || local.SceneGeneration != observed.SceneGeneration ||
            _once.Value && local == _pausedAttempt ||
            !state.Operations.Any(op => op is { Action:GameplayControlAction.Pause, Supported:true,
                StateReadiness.Success:true })) return;
        var claim = _controls.Acquire(allowExperimental:true);
        if (!claim.Success || claim.Value is not { } lease) return;
        try
        {
            if (lease.ControllerGeneration != state.ControllerGeneration || lease.ObservedRunId != note.ObservedRunId) return;
            var request = new GameplayControlRequest(GameplayControlAction.Pause, state.ControllerGeneration, note.ObservedRunId)
                { RequiredLocalAttempt = local };
            var submitted = lease.Submit(request);
            if (!submitted.Success) { _ctx.Log.Log(LogLevel.Warning, submitted.Error!.Message); return; }
            _command = submitted.Value!;
            _lease = lease;
        }
        finally { if (_lease is null) lease.Dispose(); }
    }

    private void Clear()
    {
        _pending = null;
        _pausedAttempt = null;
        _command?.Cancel();
        _command = null;
        _lease?.Dispose();
        _lease = null;
    }

    public override void OnDisable() => Clear();
}
