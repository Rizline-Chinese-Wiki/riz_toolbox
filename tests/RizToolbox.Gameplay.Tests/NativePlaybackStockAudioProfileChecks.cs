using System.Runtime.InteropServices;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

internal static partial class NativePlaybackStockMetadataChecks
{
    internal static int RunNativeStockAudioProfileChecks(string gameDirectory, int build)
    {
        gameDirectory = RequireIsolatedAudioDirectory(gameDirectory);
        var (game, api) = ClockCodeProfileChecks.InitializePinnedMetadata(gameDirectory, build);
        var unity = LoadLibraryEx(Path.Combine(gameDirectory, "UnityPlayer.dll"), IntPtr.Zero, 1);
        Check(unity != IntPtr.Zero, "Could not map the isolated UnityPlayer image.");
        return VerifyStockAudioProfile(api, api.ResolvePlaybackStockTargets(game), unity, build, "real IL2CPP declarations");
    }

    internal static int RunMappedStockAudioProfileChecks(string gameDirectory, int build)
    {
        gameDirectory = RequireIsolatedAudioDirectory(gameDirectory);
        var game = LoadLibraryEx(Path.Combine(gameDirectory, "GameAssembly.dll"), IntPtr.Zero, 1);
        var unity = LoadLibraryEx(Path.Combine(gameDirectory, "UnityPlayer.dll"), IntPtr.Zero, 1);
        Check(game != IntPtr.Zero && unity != IntPtr.Zero, "Could not map the isolated stock pair.");
        using var metadata = new MetadataFixture(game, steam27110683: build == 27110683);
        metadata.ConfigureDspClockMetadata(game, steam27110683: build == 27110683);
        var stock = metadata.Api.ResolvePlaybackStockTargets(game);
        var modern = build == 27110683;
        Check(stock.ImageSha256 == (modern ? NativeFirstInstallImageProfile.Steam27110683 : NativeFirstInstallImageProfile.Steam25977441),
            "The isolated stock image does not match the test build.");
        // Materialize the private writable cache page before sealing it. This mode
        // skips both DLL initializers, and the mapped image can start in copy-on-write.
        var cache = IntPtr.Add(game, modern ? 0x1fb0690 : 0x1fb0650);
        Check(Marshal.ReadIntPtr(cache) == IntPtr.Zero, "The isolated pitch cache is not in its initial zero state.");
        Marshal.WriteIntPtr(cache, IntPtr.Zero);
        return VerifyStockAudioProfile(metadata.Api, stock, unity, build, "fixture declarations and mapped stock images");
    }

    private static string RequireIsolatedAudioDirectory(string gameDirectory)
    {
        var path = Path.GetFullPath(gameDirectory);
        if (!path.StartsWith("D:\\riz-build-cache-next\\", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use a fresh isolated D-drive evidence directory.");
        return path;
    }

    private static int VerifyStockAudioProfile(NativeRuntime api, NativeRuntime.NativePlaybackStockTargets stock, IntPtr unity, int build, string metadataSource)
    {
        var game = stock.Module;
        var lower = NativePlaybackLowerPitchTarget.ResolveStock(stock);
        var imagesBefore = NativePlaybackExecutableSeal.ReadThreadFullImageAudits();
        var (engine, preparedTime) = lower.PrepareGroupMembers();
        var time = preparedTime ?? throw new InvalidOperationException("No stock SetTime target was proved.");
        Check(NativePlaybackExecutableSeal.ReadThreadFullImageAudits() - imagesBefore == 4,
            "Each stock preflight must verify the complete lower image at both boundaries.");
        var scheduled = engine.ScheduledPitch ?? throw new InvalidOperationException("No stock PlayScheduled path was proved.");
        var modern = build == 27110683;
        Check(ReferenceEquals(stock, lower.StockIssuer) && ReferenceEquals(lower, engine.Parent)
            && ReferenceEquals(lower, time.Parent) && lower.WrapperModule == game && lower.Module == unity
            && lower.WrapperImageSha256 == stock.ImageSha256, "The audio proofs lost their exact metadata and two-image owner.");
        Check(lower.CacheAddress == IntPtr.Add(game, modern ? 0x1fb0690 : 0x1fb0650)
            && scheduled.PlayCache == IntPtr.Add(game, modern ? 0x1fb06a0 : 0x1fb0660)
            && time.CacheAddress == IntPtr.Add(game, modern ? 0x1fb06c8 : 0x1fb0688)
            && scheduled.ScheduledTarget == stock.PlayScheduled.Address && time.WrapperAddress == stock.SetTime.Address,
            "The wrappers did not select the three caches and declarations for the exact build.");
        Check(lower.Address == IntPtr.Add(unity, 0x1d7740) && time.Address == IntPtr.Add(unity, 0x1d9210)
            && engine.Address == IntPtr.Add(unity, 0xbbad20) && scheduled.NativePlayTarget == IntPtr.Add(unity, 0x1d7ae0)
            && scheduled.ExactEngineCallReturn == IntPtr.Add(unity, 0xbb6f4e),
            "A Unity registration, lower target or scheduled reapply caller differed.");

        Action pitchRead = lower.VerifyOperationSupportingEvidence;
        Action timeRead = time.VerifyOperationSupportingEvidence;
        Action scheduleRead = scheduled.VerifyOperationSupportingEvidence;
        VerifyCache(lower.CacheAddress, lower.Address, time.Address, pitchRead);
        VerifyCache(time.CacheAddress, time.Address, lower.Address, timeRead);
        VerifyCache(scheduled.PlayCache, scheduled.NativePlayTarget, time.Address, scheduleRead);

        WithChangedByte(IntPtr.Add(stock.PitchStatic.Address, 8), () => Reject(pitchRead));
        WithChangedByte(IntPtr.Add(stock.SetTime.Address, 8), () => Reject(timeRead));
        WithChangedByte(IntPtr.Add(stock.PlayScheduled.Address, 8), () => Reject(scheduleRead));
        var dsp = lower.PrepareStockDspClock(api);
        Action dspRead = () => lower.VerifyStockDspClock(dsp);
        Check(dsp.WrapperAddress == IntPtr.Add(game, modern ? 0x1511700 : 0x15115d0)
            && dsp.CacheAddress == IntPtr.Add(game, modern ? 0x1fb05e0 : 0x1fb05a0)
            && dsp.NativeAddress == IntPtr.Add(unity, 0x1d4560), "The DSP getter did not select the exact two-image profile.");
        VerifyCache(dsp.CacheAddress, dsp.NativeAddress, time.Address, dspRead);
        WithChangedByte(IntPtr.Add(dsp.WrapperAddress, 39), () => Reject(dspRead));
        WithChangedByte(IntPtr.Add(dsp.NativeAddress, 7), () => Reject(dspRead));
        WithChangedByte(IntPtr.Add(unity, 0x1935d38), () => Reject(dspRead));
        dspRead();
        engine.VerifyUninstalled();
        time.VerifyUninstalled();
        Console.WriteLine($"Build {build}: exact audio receipts and DSP getter accepted with {metadataSource}. Four wrong caches and changed code or registration refused. No stock methods ran.");
        return 0;
    }

    private sealed partial class MetadataFixture
    {
        internal void ConfigureDspClockMetadata(IntPtr module, bool steam27110683)
        {
            var settings = Class(_audioImage, "UnityEngine", "AudioSettings", out _);
            Add("AudioDspGetter", settings, "get_dspTime", steam27110683 ? 0x1511700 : 0x15115d0, module);
            Update("AudioDspGetter", row => { row.Flags = 0x10; row.ReturnType = Double; });
        }
    }

    private static void VerifyCache(IntPtr address, IntPtr expected, IntPtr wrong, Action verify)
    {
        var original = Marshal.ReadIntPtr(address);
        try
        {
            Marshal.WriteIntPtr(address, IntPtr.Zero);
            verify();
            Marshal.WriteIntPtr(address, expected);
            verify();
            Marshal.WriteIntPtr(address, wrong);
            Reject(verify);
        }
        finally { Marshal.WriteIntPtr(address, original); }
        verify();
    }
}
