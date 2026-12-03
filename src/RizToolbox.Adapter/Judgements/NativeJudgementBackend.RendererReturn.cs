using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.Judgements;

internal sealed partial class NativeJudgementBackend
{
    private ExactHookBroker? _rendererReturnBroker;
    private IMainThreadDispatcher? _rendererReturnMain;
    private NativeSeekRendererReturnObservation? _rendererReturn;
    private bool _preparingRendererReturn;

    internal void ConfigureRendererReturnObservation(ExactHookBroker broker, IMainThreadDispatcher main)
        => (_rendererReturnBroker, _rendererReturnMain) = (broker, main);

    private SeekRendererReturnOccurrence? ObserveRendererChildReturn(NativeSeekRendererProfile profile,
        ObservedJudgementRun judgementRun, long child, long pool,
        Action<NativeSeekRendererReturnObservation, ExactHookBroker> configureCompletion,
        out string? completionFailure)
    {
        completionFailure = null;
        if (_rendererReturnBroker is not { } broker || _rendererReturnMain is not { } main)
            return null;
        main.VerifyAccess();
        var run = _state.CapturePlaybackRun(judgementRun.Information, judgementRun.Controller);
        if (run.RunId != judgementRun.RunId || run.SceneGeneration != judgementRun.SceneGeneration)
            return null;
        PumpRendererReturnObservation();
        if (_rendererReturn is { } existing)
        {
            if (existing.Closed || !ReferenceEquals(existing.Run, run) || !existing.Names(new(child), new(pool))) return null;
            completionFailure = existing.TweenCompletionObservationFailure;
            return existing.Read();
        }
        if (_preparingRendererReturn) return null;

        _preparingRendererReturn = true;
        NativeSeekRendererReturnObservation? watch = null;
        try
        {
            var target = _api.ResolveExactHook("framework.seek.renderer-return", profile.Module, profile.ChildClass,
                "ReturnToPool", Array.Empty<string>(), ExactHookBroker.StockRendererChildReturnRva, ExactHookAbi.InstanceVoid);
            if (target.MethodInfo != profile.ChildReturnMethod)
                throw new UnsupportedSignatureException("The renderer profile no longer names the exact ReturnToPool method.");
            var borrow = _api.ResolveExactHook("framework.seek.renderer-borrow", profile.Module, profile.PoolClass,
                "GetItem", new[] { "UnityEngine.Transform" }, ExactHookBroker.StockRendererPoolBorrowRva,
                ExactHookAbi.RendererPoolBorrowReference1);
            if (borrow.MethodInfo != profile.PoolBorrowMethod || borrow.ReturnClass != profile.ChildClass)
                throw new UnsupportedSignatureException("The renderer profile no longer names the exact GetItem method and child class.");
            broker.EnsureRendererChildReturnObservationSite(profile.Module, target);
            broker.EnsureRendererPoolBorrowObservationSite(profile.Module, borrow);
            watch = new NativeSeekRendererReturnObservation(broker, main, _api, target,
                new(child), new(pool), profile.PoolClass, run, borrow);
            try { configureCompletion(watch, broker); }
            catch (Exception error) { completionFailure = watch.TweenCompletionObservationFailure = error.Message; }
            run.VerifyHostCurrent();
            var observation = watch.Read();
            _rendererReturn = watch;
            return observation;
        }
        catch { watch?.Dispose(); throw; }
        finally { _preparingRendererReturn = false; }
    }

    internal void PumpRendererReturnObservation()
    {
        if (_rendererReturn is not { Closed: true } watch) return;
        watch.Pump();
        if (watch.Released) _rendererReturn = null;
    }
}
