using System.Runtime.InteropServices;
using BepInEx.Unity.IL2CPP;
using RizToolbox.Compatibility.BepInEx;

namespace Observer;

public sealed partial class Plugin : BasePlugin
{
    [DllImport("RizScore.dll", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    private static extern long PointsToGoal(long score, long goal);

    public override void Load()
    {
        var goal = Config.Bind("Report", "Goal", 750000L, "Score goal for this report.");
        RizEvents.RunFinished += result =>
        {
            if (!result.AssociatedWithObservedStart) return;
            var gap = PointsToGoal(result.Score, goal.Value);
            if (gap >= 0) RizEvents.Report($"Points to goal for {result.RunId}: {gap}");
        };
    }
}
