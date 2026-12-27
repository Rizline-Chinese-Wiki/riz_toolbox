using RizToolbox.Sdk;

namespace RizToolbox.Runtime.Hooks;

internal sealed partial class ExactHookBroker
{
    // StartCoroutine_Auto is already observed by the LOCAL launch. Reuse its
    // exact caller and the existing gate. Never install a detour during Retry.
    internal sealed class LocalRetryTarget
    {
        internal readonly VerifiedHookTarget Command, Start, Alias;
        internal readonly IntPtr Caller, Iterator;
        private LocalRetryTarget(VerifiedHookTarget command, VerifiedHookTarget start, VerifiedHookTarget alias,
            IntPtr caller, IntPtr iterator) => (Command, Start, Alias, Caller, Iterator) = (command, start, alias, caller, iterator);

        internal static LocalRetryTarget Resolve(NativeRuntime api, IntPtr module, string image)
        {
            var command = LocalRunCommandTarget.Resolve(api, module, image, LocalRunCommand.ControllerRetry).Target;
            var iterator = api.NestedClass(command.DeclaringClass, "<RetryCoroutine>d__118");
            // State -1 returns false in this exact MoveNext body. Resolve only.
            api.ResolveExactHook("local.retry.iterator", module, iterator, "MoveNext",
                Array.Empty<string>(), 0x3C68B0, ExactHookAbi.InstanceBooleanReturn0);
            var start = api.ResolveCoroutineStartHook(module, image: NativeFirstInstallImageProfile.Updated);
            var alias = api.ResolveCoroutineStartHook(module, true, image: NativeFirstInstallImageProfile.Updated);
            return new(command, start, alias, IntPtr.Add(module, 0x3C151B), iterator);
        }
    }

    [ThreadStatic] private static LocalRetryStep? _retryCaller;

    private sealed class LocalRetryStep : IDisposable
    {
        internal readonly LocalRetryTarget Target;
        internal readonly IntPtr Controller;
        private readonly IntPtr _manager;
        private readonly Action<IntPtr> _handoff;
        internal bool Admitted, Entered, Returned;
        internal Exception? Error;
        internal LocalRetryStep(LocalRetryTarget target, IntPtr controller, IntPtr manager, Action<IntPtr> handoff)
            => (Target, Controller, _manager, _handoff) = (target, controller, manager, handoff);

        internal bool Admit(LocalResultStartPolicy policy, LocalResultStartDecision decision)
        {
            if (Admitted || Error is not null || decision != LocalResultStartDecision.ClaimLocal
                || policy.Operation != nameof(LocalRunCommand.ControllerRetry) || !SameMethod(policy.Target, Target.Command))
            {
                Error ??= new InvalidOperationException("The reissued pause Retry lost its exact LOCAL gate or reentered.");
                return false;
            }
            return Admitted = true;
        }

        internal LocalRetryStep? OnStart(NativeCoroutineFrame frame)
        {
            if (this != _retryCaller || !Admitted || frame.Self != _manager || frame.Caller != Target.Caller) return null;
            try
            {
                if (Entered || frame.Enumerator == IntPtr.Zero)
                    throw new InvalidOperationException("The pause Retry submitted a duplicate or null iterator.");
                Entered = true;
                _handoff(frame.Enumerator);
                return this;
            }
            catch (Exception error) { Error ??= error; return null; }
        }
        internal void OnFault(NativeCoroutineFrame frame, string reason)
        {
            if (frame.Self == _manager && frame.Caller == Target.Caller)
                Interlocked.CompareExchange(ref Error, new InvalidOperationException(reason), null);
        }
        // The shared coroutine observer releases a per-invocation context. This
        // scope only tracks the call. The scene transition owns the unload root.
        public void Dispose() { }
    }

    private static bool SameMethod(VerifiedHookTarget left, VerifiedHookTarget right) =>
        left.Address == right.Address && left.MethodInfo == right.MethodInfo
        && left.DeclaringClass == right.DeclaringClass && left.Abi == right.Abi;

    internal void RunLocalPauseRetry(LocalRetryTarget target, IntPtr controller, IntPtr manager,
        Action invokeCommand, Action<IntPtr> handoff)
    {
        _main.VerifyAccess();
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(invokeCommand);
        ArgumentNullException.ThrowIfNull(handoff);
        if (controller == IntPtr.Zero || manager == IntPtr.Zero || _retryCaller is not null)
            throw new InvalidOperationException("Stock pause Retry requires one live controller and its original game manager.");
        var step = new LocalRetryStep(target, controller, manager, handoff);
        lock (Gate)
        {
            if (!Entries.TryGetValue(target.Command.Address, out var command)
                || !SameMethod(command.Target, target.Command) || command.NativeInstallFailure is not null
                || !command.Sinks.Any(s => s.Active && s.LocalResultPolicy?.Operation == nameof(LocalRunCommand.ControllerRetry))
                || Interlocked.Read(ref command.VoidInFlight) != 0
                || !Entries.TryGetValue(target.Start.Address, out var entry)
                || entry.CoroutineBridge?.Kind != NativeCoroutineKind.Start
                || !entry.Sinks.Any(s => s.Active && s.CaptureCoroutine is not null))
                throw new InvalidOperationException("Stock pause Retry requires its live controller and existing Start observer.");
        }
        using var retained = BindNativeCoroutineObservation<LocalRetryStep>(target.Start, NativeCoroutineKind.Start,
            () => throw new InvalidOperationException("Missing pre-installed Start observer."), step.OnStart,
            (context, _, _) => context.Returned = true, step.OnFault, target.Alias);
        if (retained.ReadActivity() is not { Known: true, InFlight: 0 })
            throw new InvalidOperationException("Stock pause Retry requires a drained Start observer.");
        _retryCaller = step;
        try
        {
            invokeCommand();
            if (step.Error is not null || !step.Admitted || !step.Entered || !step.Returned)
                throw new InvalidOperationException($"Stock pause Retry incomplete (admitted={step.Admitted}, start={step.Entered}, returned={step.Returned}).", step.Error);
        }
        finally { _retryCaller = null; }
    }
}
