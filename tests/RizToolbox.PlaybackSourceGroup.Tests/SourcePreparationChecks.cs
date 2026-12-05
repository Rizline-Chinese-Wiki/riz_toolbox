using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using RizToolbox.Adapter;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

internal static partial class SourceGroupChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int BindLower(IntPtr address);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr ReadReservedEntry(uint kind, uint slot);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ConfigureReservedEntry(
        IntPtr hub, uint kind, uint slot, uint role, IntPtr target, IntPtr original);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ReadSourceOwner(IntPtr owner, ref NativePlaybackSourceInformation info);

    private static FieldInfo PreparationField(Type owner, string name)
        => owner.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private sealed record SourcePreparationAudit(string Role, long GroupAudits, long FullImageAudits);

    private static int RunSourcePreparation(string[] args)
    {
        var mode = args[0];
        Check(args.Length == 6 && OperatingSystem.IsWindows() && IntPtr.Size == 8
            && GetModuleHandle("GameAssembly.dll") == IntPtr.Zero && GetModuleHandle("UnityPlayer.dll") == IntPtr.Zero,
            "Expected Windows x64 mode, owned wrapper and lower images, GetTime helper, source helper and Dobby.");
        Check(HashFile(args[1]) == OwnedPlaybackFixtureProfile.WrapperSha256 && HashFile(args[2]) == OwnedPlaybackFixtureProfile.LowerSha256,
            "The test must load the fixed two-image owned profile.");
        var wrapper = NativeLibrary.Load(Path.GetFullPath(args[1]));
        var lower = NativeLibrary.Load(Path.GetFullPath(args[2]));
        Check(Export<BindLower>(wrapper, "StockFixtureBindLowerPitch")(NativeLibrary.GetExport(lower, "StockLowerSetPitch")) == 1
            && Export<BindLower>(wrapper, "StockFixtureBindLowerTime")(NativeLibrary.GetExport(lower, "StockLowerSetTime")) == 1,
            "The owned wrapper did not bind both fixed lower functions.");
        var targets = PlaybackSourceGroupTargets.ResolveOwnedLowerTimeFixture(wrapper, lower);
        var broker = new ExactHookBroker(Path.GetFullPath(args[5]), new Main(), new Logger());
        using var pending = broker.BeginPlaybackSourceGroupPreparation(targets,
            Path.GetFullPath(args[3]), HashFile(args[3]), Path.GetFullPath(args[4]), HashFile(args[4]),
            () => throw new InvalidOperationException("Dormant preparation cannot read Clock."), _ => { }, _ => { });
        var group = (ExactHookBroker.PlaybackSourceInstallGroup)PreparationField(pending.GetType(), "_group").GetValue(pending)!;
        var generation = PreparationField(group.GetType(), "_installationGeneration");
        long ReadGeneration() => (long)generation.GetValue(group)!;
        var activeAudit = PreparationField(group.GetType(), "_installationAudit");
        long ReadActiveAudit() => (long)activeAudit.GetValue(group)!;
        var activeAudits = PreparationField(group.GetType(), "_fullOperationAudits");
        long ReadActiveAudits() => (long)activeAudits.GetValue(group)!;
        object? ReadInitializationMember(string field) => PreparationField(group.GetType(), field).GetValue(group);
        Check(ReadInitializationMember("_referenceMembers") is null && ReadInitializationMember("_getTime") is null
            && ReadInitializationMember("_hub") is null && broker.ReadActualPlaybackDobbyCallCounts() == (0, 0),
            "Address reservation did work assigned to the later member preflight frames.");
        pending.PrepareNext();
        Check(ReadInitializationMember("_referenceMembers") is not null && ReadInitializationMember("_getTime") is null,
            "Reference preflight must finish on its own frame.");
        pending.PrepareNext();
        Check(ReadInitializationMember("_getTime") is not null && ReadInitializationMember("_hub") is null,
            "GetTime preflight must finish before loading the source hub.");
        pending.PrepareNext();
        Check(ReadInitializationMember("_hub") is not null && broker.ReadActualPlaybackDobbyCallCounts() == (0, 0),
            "Hub preflight must register the dormant native owner before any Dobby work.");
        Reject(() => group.SourceOwner(NativePlaybackSourceRole.Pause), "Hub preflight created source members early.");
        if (mode == "prepare-source-cancel-members")
        {
            var pause = targets.SourceTarget(NativePlaybackSourceRole.Pause);
            var before = Bytes(pause.Address, targets.SourceBodyLength(NativePlaybackSourceRole.Pause));
            pending.Dispose();
            Check(!pending.IsOpen && !pending.IsPrepared && !group.IsActive &&
                broker.ReadActualPlaybackDobbyCallCounts() == (0, 0), "Cancelling member preflight prepared or activated a hook.");
            Reject(pending.PrepareNext, "Cancelled member preflight could still advance.");
            Reject(() => pending.CommitNext(), "Cancelled member preflight allowed a commit.");
            Check(before.SequenceEqual(Bytes(pause.Address, before.Length)), "Cancelling member preflight changed the original Pause body.");
            Console.WriteLine(JsonSerializer.Serialize(new { kind = "owned-playback-source-preparation", mode, passed = true, checks = _checks }));
            return 0;
        }
        pending.PrepareNext();
        var owners = targets.Roles.Select(group.SourceOwner).Where(owner => !owner.IsNativePitchPairMember).ToArray();
        Check(owners.Length == 19 && owners[0].Role == NativePlaybackSourceRole.SetPitch && targets.SourceRoleCount == 22,
            "The test needs all nineteen ordinary roles and the native family.");
        Check(ReadInitializationMember("_nativePitchPair") is null && ReadInitializationMember("_image") is null
            && ReadInitializationMember("_lowerImage") is null, "Source preflight must leave native family and image capture work for later frames.");
        pending.PrepareNext(); // Native family preflight
        Check(ReadInitializationMember("_nativePitchPair") is not null && ReadInitializationMember("_image") is null,
            "Native family preflight must finish before the GameAssembly image capture.");
        pending.PrepareNext(); // GameAssembly image capture
        Check(ReadInitializationMember("_image") is not null && ReadInitializationMember("_lowerImage") is null,
            "GameAssembly image capture must leave the lower image for its own frame.");
        pending.PrepareNext(); // Lower image capture
        Check(ReadInitializationMember("_lowerImage") is not null && broker.ReadActualPlaybackDobbyCallCounts() == (0, 0)
            && ReadActiveAudit() == 0 && !pending.IsPrepared && !group.IsActive,
            "The staged initialization must capture both images before any physical Dobby preparation.");
        pending.PrepareNext(); // GetTime
        pending.PrepareNext(); // The actual three-member native family
        Check(broker.ReadActualPlaybackDobbyCallCounts() == (4, 0), "GetTime and the native family must remain prepared and dormant.");

        if (mode == "prepare-source-audits")
        {
            var measurements = new List<SourcePreparationAudit>();
            foreach (var owner in owners)
            {
                var calls = broker.ReadActualPlaybackDobbyCallCounts();
                var before = ReadGeneration();
                var images = NativePlaybackExecutableSeal.ReadThreadFullImageAudits();
                pending.PrepareNext();
                measurements.Add(new(owner.Role.ToString(), ReadGeneration() - before,
                    NativePlaybackExecutableSeal.ReadThreadFullImageAudits() - images));
                Check(broker.ReadActualPlaybackDobbyCallCounts() == (calls.Prepared + 1, 0)
                    && owner.ConfiguredChannel.IsConfigured && !owner.IsCommitted && ReadActiveAudit() == 0,
                    "Each frame must prepare and configure its exact source once, outside a completed audit.");
            }
            pending.PrepareNext(); // Configure the shared native relationships
            Check(pending.IsPrepared && broker.ReadActualPlaybackDobbyCallCounts() == (23, 0),
                "All twenty-three physical entries must remain dormant at the end of preparation.");
            Check(measurements.All(value => value.GroupAudits == 3), "Every source needs fresh frame, post-reserve and post-Prepare group audits.");
            Check(measurements.All(value => value.FullImageAudits <= 55),
                $"The source evidence must reuse each pure image audit. Maximum observed per role: {measurements.Max(value => value.FullImageAudits)}.");
            var nativeRoles = new[] { NativePlaybackSourceRole.LowerSetPitch, NativePlaybackSourceRole.EngineSetPitch,
                NativePlaybackSourceRole.LowerSetTime };
            var nativeCommits = new List<SourcePreparationAudit>();
            long armImageAudits = 0;
            long armActiveAudits = 0;
            PlaybackSourceGroupLease? lease;
            do
            {
                var committedBefore = broker.ReadActualPlaybackDobbyCallCounts().Committed;
                var before = ReadGeneration();
                var activeBefore = ReadActiveAudits();
                var images = NativePlaybackExecutableSeal.ReadThreadFullImageAudits();
                lease = pending.CommitNext();
                if (lease is not null)
                {
                    armImageAudits = NativePlaybackExecutableSeal.ReadThreadFullImageAudits() - images;
                    armActiveAudits = ReadActiveAudits() - activeBefore;
                }
                var committedNow = broker.ReadActualPlaybackDobbyCallCounts().Committed;
                if (lease is null)
                    Check(committedNow == committedBefore + 1 && !group.IsActive
                        && !group.SourceOwner(NativePlaybackSourceRole.SetPitch).IsCommitted
                        && !group.SourceOwner(NativePlaybackSourceRole.SetTime).IsCommitted,
                        "An intermediate commit must publish exactly one dormant member with both public wrappers pristine.");
                var nativeIndex = nativeCommits.Count;
                if (nativeIndex < nativeRoles.Length && group.SourceOwner(nativeRoles[nativeIndex]).IsCommitted)
                {
                    Check(lease is null && nativeRoles.Skip(nativeIndex + 1).All(role => !group.SourceOwner(role).IsCommitted),
                        "Native family members must commit in their original order on separate dormant steps.");
                    nativeCommits.Add(new(nativeRoles[nativeIndex].ToString(), ReadGeneration() - before,
                        NativePlaybackExecutableSeal.ReadThreadFullImageAudits() - images));
                }
            } while (lease is null);
            Check(armActiveAudits == 3, $"The final arm must audit before initializer configuration, before Stop configuration and before lease publication: {armActiveAudits}.");
            Check(armImageAudits <= 366, $"The final arm step repeated a full image audit batch: {armImageAudits}.");
            Check(nativeCommits.Count == nativeRoles.Length, "Every native-family commit must finish before the final wrapper/arm frame.");
            using (lease)
            {
                Check(lease.IsActive && lease.GetTimeLease.IsActive && !lease.ProductionAdmission
                    && broker.ReadActualPlaybackDobbyCallCounts() == (23, 23), "The actual complete group must still commit and arm once.");
                lease.VerifyCurrent();
                CheckPendingProfileRetirement(lease);
            }
            Console.WriteLine(JsonSerializer.Serialize(new { kind = "owned-playback-source-preparation", mode, passed = true, checks = _checks,
                sourceSteps = measurements.Count, fullImageAudits = measurements.Sum(value => value.FullImageAudits), measurements,
                nativeCommits, armImageAudits, armActiveAudits, actualDobbyPrepareCount = 23, actualDobbyCommitCount = 23, gameCodeExecuted = false, productionAdmission = false }));
            return 0;
        }

        if (mode == "prepare-source-arm-wrong-call")
        {
            while (!pending.IsPrepared) pending.PrepareNext();
            while (broker.ReadActualPlaybackDobbyCallCounts().Committed < 21)
                if (pending.CommitNext() is not null) throw new InvalidOperationException("The fixture published the group before the final arm.");
            Check(broker.ReadActualPlaybackDobbyCallCounts() == (23, 21) && !group.IsActive,
                "The wrong-CALL fixture must start at the final wrapper and arm step.");
            var returnRva = OwnedPlaybackFixtureProfile.CallerReturnRva(NativePlaybackSourceRole.ProgressStartMoveNext, NativePlaybackSourceRole.SetClip);
            var operand = IntPtr.Add(wrapper, returnRva - 4);
            var saved = Marshal.ReadByte(operand);
            var hub = (NativePlaybackStockSourceHub)ReadInitializationMember("_hub")!;
            var field = PreparationField(hub.GetType(), "_readOwner");
            var original = field.GetValue(hub);
            var readOwner = Export<ReadSourceOwner>(hub.NativeLibraryHandle, "RtPlaybackSourceReadOwner");
            int ownerReads = 0;
            bool changed = false;
            var before = ReadActiveAudits();
            var finalHealthRead = targets.SourceRoleCount + 1;
            int ChangeAfterMemberEvidence(IntPtr owner, ref NativePlaybackSourceInformation info)
            {
                int result = readOwner(owner, ref info);
                // Executable composition does not read the native owner. The
                // member batch reads each once before the final hub health.
                if (result == 1 && group.IsActive && ReadActiveAudits() == before + 1
                    && ++ownerReads == finalHealthRead)
                {
                    Write(operand, (byte)(saved ^ 1));
                    changed = true;
                }
                return result;
            }
            ReadSourceOwner readWithFault = ChangeAfterMemberEvidence;
            field.SetValue(hub, Delegate.CreateDelegate(field.FieldType, readWithFault.Target, readWithFault.Method));
            string? error = null;
            try { _ = pending.CommitNext(); }
            catch (UnsupportedSignatureException failure) { error = failure.Message; }
            finally
            {
                field.SetValue(hub, original);
                if (changed) Write(operand, saved);
            }
            Check(changed && ownerReads == finalHealthRead && error == "UnsupportedSignature: The pinned stock caller is not the exact direct leaf CALL.",
                "The final initializer lookup must independently reject a changed real CALL after its group audit. Actual failure: " + error);
            Check(!group.IsActive && !pending.IsOpen && ReadInitializationMember("_getTimeLease") is null
                && ReadActiveAudits() == before + 1 && broker.ReadActualPlaybackDobbyCallCounts() == (23, 23),
                "A changed CALL published a lease, repeated the arm audit, or reopened the original commits.");
            Reject(() => pending.CommitNext(), "Restoring the CALL revived the refused preparation.");
            Console.WriteLine(JsonSerializer.Serialize(new { kind = "owned-playback-source-preparation", mode, passed = true, checks = _checks,
                activeAudits = ReadActiveAudits() - before, ownerReads, gameCodeExecuted = false, productionAdmission = false }));
            return 0;
        }

        Check(mode is "prepare-source-after-reserve" or "prepare-source-after-prepare"
            or "prepare-source-after-configure" or "prepare-source-next-frame", "Unknown source preparation audit mode.");
        var source = owners[0];
        var name = Marshal.PtrToStructure<HookTargetValidation.MethodInfo2022>(targets.PitchInstance.MethodInfo).Name;
        var originalByte = Marshal.ReadByte(name);
        var originalBody = Bytes(source.TargetAddress, source.OriginalBodyLength);
        var fault = new SourcePreparationMutation(mode, broker, source, name, originalByte, ReadActiveAudit);
        if (mode == "prepare-source-next-frame") pending.PrepareNext();
        var beforeFault = ReadGeneration();
        var interval = mode == "prepare-source-after-prepare" ? beforeFault + 3 : beforeFault + 2;
        try
        {
            if (mode == "prepare-source-next-frame") fault.ChangeName();
            else
            {
                var hub = (NativePlaybackStockSourceHub)PreparationField(group.GetType(), "_hub").GetValue(group)!;
                fault.Attach(hub, interval);
            }
            Reject(pending.PrepareNext, "A real metadata name change must stop the next preparation boundary.");
        }
        finally { fault.Restore(); }
        var finalRead = mode is "prepare-source-after-configure" or "prepare-source-next-frame";
        var configurations = source.ConfiguredChannel.IsConfigured;
        var total = broker.ReadActualPlaybackDobbyCallCounts();
        Check(fault.Changed && fault.AuditAtMutation == (finalRead ? 0 : interval), "The test changed the member at the wrong checkpoint.");
        Check(!pending.IsOpen && !group.IsActive && ReadActiveAudit() == 0 && total == (mode == "prepare-source-after-reserve" ? 4 : 5, 0)
            && configurations == finalRead && owners[1].EntryAddress == IntPtr.Zero,
            "The refusal must retain only physical work before the changed boundary and close the dormant preparation.");
        Check(Bytes(source.TargetAddress, source.OriginalBodyLength).AsSpan().SequenceEqual(originalBody), "A failed preparation changed its executable source entry.");
        Reject(pending.PrepareNext, "Restoring the bytes revived a failed preparation.");
        Reject(() => pending.CommitNext(), "Restoring the bytes allowed a failed preparation to commit.");
        Console.WriteLine(JsonSerializer.Serialize(new { kind = "owned-playback-source-preparation", mode, passed = true, checks = _checks,
            checkpointAudits = ReadGeneration() - beforeFault, fault.AuditAtMutation, configuredBeforeRefusal = configurations,
            actualDobbyPrepareCount = total.Prepared, actualDobbyCommitCount = total.Committed,
            gameCodeExecuted = false, productionAdmission = false }));
        return 0;
    }

    private static void CheckPendingProfileRetirement(PlaybackSourceGroupLease lease)
    {
        var logger = new AttachmentLogger();
        using var host = new NativePlaybackStockRateHost(null!, new Main(), logger, new GameEventState(), null!, "unused");
        var type = typeof(NativePlaybackStockRateHost);
        // The owned fixture has completed the physical commit. Its profile
        // placeholders only make premature entry past the pending guard fail.
        PreparationField(type, "_group").SetValue(host, lease);
        PreparationField(type, "_clockProfile").SetValue(host, RuntimeHelpers.GetUninitializedObject(typeof(GameplayClockNativeProfile)));
        PreparationField(type, "_sourceProfile").SetValue(host, RuntimeHelpers.GetUninitializedObject(typeof(NativePlaybackStockCodeProfile)));
        PreparationField(type, "_stock").SetValue(host, RuntimeHelpers.GetUninitializedObject(typeof(NativeRuntime.NativePlaybackStockTargets)));

        void Refused(Action read, ErrorCode expected)
        {
            try { read(); }
            catch (GameplayStateException error) when (error.Code == expected) { return; }
            throw new InvalidOperationException("The pre-run playback reader did not report " + expected + ".");
        }

        Check(host.PlaybackPreparation == GameplayPlaybackPreparationStage.PreparingRuntime,
            "Public preparation was Ready before the live attachment audit.");
        Refused(() => host.CaptureGetTimeHook(), ErrorCode.NotReady);
        Refused(() => host.CaptureReadClockProfile(null!, IntPtr.Zero), ErrorCode.NotReady);
        host.PumpInstallationAndRetirement();
        Check(logger.Starts == 0 && lease.IsActive && host.Stage == NativePlaybackStockHostStage.WaitingForInstallation,
            "Retirement-only maintenance attached the pending profiles or lost physical ownership.");
        logger.BeforeAttach = host.Dispose;
        host.PumpCompleted();
        Check(logger.Starts == 1 && !lease.IsActive && host.Stage == NativePlaybackStockHostStage.Withdrawn,
            "Disposal before the deferred audit did not cancel attachment and retire the actual armed group.");
        host.PumpCompleted();
        Check(logger.Starts == 1 && !host.FrameworkReady
            && host.PlaybackPreparation == GameplayPlaybackPreparationStage.Unavailable,
            "A later pump revived the cancelled attachment or published readiness.");
        Refused(() => host.CaptureGetTimeHook(), ErrorCode.TargetExpired);
        Refused(() => host.CaptureReadClockProfile(null!, IntPtr.Zero), ErrorCode.TargetExpired);
    }

    private sealed class AttachmentLogger : ILogger
    {
        internal int Starts;
        internal Action? BeforeAttach;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (message != "Playback installation: physical group complete; attaching source profiles.") return;
            ++Starts;
            BeforeAttach?.Invoke();
        }
    }

    private sealed class SourcePreparationMutation
    {
        private readonly string _mode;
        private readonly ExactHookBroker _broker;
        private readonly ExactHookBroker.PlaybackSourceOwner _source;
        private readonly IntPtr _name;
        private readonly byte _original;
        private readonly Func<long> _readAudit;
        private FieldInfo? _field;
        private NativePlaybackStockSourceHub? _hub;
        private object? _originalDelegate;
        private ReadReservedEntry? _entry;
        private ConfigureReservedEntry? _configure;
        private long _interval;
        internal bool Changed { get; private set; }
        internal long AuditAtMutation { get; private set; }

        internal SourcePreparationMutation(string mode, ExactHookBroker broker, ExactHookBroker.PlaybackSourceOwner source,
            IntPtr name, byte original, Func<long> readAudit)
            => (_mode, _broker, _source, _name, _original, _readAudit) = (mode, broker, source, name, original, readAudit);

        internal void Attach(NativePlaybackStockSourceHub hub, long interval)
        {
            _hub = hub;
            _interval = interval;
            string method;
            if (_mode == "prepare-source-after-configure")
            {
                _field = PreparationField(hub.GetType(), "_configure");
                _configure = Export<ConfigureReservedEntry>(hub.NativeLibraryHandle, "RtPlaybackSourceConfigure");
                method = nameof(Configure);
            }
            else
            {
                _field = PreparationField(hub.GetType(), "_entry");
                _entry = Export<ReadReservedEntry>(hub.NativeLibraryHandle, "RtPlaybackSourceGetEntry");
                method = nameof(ReadEntry);
            }
            _originalDelegate = _field.GetValue(hub);
            _field.SetValue(hub, Delegate.CreateDelegate(_field.FieldType, this, method));
        }

        public IntPtr ReadEntry(uint kind, uint slot)
        {
            var entry = _entry!(kind, slot);
            // The lower image is read after the wrapper image. Change the real
            // source's metadata name after its comparison in the wrapper.
            if (!Changed && kind == (uint)NativePlaybackSourceKind.IcallSingle1 && _readAudit() == _interval)
            {
                Check(_broker.ReadActualPlaybackDobbyCallCounts() == (_mode == "prepare-source-after-prepare" ? 5 : 4, 0)
                    && !_source.ConfiguredChannel.IsConfigured, "The fault must run between the reserved entry, Dobby Prepare and ConfigureOriginal.");
                ChangeName();
            }
            return entry;
        }

        public int Configure(IntPtr hub, uint kind, uint slot, uint role, IntPtr target, IntPtr original)
        {
            var result = _configure!(hub, kind, slot, role, target, original);
            if (result == 1 && role == (uint)_source.Role && !Changed) ChangeName();
            return result;
        }

        internal void ChangeName()
        {
            AuditAtMutation = _readAudit();
            Changed = true;
            Write(_name, (byte)(_original ^ 1));
        }

        internal void Restore()
        {
            _field?.SetValue(_hub, _originalDelegate);
            if (Changed) Write(_name, _original);
        }
    }
}
