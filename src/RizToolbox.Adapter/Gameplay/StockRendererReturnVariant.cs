using RizToolbox.Runtime;

namespace RizToolbox.Adapter.Gameplay;

internal sealed record StockRendererPersistentCall(long Target, string Method, bool RuntimeOnlyVoid);
internal sealed record StockRendererTweenMember(long Reference, long CompletionEvent, int Kind, int Ease, float Duration, float Delay,
    bool AutoPlay, bool UseOnStart, bool UseOnComplete, IReadOnlyList<StockRendererPersistentCall> CompletionCalls);
internal sealed record StockRendererReturnGraph(long Child, long Trigger, float ChildOffset, float TriggerOffset,
    IReadOnlyList<StockRendererPersistentCall> ChildCalls, IReadOnlyList<StockRendererPersistentCall> PlayCalls,
    IReadOnlyList<StockRendererTweenMember> Tweens);

internal static class StockRendererReturnVariant
{
    internal static int TweenCount(int poolIndex) => poolIndex switch { 0 => 4, 1 => 2, _ => 0 };

    internal static StockRendererTweenMember Verify(int poolIndex, StockRendererReturnGraph prefab, StockRendererReturnGraph instance)
    {
        var expected = TweenCount(poolIndex);
        if (expected == 0 || prefab.Child == instance.Child || prefab.Trigger == instance.Trigger
            || prefab.Tweens.Select(value => value.Reference).Intersect(instance.Tweens.Select(value => value.Reference)).Any()
            || prefab.Tweens.Select(value => value.CompletionEvent).Where(value => value != 0)
                .Intersect(instance.Tweens.Select(value => value.CompletionEvent)).Any())
            throw new UnsupportedSignatureException("The renderer instance does not have an independent supported pool prefab.");
        VerifyGraph(prefab, expected);
        return VerifyGraph(instance, expected);
    }

    private static StockRendererTweenMember VerifyGraph(StockRendererReturnGraph graph, int expected)
    {
        if (graph.Child == 0 || graph.Trigger == 0 || graph.Child == graph.Trigger || graph.ChildOffset != 0 || graph.TriggerOffset != 0
            || !graph.ChildCalls.SequenceEqual(new[] { new StockRendererPersistentCall(graph.Trigger, "StartEvents", true),
                new StockRendererPersistentCall(graph.Child, "SetDirty", true) })
            || graph.Tweens.Count != expected || graph.PlayCalls.Count != expected
            || graph.Tweens.Select(value => value.Reference).Distinct().Count() != expected
            || graph.Tweens.Where(value => value.CompletionEvent != 0).GroupBy(value => value.CompletionEvent).Any(group => group.Count() != 1)
            || graph.PlayCalls.Select(value => value.Target).Distinct().Count() != expected)
            throw new UnsupportedSignatureException("The renderer does not have the exact zero-delay trigger and independent Tween members.");

        var byReference = graph.Tweens.ToDictionary(value => value.Reference);
        StockRendererTweenMember? completion = null;
        for (var index = 0; index < expected; ++index)
        {
            var call = graph.PlayCalls[index];
            var isReturn = index == expected - 1;
            if (!call.RuntimeOnlyVoid || call.Method != "Play" || call.Target == 0 || !byReference.TryGetValue(call.Target, out var tween)
                || (isReturn && tween.CompletionEvent == 0) || tween.Kind != (index == 0 ? 3 : 7) || tween.Ease != 2
                || tween.Duration != 1 || tween.Delay != 0 || tween.AutoPlay || tween.UseOnStart || tween.UseOnComplete != isReturn
                || (isReturn ? !tween.CompletionCalls.SequenceEqual(new[] { new StockRendererPersistentCall(graph.Child, "ReturnToPool", true) })
                    : tween.CompletionCalls.Count != 0))
                throw new UnsupportedSignatureException("A renderer Play or completion listener differs from the exact stock role.");
            if (isReturn) completion = tween;
        }
        return completion!;
    }
}
