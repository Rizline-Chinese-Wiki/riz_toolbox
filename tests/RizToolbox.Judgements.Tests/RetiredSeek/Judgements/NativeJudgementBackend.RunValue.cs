using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.Judgements;

internal abstract partial class JudgementRunCapture
{
    internal virtual NativeSeekChartPlan CaptureSeekPlan(GameplaySeekTargetSeconds target, ISeekChartNativeProfile profile)
        => throw new NotSupportedException("This retained chart has no full-graph seek-plan reader.");
    internal virtual NativeSeekRuntimeNoteView CaptureSeekRuntimeNoteView(ISeekChartNativeProfile profile)
        => throw new NotSupportedException("This retained run has no actual runtime-note view reader.");
    internal virtual NativeSeekJudgeStateView CaptureSeekJudgeStateView(ISeekChartNativeProfile profile)
        => throw new NotSupportedException("This retained run has no actual Judge-state view reader.");
    internal virtual NativeJudgementCounterResetParticipant PrepareJudgementCounterReset(ISeekChartNativeProfile profile)
        => throw new NotSupportedException("This retained run has no actual judgement-counter reset accessor.");
    internal virtual NativeSeekNoteFlagsParticipant PrepareSeekNoteFlags(ISeekChartNativeProfile profile,
        IReadOnlyList<SeekNoteFlagTarget> targets)
        => throw new NotSupportedException("This retained run has no actual explicit note-flags accessor.");
    internal virtual NativeSeekJudgeQueuesParticipant PrepareSeekJudgeQueues(ISeekChartNativeProfile profile,
        SeekJudgeQueueTargets targets)
        => throw new NotSupportedException("This retained run has no actual explicit Judge-queues accessor.");
    internal virtual NativeSeekFingerIdsParticipant PrepareSeekFingerIds(ISeekChartNativeProfile profile,
        IReadOnlyList<SeekFingerIdsTarget> targets)
        => throw new NotSupportedException("This retained run has no actual explicit nullable fingerIds accessor.");
    internal NativeSeekRendererCommands PrepareSeekRendererCommands(ISeekRendererNativeProfile profile,
        IReadOnlyList<SeekRendererCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        return PrepareSeekRendererCommands(profile, () => commands);
    }
    internal virtual NativeSeekRendererCommands PrepareSeekRendererCommands(ISeekRendererNativeProfile profile,
        Func<IReadOnlyList<SeekRendererCommand>> planCommands)
        => throw new NotSupportedException("This retained run has no actual explicit renderer command/effects accessor.");
    internal virtual NativeSeekTargetStatePlan CaptureSeekTargetStatePlan(ISeekTargetNativeProfile profile,
        GameplaySeekTargetSeconds target, SeekPracticePolicy policy)
        => throw new NotSupportedException("This retained run has no actual native target-state planner source.");
    internal virtual NativeSeekHoldStateParticipant PrepareSeekHoldState(ISeekHoldNativeProfile profile,
        SeekHoldStateTargets targets)
        => throw new NotSupportedException("This retained run has no actual explicit Hold-state accessor.");
    internal virtual NativeSeekNoteTimeParticipant PrepareSeekNoteTime(ISeekChartNativeProfile profile,
        IReadOnlyList<SeekRuntimeTimeTarget> targets)
        => throw new NotSupportedException("This retained run has no actual explicit note-time cache accessor.");
    internal virtual NativeSeekJudgeInitializationParticipant PrepareSeekJudgeInitialization(ISeekTargetNativeProfile profile,
        SeekJudgeInitializationTargets targets)
        => throw new NotSupportedException("This retained run has no actual explicit Judge initialization accessor.");
    internal virtual NativeSeekHoldGeometryCommands PrepareSeekHoldGeometry(ISeekHoldGeometryProfile profile,
        SeekHoldGeometryRequest request)
        => throw new NotSupportedException("This retained run has no actual Hold geometry command accessor.");
    internal virtual NativeSeekCanvasTargetCapture CaptureSeekCanvasTargetSource(ISeekCanvasNativeProfile profile,
        float chartTime, float speed)
        => throw new NotSupportedException("This retained run has no actual Canvas target source reader.");
    internal virtual NativeSeekCanvasPositionCommands PrepareSeekCanvasPositions(ISeekCanvasNativeProfile sourceProfile,
        ISeekCanvasPositionNativeProfile positionProfile, float chartTime, float speed)
        => throw new NotSupportedException("This retained run has no actual Canvas position command accessor.");
    internal virtual NativeSeekCanvasCacheParticipant PrepareSeekCanvasCaches(ISeekCanvasNativeProfile profile,
        float chartTime, float speed)
        => throw new NotSupportedException("This retained run has no actual Canvas cache storage accessor.");
    internal virtual NativeSeekCanvasBasisCommands PrepareSeekCanvasBasis(ISeekCanvasNativeProfile sourceProfile,
        ISeekCanvasPositionNativeProfile positionProfile, float chartTime, float speed)
        => throw new NotSupportedException("This retained run has no same-source Canvas basis command accessor.");
    internal virtual NativeNoteCursorRewindParticipant PrepareCursorRewind(NativeSeekChartPlan plan, ISeekChartNativeProfile profile)
        => throw new NotSupportedException("This retained run has no actual NoteControl cursor accessor.");
}

internal sealed partial class NativeJudgementBackend
{
    private sealed partial class RunValue
    {
        private bool _capturingSeekJudgeStateView;
        private bool _preparingSeekNoteFlags;
        private bool _preparingSeekJudgeQueues;
        private bool _preparingSeekFingerIds;
        private bool _preparingSeekRendererCommands;
        private bool _capturingSeekTargetStatePlan;
        private bool _preparingSeekHoldState;
        private bool _preparingSeekHoldGeometry;
        private bool _preparingSeekJudgeInitialization;
        private bool _preparingSeekNoteTime;
        private bool _capturingSeekCanvasTargetSource;
        private long _canvasSourceConstructionSerial;

        internal override NativeSeekChartPlan CaptureSeekPlan(GameplaySeekTargetSeconds target, ISeekChartNativeProfile profile)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            return NativeSeekChartPlan.Capture(new NativeSeekChartReader(_owner,this,profile),target);
        }
        internal override NativeSeekRuntimeNoteView CaptureSeekRuntimeNoteView(ISeekChartNativeProfile profile)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            return NativeSeekRuntimeNoteView.Capture(new NativeSeekRuntimeNoteReader(_owner, this, profile));
        }
        internal override NativeSeekJudgeStateView CaptureSeekJudgeStateView(ISeekChartNativeProfile profile)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            if (_capturingSeekJudgeStateView)
                throw new InvalidOperationException("Judge-state capture cannot reenter the same retained run.");
            // Include reader construction: its native callbacks can reenter
            // before a view exists and has its own verification guard.
            _capturingSeekJudgeStateView = true;
            try
            {
                return NativeSeekJudgeStateView.Capture(new NativeSeekJudgeStateReader(_owner, this, profile));
            }
            finally { _capturingSeekJudgeStateView = false; }
        }
        internal override NativeJudgementCounterResetParticipant PrepareJudgementCounterReset(ISeekChartNativeProfile profile)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            return NativeJudgementCounterResetParticipant.Prepare(new NativeJudgementCounterAccess(_owner, this, profile));
        }
        internal override NativeSeekNoteFlagsParticipant PrepareSeekNoteFlags(ISeekChartNativeProfile profile,
            IReadOnlyList<SeekNoteFlagTarget> targets)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(targets);
            if (_preparingSeekNoteFlags)
                throw new InvalidOperationException("Note-flags preparation cannot reenter the same retained run.");
            _preparingSeekNoteFlags = true;
            try
            {
                return NativeSeekNoteFlagsParticipant.Prepare(new NativeSeekNoteFlagsAccess(_owner, this, profile), targets);
            }
            finally { _preparingSeekNoteFlags = false; }
        }
        internal override NativeSeekJudgeQueuesParticipant PrepareSeekJudgeQueues(ISeekChartNativeProfile profile,
            SeekJudgeQueueTargets targets)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(targets);
            if (_preparingSeekJudgeQueues)
                throw new InvalidOperationException("Judge-queues preparation cannot reenter the same retained run.");
            _preparingSeekJudgeQueues = true;
            try
            {
                return NativeSeekJudgeQueuesParticipant.Prepare(new NativeSeekJudgeStateReader(_owner, this, profile, queueWriter: true), targets);
            }
            finally { _preparingSeekJudgeQueues = false; }
        }
        internal override NativeSeekFingerIdsParticipant PrepareSeekFingerIds(ISeekChartNativeProfile profile,
            IReadOnlyList<SeekFingerIdsTarget> targets)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(targets);
            if (_preparingSeekFingerIds)
                throw new InvalidOperationException("FingerIds preparation cannot reenter the same retained run.");
            _preparingSeekFingerIds = true;
            try
            {
                return NativeSeekFingerIdsParticipant.Prepare(new NativeSeekNoteFlagsAccess(_owner, this, profile, fingerIds: true), targets);
            }
            finally { _preparingSeekFingerIds = false; }
        }
        internal override NativeSeekRendererCommands PrepareSeekRendererCommands(ISeekRendererNativeProfile profile,
            Func<IReadOnlyList<SeekRendererCommand>> planCommands)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(planCommands); ArgumentNullException.ThrowIfNull(profile);
            if (_preparingSeekRendererCommands)
                throw new InvalidOperationException("Renderer command preparation cannot reenter the same retained run.");
            _preparingSeekRendererCommands = true;
            try
            {
                return NativeSeekRendererCommands.Prepare(() => new NativeSeekRendererAccess(_owner, this, profile), planCommands);
            }
            finally { _preparingSeekRendererCommands = false; }
        }
        internal override NativeSeekTargetStatePlan CaptureSeekTargetStatePlan(ISeekTargetNativeProfile profile,
            GameplaySeekTargetSeconds target, SeekPracticePolicy policy)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(profile); ArgumentNullException.ThrowIfNull(policy);
            if (_capturingSeekTargetStatePlan) throw new InvalidOperationException("Target-state capture cannot reenter the same retained run.");
            _capturingSeekTargetStatePlan = true;
            try { return NativeSeekTargetStatePlan.Capture(CreateSeekTargetStateReader(_owner, this, profile, target), policy); }
            finally { _capturingSeekTargetStatePlan = false; }
        }
        internal override NativeSeekHoldStateParticipant PrepareSeekHoldState(ISeekHoldNativeProfile profile,
            SeekHoldStateTargets targets)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(profile); ArgumentNullException.ThrowIfNull(targets);
            if (_preparingSeekHoldState)
                throw new InvalidOperationException("Hold-state preparation cannot reenter the same retained run.");
            _preparingSeekHoldState = true;
            try
            {
                return NativeSeekHoldStateParticipant.Prepare(() => CreateSeekHoldStateAccess(_owner, this, profile), targets);
            }
            finally { _preparingSeekHoldState = false; }
        }
        internal override NativeSeekNoteTimeParticipant PrepareSeekNoteTime(ISeekChartNativeProfile profile,
            IReadOnlyList<SeekRuntimeTimeTarget> targets)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(profile); ArgumentNullException.ThrowIfNull(targets);
            if (_preparingSeekNoteTime) throw new InvalidOperationException("Note-time preparation cannot reenter the same retained run.");
            _preparingSeekNoteTime = true;
            try { return NativeSeekNoteTimeParticipant.Prepare(() => CreateNoteTimeAccess(_owner, this, profile), targets); }
            finally { _preparingSeekNoteTime = false; }
        }
        internal override NativeSeekJudgeInitializationParticipant PrepareSeekJudgeInitialization(ISeekTargetNativeProfile profile,
            SeekJudgeInitializationTargets targets)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(profile); ArgumentNullException.ThrowIfNull(targets);
            if (_preparingSeekJudgeInitialization)
                throw new InvalidOperationException("Judge initialization preparation cannot reenter the same retained run.");
            _preparingSeekJudgeInitialization = true;
            try { return NativeSeekJudgeInitializationParticipant.Prepare(() => CreateJudgeInitializationAccess(_owner, this, profile), targets); }
            finally { _preparingSeekJudgeInitialization = false; }
        }
        internal override NativeSeekHoldGeometryCommands PrepareSeekHoldGeometry(ISeekHoldGeometryProfile profile,
            SeekHoldGeometryRequest request)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(profile); ArgumentNullException.ThrowIfNull(request);
            if (_preparingSeekHoldGeometry)
                throw new InvalidOperationException("Hold geometry preparation cannot reenter the same retained run.");
            _preparingSeekHoldGeometry = true;
            try { return NativeSeekHoldGeometryCommands.Prepare(() => CreateSeekHoldGeometryAccess(_owner, this, profile), request); }
            finally { _preparingSeekHoldGeometry = false; }
        }
        internal override NativeNoteCursorRewindParticipant PrepareCursorRewind(NativeSeekChartPlan plan, ISeekChartNativeProfile profile)
        {
            Controller.VerifyOwnerThread();
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            return NativeNoteCursorRewindParticipant.Prepare(new NativeNoteCursorAccess(_owner, this, plan, profile));
        }
        internal long CanvasSourceConstructionSerial
        {
            get { Controller.VerifyOwnerThread(); return _canvasSourceConstructionSerial; }
        }
        internal void VerifyCanvasSourceConstruction(long serial)
        {
            Controller.VerifyOwnerThread();
            if (_capturingSeekCanvasTargetSource && serial == _canvasSourceConstructionSerial && _disposed)
                throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
        }
        internal override NativeSeekCanvasTargetCapture CaptureSeekCanvasTargetSource(ISeekCanvasNativeProfile profile,
            float chartTime, float speed)
        {
            Controller.VerifyOwnerThread();
            // This admission covers construction itself, before argument/profile
            // access or the first independent source/native publication exists.
            if (_capturingSeekCanvasTargetSource)
                throw new InvalidOperationException("Canvas source capture cannot reenter the same retained run.");
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(profile);
            if (!float.IsFinite(chartTime) || !float.IsFinite(speed))
                throw new ArgumentOutOfRangeException(nameof(chartTime), "Canvas targets require finite chart-time and speed inputs.");
            _canvasSourceConstructionSerial = checked(_canvasSourceConstructionSerial + 1);
            _capturingSeekCanvasTargetSource = true;
            try { return NativeSeekCanvasTargetCapture.Capture(() => CreateSeekCanvasTargetReader(_owner, this, profile), chartTime, speed); }
            finally { _capturingSeekCanvasTargetSource = false; }
        }
        internal override NativeSeekCanvasPositionCommands PrepareSeekCanvasPositions(ISeekCanvasNativeProfile sourceProfile,
            ISeekCanvasPositionNativeProfile positionProfile, float chartTime, float speed)
        {
            Controller.VerifyOwnerThread();
            if (_capturingSeekCanvasTargetSource)
                throw new InvalidOperationException("Canvas source/position preparation cannot reenter the same retained run.");
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(sourceProfile); ArgumentNullException.ThrowIfNull(positionProfile);
            if (!float.IsFinite(chartTime) || !float.IsFinite(speed)) throw new ArgumentOutOfRangeException(nameof(chartTime));
            _canvasSourceConstructionSerial = checked(_canvasSourceConstructionSerial + 1);
            _capturingSeekCanvasTargetSource = true;
            try
            {
                return NativeSeekCanvasPositionCommands.Prepare(() =>
                    CreateSeekCanvasPositionAccess(_owner, this, sourceProfile, positionProfile, chartTime, speed));
            }
            finally { _capturingSeekCanvasTargetSource = false; }
        }
        internal override NativeSeekCanvasCacheParticipant PrepareSeekCanvasCaches(ISeekCanvasNativeProfile profile,
            float chartTime, float speed)
        {
            Controller.VerifyOwnerThread();
            if (_capturingSeekCanvasTargetSource)
                throw new InvalidOperationException("Canvas cache/source preparation cannot reenter the same retained run.");
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(profile);
            if (!float.IsFinite(chartTime) || !float.IsFinite(speed)) throw new ArgumentOutOfRangeException(nameof(chartTime));
            _canvasSourceConstructionSerial = checked(_canvasSourceConstructionSerial + 1);
            _capturingSeekCanvasTargetSource = true;
            try { return NativeSeekCanvasCacheParticipant.Prepare(() => CreateSeekCanvasCacheAccess(_owner, this, profile, chartTime, speed)); }
            finally { _capturingSeekCanvasTargetSource = false; }
        }
        internal override NativeSeekCanvasBasisCommands PrepareSeekCanvasBasis(ISeekCanvasNativeProfile sourceProfile,
            ISeekCanvasPositionNativeProfile positionProfile, float chartTime, float speed)
        {
            Controller.VerifyOwnerThread();
            if (_capturingSeekCanvasTargetSource)
                throw new InvalidOperationException("Canvas basis/source preparation cannot reenter the same retained run.");
            if (_disposed) throw new ObjectDisposedException(nameof(JudgementRunCapture));
            if (_owner._backendDisposed) throw new ObjectDisposedException(nameof(NativeJudgementBackend));
            ArgumentNullException.ThrowIfNull(sourceProfile); ArgumentNullException.ThrowIfNull(positionProfile);
            if (!float.IsFinite(chartTime) || !float.IsFinite(speed)) throw new ArgumentOutOfRangeException(nameof(chartTime));
            _canvasSourceConstructionSerial = checked(_canvasSourceConstructionSerial + 1);
            _capturingSeekCanvasTargetSource = true;
            try
            {
                return NativeSeekCanvasBasisCommands.Prepare(() =>
                    CreateSeekCanvasBasisAccess(_owner, this, sourceProfile, chartTime, speed), positionProfile);
            }
            finally { _capturingSeekCanvasTargetSource = false; }
        }
    }
}
