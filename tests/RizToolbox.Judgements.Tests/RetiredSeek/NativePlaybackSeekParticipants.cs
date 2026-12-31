using RizToolbox.Sdk;

namespace RizToolbox.Adapter.Gameplay;

/// <summary>One actual Seek: stop the old Hold epoch, audio, progress/cache targets, game
/// state reconstruction, then the published clock. Reverse recovery keeps the
/// private time continuation alive until all other prepared owners have drained.</summary>
internal static partial class NativePlaybackSeekParticipants
{
    internal static GameplayPreparedControl Prepare(GameplayControlRequest request,
        INativePlaybackSeekSource source, NativeSeekProgressParticipant progress,
        NativeSeekGameStatePreparation gameState, Action verifyOrigin)
    {
        Plan? plan = null; Audio? audio = null; Clock? clock = null; HoldEpoch? epoch = null;
        try
        {
            if (request.Action != GameplayControlAction.Seek || request.Value is not double value || !double.IsFinite(value)
                || request.Unit is not (GameplayControlValueUnit.GameSeconds or GameplayControlValueUnit.ChartCoordinates)
                || request.ControllerGeneration <= 0 || string.IsNullOrWhiteSpace(request.ObservedRunId))
                throw new GameplayStateException(ErrorCode.InvalidArgument, "Seek needs a finite typed target and the current observed run.");
            verifyOrigin();
            plan = Plan.Capture(request, source, progress);
            audio = new(plan, gameState.VerifyTimeRestoration); clock = new(plan);
            epoch = new(plan, gameState.CaptureHoldEpochParticipant());
            var transaction = GameplayPreparedValueControl.Prepare(request,
                new Func<IGameplayValueParticipant>[]
                {
                    () => epoch, () => audio, () => new ProgressRecovery(progress, gameState), () => gameState, () => clock
                },
                () => { verifyOrigin(); source.VerifyAuthority(); }, progress.ValueTolerance);
            return new SeekControl(transaction, gameState);
        }
        catch (Exception error)
        {
            // This method owns every incoming preparation, even when failure
            // occurs before the common transaction enters its first factory.
            foreach (var owner in new IDisposable?[] { clock, gameState, progress, audio, epoch, plan, source })
                try { owner?.Dispose(); }
                catch (Exception cleanup)
                {
                    error.Data["SeekCleanupOwner/" + owner!.GetType().Name] = owner;
                    error.Data["SeekCleanupFailure/" + owner.GetType().Name] = cleanup;
                }
            throw;
        }
    }

    private sealed class SeekControl : GameplayPreparedControl
    {
        private readonly GameplayPreparedControl _inner;
        private readonly NativeSeekGameStatePreparation _gameState;
        internal SeekControl(GameplayPreparedControl inner, NativeSeekGameStatePreparation gameState)
            => (_inner, _gameState) = (inner, gameState);
        internal override bool CanRestore => _inner.CanRestore;
        internal override double ValueTolerance => _inner.ValueTolerance;
        internal override void Commit() => _inner.Commit();
        internal override GameplayControlConfirmation Confirm() => _inner.Confirm();
        internal override void Restore()
        {
            // Revocation is a pure owner operation. It must happen even when a
            // withdrawn run will reject the common transaction's native guards.
            _gameState.RevokeAllocationAcknowledgement();
            _inner.Restore();
        }
        internal override GameplayControlRestoration ConfirmRestored() => _inner.ConfirmRestored();
        public override void Dispose() => _inner.Dispose();
    }

    // Only the dependent time inverse is gated. All other verification,
    // restoration order and preparation-resource ownership remain unchanged.
    private sealed class ProgressRecovery : IGameplayValueParticipant
    {
        private readonly NativeSeekProgressParticipant _inner;
        private readonly NativeSeekGameStatePreparation _gameState;
        internal ProgressRecovery(NativeSeekProgressParticipant inner, NativeSeekGameStatePreparation gameState)
            => (_inner, _gameState) = (inner, gameState);
        public string Id => _inner.Id;
        public void VerifyPrepared() => _inner.VerifyPrepared();
        public void Commit() => _inner.Commit();
        public GameplayControlConfirmation Confirm() => _inner.Confirm();
        public void Restore() => _inner.Restore(_gameState.VerifyTimeRestoration);
        public GameplayControlRestoration ConfirmRestored() => _inner.ConfirmRestored();
        public void Dispose() => _inner.Dispose();
    }
}
