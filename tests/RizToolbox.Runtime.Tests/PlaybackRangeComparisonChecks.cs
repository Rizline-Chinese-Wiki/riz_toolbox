using System.Runtime.InteropServices;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

internal static class PlaybackRangeComparisonChecks
{
    internal static readonly (string Name, Action Run)[] Cases =
    {
        ("sealed playback ranges accept exact bytes and reread every call", CompareCurrentBytes),
        ("a detected mismatch cannot become a successful reread", ChangedBeforeDiagnostic)
    };

    private static void CompareCurrentBytes()
    {
        foreach (int length in new[] { 0, 1, 15, 16, 65, 4095, 4096, 4097, 8192, 8211 })
        {
            var expected = new byte[length];
            new Random(851).NextBytes(expected);
            var address = Marshal.AllocHGlobal(Math.Max(1, length));
            try
            {
                Marshal.Copy(expected, 0, address, length);
                if (!NativePlaybackExecutableSeal.RangeSeal.TryMatchSealedRange(address, expected, out var offset, out var window)
                    || offset != -1 || window != string.Empty)
                    throw new InvalidOperationException($"Incorrect matching result for {length} bytes.");

                foreach (var index in new[] { 0, 15, 4089, 4095, 4096, length - 1 }.Distinct().Where(i => i >= 0 && i < length))
                {
                    var changed = (byte)(expected[index] ^ 1);
                    var observed = expected.AsSpan(index, Math.Min(16, length - index)).ToArray();
                    observed[0] = changed;
                    Marshal.WriteByte(address, index, changed);
                    if (NativePlaybackExecutableSeal.RangeSeal.TryMatchSealedRange(address, expected, out offset, out window)
                        || offset != index || window != Convert.ToHexString(observed))
                        throw new InvalidOperationException($"Incorrect mismatch at {index} of {length} bytes.");
                    Marshal.WriteByte(address, index, expected[index]);
                }
            }
            finally { Marshal.FreeHGlobal(address); }
        }
    }

    private static void ChangedBeforeDiagnostic()
    {
        var bytes = new byte[4098];
        try { NativePlaybackExecutableSeal.RangeSeal.LocateObservedMismatch(bytes, bytes, out _); }
        catch (UnsupportedSignatureException) { return; }
        throw new InvalidOperationException("A mismatch disappeared between observation and the diagnostic reread.");
    }
}
