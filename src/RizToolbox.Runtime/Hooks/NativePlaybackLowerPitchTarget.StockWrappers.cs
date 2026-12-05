using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace RizToolbox.Runtime.Hooks;

internal sealed partial class NativePlaybackLowerPitchTarget
{
    private sealed record StockWrapper(uint Rva, uint CacheRva, uint NameRva, int Length,
        int LoadOffset, int NameOffset, int TailOffset, string ResolverName, string Sha256);

    private sealed record StockAudioLayout(StockWrapper Pitch, StockWrapper Scheduled, StockWrapper Time,
        string ScheduleSecondUnwind, string ScheduleTailUnwind)
    {
        internal static StockAudioLayout Select(string fingerprint) => fingerprint switch
        {
            NativeFirstInstallImageProfile.Steam25977441 => Steam25977441,
            NativeFirstInstallImageProfile.Steam27110683 => Steam27110683,
            _ => throw new UnsupportedSignatureException("This stock image has no fixed lower audio wrapper profile.")
        };

        private static readonly StockAudioLayout Steam25977441 = new(
            PitchAt(0x15117c0, 0x1fb0650, "7f6d92b57a6420bd4fa11ecc508c0aaec5dca9f1dfd784cbd826e42ebbc2ea07"),
            ScheduledAt(0x15116d0, 0x1fb0660, "a85d60f8b5c097c377d0b998c4ea6bd90ce2a51f0b7226b8612ffa1cc2582cef"),
            TimeAt(0x1511c00, 0x1fb0688, "af9ed985ff99f5f8b1c58c0ca92ea565a2de6cac11381c9147dd8cccc4763b63"),
            "2105020005680200d0165101e5165101c850ce01", "21000000d0165101e5165101c850ce01");

        private static readonly StockAudioLayout Steam27110683 = new(
            PitchAt(0x15118f0, 0x1fb0690, "65e56effc1bc711b389593e55be2ed3d0deb943b025dd1ccdff00a7972e2e35c"),
            ScheduledAt(0x1511800, 0x1fb06a0, "2bb01a8df104312aa302b109ecedb20fcd8bc9479c966fa512ca620d9a2ca4a4"),
            TimeAt(0x1511d30, 0x1fb06c8, "3762f23fb1908eea84a096ff31a3b41d323e7259faaf26cdee8bcf9d98a656e2"),
            "21050200056802000018510115185101c850ce01", "210000000018510115185101c850ce01");

        private static StockWrapper PitchAt(uint rva, uint cache, string hash)
            => new(rva, cache, 0x1855030, 80, 6, 0x1d, 0x40,
                "UnityEngine.AudioSource::SetPitch(UnityEngine.AudioSource,System.Single)", hash);

        private static StockWrapper ScheduledAt(uint rva, uint cache, string hash)
            => new(rva, cache, 0x18550d0, 96, 0xe, 0x26, 0x49, "UnityEngine.AudioSource::Play(System.Double)", hash);

        private static StockWrapper TimeAt(uint rva, uint cache, string hash)
            => new(rva, cache, 0x18551b8, 80, 6, 0x1d, 0x40, "UnityEngine.AudioSource::set_time(System.Single)", hash);
    }

    private static byte[] PinStockWrapper(PinnedImageFile file, StockWrapper wrapper, NativePlaybackSourceRole role,
        out NativePlaybackExecutableSeal.RangeSeal tail, out NativePlaybackExecutableSeal.RangeSeal resolverName)
    {
        var original = file.CanonicalBytes(wrapper.Rva, wrapper.Length);
        VerifyStockWrapperBody(original, wrapper, role);

        var text = Encoding.ASCII.GetBytes(wrapper.ResolverName + "\0");
        resolverName = file.CaptureCanonical(wrapper.NameRva, text.Length);
        if (resolverName.StartProtection != 2 || !resolverName.Bytes.AsSpan().SequenceEqual(text))
            throw new UnsupportedSignatureException("The fixed native audio resolver name or page differs.");

        // The source owner audits the patchable entry. The lower receipt keeps
        // responsibility for the live suffix containing the resolver edges.
        tail = file.CaptureCanonical(wrapper.Rva + 6, wrapper.Length - 6, executable: true);
        return original;
    }

    private static void VerifyStockWrapperBody(ReadOnlySpan<byte> original, StockWrapper wrapper, NativePlaybackSourceRole role)
    {
        if (original.Length != wrapper.Length
            || !Convert.ToHexString(SHA256.HashData(original)).Equals(wrapper.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new UnsupportedSignatureException("The fixed native audio wrapper differs from its pinned original: " + role);
        NativePlaybackSourcePrologue.ForRole(role).RequirePrefix(original);
        RequireRelative(original, wrapper.Rva, wrapper.LoadOffset, new byte[] { 0x48, 0x8b, 0x05 }, wrapper.CacheRva);
        RequireRelative(original, wrapper.Rva, wrapper.NameOffset, new byte[] { 0x48, 0x8d, 0x0d }, wrapper.NameRva);
        RequireRelative(original, wrapper.Rva, wrapper.NameOffset + 7, new byte[] { 0xe8 }, 0x265060);
        RequireRelative(original, wrapper.Rva, wrapper.NameOffset + 12, new byte[] { 0x48, 0x89, 0x05 }, wrapper.CacheRva);
        if (!original.Slice(wrapper.TailOffset, 3).SequenceEqual(new byte[] { 0x48, 0xff, 0xe0 }))
            throw new UnsupportedSignatureException("The fixed native audio wrapper lost its tail JMP.");
    }

    private static void RequireRelative(ReadOnlySpan<byte> original, uint rva, int offset, ReadOnlySpan<byte> opcode, uint target)
    {
        var actual = original.Slice(offset, opcode.Length + 4);
        if (!actual[..opcode.Length].SequenceEqual(opcode)
            || (long)rva + offset + actual.Length + BinaryPrimitives.ReadInt32LittleEndian(actual[opcode.Length..]) != target)
            throw new UnsupportedSignatureException("A fixed native audio resolver reference changed.");
    }

    private static void PinSingleRuntimeFunction(PinnedImageFile file, IntPtr module, uint begin, int length,
        uint unwind, ReadOnlySpan<byte> program, List<NativePlaybackExecutableSeal.RangeSeal> seals)
    {
        var start = IntPtr.Add(module, checked((int)begin));
        var function = RtlLookupFunctionEntry(unchecked((ulong)start.ToInt64()), out var image, IntPtr.Zero);
        if (function == IntPtr.Zero || image != unchecked((ulong)module.ToInt64()))
            throw new UnsupportedSignatureException("The fixed audio runtime function lost its pinned image owner.");
        var rf = file.CaptureCanonical(checked((uint)(function.ToInt64() - module.ToInt64())), 12);
        if (BinaryPrimitives.ReadUInt32LittleEndian(rf.Bytes) != begin
            || BinaryPrimitives.ReadUInt32LittleEndian(rf.Bytes.AsSpan(4)) != begin + length
            || BinaryPrimitives.ReadUInt32LittleEndian(rf.Bytes.AsSpan(8)) != unwind)
            throw new UnsupportedSignatureException("The fixed audio runtime-function extent or unwind RVA changed.");
        var uw = file.CaptureCanonical(unwind, program.Length);
        if (!uw.Bytes.AsSpan().SequenceEqual(program))
            throw new UnsupportedSignatureException("The fixed audio unwind program changed.");
        seals.Add(rf); seals.Add(uw);
    }
}
