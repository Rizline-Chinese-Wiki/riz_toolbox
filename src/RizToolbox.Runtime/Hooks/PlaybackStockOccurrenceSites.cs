using System.Buffers.Binary;
using System.Security.Cryptography;

namespace RizToolbox.Runtime.Hooks;

internal static class PlaybackStockOccurrenceSites
{
    private const int PauseUiResumeReturnRva = 0x3c3ced;
    private static readonly (NativePlaybackSourceRole Parent, NativePlaybackSourceRole Leaf, int ReturnRva)[] Steam27110683 =
    {
        (NativePlaybackSourceRole.Pause, NativePlaybackSourceRole.PauseLeaf, 0x3fbf01),
        (NativePlaybackSourceRole.ProgressPlay, NativePlaybackSourceRole.PauseLeaf, 0x4008ae),
        (NativePlaybackSourceRole.Replay, NativePlaybackSourceRole.AudioStop, 0x3fc051),
        (NativePlaybackSourceRole.Replay, NativePlaybackSourceRole.SetPitch, 0x3fc0b3),
        (NativePlaybackSourceRole.Replay, NativePlaybackSourceRole.PlayScheduled, 0x3fc0da),
        (NativePlaybackSourceRole.Resume, NativePlaybackSourceRole.AudioStop, 0x3fc2b5),
        (NativePlaybackSourceRole.Resume, NativePlaybackSourceRole.SetTime, 0x3fc2cd),
        (NativePlaybackSourceRole.Resume, NativePlaybackSourceRole.SetPitch, 0x3fc333),
        (NativePlaybackSourceRole.Resume, NativePlaybackSourceRole.PlayScheduled, 0x3fc35a),
        (NativePlaybackSourceRole.ProgressStartMoveNext, NativePlaybackSourceRole.SetClip, 0x404c36)
    };

    // The metadata-only issuer checks these calls before a transport is available.
    // Registration of a source group remains a separate installation step.
    internal static void VerifySteam27110683(NativeRuntime.NativePlaybackStockTargets stock)
    {
        if (stock.ImageSha256 != NativeFirstInstallImageProfile.Steam27110683)
            throw new UnsupportedSignatureException("The stock caller profile belongs to Steam 27110683.");
        foreach (var site in Steam27110683)
        {
            var target = site.Leaf switch
            {
                NativePlaybackSourceRole.PauseLeaf => stock.AudioPause,
                NativePlaybackSourceRole.AudioStop => stock.AudioStop,
                NativePlaybackSourceRole.SetPitch => stock.PitchStatic,
                NativePlaybackSourceRole.PlayScheduled => stock.PlayScheduled,
                NativePlaybackSourceRole.SetTime => stock.SetTime,
                NativePlaybackSourceRole.SetClip => stock.SetClip,
                _ => throw new UnsupportedSignatureException("The stock caller profile has an unknown leaf.")
            };
            VerifyDirectCall(stock.Module, site.ReturnRva, target.Address);
        }
        VerifyDirectCall(stock.Module, PauseUiResumeReturnRva, stock.ProgressPlay.Address);
    }

    internal static IntPtr VerifySteam27110683Leaf(IntPtr module, NativePlaybackSourceRole parent,
        NativePlaybackSourceRole leaf, IntPtr target)
    {
        foreach (var site in Steam27110683)
        {
            if (site.Parent == parent && site.Leaf == leaf)
                return VerifyDirectCall(module, site.ReturnRva, target);
        }
        throw new UnsupportedSignatureException("The pinned Steam 27110683 image has no such parent and leaf call.");
    }

    internal static int ProgressPlayRvaForImage(string fingerprint) => fingerprint switch
    {
        NativeFirstInstallImageProfile.Steam25977441 => 0x400700,
        NativeFirstInstallImageProfile.Steam27110683 => 0x400830,
        _ => 0
    };

    internal static bool IsResumeCountdownCaller(IntPtr module, string fingerprint, IntPtr caller, IntPtr target)
    {
        var playRva = ProgressPlayRvaForImage(fingerprint);
        return playRva != 0 && target == IntPtr.Add(module, playRva)
            && caller == IntPtr.Add(module, PauseUiResumeReturnRva) && Calls(caller, target);
    }

    internal static IntPtr VerifyDestinationResumeCaller(IntPtr module, string fingerprint, IntPtr target)
    {
        var (update, returnRva) = fingerprint switch
        {
            NativeFirstInstallImageProfile.Steam25977441 => (PlaybackStockBodies.OriginalProgressUpdate, 0x4012f3),
            NativeFirstInstallImageProfile.Steam27110683 => (PlaybackStockBodies.UpdatedProgressUpdate, 0x401423),
            _ => throw new UnsupportedSignatureException("This image has no fixed destination Resume caller.")
        };
        var body = NativePlaybackExecutableSeal.RangeSeal.Capture(IntPtr.Add(module, update.Rva),
            update.Length, module, image: true, executable: true);
        if (!Convert.ToHexString(SHA256.HashData(body.Bytes)).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new UnsupportedSignatureException("The pinned destination Resume caller body changed.");
        return VerifyDirectCall(module, returnRva, target);
    }

    internal static IntPtr VerifyDirectCall(IntPtr module, int returnRva, IntPtr target)
    {
        var caller = IntPtr.Add(module, returnRva);
        if (!Calls(caller, target))
            throw new UnsupportedSignatureException("The pinned stock caller is not the exact direct leaf CALL.");
        return caller;
    }

    private static bool Calls(IntPtr returnAddress, IntPtr target)
    {
        const int callSize = 5;
        var call = NativePlaybackExecutableSeal.RangeSeal.Read(IntPtr.Add(returnAddress, -callSize), callSize);
        return call[0] == 0xe8 && IntPtr.Add(returnAddress, BinaryPrimitives.ReadInt32LittleEndian(call.AsSpan(1))) == target;
    }
}
