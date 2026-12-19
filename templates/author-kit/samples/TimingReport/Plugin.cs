using RizToolbox.Sdk;

namespace TimingReport;

public sealed class Plugin : RizMod
{
    public override void OnEnable(ModContext ctx)
    {
        var registration = ctx.Results.AddSection("timing", result =>
            result.Timing is { } t ? $"Fast {t.Fast}    Late {t.Late}" : "本局未采集到判定数据");
        if (!registration.Success)
            ctx.Log.Log(LogLevel.Warning, registration.Error!.Message);
    }
}
