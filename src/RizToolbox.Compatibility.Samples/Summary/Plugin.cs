using BepInEx;
using BepInEx.Unity.IL2CPP;
using RizToolbox.Compatibility.BepInEx;

namespace RizToolbox.Be789;

[BepInPlugin("riz.observer.summary", "RizToolbox result observer", "1.0.0")]
[BepInDependency("riz.observer.settings", "1.0.0")]
public sealed class Summary : BasePlugin
{
    public override void Load()
    {
        var settings = (Settings)IL2CPPChainloader.Instance.Plugins["riz.observer.settings"].Instance;
        RizEvents.RunFinished += result =>
        {
            if (!result.AssociatedWithObservedStart || string.IsNullOrEmpty(result.RunId))
            {
                RizEvents.Report("Result without an observed start.");
                return;
            }
            string score = settings.ShowScore ? $" score={result.Score}" : string.Empty;
            RizEvents.Report($"Finished {result.RunId}{score}");
        };
    }
}
