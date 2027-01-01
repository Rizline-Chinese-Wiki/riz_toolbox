using BepInEx.Unity.IL2CPP;
using RizToolbox.Compatibility.BepInEx;

namespace Observer;

// Creator generates the BepInPlugin and BepInDependency attributes from plugin.json.
public sealed partial class Plugin : BasePlugin
{
    public override void Load()
    {
        var verbose = Config.Bind("Report", "ShowRunId", true, "Include the current run ID.");
        RizEvents.RunStarted += run =>
            RizEvents.Report(verbose.Value ? $"My observer started {run.RunId}" : "My observer started.");
        RizEvents.RunFinished += result =>
        {
            if (result.AssociatedWithObservedStart)
            {
                RizEvents.Report($"My observer finished {result.RunId}: {result.Score}");
                var timing = result.Timing is { } counts
                    ? $"Fast {counts.Fast}, Late {counts.Late}"
                    : "unavailable";
                RizEvents.Report($"My observer timing {result.RunId}: {timing}");
            }
        };
    }
}
