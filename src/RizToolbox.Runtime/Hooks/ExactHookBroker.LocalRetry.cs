using RizToolbox.Sdk;

namespace RizToolbox.Runtime.Hooks;

internal sealed partial class ExactHookBroker
{
    // Only the pinned pause command may be reissued. Its first yield is a stock
    // Addressables loader. Returning false to Unity here prevents *starting*
    // that loader. No plugin gets a Boolean override or an original trampoline.
    internal sealed class LocalRetryTarget
    {
        internal readonly VerifiedHookTarget Command, Move;
        private LocalRetryTarget(VerifiedHookTarget command, VerifiedHookTarget move) => (Command, Move) = (command, move);

        internal static LocalRetryTarget Resolve(NativeRuntime api, IntPtr module, string image)
        {
            var command = LocalRunCommandTarget.Resolve(api, module, image, LocalRunCommand.ControllerRetry).Target;
            var iterator = api.NestedClass(command.DeclaringClass, "<RetryCoroutine>d__118");
            var move = api.ResolveExactHook("local.retry.first-yield", module, iterator, "MoveNext",
                Array.Empty<string>(), 0x3C68B0, ExactHookAbi.InstanceBooleanReturn0);
            return new(command, move);
        }
    }

    [ThreadStatic] private static LocalRetryStep? _retryCaller;
    internal sealed partial class Entry
    {
        internal LocalRetryStep? RetryStep;
    }

    internal sealed class LocalRetryStep
    {
        internal readonly LocalRetryTarget Target;
        internal readonly IntPtr Controller;
        internal readonly IMainThreadDispatcher Main;
        internal readonly Func<IntPtr, bool> Owns;
        internal readonly Action<IntPtr> CaptureUnload, VerifyYield;
        internal bool Admitted, Entered, Yielded;
        internal Exception? Error;
        internal LocalRetryStep(LocalRetryTarget target, IntPtr controller, IMainThreadDispatcher main,
            Func<IntPtr, bool> owns, Action<IntPtr> captureUnload, Action<IntPtr> verifyYield)
            => (Target, Controller, Main, Owns, CaptureUnload, VerifyYield) =
                (target, controller, main, owns, captureUnload, verifyYield);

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

        internal bool TryEnter(IntPtr iterator, IntPtr method)
        {
            try
            {
                if (!Owns(iterator)) return false;
                if (this != _retryCaller || !Admitted || Entered || Error is not null
                    || method != IntPtr.Zero && method != Target.Move.MethodInfo)
                    throw new InvalidOperationException("A LOCAL retry iterator was late, repeated or mismatched.");
                Entered = true;
                CaptureUnload(iterator);
            }
            catch (Exception error) { Error ??= error; }
            return true; // An uncertain owner must never leak its loader to Unity.
        }
        internal void Finish(IntPtr iterator, byte result)
        {
            try
            {
                if (result == 0) throw new InvalidOperationException("Stock Retry did not yield its first loader.");
                VerifyYield(iterator);
                Yielded = true;
            }
            catch (Exception error) { Error ??= error; }
        }
    }

    private static bool SameMethod(VerifiedHookTarget left, VerifiedHookTarget right) =>
        left.Address == right.Address && left.MethodInfo == right.MethodInfo
        && left.DeclaringClass == right.DeclaringClass && left.Abi == right.Abi;

    internal void RunLocalPauseRetry(LocalRetryTarget target, IntPtr controller, Action invokeCommand,
        Func<IntPtr, bool> owns, Action<IntPtr> captureUnload, Action<IntPtr> verifyYield)
    {
        _main.VerifyAccess();
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(invokeCommand);
        ArgumentNullException.ThrowIfNull(owns);
        ArgumentNullException.ThrowIfNull(captureUnload);
        ArgumentNullException.ThrowIfNull(verifyYield);
        if (controller == IntPtr.Zero || _retryCaller is not null)
            throw new InvalidOperationException("Stock pause Retry requires one live LOCAL controller.");
        var step = new LocalRetryStep(target, controller, _main, owns, captureUnload, verifyYield);
        using var retained = BindInternal(target.Move, _ => false, (_, _, _, _) => { }, null, null, null);
        Entry entry;
        lock (Gate)
        {
            entry = Entries[target.Move.Address];
            if (!Entries.TryGetValue(target.Command.Address, out var command)
                || !SameMethod(command.Target, target.Command) || command.NativeInstallFailure is not null
                || !command.Sinks.Any(s => s.Active && s.LocalResultPolicy?.Operation == nameof(LocalRunCommand.ControllerRetry))
                || !SameMethod(entry.Target, target.Move) || entry.CoroutineBridge is not null
                || entry.RetryStep is not null || Interlocked.Read(ref command.VoidInFlight) != 0
                || Interlocked.Read(ref entry.VoidInFlight) != 0 || Original(entry) is not InstanceBooleanReturn0)
                throw new InvalidOperationException("Stock pause Retry requires its idle, exact controller and iterator gates.");
            Volatile.Write(ref entry.RetryStep, step);
        }
        _retryCaller = step;
        try
        {
            invokeCommand();
            if (step.Error is not null || !step.Admitted || !step.Entered || !step.Yielded)
                throw new InvalidOperationException("Stock pause Retry failed before the verified LOCAL handoff.", step.Error);
        }
        finally
        {
            _retryCaller = null;
            // A missing synchronous MoveNext cannot certify retirement. Keep
            // the owner filter for a late Unity start on this retained run.
            if (!step.Admitted || step.Entered) Volatile.Write(ref entry.RetryStep, null);
        }
    }
}
