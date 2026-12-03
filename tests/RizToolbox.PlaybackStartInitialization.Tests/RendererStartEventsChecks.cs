using System.Runtime.InteropServices;
using RizToolbox.Adapter;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

internal static partial class StartChecks
{
    private static void CheckMappedRendererTriggerCallers(IntPtr module)
    {
        var invoke = IntPtr.Add(module, 0x15642e0);
        Check(NativeFirstInstall.VerifyRendererTriggerCallers(module, invoke) == new NativeRendererTriggerCallers(
            IntPtr.Add(module, 0x3f7e2c), IntPtr.Add(module, 0x38a693)), "The fixed trigger call links did not resolve.");
        RejectChangedByte(IntPtr.Add(module, 0x38a677), () => NativeFirstInstall.VerifyRendererTriggerCallers(module, invoke),
            "A changed StartEvents delay branch passed fixed caller verification.");
        RejectChangedByte(IntPtr.Add(module, 0x3f7df6), () => NativeFirstInstall.VerifyRendererTriggerCallers(module, invoke),
            "A changed StartTrigger coroutine branch passed fixed caller verification.");
        Reject(() => NativeFirstInstall.VerifyRendererTriggerCallers(module, IntPtr.Add(invoke, 1)),
            "A different UnityEvent target borrowed the fixed trigger callers.");
        var flags = new[] { "Rizline.exe", NativeSeekRendererBorrowWindow.AppearProbeArgument,
            NativeSeekRendererBorrowWindow.ExecuteProbeArgument, NativeSeekRendererBorrowWindow.TriggerProbeArgument };
        Check(NativeSeekRendererBorrowWindow.IsTriggerProbeRequested(flags)
            && !NativeSeekRendererBorrowWindow.IsTriggerProbeRequested(flags[..^1])
            && !NativeSeekRendererBorrowWindow.IsTriggerProbeRequested(flags[..^1].Append(flags[^1].ToUpperInvariant()).ToArray()),
            "The renderer trigger reader attached without its exact opt-in.");
    }

    private static void CheckInlineRendererStartEvents(IntPtr module, string helper, FakeNative fake, ExactHookBroker broker,
        GameEventState state, Func<NativeSeekRendererBorrowWindow> window, VerifiedHookTarget invoke, (IntPtr Play, IntPtr Execute) callers,
        IntPtr pool, IntPtr child, ExactHookBroker.RendererPoolBorrowReference1 borrow, IntPtr borrowMethod,
        ExactHookBroker.InstanceVoid returnChild, IntPtr returnMethod, IntPtr invokeMethod,
        VerifiedHookTarget appearTarget, (IntPtr Note, IntPtr PlanClass, IntPtr[] Plans, IntPtr Parent, IntPtr OtherChild) appearance)
    {
        var (note, planClass, plans, parent, otherChild) = appearance;
        var outerEvent = fake.NewOwnedRendererTriggerEvent();
        var innerEvent = fake.NewOwnedRendererTriggerEvent();
        var unrelated = fake.NewOwnedRendererTriggerEvent();
        var appear = Export<ExactHookBroker.InstanceVoid>(module, "AppearExecuteOwned");
        var invokeOuter = Export<ExactHookBroker.InstanceVoid>(module, "PlayCompletion");
        var invokeInner = Export<ExactHookBroker.InstanceVoid>(module, "ExecuteCompletion");
        var invokeForeign = Export<ExactHookBroker.InstanceVoid>(module, "InvokeCompletion");
        var configureAppear = Export<ConfigureOwnedCompletionBody>(module, "ConfigureAppearBody");
        var configureInvoke = Export<ConfigureOwnedCompletionBody>(module, "ConfigureCompletionBody");
        var configureBorrow = Export<ConfigureOwnedBorrowResult>(module, "ConfigureBorrowResult");
        var nativeCallers = new NativeRendererTriggerCallers(callers.Play, callers.Execute);
        var roots = fake.ActiveRoots;

        foreach (var scenario in new[] { "inline", "late", "no-outer", "foreign-parent", "wrong-receiver", "reborrow", "retarget", "no-inline" })
        {
            state.Scene("Select");
            using var observer = window();
            var currentInner = innerEvent;
            var nestedPublished = false;
            Check(observer.AttachRequestedAppearObservation(broker, () => (appearTarget, planClass),
                new[] { "Rizline.exe", NativeSeekRendererBorrowWindow.AppearProbeArgument }), "The trigger fixture failed to attach Appear.");
            observer.AttachStartEventsObservation(nativeCallers, () => nativeCallers,
                root => root.Target != child ? null : new(
                    fake.GameplayApi.RetainExactObject(outerEvent, invoke.DeclaringClass),
                    fake.GameplayApi.RetainExactObject(currentInner, invoke.DeclaringClass),
                    fake.GameplayApi.RetainExactObject(unrelated, invoke.DeclaringClass)),
                (enter, exit, fault) =>
                {
                    var binding = broker.BindNativeVoidObservation(invoke, () => new NativeVoidContextBridge(helper, new Logger()), enter, exit, fault);
                    return (binding, broker.BindBoundaryProbe(invoke, (_, _, _) => { }, (_, _, _, _) => { }));
                });
            ExactHookBroker.InstanceVoid appearBody = (_, _) =>
            {
                configureBorrow(child);
                fake.SetOwnedRendererPlan(plans[0], borrow(pool, parent, borrowMethod), true);
            };
            ExactHookBroker.InstanceVoid invokeBody = (actual, _) =>
            {
                if (actual == outerEvent)
                {
                    if (scenario == "foreign-parent") invokeForeign(unrelated, invokeMethod);
                    else if (scenario == "wrong-receiver") invokeInner(unrelated, invokeMethod);
                    else if (scenario != "no-inline") invokeInner(innerEvent, invokeMethod);
                }
                if (actual == unrelated && scenario == "foreign-parent") invokeInner(innerEvent, invokeMethod);
                if (actual == innerEvent) nestedPublished |= observer.Read(child, pool)?.InlineStartEvents is not null;
            };
            configureAppear(appearBody);
            configureInvoke(invokeBody);
            try
            {
                Open();
                if (scenario == "no-outer") invokeInner(innerEvent, invokeMethod);
                else invokeOuter(outerEvent, invokeMethod);
                returnChild(child, returnMethod);
                if (scenario == "inline") invokeForeign(unrelated, invokeMethod);
                if (scenario == "late") invokeForeign(innerEvent, invokeMethod);
                if (scenario == "retarget") currentInner = unrelated;
                var result = observer.Read(child, pool);
                Check(!nestedPublished && result is { ReturnedBorrowOrdinal: 1, PlanBorrow.Ordinal: 1 }
                    && (result.InlineStartEvents?.PlanBorrow.Ordinal == 1) == (scenario is "inline" or "reborrow"),
                    "The exact inline original borrowed a delayed, intervening or foreign event, or lost its correct parent: " + scenario);
                if (scenario == "reborrow")
                {
                    Open();
                    invokeForeign(innerEvent, invokeMethod);
                    invokeOuter(outerEvent, invokeMethod);
                    returnChild(child, returnMethod);
                    Check(observer.Read(child, pool) is { ReturnedBorrowOrdinal: 2, PlanBorrow.Ordinal: 2, InlineStartEvents: null },
                        "A late callback or previous receipt was applied to the same child after a real reborrow.");
                    Open();
                    invokeOuter(outerEvent, invokeMethod);
                    returnChild(child, returnMethod);
                    Check(observer.Read(child, pool) is { ReturnedBorrowOrdinal: 3, InlineStartEvents.PlanBorrow.Ordinal: 3 },
                        "A valid new borrow did not recover after an earlier late callback.");
                }
            }
            finally
            {
                configureInvoke(null);
                configureAppear(null);
                configureBorrow(IntPtr.Zero);
                GC.KeepAlive(invokeBody);
                GC.KeepAlive(appearBody);
            }
            state.Scene("Select");
            Check(observer.Released && observer.Read(child, pool) is null && fake.ActiveRoots == roots,
                "Renderer trigger roots or inline credit leaked after run withdrawal.");

            void Open()
            {
                fake.SetOwnedRendererPlan(plans[0], IntPtr.Zero, false);
                fake.SetOwnedRendererPlan(plans[1], otherChild, true);
                appear(note, appearTarget.MethodInfo);
            }
        }
    }
}

internal sealed partial class FakeNative
{
    internal IntPtr NewOwnedRendererTriggerEvent()
    {
        var value = GameplayAllocate(0x40);
        _boxedTypes[value] = _ownedRendererEventType;
        Marshal.WriteIntPtr(value, ClassOf(_ownedRendererEventType));
        return value;
    }
}
