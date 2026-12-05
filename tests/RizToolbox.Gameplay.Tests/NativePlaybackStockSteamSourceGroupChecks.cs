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
        var stock = metadata.CreateReadableRuntime().ResolvePlaybackStockTargets(module);
        var code = new NativePlaybackStockCodeProfile(module);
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
        var members = targets.Roles.Select(group.SourceLease).ToArray();
        var installedCalls = broker.ReadActualPlaybackDobbyCallCounts();
        Check(installedCalls == (23, 23) && group.IsActive && group.FoundationEpoch == foundation.Epoch
            && members.Length == 22 && members.All(member => member.IsActive && member.GroupEpoch == group.Epoch)
            && members.Select(member => member.TrampolineUnwindAddress).Append(getTime.TrampolineUnwindAddress).Distinct().Count() == 23,
            "The installed group did not retain 23 distinct originals on its pinned foundation.");
        var originals = NativePlaybackStockCodeProfile.Steam27110683HookBodies
            .Select(body => (IntPtr.Add(module, body.Rva), body.Sha256, body.Length)).ToArray();
        Check(group.MatchesOriginalBodies(originals), "The group did not retain the modern complete source spans.");
        code.AttachSourceGroup(group, stock, requireFreshSourceProtocol: true);
        var clock = GameplayClockCodeProfile.ReadCode.Open(module);
        clock.VerifyGetTimeOriginal(getTime, stock.GetTime.MethodInfo);
        clock.VerifyCurrent(getTime, stock.GetTime.MethodInfo);
        group.VerifyCurrent(stock);
        Check(!group.ProductionAdmission && callbacks == 0
            && getTime.ReadHealth() is { Known: true, OriginalCalls: 0, InFlight: 0, AuthorityActive: false }
            && group.ReadSourceHealth() is { Entered: 0, Exited: 0, InFlight: 0 },
            "Mapping and verification must leave the game and authority callbacks untouched.");
        group.Dispose();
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
            foundationRanges = 64,
            groupWithdrawn = true,
            callbacks,
            productionAdmission = false
        }));
        return 0;
    }
}
