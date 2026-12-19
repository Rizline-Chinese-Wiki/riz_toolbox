using RizToolbox.Sdk;

namespace RizModProject;

/// <summary>A read-only scene probe. The host owns its subscriptions for each activation.</summary>
public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext ctx)
    {
        var state = ctx.Game.GetSnapshot();
        if (!state.Success || state.Value is null) throw new InvalidOperationException(state.Error?.Message);
        ctx.Log.Log(LogLevel.Info, $"{ctx.Id}: current scene {state.Value.Scene}");
        ctx.Events.Subscribe<GameSceneChanged>(change =>
            ctx.Log.Log(LogLevel.Info, $"{ctx.Id}: scene {change.PreviousScene} -> {change.Scene}"));
    }
}
