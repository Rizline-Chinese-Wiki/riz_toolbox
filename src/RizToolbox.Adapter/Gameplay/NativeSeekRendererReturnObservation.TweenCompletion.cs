using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

internal sealed partial class NativeSeekRendererReturnObservation
{
    private TweenCompletionObservation? _completion;
    internal string? TweenCompletionObservationFailure { get; set; }

    internal void AttachTweenCompletion(ExactHookBroker broker, NativeTweenSourceMetadata metadata,
        IntPtr tween, IReadOnlyList<IntPtr> siblings, IntPtr completionEvent, VerifiedHookTarget invoke,
        (IntPtr Play, IntPtr Execute) callers,
        Func<(IntPtr Play, IntPtr Execute)>? verifyCallers = null,
        Func<Func<NativeVoidFrame, TweenCompletionScope?>, Action<TweenCompletionScope, NativeVoidFrame>,
            Action<NativeVoidFrame, string>, (ExactHookBroker.Binding, ExactHookBroker.BoundaryProbeBinding)>? bind = null)
    {
        _main.VerifyAccess(); Run.VerifyHostCurrent();
        if (Closed || _completion is not null || callers.Play == IntPtr.Zero || callers.Execute == IntPtr.Zero
            || callers.Play == callers.Execute || siblings.Count is not (1 or 3) || siblings.Contains(tween)
            || siblings.Distinct().Count() != siblings.Count || metadata.OnComplete.FieldClass != invoke.DeclaringClass)
            throw new UnsupportedSignatureException("Renderer Tween completion requires its unique live event and two exact source callers.");
        var observation = new TweenCompletionObservation(this, metadata, tween, siblings, completionEvent, callers, verifyCallers,
            bind ?? ((capture, after, fault) => broker.BindNativeVoidObservationWithActivity(invoke, capture, after, fault)));
        if (Closed)
        {
            observation.Dispose();
            throw new UnsupportedSignatureException("Renderer Tween completion was withdrawn during registration.");
        }
        _completion = observation;
    }

    internal sealed class TweenCompletionScope : IDisposable
    {
        internal readonly long Ordinal;
        internal bool ReturnedChild;
        internal TweenCompletionScope(long ordinal) => Ordinal = ordinal;
        public void Dispose() { }
    }

    private sealed class TweenCompletionObservation : IDisposable
    {
        private readonly NativeSeekRendererReturnObservation _watch;
        private readonly NativeExactReadField _onComplete, _useOnComplete;
        private readonly NativeRuntime.RootHandle _tween, _event;
        private readonly List<(IntPtr Address, NativeRuntime.RootHandle Root)> _siblings = new();
        private readonly IntPtr _tweenAddress, _eventAddress;
        private readonly IntPtr _play, _execute;
        private readonly Func<(IntPtr Play, IntPtr Execute)>? _verifyCallers;
        private readonly ExactHookBroker.Binding _binding;
        private readonly ExactHookBroker.BoundaryProbeBinding _probe;
        private TweenCompletionScope? _current, _returnContext;
        private long _completeOrdinal;
        private int _unknown, _reads;
        private bool _closed;

        internal TweenCompletionObservation(NativeSeekRendererReturnObservation watch, NativeTweenSourceMetadata metadata,
            IntPtr tween, IReadOnlyList<IntPtr> siblings, IntPtr completionEvent, (IntPtr Play, IntPtr Execute) callers,
            Func<(IntPtr Play, IntPtr Execute)>? verifyCallers,
            Func<Func<NativeVoidFrame, TweenCompletionScope?>, Action<TweenCompletionScope, NativeVoidFrame>,
                Action<NativeVoidFrame, string>, (ExactHookBroker.Binding, ExactHookBroker.BoundaryProbeBinding)> bind)
        {
            (_watch, _onComplete, _tweenAddress, _eventAddress, _play, _execute)
                = (watch, metadata.OnComplete, tween, completionEvent, callers.Play, callers.Execute);
            _verifyCallers = verifyCallers;
            var api = watch._api;
            _useOnComplete = api.InspectExactDeclaredReadField(metadata.TweenClass, "useOnComplete", "System.Boolean", false, 0x46);
            _tween = api.RetainExactObject(tween, metadata.TweenClass);
            try { _event = api.RetainExactObject(completionEvent, metadata.OnComplete.FieldClass); }
            catch { _tween.Dispose(); throw; }
            try
            {
                _siblings.EnsureCapacity(siblings.Count);
                foreach (var sibling in siblings) _siblings.Add((sibling, api.RetainExactObject(sibling, metadata.TweenClass)));
                VerifyGraph();
                (_binding, _probe) = bind(Enter, Exit, Fault);
            }
            catch { ReleaseRoots(); throw; }
        }

        private bool Known => !_closed && !_watch.Closed && Volatile.Read(ref _unknown) == 0;

        private TweenCompletionScope? Enter(NativeVoidFrame frame)
        {
            if (!Known || frame.Self != _eventAddress || (frame.Caller != _play && frame.Caller != _execute)) return null;
            if (_current is not null || _watch._inside || _watch._borrowInside)
            {
                Interlocked.Exchange(ref _unknown, 1);
                return null;
            }
            if (_watch._openBorrow == 0)
            {
                _completeOrdinal = 0;
                return null;
            }
            // Unknown runtime graph changes never escape the optional sink.
            if (!GraphIsCurrent()) return null;
            return _current = new(_watch._openBorrow);
        }

        internal void CaptureReturnEntry(long ordinal)
        {
            _returnContext = null;
            if (!Known || ordinal == 0 || _current is not { } expected || expected.Ordinal != ordinal) return;
            if (_binding.TryGetCurrentNativeVoidContext<TweenCompletionScope>(_eventAddress, out var scope, out _)
                && ReferenceEquals(scope, expected)) _returnContext = expected;
        }

        internal void RecordReturnExit(long ordinal)
        {
            if (_returnContext is { } scope && Known && ordinal != 0 && ordinal == scope.Ordinal
                && _binding.TryGetCurrentNativeVoidContext<TweenCompletionScope>(_eventAddress, out var current, out _)
                && ReferenceEquals(current, scope)) scope.ReturnedChild = true;
            _returnContext = null;
        }

        private void Exit(TweenCompletionScope scope, NativeVoidFrame frame)
        {
            if (!Known || !ReferenceEquals(_current, scope)) return;
            _current = null;
            if (scope.ReturnedChild && _watch._returnedBorrow == scope.Ordinal && GraphIsCurrent()) _completeOrdinal = scope.Ordinal;
        }

        private void Fault(NativeVoidFrame frame, string _)
        {
            if (frame.Self == _eventAddress) Interlocked.Exchange(ref _unknown, 1);
        }

        internal long? Read(long returnedOrdinal)
        {
            if (!Known || returnedOrdinal == 0 || returnedOrdinal != _completeOrdinal || _current is not null
                || _probe.ReadActivity() is not { Known: true, InFlight: 0 }) return null;
            try
            {
                if (_verifyCallers is not null && _verifyCallers() != (_play, _execute))
                    throw new UnsupportedSignatureException("The installed renderer completion callers changed.");
                return GraphIsCurrent() && _probe.ReadActivity() is { Known: true, InFlight: 0 } ? returnedOrdinal : null;
            }
            catch { Interlocked.Exchange(ref _unknown, 1); return null; }
        }

        private bool GraphIsCurrent()
        {
            try { VerifyGraph(); return Known; }
            catch { Interlocked.Exchange(ref _unknown, 1); return false; }
        }

        private void VerifyGraph()
        {
            if (_reads != 0) throw new UnsupportedSignatureException("Renderer completion graph read reentered.");
            ++_reads;
            try
            {
                _watch.Run.VerifyHostCurrent();
                var api = _watch._api;
                if (_event.Target != _eventAddress || _tween.Target != _tweenAddress || !api.ReadExactField<bool>(_tween, _useOnComplete))
                    throw new UnsupportedSignatureException("Renderer completion lost its unique enabled sibling or retained identity.");
                api.PublishExactReferenceField(_tween, _onComplete, actual =>
                {
                    if (actual != _eventAddress) throw new UnsupportedSignatureException("Renderer completion event changed.");
                });
                foreach (var sibling in _siblings)
                {
                    if (sibling.Root.Target != sibling.Address || api.ReadExactField<bool>(sibling.Root, _useOnComplete))
                        throw new UnsupportedSignatureException("Another renderer sibling changed identity or enabled completion.");
                    api.PublishExactReferenceField(sibling.Root, _onComplete, actual =>
                    {
                        if (actual == _eventAddress) throw new UnsupportedSignatureException("Renderer completion event has another sibling owner.");
                    });
                }
            }
            finally { --_reads; if (_closed) ReleaseRoots(); }
        }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            try { _probe.Dispose(); }
            finally { try { _binding.Dispose(); } finally { if (_reads == 0) ReleaseRoots(); } }
        }

        private void ReleaseRoots()
        {
            Exception? failure = null;
            foreach (var sibling in _siblings)
                try { sibling.Root.Dispose(); } catch (Exception error) { failure ??= error; }
            try { _event.Dispose(); } catch (Exception error) { failure ??= error; }
            try { _tween.Dispose(); } catch (Exception error) { failure ??= error; }
            if (failure is not null) throw failure;
        }
    }
}
