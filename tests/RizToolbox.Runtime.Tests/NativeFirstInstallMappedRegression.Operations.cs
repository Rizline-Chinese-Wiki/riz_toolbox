using System.Diagnostics;
using System.Runtime.InteropServices;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

internal static partial class NativeFirstInstallMappedRegression
{
    private static readonly int[] RizOperationRvas = {
        0x15640a0,0x15630e0,0x1563c50,0x1563b80,0x15631a0,0x1563b40,
        0x154ded0,0x154df90,0x154e280,0x154e110,0x154e050,0x1550ee0,0x154e890,0x154e930,
        0x153d900,0x153d7f0,0x153d6c0,0x153d750,0x153d700,0x153d7a0,
        0x3956f0,0x396be0,0x396e40,0x398d60,0x396cf0,0xbc0ff0 };
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint FirstInfoV7Native(ref NativeFirstInstallInformationV7 info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint OperationInfoNative(uint kind, uint slot, ref NativeOperationBootstrapInformation info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint SourcePublicationNative(ref NativeTweenSourcePublication publication);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint JointPublicationNative(
        ref NativeFirstInstallInformationV7 info, ref NativeTweenSourcePublication sources);

    private sealed record PublicationReadEvidence(int Pairs, double SeparateMilliseconds, double JointMilliseconds);

    // Alternate order on the very same mapped image. All samples must return
    // identical packets. The observed wall times are descriptive, never a gate.
    private static PublicationReadEvidence CheckPublicationReads(IntPtr helper, FirstInfoV7Native read,
        NativeFirstInstallInformationV7 expected, Action<bool, string> check)
    {
        var sources = Export<SourcePublicationNative>(helper, "RizFirstInstall_GetTweenSourceInfoV1");
        var both = Export<JointPublicationNative>(helper, "RizFirstInstall_ReadPublicationV7");
        var rows = new NativeTweenSourcePublication { Version = 1, Size = 2032 };
        check(sources(ref rows) == 0, "Missing source reference for joint audit.");
        const int pairs = 12;
        long separate = 0, joint = 0;
        for (var i = 0; i < pairs; ++i)
        {
            for (var j = 0; j < 2; ++j)
            {
                var combined = ((i + j) & 1) == 0;
                var info = new NativeFirstInstallInformationV7 { Listener = new() { Common = new() { Version = 7, Size = 2528 } } };
                var actual = new NativeTweenSourcePublication { Version = 1, Size = 2032 };
                var start = Stopwatch.GetTimestamp();
                var ok = combined ? both(ref info, ref actual) == 0 : read(ref info) == 0 && sources(ref actual) == 0;
                var elapsed = Stopwatch.GetTimestamp() - start;
                if (combined) joint += elapsed;
                else separate += elapsed;
                check(ok && expected.Equals(info) && rows.Equals(actual), "Joint and standalone publication reads disagree.");
            }
        }
        return new(pairs, separate * 1000d / Stopwatch.Frequency, joint * 1000d / Stopwatch.Frequency);
    }

    private static void CheckLiveSourceOrigins(NativeFirstInstall producer, IntPtr helper, Action<bool, string> check)
    {
        var ready = producer.RequireTweenSourceReady();
        var packet = new NativeTweenSourcePublication { Version = 1, Size = 2032 };
        var read = Export<SourcePublicationNative>(helper, "RizFirstInstall_GetTweenSourceInfoV1");
        check(read(ref packet) == 0 && packet.SiteCount == 22 && packet.Epoch == producer.RetainedTweenSourceEpoch,
            "Mapped source publication was not available.");
        for (uint site = 0; site < packet.SiteCount; ++site)
        {
            var row = packet.Row(site);
            var origin = new NativeTweenSourceReferenceOrigin {
                Site = (NativeTweenSourceSite)site, SourceEpoch = packet.Epoch,
                SourcePc = row.SourcePc, RelayReturnPc = row.PreReturnPc
            };
            ready.VerifyReferenceOrigin(origin);
            var wrong = origin;
            wrong.SourcePc = IntPtr.Add(wrong.SourcePc, 1);
            check(Rejected<UnsupportedSignatureException>(() => ready.VerifyReferenceOrigin(wrong)), "Foreign source PC accepted.");
            wrong = origin;
            wrong.RelayReturnPc = IntPtr.Add(wrong.RelayReturnPc, 1);
            check(Rejected<UnsupportedSignatureException>(() => ready.VerifyReferenceOrigin(wrong)), "Foreign relay return accepted.");
            wrong = origin;
            ++wrong.SourceEpoch;
            check(Rejected<UnsupportedSignatureException>(() => ready.VerifyReferenceOrigin(wrong)), "Foreign source epoch accepted.");
        }
        producer.VerifyReady();
    }

    private sealed record OperationAdoptionEvidence(bool ProductionV7Verified, int DeclaredChannels, int ReadOnlyChannels,
        int AttachedChannels, int SharedPeerSinks, int LogicalDetachChecks, int RejectedWrongTargets, int RejectedWrongKinds,
        int RejectedConflictingMetadata, bool UnchangedInstructions, bool ZeroEngineInstallCalls, bool MetadataControlled,
        bool ActualGameCallbacksVerified, bool SingleEventPublicationVerified, bool SingleEventMemoryVerified,
        bool SingleEventReadonlyAdoption, double HoldStopAttachMilliseconds, PublicationReadEvidence PublicationReads);

    private static void VerifyOperationAdoptionUnavailable(IntPtr module, NativeFirstInstallImageProfile profile, Action<bool, string> check)
    {
        var row = CoroutineStopProfile.Get(CoroutineStopOperation.All);
        var target = new VerifiedHookTarget("mapped.hold.stop.unavailable", IntPtr.Add(module, profile.CoroutineStopRva(row)),
            new(0x340000), new(0x450000), ExactHookBroker.OperationAbi(row.Kind));
        var engine = new NeverInstallEngine();
        var broker = new ExactHookBroker(engine, new MainDispatcher(), new Logger());
        for (var attempt = 0; attempt < 2; ++attempt)
            check(Rejected<UnsupportedSignatureException>(() => broker.BindNativeOperationObservation<ObservationContext>(target, row.Kind,
                _ => throw new InvalidOperationException("Unavailable Stop must not capture."), (_, _, _) => { }, (_, _) => { })),
                "An unavailable producer granted a Hold Stop observer.");
        check(engine.InstallCalls == 0 && engine.PrepareCalls == 0 && engine.CommitCalls == 0,
            "An unavailable producer caused a late Hold Stop install.");
    }

    private static bool ListenerViewAgrees(NativeFirstInstallInformationV2 prefix, NativeFirstInstallInformationV2 v2)
    {
        if (prefix.Common.Version != 7 || prefix.Common.Size != 2528 || prefix.Common.WritesStarted != 64) return false;
        return prefix.Equals(v2);
    }
    private static OperationAdoptionEvidence ValidateOperationPublication(NativeFirstInstall producer, IntPtr helper, IntPtr module,
        string mode, Logger logger, Counters counters, NeverInstallEngine engine, Action<bool,string> check)
    {
        var read = Export<FirstInfoV7Native>(helper, "RizFirstInstall_GetInfoV7");
        var readLane = Export<OperationInfoNative>(helper, "RizOperationBootstrap_GetInfo");
        var publication = new NativeFirstInstallInformationV7 { Listener = new() { Common = new() { Version = 7, Size = 2528 } } };
        check(read(ref publication) == 0 && NativeOperationPublication.HasShape(publication, producer.ImageProfile)
            && producer.HasCompleteOperationPublication && publication.Equals(producer.OperationPublication),
            "The actual V7 publication differs from the private production owner or its late Tween admission.");
        CheckLiveSourceOrigins(producer, helper, check);
        var publicationReads = CheckPublicationReads(helper, read, publication, check);
        var before = CodeSnapshot(module, producer.ImageProfile); var attached = 0; var shared = 0; var detached = 0;
        var wrongTarget = 0; var wrongKind = 0; var metadata = 0;
        double holdStopAttachMilliseconds = 0;
        var main = new MainDispatcher(); var broker = new ExactHookBroker(engine, main, logger); var peer = new ExactHookBroker(engine, main, logger);
        Owners.Add(main); Owners.Add(broker); Owners.Add(peer);
        NativeOperationBootstrapInformation Info(NativeOperationPublicationRow row)
        {
            var value = new NativeOperationBootstrapInformation { Version = 1, Size = 96 };
            check(readLane(row.Kind, row.Slot, ref value) == 0, "Actual configured operation information is missing.");
            return value;
        }
        for (uint i = 0; i < NativeOperationPublication.Count; ++i)
        {
            var row = NativeOperationPublication.Row(publication, i); var identity = row.Identity;
            var expectedRva = checked((int)producer.ImageProfile.OperationRva(i, (uint)RizOperationRvas[i]));
            check(row.Id == i && row.Rva == expectedRva && row.Target == IntPtr.Add(module, expectedRva), "V7 declaration order or pinned target differs.");
            check(NativeBootstrappedOperationBridge.MatchesInformation(Info(row), identity, false), "An initially unattached permanent operation identity changed.");
            if (mode != "happy") continue;
            // These metadata values deliberately are opaque controlled carriers.
            // Only real production resolvers can authorize actual IL2CPP metadata.
            var target = new VerifiedHookTarget("mapped.operation." + i, row.Target, new(0x340000 + i * 0x100),
                new(0x450000 + i * 0x100), ExactHookBroker.OperationAbi(identity.Kind));
            ExactHookBroker.Binding Bind(ExactHookBroker owner, VerifiedHookTarget requested, NativeOperationKind kind)
                => owner.BindNativeOperationObservation<ObservationContext>(requested, kind,
                    _ => { ++counters.Captures; return new(counters); }, (_, _, _) => ++counters.Afters, (_, _) => ++counters.Faults);
            check(Rejected<UnsupportedSignatureException>(() => Bind(broker, target with { Address = target.Address + 16 }, identity.Kind)), "A nonallowlisted address consumed a production operation slot."); ++wrongTarget;
            var otherKind = identity.Kind == NativeOperationKind.Void0 ? NativeOperationKind.Reference1 : NativeOperationKind.Void0;
            check(Rejected<UnsupportedSignatureException>(() => Bind(broker, target with { Abi = ExactHookBroker.OperationAbi(otherKind) }, otherKind)), "A mismatched operation ABI consumed the permanent native slot."); ++wrongKind;
            if (i == 14)
            {
                check(Rejected<ArgumentNullException>(() => Bind(broker, null!, identity.Kind)),
                    "A missing target reached native adoption.");
                check(Task.Run(() => Rejected<InvalidOperationException>(() => Bind(broker, target, identity.Kind)))
                    .GetAwaiter().GetResult(), "A worker claimed a main-thread Hold Stop observer.");
            }
            check(NativeBootstrappedOperationBridge.MatchesInformation(Info(row), identity, false), "A rejected declaration attached a native operation observer.");
            var started = Stopwatch.GetTimestamp();
            var first = Bind(broker, target, identity.Kind); Owners.Add(first); ++attached;
            if (i is >= 14 and <= 19)
                holdStopAttachMilliseconds += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            check(first.ReadActivity() is { Known: true, InFlight: 0 }
                && NativeBootstrappedOperationBridge.MatchesInformation(Info(row), identity, true), "Production operation adoption failed to attach its idle real channel.");
            var second = Bind(peer, target with { Id = "mapped.operation.peer." + i }, identity.Kind); Owners.Add(second); ++shared;
            check(Rejected<UnsupportedSignatureException>(() => Bind(peer, target with { MethodInfo = target.MethodInfo + 8 }, identity.Kind)), "A metadata alias shared an adopted operation channel."); ++metadata;
            first.Dispose();
            check(second.ReadActivity() is { Known: true, InFlight: 0 }
                && NativeBootstrappedOperationBridge.MatchesInformation(Info(row), identity, true), "Logical detach changed a permanent operation transport or peer."); ++detached;
            second.Dispose();
            var after = Info(row);
            check(after.Entered == 0 && after.Exited == 0 && after.InFlight == 0 && after.EnterFaults == 0 && after.ExitFaults == 0,
                "A read-only mapped adoption unexpectedly called game code or a native original.");
        }
        if (mode == "happy")
            CheckOperationSets(broker, peer, publication, check);
        check(before.SequenceEqual(CodeSnapshot(module, producer.ImageProfile)), "Operation CLR adoption modified published instructions.");
        check(engine.InstallCalls == 0 && engine.PrepareCalls == 0 && engine.CommitCalls == 0, "Production operation adoption attempted a second instruction installation.");
        producer.VerifyReady();
        return new(true, 26, 26, attached, shared, detached, wrongTarget, wrongKind, metadata, true, true, true, false, true, true, true,
            holdStopAttachMilliseconds, publicationReads);
    }

    // Reuse the real mapped native publication. No IL2CPP call or game input
    // is made. As above the declaration metadata is a controlled carrier.
    private static void CheckOperationSets(ExactHookBroker broker, ExactHookBroker peer,
        NativeFirstInstallInformationV7 publication, Action<bool, string> check)
    {
        var interrupted = new ExactHookBroker.OperationDelivery();
        check(!interrupted.CanDeliver() && Rejected<UnsupportedSignatureException>(interrupted.Publish)
            && !interrupted.CanDeliver(), "A callback racing partial attachment reached the LOCAL owner.");
        var published = new ExactHookBroker.OperationDelivery();
        published.Publish();
        check(published.CanDeliver() && published.CanDeliver()
            && Rejected<UnsupportedSignatureException>(published.Publish),
            "Operation delivery was not a single publication shared by all lanes.");
        foreach (var (set, offset, count) in new[] {
            (NativeOperationSet.UnityEvent, 0, 14), (NativeOperationSet.CoroutineStop, 14, 6),
            (NativeOperationSet.Tween, 20, 5) })
        {
            var targets = new VerifiedHookTarget[count];
            for (var lane = 0; lane < count; ++lane)
            {
                var i = checked((uint)(offset + lane));
                var row = NativeOperationPublication.Row(publication, i);
                targets[lane] = new("mapped.set." + i, row.Target, new(0x340000 + i * 0x100),
                    new(0x450000 + i * 0x100), ExactHookBroker.OperationAbi(row.Identity.Kind));
            }
            var unexpected = 0;
            ExactHookBroker.Binding[] Open(ExactHookBroker owner, VerifiedHookTarget[] requested)
                => owner.BindOperationSet<ObservationContext>(set, requested,
                    (_, _) => { ++unexpected; return null; }, (_, _, _) => ++unexpected, (_, _, _) => ++unexpected);

            check(Rejected<UnsupportedSignatureException>(() => Open(broker, targets[..^1])),
                "An incomplete LOCAL operation set was accepted.");
            check(Task.Run(() => Rejected<InvalidOperationException>(() => Open(broker, targets))).GetAwaiter().GetResult(),
                "An operation set was attachable from a worker.");
            var first = Open(broker, targets);
            var wrong = targets.ToArray();
            wrong[^1] = wrong[0];
            check(Rejected<UnsupportedSignatureException>(() => Open(peer, wrong)),
                "A duplicate final lane was published as an operation set.");
            wrong[^1] = targets[^1] with { MethodInfo = targets[^1].MethodInfo + 8 };
            check(Rejected<UnsupportedSignatureException>(() => Open(peer, wrong)),
                "An operation set shared the last lane with different method metadata.");
            var second = Open(peer, targets);
            check(first.Length == count && second.Length == count
                && first.Concat(second).All(binding => !binding.IsDisposed && binding.ReadActivity() is { Known: true, InFlight: 0 }),
                "A peer operation set did not acquire every verified channel.");
            foreach (var binding in first) binding.Dispose();
            check(first.All(binding => binding.IsDisposed)
                && second.All(binding => !binding.IsDisposed && binding.ReadActivity() is { Known: true, InFlight: 0 }),
                "Unsubscribing one LOCAL operation set withdrew a peer or a permanent bridge.");
            foreach (var binding in second) binding.Dispose();
            check(unexpected == 0 && second.All(binding => binding.IsDisposed),
                "Mapping a subscription set raised an operation callback or leaked a subscription.");
        }
    }
}
