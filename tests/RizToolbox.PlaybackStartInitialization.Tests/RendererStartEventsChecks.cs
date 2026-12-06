using System.Runtime.InteropServices;
using RizToolbox.Adapter;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

internal static partial class StartChecks
{
    private static void CheckMappedRendererTriggerCallers(IntPtr module, NativeFirstInstallImageProfile image)
    {
        var invoke = IntPtr.Add(module, image.UnityRva);
        var updated = image.ImageSha256 == NativeFirstInstallImageProfile.Steam27110683;
        var offsetDispatch = updated ? 0x3f7f26 : 0x3f7df6;
        Check(NativeFirstInstall.VerifyRendererTriggerCallers(module, invoke, image) == new NativeRendererTriggerCallers(
            IntPtr.Add(module, updated ? 0x3f7f5c : 0x3f7e2c), IntPtr.Add(module, 0x38a693), IntPtr.Add(module, offsetDispatch + 5)),
            "The fixed trigger and offset dispatch call links did not resolve.");
        RejectChangedByte(IntPtr.Add(module, 0x38a677), () => NativeFirstInstall.VerifyRendererTriggerCallers(module, invoke, image),
            "A changed StartEvents delay branch passed fixed caller verification.");
        RejectChangedByte(IntPtr.Add(module, offsetDispatch), () => NativeFirstInstall.VerifyRendererTriggerCallers(module, invoke, image),
            "A changed StartTrigger coroutine branch passed fixed caller verification.");
        Reject(() => NativeFirstInstall.VerifyRendererTriggerCallers(module, IntPtr.Add(invoke, 1), image),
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
        var directStart = Export<ExactHookBroker.RendererPoolBorrowReference1>(module, "ObserveStartCoroutine");
        var dispatchOffset = Export<ExactHookBroker.RendererPoolBorrowReference1>(module, "DispatchChildOffset");
        var lastOffsetCaller = Export<Create>(module, "LastOffsetCaller");
        var coroutineTarget = new VerifiedHookTarget("owned.renderer-offset-start", NativeLibrary.GetExport(module, "ObserveStartCoroutine"),
            new IntPtr(0x772f0), appearTarget.DeclaringClass, ExactHookAbi.CoroutineStartReference1, invoke.DeclaringClass);
        Check(dispatchOffset(child, unrelated, coroutineTarget.MethodInfo) == unrelated, "The owned StartCoroutine original did not return its enumerator.");
        var nativeCallers = new NativeRendererTriggerCallers(callers.Play, callers.Execute, lastOffsetCaller());
        using var coroutine = broker.BindNativeCoroutineObservation<IDisposable>(coroutineTarget, NativeCoroutineKind.Start,
            () => new NativeCoroutineContextBridge(helper, NativeCoroutineKind.Start, new Logger()),
            _ => null, (_, _, _) => { }, (_, _) => { });
        var roots = fake.ActiveRoots;

        foreach (var scenario in new[] { "inline", "late", "no-outer", "foreign-parent", "wrong-receiver", "reborrow", "retarget",
            "no-inline", "offset-before-borrow", "offset-after-borrow", "unrelated-offset", "foreign-offset-caller", "late-offset",
            "worker-offset", "late-attach", "source-withdrawn", "without-coverage" })
        {
            state.Scene("Select");
            using var observer = window();
            var currentInner = innerEvent;
            var nestedPublished = false;
            var coroutineCurrent = true;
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
            if (scenario is not ("late-attach" or "without-coverage")) observer.AttachChildOffsetObservation(coroutine, VerifyCoroutine);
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
                if (scenario == "offset-before-borrow") Offset(child);
                Open();
                if (scenario == "late-attach")
                    Reject(() => observer.AttachChildOffsetObservation(coroutine, VerifyCoroutine), "A hot observer claimed the already borrowed child.");
                if (scenario == "offset-after-borrow") Offset(child);
                if (scenario == "unrelated-offset") Offset(otherChild);
                if (scenario == "foreign-offset-caller") directStart(child, unrelated, coroutineTarget.MethodInfo);
                if (scenario == "worker-offset") Task.Run(() => Offset(child)).GetAwaiter().GetResult();
                if (scenario == "no-outer") invokeInner(innerEvent, invokeMethod);
                else invokeOuter(outerEvent, invokeMethod);
                returnChild(child, returnMethod);
                if (scenario == "inline") invokeForeign(unrelated, invokeMethod);
                if (scenario == "late") invokeForeign(innerEvent, invokeMethod);
                if (scenario == "late-offset") Offset(child);
                if (scenario == "retarget") currentInner = unrelated;
                if (scenario == "source-withdrawn") coroutineCurrent = false;
                var result = observer.Read(child, pool);
                var inline = scenario is not ("late" or "no-outer" or "foreign-parent" or "wrong-receiver" or "retarget" or "no-inline");
                var covered = scenario is "inline" or "reborrow" or "unrelated-offset" or "foreign-offset-caller";
                Check(!nestedPublished && result is { ReturnedBorrowOrdinal: 1, PlanBorrow.Ordinal: 1 }
                    && (result.InlineStartEvents?.PlanBorrow.Ordinal == 1) == inline
                    && (result.InlineStartEvents?.ChildOffsetCoverage is { PlanBorrow.Ordinal: 1 } coverage
                        && coverage.Child == child.ToInt64() && coverage.RunEpoch == observer.Run.Epoch) == covered,
                    "The exact inline original borrowed a delayed, intervening or foreign event, or lost its correct parent: " + scenario);
                if (scenario is "unrelated-offset" or "foreign-offset-caller")
                    Check(result!.InlineStartEvents!.ChildOffsetCoverage is { } calls && calls.StartCallsAtRead == calls.StartCallsAtAttachment + 1,
                        "A foreign native coroutine start did not remain in the covered physical channel count.");
                if (scenario == "source-withdrawn")
                {
                    coroutineCurrent = true;
                    Check(observer.Read(child, pool) is { InlineStartEvents.ChildOffsetCoverage: null },
                        "A previously withdrawn coroutine channel regained offset coverage.");
                }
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
                    Check(observer.Read(child, pool) is
                        { ReturnedBorrowOrdinal: 3, InlineStartEvents: { PlanBorrow.Ordinal: 3, ChildOffsetCoverage: null } },
                        "A valid new borrow failed to recover its inline receipt or reused first-borrow offset coverage.");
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
            void Offset(IntPtr receiver) => dispatchOffset(receiver, unrelated, coroutineTarget.MethodInfo);
            void VerifyCoroutine()
            {
                if (!coroutineCurrent) throw new UnsupportedSignatureException("The fixture coroutine source changed.");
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
