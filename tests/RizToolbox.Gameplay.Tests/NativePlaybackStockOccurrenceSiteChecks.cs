using System.Runtime.InteropServices;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime.Hooks;

internal static partial class NativePlaybackStockMetadataChecks
{
    internal static int RunNativeSteamOccurrenceChecks(string gameDirectory)
    {
        var (module, api) = ClockCodeProfileChecks.InitializePinnedMetadata(gameDirectory, 27110683);
        var stock = api.ResolvePlaybackStockTargets(module);
        stock.VerifyCurrent();
        new NativePlaybackStockCodeProfile(module).VerifyCurrent();
        Check(stock.ImageSha256 == NativeFirstInstallImageProfile.Steam27110683
            && stock.PitchInstance.MethodInfo != stock.PitchStatic.MethodInfo
            && stock.PitchInstance.Address == stock.PitchStatic.Address
            && stock.PlayerConstructor.Address == IntPtr.Add(module, 0x36c3e0),
            "The live metadata did not retain the shared and unmoved entries.");
        Reject(() => PlaybackSourceGroupTargets.FromStock(stock));
        Reject(() => NativePlaybackLowerPitchTarget.ResolveStock(stock));
        Console.WriteLine("Steam 27110683 IL2CPP issued the source declarations and verified their fixed bodies and 11 calls. Installation remains closed.");
        return 0;
    }

    internal static int RunMappedSteamOccurrenceChecks(string path)
    {
        path = Path.GetFullPath(path);
        if (!path.StartsWith("D:\\riz-build-cache-next\\", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use a fresh isolated D-drive evidence copy.");
        var module = LoadLibraryEx(path, IntPtr.Zero, 1);
        Check(module != IntPtr.Zero, "Could not map the isolated Steam image.");
        try
        {
            using var oldMetadata = new MetadataFixture(module);
            Reject(() => oldMetadata.Api.ResolvePlaybackStockTargets(module));
            using var metadata = new MetadataFixture(module, steam27110683: true);
            var stock = metadata.Api.ResolvePlaybackStockTargets(module);
            stock.VerifyCurrent();
            Check(metadata.Rows.Count == 21 && metadata.Rows.Values.Select(row => Marshal.ReadIntPtr(row.Method)).Distinct().Count() == 20
                && stock.PlayerConstructor.Address == IntPtr.Add(module, 0x36c3e0),
                "The exact 21 declarations and 20 physical entries were not retained.");
            Reject(() => PlaybackSourceGroupTargets.FromStock(stock));

            var callers = new[]
            {
                (NativePlaybackSourceRole.Pause, NativePlaybackSourceRole.PauseLeaf, stock.AudioPause.Address, 0x3fbf01),
                (NativePlaybackSourceRole.ProgressPlay, NativePlaybackSourceRole.PauseLeaf, stock.AudioPause.Address, 0x4008ae),
                (NativePlaybackSourceRole.Replay, NativePlaybackSourceRole.AudioStop, stock.AudioStop.Address, 0x3fc051),
                (NativePlaybackSourceRole.Replay, NativePlaybackSourceRole.SetPitch, stock.PitchStatic.Address, 0x3fc0b3),
                (NativePlaybackSourceRole.Replay, NativePlaybackSourceRole.PlayScheduled, stock.PlayScheduled.Address, 0x3fc0da),
                (NativePlaybackSourceRole.Resume, NativePlaybackSourceRole.AudioStop, stock.AudioStop.Address, 0x3fc2b5),
                (NativePlaybackSourceRole.Resume, NativePlaybackSourceRole.SetTime, stock.SetTime.Address, 0x3fc2cd),
                (NativePlaybackSourceRole.Resume, NativePlaybackSourceRole.SetPitch, stock.PitchStatic.Address, 0x3fc333),
                (NativePlaybackSourceRole.Resume, NativePlaybackSourceRole.PlayScheduled, stock.PlayScheduled.Address, 0x3fc35a),
                (NativePlaybackSourceRole.ProgressStartMoveNext, NativePlaybackSourceRole.SetClip, stock.SetClip.Address, 0x404c36)
            };
            foreach (var (parent, leaf, target, rva) in callers)
            {
                Check(PlaybackStockOccurrenceSites.VerifySteam27110683Leaf(module, parent, leaf, target) == IntPtr.Add(module, rva),
                    "A modeled leaf did not return its pinned occurrence.");
                Reject(() => PlaybackStockOccurrenceSites.VerifySteam27110683Leaf(module, parent, leaf, IntPtr.Add(target, 1)));
                WithChangedByte(IntPtr.Add(module, rva - 4), () =>
                {
                    Reject(() => PlaybackStockOccurrenceSites.VerifySteam27110683Leaf(module, parent, leaf, target));
                    Reject(stock.VerifyCurrent);
                });
            }
            var caller = IntPtr.Add(module, 0x3c3ced);
            bool IsCountdown(IntPtr pointer, string image, IntPtr target)
                => PlaybackStockOccurrenceSites.IsResumeCountdownCaller(module, image, pointer, target);
            Check(IsCountdown(caller, stock.ImageSha256, stock.ProgressPlay.Address), "The stock Resume countdown caller was not accepted.");
            Check(!IsCountdown(caller, NativeFirstInstallImageProfile.Steam25977441, stock.ProgressPlay.Address)
                && !IsCountdown(IntPtr.Add(caller, 1), stock.ImageSha256, stock.ProgressPlay.Address)
                && !IsCountdown(caller, stock.ImageSha256, stock.AudioPause.Address), "Wrong countdown version, return or target was accepted.");
            WithChangedByte(IntPtr.Add(caller, -4), () => Reject(stock.VerifyCurrent));
            stock.VerifyCurrent();

            IntPtr VerifyDestination(IntPtr target)
                => PlaybackStockOccurrenceSites.VerifyDestinationResumeCaller(module, stock.ImageSha256, target);
            Check(VerifyDestination(stock.ResumeScheduled.Address) == IntPtr.Add(module, 0x401423),
                "The exact destination Resume call was not retained.");
            Reject(() => VerifyDestination(IntPtr.Add(stock.ResumeScheduled.Address, 1)));
            WithChangedByte(IntPtr.Add(module, 0x40141f), () => Reject(() => VerifyDestination(stock.ResumeScheduled.Address)));

            var bodies = NativePlaybackStockCodeProfile.Steam27110683HookBodies.Concat(NativePlaybackStockCodeProfile.Steam27110683ReadOnlyBodies).ToArray();
            Check(bodies.Length == 26, "A source or read-only span was omitted.");
            foreach (var body in bodies)
            {
                var current = new NativePlaybackStockCodeProfile(module);
                WithChangedByte(IntPtr.Add(module, body.Rva + body.Length - 1), () => Reject(current.VerifyCurrent));
                Reject(current.VerifyCurrent);
            }
            new NativePlaybackStockCodeProfile(module).VerifyCurrent();
            Check(metadata.Base.Invocations == 0 && metadata.Base.NewRoots == 0 && metadata.Base.ObjectAllocations == 0,
                "The source check called a stock method or touched a game object.");
            Console.WriteLine("Steam 27110683 mapped verification passed for 11 altered calls and 26 altered bodies. No game code was executed.");
            return 0;
        }
        finally { Check(FreeLibrary(module), "The offline image did not unload."); }
    }

    private static void WithChangedByte(IntPtr address, Action check)
    {
        var original = Marshal.ReadByte(address);
        try
        {
            Write(address, (byte)(original ^ 1));
            check();
        }
        finally { Write(address, original); }
    }
}
