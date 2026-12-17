namespace RizToolbox.Runtime.Hooks;

// The three ordered sets in the game's operation publication. The typed
// Single channel has a different owner and keeps its single-channel path.
internal enum NativeOperationSet { UnityEvent, CoroutineStop, Tween }

internal sealed partial class ExactHookBroker
{
    // A staged sink may be present in a native observer snapshot before the
    // other sinks have been installed. A callback in that interval refuses
    // this set. It must never reach the LOCAL owner with a partial mapping.
    internal sealed class OperationDelivery
    {
        private int _state; // 0 staging, 1 published, -1 interrupted

        internal bool CanDeliver() => Volatile.Read(ref _state) == 1
            || Interlocked.CompareExchange(ref _state, -1, 0) == 1;

        internal void Publish()
        {
            if (Interlocked.CompareExchange(ref _state, 1, 0) != 0)
                throw new UnsupportedSignatureException("An operation entered during observer set attachment.");
        }
    }

    // One synchronous subscription with two current publication audits. Do
    // not hand a reusable audit to a caller or invoke a caller between them.
    // Each native bridge still checks its own slot, original and epoch when
    // attached. Existing peers keep their observers and in-flight duties.
    internal Binding[] BindOperationSet<T>(NativeOperationSet set, VerifiedHookTarget[] targets,
        Func<int, NativeOperationFrame, T?> capture, Action<T, NativeOperationFrame, NativeOperationExitFlags> complete,
        Action<int, NativeOperationFrame, string> fault) where T : class, IDisposable
    {
        _main.VerifyAccess();
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(complete);
        ArgumentNullException.ThrowIfNull(fault);
        var (offset, count) = set switch
        {
            NativeOperationSet.UnityEvent => (0, UnityEventOperationProfile.All.Count),
            NativeOperationSet.CoroutineStop => (14, CoroutineStopProfile.All.Count),
            NativeOperationSet.Tween => (20, TweenOperationProfile.All.Count),
            _ => throw new ArgumentOutOfRangeException(nameof(set))
        };
        if (targets.Length != count) throw new UnsupportedSignatureException("An operation set must be complete.");
        var selected = (VerifiedHookTarget[])targets.Clone();
        var producer = NativeFirstInstall.SelectOperationAdoptionProducer();
        lock (Gate)
        {
            producer.VerifyReady();
            var publication = producer.OperationPublication;
            var identities = new NativeOperationChannelIdentity[count];
            for (var i = 0; i < count; ++i)
            {
                var index = checked((uint)(offset + i));
                var identity = NativeOperationPublication.Row(publication, index).Identity;
                var target = selected[i];
                ValidateConfiguredNativeOperationTarget(target, identity.Kind);
                if (target.Address != identity.Target || !identity.IsComplete)
                    throw new UnsupportedSignatureException("The operation set differs from its exact publication order.");
                if (Entries.TryGetValue(target.Address, out var existing))
                    RequireConfiguredOperation(existing, target, identity);
                identities[i] = identity;
            }

            var delivery = new OperationDelivery();
            var bindings = new Binding[count];
            var attached = 0;
            try
            {
                for (; attached < count; ++attached)
                {
                    var index = attached;
                    var identity = identities[index];
                    bindings[index] = BindConfiguredNativeOperationObservation<T>(selected[index], identity,
                        () => NativeBootstrappedOperationBridge.AdoptBootstrap(producer.HelperPath, identity, _log),
                        frame => delivery.CanDeliver() ? capture(index, frame) : null, complete,
                        (frame, reason) => { if (delivery.CanDeliver()) fault(index, frame, reason); });
                }
                try { producer.VerifyReady(); }
                catch
                {
                    // Match single-channel adoption. Only a failed current
                    // publication audit makes the adopted physical lanes unknown.
                    // A rejected request or an interrupted delivery does not.
                    foreach (var target in selected) MarkOperationUnknown(target);
                    throw;
                }
                foreach (var binding in bindings)
                    if (binding.ReadActivity() is not { Known: true, InFlight: 0 })
                        throw new UnsupportedSignatureException("The operation set has unknown or pending activity.");
                delivery.Publish();
                return bindings;
            }
            catch
            {
                // Logical rollback only. The broker owns the permanent bridge.
                for (var i = attached - 1; i >= 0; --i) bindings[i].Dispose();
                throw;
            }
        }
    }
}
