using System.Text.Json;
using RizToolbox.Judgements.Tests.CanvasBasis;
using RizToolbox.Judgements.Tests.CanvasTargets;
using RizToolbox.Judgements.Tests.LineRingNumeric;
using RizToolbox.Judgements.Tests.LineRingSource;
using RizToolbox.Judgements.Tests.NoteFlags;
using Hold = RizToolbox.Judgements.Tests.NoteFlags.HoldLifecycleChecks;
using Lines = RizToolbox.Judgements.Tests.LineRingSource.NativeSeekLineRingSourceChecks;
using Targets = RizToolbox.Judgements.Tests.NoteFlags.NativeSeekTargetStateChecks;

if (args.Length == 0)
    return JudgementChecks.Run(Registered().Concat(NativeJudgementChartLineChecks.Cases).ToArray());

if (args.Length == 1 && args[0] == "--list-legacy-cases")
{
    var names = Legacy().Select((test, i) => new { index = i + 1, name = test.Name });
    Console.WriteLine(JsonSerializer.Serialize(names));
    return 0;
}

if (args.Length == 1 && args[0] == "--list-build-cases")
{
    Console.WriteLine(JsonSerializer.Serialize(BuildCases()));
    return 0;
}

var selected = SelectCases(args[0], args.Length);
if (selected is null)
{
    Console.Error.WriteLine($"Unknown selector or argument count for {args[0]}.");
    return 2;
}
if (args.Length == 1)
    return JudgementChecks.Run(selected.ToArray());

var cases = selected.ToArray();
if (!int.TryParse(args[1], out var index) || index < 1 || index > cases.Length)
{
    Console.Error.WriteLine($"{args[0]} needs an index from 1 to {cases.Length}.");
    return 2;
}
return JudgementChecks.Run(new[] { cases[index - 1] });

static IEnumerable<(string Name, Action Run)>? SelectCases(string selector, int arity) =>
    (selector, arity) switch
    {
        ("--legacy-case", 2) or ("--without-canvas-basis-checks", 1) => Legacy(),
        ("--hold-observation-case", 2) => Hold.Cases.Concat(Hold.StopCases),
        ("--hold-native-owner-case", 2) or ("--hold-native-owner", 1) => Hold.NativeOwnerCases,
        ("--hold-source-guard-case", 2) => Hold.SourceGuardCases,
        ("--hold-alive-guard-case", 2) => Hold.AliveGuardCases,
        ("--hold-discovery-guard-case", 2) => Hold.DiscoveryGuardCases,
        ("--seek-hold-lifecycle-checks", 1) => HoldLifecycle(),
        ("--seek-hold-epoch-case", 2) or ("--seek-hold-epoch-checks", 1) => Hold.SeekEpochCases,
        ("--seek-game-state-case", 2) or ("--seek-game-state-checks", 1) => Hold.GameStateCases,
        ("--seek-target-state-checks", 1) => TargetState(),
        ("--seek-hold-mode-case", 2) or ("--seek-hold-mode-checks", 1) => Targets.HoldModeCases,
        ("--canvas-native-source-checks", 1) => NativeSeekCanvasSourceChecks.Cases,
        ("--canvas-position-checks", 1) => NativeSeekCanvasPositionChecks.Cases,
        ("--canvas-cache-checks", 1) => NativeSeekCanvasCacheChecks.Cases,
        ("--canvas-cache-tail-checks", 1) => NativeSeekCanvasCacheChecks.Cases.Skip(8),
        ("--canvas-basis-case", 2) or ("--canvas-basis-checks", 1) => NativeSeekCanvasBasisChecks.Cases,
        ("--canvas-basis-conflict-checks", 1) => NativeSeekCanvasBasisChecks.Cases.Skip(9).Take(1),
        ("--line-ring-source-case", 2) or ("--line-ring-source-checks", 1) => Lines.Cases,
        ("--line-ring-source-review-checks", 1) => Lines.SourceReviewCases,
        ("--line-ring-numeric-checks", 1) => NativeSeekLineRingNumericChecks.Cases,
        ("--line-ring-ring-x-numeric-checks", 1) => NativeSeekLineRingXNumericChecks.Cases,
        ("--line-ring-endpoint-local-checks", 1) => NativeSeekLineEndpointLocalChecks.Cases,
        ("--line-chart-occurrence-checks", 1) => NativeSeekLineChartOccurrenceChecks.Cases,
        ("--line-ring-target-provider-checks", 1) => Lines.TargetProviderCases,
        ("--line-ring-endpoint-writer-case", 2) or ("--line-ring-endpoint-writer-checks", 1) => Lines.EndpointWriterCases,
        ("--line-ring-buffer-checks", 1) => Lines.LineBufferCases,
        ("--line-renderer-consumer-case", 2) or ("--line-renderer-consumer", 1) => Lines.RendererConsumerCases,
        ("--line-producer-control-case", 2) or ("--line-producer-control", 1) => Lines.ProducerControlCases,
        ("--without-line-ring-source-checks", 1) => Registered().Where(t => !t.Name.StartsWith("Line ring source ", StringComparison.Ordinal)),
        ("--judgement-chart-lines-checks", 1) => NativeJudgementChartLineChecks.Cases,
        _ => null
    };

static IEnumerable<string[]> BuildCases()
{
    // Keep the historic order. Only indexed suites need a separate process per case.
    string[] selectors =
    {
        "--line-ring-source-case", "--canvas-basis-case",
        "--line-ring-numeric-checks", "--line-ring-ring-x-numeric-checks",
        "--line-ring-endpoint-local-checks", "--line-chart-occurrence-checks",
        "--judgement-chart-lines-checks", "--line-ring-target-provider-checks",
        "--line-ring-endpoint-writer-checks", "--line-ring-buffer-checks",
        "--line-renderer-consumer-case", "--line-producer-control-case",
        "--hold-native-owner-case", "--hold-source-guard-case",
        "--hold-alive-guard-case", "--hold-discovery-guard-case", "--legacy-case"
    };
    foreach (var selector in selectors)
    {
        bool indexed = selector.EndsWith("-case", StringComparison.Ordinal);
        var suite = SelectCases(selector, indexed ? 2 : 1)?.ToArray();
        if (suite is not { Length: > 0 } || suite.Any(c => string.IsNullOrWhiteSpace(c.Name))
            || suite.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count() != suite.Length)
            throw new InvalidOperationException($"Missing or duplicate fixture for {selector}.");

        if (indexed)
        {
            for (int i = 1; i <= suite.Length; i++)
                yield return new[] { selector, i.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        }
        else yield return new[] { selector };
    }
}

static IEnumerable<(string Name, Action Run)> TargetState() =>
    Targets.Cases.Concat(Targets.InitializationTargetCases).Concat(Targets.TimeTargetCases);

static IEnumerable<(string Name, Action Run)> HoldLifecycle() =>
    Hold.Cases.Concat(Hold.StopCases).Concat(Hold.NativeOwnerCases)
        .Concat(Hold.SourceGuardCases).Concat(Hold.AliveGuardCases).Concat(Hold.DiscoveryGuardCases);

// The archived case numbers are part of earlier validation records.
static IEnumerable<(string Name, Action Run)> Registered() =>
    JudgementChecks.Registry()
        .Concat(NativeSeekNoteFlagsChecks.Cases)
        .Concat(NativeSeekJudgeQueuesChecks.Cases)
        .Concat(NativeSeekFingerIdsChecks.Cases)
        .Concat(NativeSeekRendererCommandsChecks.Cases)
        .Concat(TargetState()).Concat(Targets.HoldModeCases)
        .Concat(NativeSeekJudgeInitializationChecks.Cases)
        .Concat(NativeSeekNoteTimeChecks.Cases)
        .Concat(NativeSeekCanvasTargetChecks.Cases)
        .Concat(NativeSeekCanvasSourceChecks.Cases)
        .Concat(NativeSeekCanvasPositionChecks.Cases)
        .Concat(NativeSeekCanvasCacheChecks.Cases)
        .Concat(NativeSeekCanvasBasisChecks.Cases)
        .Concat(Lines.Cases)
        .Concat(NativeSeekLineRingNumericChecks.Cases)
        .Concat(NativeSeekLineRingXNumericChecks.Cases)
        .Concat(NativeSeekLineEndpointLocalChecks.Cases)
        .Concat(NativeSeekLineChartOccurrenceChecks.Cases)
        .Concat(Lines.TargetProviderCases).Concat(Lines.EndpointWriterCases).Concat(Lines.LineBufferCases)
        .Concat(Lines.RendererConsumerCases).Concat(Lines.ProducerControlCases)
        .Concat(NativeSeekHoldStateChecks.Cases).Concat(NativeSeekHoldGeometryChecks.Cases)
        .Concat(HoldLifecycle()).Concat(Hold.SeekEpochCases);

static IEnumerable<(string Name, Action Run)> Legacy() => Registered().Where(test =>
    !test.Name.StartsWith("Canvas basis ", StringComparison.Ordinal)
    && !test.Name.StartsWith("Hold native owner ", StringComparison.Ordinal)
    && !test.Name.StartsWith("Hold source guard ", StringComparison.Ordinal)
    && !test.Name.StartsWith("Hold alive guard ", StringComparison.Ordinal)
    && !test.Name.StartsWith("Hold discovery guard ", StringComparison.Ordinal)
    && !test.Name.StartsWith("Line ring source ", StringComparison.Ordinal)
    && !test.Name.StartsWith("Line ring numeric ", StringComparison.Ordinal)
    && !test.Name.StartsWith("Line chart occurrence ", StringComparison.Ordinal));
