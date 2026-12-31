using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Judgements;

internal sealed partial class JudgementModule
{
    private readonly ExactHookBroker.Binding?[] _holdStops = new ExactHookBroker.Binding?[6];

    partial void AttachObservers(NativeJudgementBackend backend, ExactHookBroker broker, ExactHookBroker.Binding holdStart)
        => backend.ConfigureRendererReturnObservation(broker, _main, holdStart);
    partial void TickObservers(NativeJudgementBackend backend) => backend.PumpRendererReturnObservation();
    partial void ReleaseObservers()
    {
        List<Exception>? failures = null;
        for (var index = _holdStops.Length - 1; index >= 0; --index)
        {
            try { _holdStops[index]?.Dispose(); }
            catch (Exception error) { (failures ??= new()).Add(error); }
            finally { _holdStops[index] = null; }
        }
        if (failures is not null) throw new AggregateException("Hold Stop binding withdrawal is unknown.", failures);
    }
}

internal sealed partial class NativeJudgementBackend
{
    partial void ReleaseRunObservers()
    {
        try { CloseRendererBorrowWindow(); }
        finally { _rendererReturn?.Dispose(); }
    }
    partial void ObserveHoldStart(HoldStartObservation observation) => _seekHoldEpoch?.ObserveStartCapture(observation);
}
