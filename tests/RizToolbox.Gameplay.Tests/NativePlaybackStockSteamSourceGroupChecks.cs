using System.Runtime.InteropServices;
using System.Text.Json;
using RizToolbox.Adapter;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

internal static partial class NativePlaybackStockMetadataChecks
{
    internal static int RunSteamSourceGroupMapped(string gameDirectory, string dobby, string getTimeHelper, string sourceHelper,
        bool exerciseHost = false, bool exerciseDormant = false)
    {
        gameDirectory = RequireIsolatedAudioDirectory(gameDirectory);
        var gamePath = Path.Combine(gameDirectory, "GameAssembly.dll");
        var unityPath = Path.Combine(gameDirectory, "UnityPlayer.dll");
        Check(GroupHashFile(gamePath) == NativeFirstInstallImageProfile.Steam27110683
            && GroupHashFile(unityPath) == NativePlaybackLowerPitchTarget.UnityPlayerSha256,
            "The isolated source group requires the exact Steam 27110683 and Unity images.");
        var module = LoadLibraryEx(gamePath, IntPtr.Zero, 1);
        var unity = exerciseDormant ? IntPtr.Zero : LoadLibraryEx(unityPath, IntPtr.Zero, 1);
        Check(module != IntPtr.Zero && (exerciseDormant || unity != IntPtr.Zero), "Could not map the isolated stock pair.");
        var pitchCache = IntPtr.Add(module, 0x1fb0690);
        Check(Marshal.ReadIntPtr(pitchCache) == IntPtr.Zero, "The isolated pitch cache was already initialized.");
        Marshal.WriteIntPtr(pitchCache, IntPtr.Zero);

        var helperPath = Path.Combine(AppContext.BaseDirectory, "RizToolbox.JudgeContext.dll");
        var helper = NativeLibrary.Load(helperPath);
        var before = Marshal.GetDelegateForFunctionPointer<GroupBeforeInit>(NativeLibrary.GetExport(helper, "RizFirstInstall_BeforeIl2CppInit"));
        Check(before(NativeLibrary.GetExport(module, "il2cpp_init"), Path.GetFullPath(dobby)) == 1,
            "The isolated native foundation did not publish Ready.");
        var foundation = NativeFirstInstall.RequireReady().RequirePlaybackGroupAdoptionEvidence();
        using var metadata = new MetadataFixture(module, steam27110683: true);
        metadata.ConfigureClockMetadata(module, steam27110683: true);
        metadata.ConfigureDspClockMetadata(module, steam27110683: true);
        if (exerciseHost) metadata.ConfigureUpdatedLevelStart(module);
        var api = metadata.CreateReadableRuntime();
        if (exerciseHost) return VerifySteamHost(api, foundation, dobby);
        var stock = api.ResolvePlaybackStockTargets(module);
        if (exerciseDormant)
            return VerifyDeferredStockPlay(stock, foundation, dobby, getTimeHelper, sourceHelper, unityPath);
        var code = new NativePlaybackStockCodeProfile(module);
        var control = new GameplayClockNativeProfile(api, metadata.ClockInformationClass);
        var consumer = new NativePlaybackGetTimeCallProfile(control);
        var targets = PlaybackSourceGroupTargets.FromStock(stock);
        Check(targets.ImageSha256 == foundation.ImageSha256 && targets.SourceRoleCount == 22
            && targets.GetTimeBodyLength == 626 && targets.HasLowerTime && targets.HasEnginePitch
            && targets.ProgressClipTail == IntPtr.Add(module, 0x263f60)
            && targets.ProgressMusicPlayerTail == targets.ProgressClipTail,
            "The source receipt did not resolve the complete modern two-image target family.");

        var callbacks = 0;
        var broker = new ExactHookBroker(dobby, new GroupMain(), new GroupLogger());
        using var group = broker.BindPlaybackSourceGroup(targets,
            getTimeHelper, GroupHashFile(getTimeHelper), sourceHelper, GroupHashFile(sourceHelper),
            () => throw new InvalidOperationException("Mapped stock code must not run."),
            _ => callbacks++, _ => callbacks++, observation => { callbacks++; observation.Dispose(); },
            _ => callbacks++, foundation: foundation);
        var getTime = group.GetTimeLease;
        var dsp = group.CaptureStockDspClock(api);
        group.VerifyStockDspClock(dsp);
        Check(group.HasScheduledEnginePitch && dsp.WrapperAddress == IntPtr.Add(module, 0x1511700)
            && dsp.NativeAddress == IntPtr.Add(unity, 0x1d4560), "The active group issued the wrong DSP getter.");
        Reject(() => group.CaptureStockDspClock(metadata.Api));
        var members = targets.Roles.Select(group.SourceLease).ToArray();
        var installedCalls = broker.ReadActualPlaybackDobbyCallCounts();
        Check(installedCalls == (23, 23) && group.IsActive && group.FoundationEpoch == foundation.Epoch
            && members.Length == 22 && members.All(member => member.IsActive && member.GroupEpoch == group.Epoch)
            && members.Select(member => member.TrampolineUnwindAddress).Append(getTime.TrampolineUnwindAddress).Distinct().Count() == 23,
            "The installed group did not retain 23 distinct originals on its pinned foundation.");
        var originals = NativePlaybackStockCodeProfile.Steam27110683HookBodies
            .Select(body => (IntPtr.Add(module, body.Rva), body.Sha256, body.Length)).ToArray();
        Check(group.MatchesOriginalBodies(originals), "The group did not retain the modern complete source spans.");
        control.AttachStockSourceGroup(group, code, stock);
        var readClock = GameplayClockCodeProfile.ReadCode.Open(module);
        readClock.VerifyGetTimeOriginal(getTime, stock.GetTime.MethodInfo);
        readClock.VerifyCurrent(getTime, stock.GetTime.MethodInfo);
        var caller = consumer.ProgressUpdateReturnAddress;
        Check(consumer.MethodInfo == stock.GetTime.MethodInfo && caller == IntPtr.Add(module, 0x40134d)
            && consumer.AllowsNull(caller.ToInt64())
            && !consumer.AllowsNull(IntPtr.Add(module, 0x40121d).ToInt64())
            && !consumer.AllowsNull(IntPtr.Add(caller, -1).ToInt64())
            && !consumer.AllowsCall(IntPtr.Add(consumer.MethodInfo, 1).ToInt64(), caller.ToInt64()),
            "The attached consumer accepted a foreign build, adjacent address or MethodInfo.");
        consumer.VerifyPreparedSource(getTime);
        group.VerifyCurrent(stock);
        Check(!group.ProductionAdmission && callbacks == 0
            && getTime.ReadHealth() is { Known: true, OriginalCalls: 0, InFlight: 0, AuthorityActive: false }
            && group.ReadSourceHealth() is { Entered: 0, Exited: 0, InFlight: 0 },
            "Mapping and verification must leave the game and authority callbacks untouched.");

        // The binding supplies a deterministic paused baseline to the actual
        // group publication. No stock method or game receiver is dispatched.
        var binding = new NativePlaybackBinding("steam-27110683-group-clock", 1, 1, 1,
            0x201, 0x202, 0x203, 0x204, 0x205, 0x206, stock.GetTime.MethodInfo.ToInt64());
        var initial = new NativePlaybackClockState(binding, 1, NativePlaybackPhase.Paused, 100, 4, 1, 120);
        var publication = new NativePlaybackClockPublication(getTime, initial, caller,
            () => control.VerifyWithSourceGroup(group, code));
        var clock = new NativePlaybackClock(binding, 100, 4, 1, 120, publication);
        Check(publication.IsCurrent(clock.Capture()) && getTime.ReadCurrent().Authority is { Rate: 1, Revision: 1 },
            "The registered grouped clock did not publish the paused baseline.");
        using (var rate = clock.PreparePausedRate(binding, 2))
        {
            rate.Commit();
            Check(rate.Confirm() && getTime.ReadCurrent().Authority is { Rate: 2, Revision: 2 },
                "The attached native clock did not retain the committed rate.");
            rate.Restore();
            Check(rate.ConfirmRestored() && getTime.ReadCurrent().Authority is { Rate: 1, Revision: 3 },
                "The attached native clock did not restore the original rate.");
        }
        publication.Withdraw("The isolated grouped clock check completed.");
        Check(!getTime.ReadCurrent().Active && group.IsActive
            && getTime.ReadHealth() is { Known: true, OriginalCalls: 0, InFlight: 0 },
            "Clock withdrawal lost the physical group or called a stock method.");
        group.Dispose();
        Reject(() => group.VerifyStockDspClock(dsp));
        Check(!group.IsActive && !getTime.IsActive && members.All(member => !member.IsActive)
            && callbacks == 0 && foundation.ImageRanges().Length == 64,
            "Withdrawal did not close the whole group while preserving the native foundation.");
        Check(GroupHashFile(gamePath) == foundation.ImageSha256
            && GroupHashFile(unityPath) == NativePlaybackLowerPitchTarget.UnityPlayerSha256,
            "The isolated source group changed a game file.");
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            build = 27110683,
            prepareCalls = installedCalls.Item1,
            commitCalls = installedCalls.Item2,
            fixedGameBodies = originals.Length,
            fixedClockConsumerReadBack = true,
            fixedClockReturnRva = caller.ToInt64() - module.ToInt64(),
            nativeClockRevisions = new[] { 1, 2, 3 },
            stockDspGetterRetained = true,
            foundationRanges = 64,
            groupWithdrawn = true,
            callbacks,
            productionAdmission = false
        }));
        return 0;
    }

    private static int VerifyDeferredStockPlay(NativeRuntime.NativePlaybackStockTargets stock,
        NativeFirstInstall.PlaybackMembership foundation, string dobby, string getTimeHelper, string sourceHelper, string unityPath)
    {
        var broker = new ExactHookBroker(dobby, new GroupMain(), new GroupLogger());
        var imageAudits = NativePlaybackExecutableSeal.ReadThreadFullImageAudits();
        var targets = PlaybackSourceGroupTargets.ForDormantStockPlay(stock);
        var play = targets.ProgressPlay with { Abi = ExactHookAbi.LocalProgressPlayBooleanVoid };
        var role = NativePlaybackSourceRole.ProgressPlay;
        var playBytes = targets.SourceBodyLength(role);
        var playHash = targets.SourceBodySha256(role);
        Check(targets.DormantStockOnly && targets.SourceRoleCount == 19 && !targets.HasLowerPitch && !targets.HasLowerTime
            && !targets.HasEnginePitch && NativePlaybackExecutableSeal.ReadThreadFullImageAudits() == imageAudits,
            "A LOCAL Play receipt prepared the unrelated Unity audio family.");
        Reject(targets.RequireFullGroup);
        Reject(() => targets.SourceTarget(NativePlaybackSourceRole.LowerSetPitch));
        var sourceHash = GroupHashFile(sourceHelper);
        var getTimeHash = GroupHashFile(getTimeHelper);
        void AttemptGroup(PlaybackSourceGroupTargets candidate)
        {
            using var pending = broker.BeginPlaybackSourceGroupPreparation(candidate, getTimeHelper, getTimeHash,
                sourceHelper, sourceHash, () => throw new InvalidOperationException("Mapped stock code must not run."),
                _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), foundation: foundation);
        }
        Reject(() => AttemptGroup(targets));
        Check(broker.ReadActualPlaybackDobbyCallCounts() == (0, 0), "An incomplete group reached the installer.");

        using var reservation = broker.ReserveLocalProgressPlay(play);
        reservation.PublishDormantSharedPlay(targets, sourceHelper, sourceHash, foundation);
        bool SamePlay() => ExactHookBroker.TryVerifyDormantProgressPlayBody(stock.Module, play.Address, playBytes, playHash)
            && broker.ReadActualPlaybackDobbyCallCounts() == (1, 1);
        Check(reservation.SharesOfficialPlay && SamePlay(), "LOCAL must install only the shared Play channel.");
        // The separate Unity image is deliberately absent. A failed request
        // cannot partially upgrade the issuer or replace the original Play.
        Reject(() => broker.ReadDormantPlaybackTargets(stock.Module));
        Check(SamePlay() && targets.DormantStockOnly, "A failed optional resolution invalidated LOCAL Play.");

        var unity = LoadLibraryEx(unityPath, IntPtr.Zero, 1);
        Check(unity != IntPtr.Zero, "Could not map the isolated Unity audio image.");
        var full = broker.ReadDormantPlaybackTargets(stock.Module)
            ?? throw new InvalidOperationException("The dormant stock owner disappeared.");
        full.RequireFullGroup();
        full.VerifyCurrent();
        Check(full.IdentifiesStock(stock) && full.SourceRoleCount == 22 && full.LowerPitch?.Module == unity
            && full.HasLowerTime && full.HasEnginePitch && full.ProgressPlay == targets.ProgressPlay
            && ReferenceEquals(full, broker.ReadDormantPlaybackTargets(stock.Module)) && SamePlay(),
            "Late stock resolution must keep the original owner and supply all three additional roles exactly once.");
        Reject(() => full.ResolveFullStockGroup());
        Reject(() => AttemptGroup(targets));
        Reject(() => AttemptGroup(full)); // LOCAL still holds the reservation.
        Check(SamePlay() && targets.DormantStockOnly, "A reserved Play was promoted or replaced.");
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            build = 27110683, localRoles = targets.SourceRoleCount, stockRoles = full.SourceRoleCount,
            preservedAfterMissingUnity = true, reservedPromotionRefused = true, prepareCalls = 1, commitCalls = 1
        }));
        return 0;
    }

    private static int VerifySteamHost(NativeRuntime api, NativeFirstInstall.PlaybackMembership foundation, string dobby)
    {
        var profile = new AdapterBuildProfile("steam-27110683", foundation.ImageSha256, "Steam build 27110683",
            "2022.3.62f2", "gameManager", "Update", new Dictionary<string, TypeBinding>());
        var log = new SteamHostLog();
        using var host = new NativePlaybackStockRateHost(api, new GroupMain(), log, new GameEventState(), profile, dobby);
        Check(host.PlaybackPreparation == GameplayPlaybackPreparationStage.Pending && host.CaptureReadClockHook() is null,
            "The dormant host installed controls before a request.");
        var sawFilePreparation = false;
        var sawRuntimePreparation = false;
        var time = System.Diagnostics.Stopwatch.StartNew();
        while (host.PlaybackPreparation is not (GameplayPlaybackPreparationStage.Ready or GameplayPlaybackPreparationStage.Unavailable)
            && time.Elapsed < TimeSpan.FromMinutes(5))
        {
            host.PumpCompleted();
            sawFilePreparation |= host.PlaybackPreparation == GameplayPlaybackPreparationStage.CheckingFiles;
            sawRuntimePreparation |= host.PlaybackPreparation == GameplayPlaybackPreparationStage.PreparingRuntime;
            Thread.Sleep(20);
        }
        Check(sawFilePreparation && sawRuntimePreparation && host.PlaybackPreparation == GameplayPlaybackPreparationStage.Ready
            && host.Stage == NativePlaybackStockHostStage.WaitingForRun && log.LevelStartAttached,
            "The stock host did not finish staged preparation and attach LevelControl.Start: " + host.Detail);
        var hook = host.CaptureReadClockHook() ?? throw new InvalidOperationException("The prepared host did not retain GetTime.");
        Check(hook is { OriginalBodyLength: 626, IsActive: true } && !host.FrameworkReady
            && hook.ReadHealth() is { Known: true, OriginalCalls: 0, AuthorityActive: false }
            && foundation.ImageRanges().Length == 64,
            "An observed song is required before the physical group can publish a logical clock.");
        host.Dispose();
        NativePlaybackStockRateHost.PumpRetired();
        Check(host.Stage == NativePlaybackStockHostStage.Withdrawn && !hook.IsActive,
            "Closing the staged host left the playback group active.");
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            build = 27110683,
            filePreparation = sawFilePreparation,
            runtimePreparation = sawRuntimePreparation,
            levelStartAttached = log.LevelStartAttached,
            getTimeOriginalBytes = hook.OriginalBodyLength,
            waitingForActualRun = true,
            originalCalls = 0,
            hostWithdrawn = true
        }));
        return 0;
    }

    private sealed class SteamHostLog : ILogger
    {
        internal bool LevelStartAttached { get; private set; }
        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            LevelStartAttached |= message == "Playback LevelControl.Start observer attached.";
            if (level >= LogLevel.Warning)
                Console.Error.WriteLine(message + " " + exception);
        }
    }

    private sealed partial class MetadataFixture
    {
        internal void ConfigureUpdatedLevelStart(IntPtr module)
        {
            var level = Class(_gameImage, "InLevel", "LevelControl", out _);
            var infoType = Types.Keys.Single(type => Base.ClassOf(type) == ClockInformationClass);
            ClockField(level, "levelInformation", infoType, 0x20);
            Add("LevelControlStart", level, "Start", 0x3ea6b0, module);
        }
    }
}
