using System.Diagnostics;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.Judgements;

internal sealed partial class NativeJudgementBackend
{
    private ExactHookBroker? _rendererReturnBroker;
    private ExactHookBroker.Binding? _rendererCoroutineStart;
    private IMainThreadDispatcher? _rendererReturnMain;
    private NativeSeekRendererReturnObservation? _rendererReturn;
    private bool _preparingRendererReturn;
    private GameEventState.PlaybackRunAssociation? _rendererBorrowAttempt, _rendererBorrowProbeRun;
    private long _rendererBorrowNextProbe;
    private NativeSeekRendererBorrowWindow? _rendererBorrowWindow;
    private bool _rendererBorrowDiagnostic;

    internal void ConfigureRendererReturnObservation(ExactHookBroker broker, IMainThreadDispatcher main,
        ExactHookBroker.Binding coroutineStart)
        => (_rendererReturnBroker, _rendererReturnMain, _rendererCoroutineStart) = (broker, main, coroutineStart);

    private SeekRendererReturnOccurrence? ObserveRendererChildReturn(NativeSeekRendererProfile profile,
        ObservedJudgementRun judgementRun, long child, long pool, StockRendererTweenMember completionTween,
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
        var early = _rendererBorrowWindow is { Closed: false } window && ReferenceEquals(window.Run, run) ? window : null;
        SeekRendererReturnOccurrence? Earlier() => early?.Read(new(child), new(pool), new(completionTween.Reference), new(completionTween.CompletionEvent));
        var prior = Earlier();
        if (prior?.CompletionReturnBorrowOrdinal is not null) return prior;
        completionFailure = early?.CompletionUnavailable;
        if (_rendererReturn is { } existing)
        {
            if (existing.Closed || !ReferenceEquals(existing.Run, run) || !existing.Names(new(child), new(pool))) return prior;
            completionFailure = existing.TweenCompletionObservationFailure;
            var observed = existing.Read();
            if (observed is { CompletionReturnBorrowOrdinal: not null }) return observed;
            return Earlier() ?? observed;
        }
        if (_preparingRendererReturn) return null;

        _preparingRendererReturn = true;
        NativeSeekRendererReturnObservation? watch = null;
        try
        {
            var target = _api.ResolveExactHook("framework.seek.renderer-return", profile.Module, profile.ChildClass,
                "ReturnToPool", Array.Empty<string>(), ExactHookBroker.RendererChildReturnSite(profile.Image).Rva, ExactHookAbi.InstanceVoid);
            if (target.MethodInfo != profile.ChildReturnMethod)
                throw new UnsupportedSignatureException("The renderer profile no longer names the exact ReturnToPool method.");
            var borrow = _api.ResolveExactHook("framework.seek.renderer-borrow", profile.Module, profile.PoolClass,
                "GetItem", new[] { "UnityEngine.Transform" }, ExactHookBroker.RendererPoolBorrowSite(profile.Image).Rva,
                ExactHookAbi.RendererPoolBorrowReference1);
            if (borrow.MethodInfo != profile.PoolBorrowMethod || borrow.ReturnClass != profile.ChildClass)
                throw new UnsupportedSignatureException("The renderer profile no longer names the exact GetItem method and child class.");
            broker.EnsureRendererChildReturnObservationSite(profile.Module, target, profile.Image);
            broker.EnsureRendererPoolBorrowObservationSite(profile.Module, borrow, profile.Image);
            watch = new NativeSeekRendererReturnObservation(broker, main, _api, target,
                new(child), new(pool), profile.PoolClass, run, borrow,
                early is null ? null : probe => broker.BindSelectedRendererPoolBorrow(borrow, probe));
            try { configureCompletion(watch, broker); }
            catch (Exception error) { completionFailure = watch.TweenCompletionObservationFailure = error.Message; }
            run.VerifyHostCurrent();
            var observation = watch.Read();
            _rendererReturn = watch;
            return Earlier() ?? observation;
        }
        catch (Exception error)
        {
            watch?.Dispose();
            var stillCurrent = Earlier();
            if (stillCurrent is null) throw;
            completionFailure = error.Message;
            return stillCurrent;
        }
        finally { _preparingRendererReturn = false; }
    }

    internal bool TakeRendererBorrowWindowDiagnostic()
    {
        var value = _rendererBorrowDiagnostic;
        _rendererBorrowDiagnostic = false;
        return value;
    }

    internal void TryOpenRendererBorrowWindow(GameEventState.PlaybackRunAssociation run, IntPtr module, Action onAppearAttached)
    {
        if (_backendDisposed || _rendererReturnBroker is not { } broker || _rendererReturnMain is not { } main
            || ReferenceEquals(_rendererBorrowAttempt, run)) return;
        main.VerifyAccess();
        PumpRendererReturnObservation();
        if (_rendererBorrowWindow is not null || _rendererReturn is not null) return;
        var now = Stopwatch.GetTimestamp();
        if (ReferenceEquals(_rendererBorrowProbeRun, run) && now < _rendererBorrowNextProbe) return;
        _rendererBorrowProbeRun = run;
        _rendererBorrowNextProbe = now + Stopwatch.Frequency / 4;
        _rendererBorrowAttempt = run;
        _rendererBorrowDiagnostic = true;
        run.VerifyHostCurrent();
        var levelClass = _api.Class("Assembly-CSharp.dll", "InLevel", "LevelControl");
        var poolClass = _api.Class("Assembly-CSharp.dll", "InLevel", "EasyPool");
        var childClass = _api.Class("Assembly-CSharp.dll", "InLevel", "EasyPoolChild");
        using var roots = new Roots();
        using var information = _api.RetainExactObject(new(run.Information), _info);
        NativeRuntime.RootHandle? RetainField(NativeRuntime.RootHandle owner, NativeExactReadField field)
        {
            NativeRuntime.RootHandle? root = null;
            _api.PublishExactReferenceField(owner, field, pointer =>
            {
                if (pointer != IntPtr.Zero) root = roots.Add(_api.RetainExactObject(pointer, field.FieldClass));
            });
            return root;
        }
        var levelField = _api.InspectExactDeclaredReadField(_info, "levelControl", "InLevel.LevelControl", false, 0x20);
        var control = RetainField(information, levelField);
        var poolsField = _api.InspectExactDeclaredReadField(levelClass, "notePools", "InLevel.EasyPool[]", false, 0x58);
        var pools = control is null ? null : RetainField(control, poolsField);
        if (control is null || pools is null)
        {
            // The host may observe the run before LevelControl publishes its
            // object graph. Retry only that unpublished read, not hook setup.
            _rendererBorrowAttempt = null;
            _rendererBorrowDiagnostic = false;
            return;
        }
        var read = _api.ReadRootedReferenceArrayWithPublication(pools, poolsField.FieldClass, poolClass, 4,
            (index, pointer) => { if (index < 2 && pointer != IntPtr.Zero) roots.Add(_api.RetainExactObject(pointer, poolClass)); });
        if (read.Items.Count != 4 || read.Items[0] == IntPtr.Zero || read.Items[1] == IntPtr.Zero || read.Items[0] == read.Items[1])
            throw new UnsupportedSignatureException("Early renderer observation requires the two distinct stock note pools.");
        var size = _api.InspectExactDeclaredReadField(poolClass, "poolSize", "System.Int32", false, 0x28);
        var prefabField = _api.InspectExactDeclaredReadField(poolClass, "easyPoolChild", "InLevel.EasyPoolChild", false, 0x20);
        var componentField = _api.InspectExactDeclaredReadField(childClass, "targetComponent", "UnityEngine.Component", false, 0x20);
        var selected = read.Items.Take(2).ToArray();
        foreach (var pointer in selected)
        {
            using var pool = _api.RetainExactObject(pointer, poolClass);
            if (_api.ReadExactField<int>(pool, size) != 40)
                throw new UnsupportedSignatureException("Early renderer observation requires the stock pool capacity.");
            var prefab = RetainField(pool, prefabField)
                ?? throw new UnsupportedSignatureException("Early renderer observation requires the stock prefab.");
            _api.PublishExactReferenceField(prefab, componentField, component =>
            {
                if (component != IntPtr.Zero) throw new UnsupportedSignatureException("Early renderer observation requires the stock null-component prefab.");
            });
        }
        var producer = NativeFirstInstall.RequireReady();
        if (producer.Module != module)
            throw new UnsupportedSignatureException("Early renderer observation lost its exact game module.");
        var image = producer.ImageProfile;
        var returns = _api.ResolveExactHook("framework.seek.renderer-return", module, childClass, "ReturnToPool",
            Array.Empty<string>(), ExactHookBroker.RendererChildReturnSite(image).Rva, ExactHookAbi.InstanceVoid);
        var borrow = _api.ResolveExactHook("framework.seek.renderer-borrow", module, poolClass, "GetItem",
            new[] { "UnityEngine.Transform" }, ExactHookBroker.RendererPoolBorrowSite(image).Rva, ExactHookAbi.RendererPoolBorrowReference1);
        broker.EnsureRendererChildReturnObservationSite(module, returns, image);
        broker.EnsureRendererPoolBorrowObservationSite(module, borrow, image);
        var current = _api.ReadRootedReferenceArrayWithPublication(pools, poolsField.FieldClass, poolClass, 4, (_, _) => { });
        var liveLevel = RetainField(information, levelField);
        if (!current.Items.SequenceEqual(read.Items) || liveLevel is null || liveLevel.Target != control.Target
            || RetainField(liveLevel, poolsField)?.Target != pools.Target)
            throw new UnsupportedSignatureException("The exact LevelControl pool identity changed during early observation preparation.");
        run.VerifyHostCurrent();
        var window = new NativeSeekRendererBorrowWindow(_api, main, broker, run, borrow, returns, selected);
        _rendererBorrowWindow = window;
        _rendererBorrowDiagnostic = false;
        try
        {
            if (window.AttachRequestedAppearObservation(broker, () =>
            {
                var noteClass = _api.Class("Assembly-CSharp.dll", "InLevel", "NoteInformation");
                var planClass = _api.NestedClass(noteClass, "NoteRenderer");
                var appear = _api.ResolveExactHook("framework.seek.renderer-appear", module, noteClass, "Appear",
                    Array.Empty<string>(), ExactHookBroker.RendererAppearSite(image).Rva, ExactHookAbi.InstanceVoid);
                broker.EnsureRendererAppearObservationSite(module, appear, image);
                return (appear, planClass);
            })) onAppearAttached();
        }
        catch (Exception error) { window.AppearUnavailable = error.Message; }
        try { AttachEarlyRendererCompletion(window, module, broker, producer); }
        catch (Exception error) { window.CompletionUnavailable = error.Message; }
    }

    internal void CloseRendererBorrowWindow()
    {
        _rendererBorrowWindow?.Dispose();
        PumpRendererReturnObservation();
    }

    internal void PumpRendererReturnObservation()
    {
        if (_rendererBorrowWindow is { Closed: true } early)
        {
            early.Pump();
            if (early.Released) _rendererBorrowWindow = null;
        }
        if (_rendererReturn is not { Closed: true } watch) return;
        watch.Pump();
        if (watch.Released) _rendererReturn = null;
    }
}
