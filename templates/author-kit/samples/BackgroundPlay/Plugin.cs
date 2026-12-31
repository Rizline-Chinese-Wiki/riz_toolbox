using RizToolbox.Sdk;

namespace BackgroundPlay;

public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext context)
    {
        context.BackgroundPlay.EnableForScope().OrThrow();
        context.Log.Log(LogLevel.Info, "Background play armed for the next focus loss during a chart.");
    }
}
