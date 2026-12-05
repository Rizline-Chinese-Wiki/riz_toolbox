using System.Runtime.InteropServices;
using System.Text.Json;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime.Hooks;

internal static partial class NativePlaybackStockMetadataChecks
{
    internal static int RunSteamSourceGroupMapped(string gameDirectory, string dobby, string getTimeHelper, string sourceHelper)
    {
        gameDirectory = RequireIsolatedAudioDirectory(gameDirectory);
        var gamePath = Path.Combine(gameDirectory, "GameAssembly.dll");
        var unityPath = Path.Combine(gameDirectory, "UnityPlayer.dll");
        Check(GroupHashFile(gamePath) == NativeFirstInstallImageProfile.Steam27110683
            && GroupHashFile(unityPath) == NativePlaybackLowerPitchTarget.UnityPlayerSha256,
            "The isolated source group requires the exact Steam 27110683 and Unity images.");
        var module = LoadLibraryEx(gamePath, IntPtr.Zero, 1);
        var unity = LoadLibraryEx(unityPath, IntPtr.Zero, 1);
        Check(module != IntPtr.Zero && unity != IntPtr.Zero, "Could not map the isolated stock pair.");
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
        var api = metadata.CreateReadableRuntime();
        var stock = api.ResolvePlaybackStockTargets(module);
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
}
