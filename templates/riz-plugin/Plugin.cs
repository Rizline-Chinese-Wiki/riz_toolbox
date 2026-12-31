using RizToolbox.Sdk;

namespace RizModProject;

/// <summary>A read-only scene probe. The host owns its subscriptions for each activation.</summary>
public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext ctx)
    {
        var scene = ctx.Game.GetSnapshot().OrThrow().Scene;
        ctx.Log.Log(LogLevel.Info, $"{ctx.Id}: current scene {scene}");
        ctx.Events.Subscribe<GameSceneChanged>(change =>
            ctx.Log.Log(LogLevel.Info, $"{ctx.Id}: scene {change.PreviousScene} -> {change.Scene}"));
    }
}
