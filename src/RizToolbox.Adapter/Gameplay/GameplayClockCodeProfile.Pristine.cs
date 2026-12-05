using System.Buffers.Binary;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

internal sealed partial class GameplayClockCodeProfile
{
    internal const string Steam27110683Fingerprint = "426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba";

    // Hashes cover the actual unwind ranges or the leaf through its RET.
    private sealed record PristineEvidence(int Build, ClockBody Update, ClockBody RealToChart,
        ClockBody ChartToReal, ClockBody ChartDelay, ClockBody GetTime, int GetTimeCallRva, int RealToChartCallRva);

    private readonly record struct ClockBody(int Rva, int Length, string Sha256);

    private static readonly PristineEvidence Steam25977441 = new(25977441,
        new(0x400FE0, 1725, "3cc33d9389899e95ddcf95ebbcf174f9bfeb66ace51aa9333ea7a9cfd9519a04"),
        new(0x400C80, 617, "b58a439a8db9b4307df558b4f8bbbe5574fe769510d67a17fd34e3973bca067c"),
        new(0x400400, 613, "173e6ef392a88782646bcecd1216f5bac4ad390bfff3a531e4c0b744f969ed90"),
        new(0x3E5670, 17, "60cf1bf5744eb87be3980ca306a99775d73cd8d8d26f58e318c09c79b3c725bf"),
        new(0x3FBB10, 626, "1fc5755ba80e8117a707e27a4fb269a2277b012465caad5b73506ded44f60b33"),
        0x401218, 0x4012A7);

    private static readonly PristineEvidence Steam27110683 = new(27110683,
        new(0x401110, 1725, "d65ee7a1c4e6ec56a41dd9c91c1fc0a8705642fb7ed4e70e487e0d273baa8111"),
        new(0x400DB0, 617, "870caa326a5e90b12f75ff462ed375e32cbc753f39971cba6f03a69874a32e61"),
        new(0x400530, 613, "3ed9569ad3343fca3c21ee863a0a6d008f3ebdbc3b364c0583d5d61138904d57"),
        new(0x3E57A0, 17, "3470a3aed7bff5b65c9a00faa9acbea6b2bceca4eca67f405bed411364ab240f"),
        new(0x3FBC40, 626, "baaa810d6f73e1c6c31535bf5f7a9d7af6eae87245f5f5952c1a4578c5383b1f"),
        0x401348, 0x4013D7);

    /// <summary>Verifies pristine mapped clock code and returns the admitted build for static clock evidence.</summary>
    internal static int VerifyPristineReadOnly(IntPtr module)
    {
        var code = ReadCode.Open(module);
        code.VerifyCurrent();
        return code.Build;
    }

    internal sealed class ReadCode
    {
        private readonly string _path;
        private readonly IntPtr _module;
        private readonly PristineEvidence _evidence;

        private ReadCode(IntPtr module, string path, PristineEvidence evidence)
            => (_module, _path, _evidence) = (module, path, evidence);

        internal int Build => _evidence.Build;
        internal int UpdateRva => _evidence.Update.Rva;
        internal int RealToChartRva => _evidence.RealToChart.Rva;
        internal int ChartToRealRva => _evidence.ChartToReal.Rva;
        internal int ChartDelayRva => _evidence.ChartDelay.Rva;
        internal int GetTimeRva => _evidence.GetTime.Rva;

        internal static ReadCode Open(IntPtr module)
        {
            var path = ReadModulePath(module);
            var evidence = ReadImageFingerprint(path) switch
            {
                GameplayClockNativeProfile.Fingerprint => Steam25977441,
                Steam27110683Fingerprint => Steam27110683,
                _ => throw new UnsupportedSignatureException("The mapped clock image has no pristine read-only profile.")
            };
            return new(module, path, evidence);
        }

        internal void VerifyCurrent(NativePlaybackGetTimeHookLease? hook = null, IntPtr methodInfo = default)
        {
            VerifyMappedModule(_module, _path);
            hook?.VerifyOperationCurrent(_module, IntPtr.Add(_module, GetTimeRva), methodInfo);
            var update = Verify("InLevel.ProgressControl.Update", _evidence.Update);
            Verify("InLevel.ProgressControl.RealTimeToChartTime", _evidence.RealToChart);
            Verify("InLevel.ProgressControl.ChartTimeToRealTime", _evidence.ChartToReal);
            Verify("InLevel.Chart.get_ChartDelay", _evidence.ChartDelay);
            if (hook is null)
                Verify("Pigeon.MUGToolkit.Core.MUGMusicPlayer.GetTime", _evidence.GetTime);
            VerifyDirectCall(update, UpdateRva, _evidence.GetTimeCallRva, GetTimeRva);
            VerifyDirectCall(update, UpdateRva, _evidence.RealToChartCallRva, RealToChartRva);
            hook?.VerifyOperationCurrent(_module, IntPtr.Add(_module, GetTimeRva), methodInfo);
            VerifyMappedModule(_module, _path);

            byte[] Verify(string producer, ClockBody body) => VerifyBodyBytes(_module, producer, body.Rva, body.Length, body.Sha256);
        }

        internal void VerifyGetTimeOriginal(NativePlaybackGetTimeHookLease hook, IntPtr methodInfo)
        {
            var original = _evidence.GetTime;
            if (!hook.MatchesOriginalBody(_module, IntPtr.Add(_module, original.Rva), methodInfo, original.Sha256, original.Length))
                throw new UnsupportedSignatureException("The broker GetTime original differs from the pinned clock function.");
        }
    }

    private static void VerifyDirectCall(ReadOnlySpan<byte> update, int updateRva, int callRva, int targetRva)
    {
        const int callLength = 5;
        var offset = callRva - updateRva;
        if (offset < 0 || offset > update.Length - callLength || update[offset] != 0xE8
            || (long)callRva + callLength + BinaryPrimitives.ReadInt32LittleEndian(update.Slice(offset + 1, 4)) != targetRva)
            throw new UnsupportedSignatureException($"ProgressControl.Update direct call at RVA 0x{callRva:X} differs from the pinned target.");
    }
}
