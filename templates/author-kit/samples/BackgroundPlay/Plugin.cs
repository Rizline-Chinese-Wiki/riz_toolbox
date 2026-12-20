using RizToolbox.Sdk;

namespace BackgroundPlay;

public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext context)
    {
        var result = context.BackgroundPlay.EnableForScope();
        if (!result.Success) throw new InvalidOperationException(result.Error!.Message);
        context.Log.Log(LogLevel.Info, "Background play armed for the next focus loss during a chart.");
    }
}
