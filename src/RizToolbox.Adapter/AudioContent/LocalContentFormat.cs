namespace RizToolbox.Adapter.AudioContent;

// The standalone song packer links the same bounded CPU readers. No host,
// native method or session state is needed to validate a folder offline.
internal static class LocalContentFormat
{
    internal const int MaximumFileBytes = 16 * 1024 * 1024;
    internal const int MaximumWaveBytes = 32 * 1024 * 1024;
    internal const int WaveIndexBytes = 2048;
    internal const long MaximumUploadBytes = 64L * 1024 * 1024;
    internal const int MaximumOwnerItems = 32;
    internal const long MaximumOwnerBytes = 64L * 1024 * 1024;

    internal static PngDecoder.Image DecodeCover(byte[] bytes) =>
        PngDecoder.Decode(bytes, 2048, 2048 * 2048, MaximumOwnerBytes, MaximumFileBytes);
    internal static long UploadBytes(long audioBytes, PngDecoder.Image cover) =>
        checked(audioBytes + (long)cover.Width * cover.Height * 4 + 1024);
    internal static long CoverBytes(PngDecoder.Image cover) => checked((long)cover.Width * cover.Height * 16);
    internal static long ChartBytes(int bytes) => checked((long)bytes * 8);
}
