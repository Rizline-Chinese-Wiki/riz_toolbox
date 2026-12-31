using RizToolbox.Adapter.Judgements;
using RizToolbox.Judgements.Tests.NoteFlags;

if (args.Length != 0)
{
    Console.Error.WriteLine("Historical selectors belong to RetiredSeek/RizToolbox.RetiredSeek.Tests.csproj.");
    return 2;
}

return JudgementChecks.Run(JudgementChecks.Registry()
    .Prepend(("Player judgement tests use the shipping adapter without Seek writers", (Action)CheckPlayerAssembly))
    .Concat(HoldLifecycleChecks.Cases)
    .Concat(HoldLifecycleChecks.SourceGuardCases)
    .Concat(HoldLifecycleChecks.AliveGuardCases)
    .Concat(HoldLifecycleChecks.DiscoveryGuardCases)
    .Concat(NativeJudgementChartLineChecks.Cases)
    .ToArray());

static void CheckPlayerAssembly()
{
    var adapter = typeof(HoldCoroutineLifecycle).Assembly;
    if (adapter.GetName().Name != "RizToolbox.Adapter"
        || adapter.GetType("RizToolbox.Adapter.Gameplay.NativeSeekCanvasBasisCommands") is not null
        || adapter.GetType("RizToolbox.Adapter.Gameplay.NativeSeekRendererReturnObservation") is not null)
        throw new InvalidOperationException("The Player and historical Seek fixtures must be built separately.");
}
