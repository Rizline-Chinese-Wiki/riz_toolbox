using System.Buffers.Binary;

namespace RizToolbox.Adapter.AudioContent;

internal sealed record PcmAudio(int SampleFrames,int Channels,int Frequency,float[] Samples)
{ internal long EstimatedBytes=>(long)Samples.Length*sizeof(float); }
internal readonly record struct WaveLayout(int DataAt, int DataBytes, int Channels, int Frequency)
{
    internal int SampleFrames => DataBytes / (sizeof(short) * Channels);
    internal long DecodedBytes => (long)DataBytes * 2;
}

internal static class WavDecoder
{
    internal const int MaximumDecodedBytes = 32 * 1024 * 1024;

    internal static PcmAudio Decode(byte[] bytes, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (bytes is null) throw new InvalidDataException("No PCM16 file.");
        using var input = new MemoryStream(bytes, writable: false);
        var layout = Inspect(input, LocalContentFormat.MaximumFileBytes, token);
        if (layout.DecodedBytes > MaximumDecodedBytes) throw new InvalidDataException("PCM exceeds its decoded budget.");
        var samples = new float[layout.DataBytes / 2];
        DecodeSamples(bytes.AsSpan(layout.DataAt, layout.DataBytes), samples, token);
        return new(layout.SampleFrames, layout.Channels, layout.Frequency, samples);
    }

    // PCM16 has no per-sample invalid bit patterns. Validate its complete RIFF
    // structure and alignment without allocating or retaining the sample data.
    internal static WaveLayout Inspect(Stream input, int limit, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (limit < 1 || limit > LocalContentFormat.MaximumWaveBytes || !input.CanSeek ||
            input.Length < 44 || input.Length > limit)
            throw new InvalidDataException("Only bounded, seekable PCM16 RIFF/WAVE files are supported.");
        input.Position = 0;
        Span<byte> header = stackalloc byte[16];
        ReadBlock(input, header[..12]);
        if (!Tag(header, "RIFF") || !Tag(header[8..], "WAVE") || U32(header[4..]) != input.Length - 8)
            throw new InvalidDataException("RIFF/WAVE file size or signature differs from its declaration.");
        int channels = 0, frequency = 0, dataAt = -1, dataLength = 0;
        while (input.Position < input.Length)
        {
            token.ThrowIfCancellationRequested();
            if (input.Length - input.Position < 8) throw new InvalidDataException("Truncated WAV chunk header.");
            ReadBlock(input, header[..8]);
            var size = U32(header[4..]);
            var next = input.Position + size + (size & 1);
            if (next > input.Length) throw new InvalidDataException("WAV chunk or padding exceeds its file.");
            if (Tag(header, "fmt "))
            {
                if (channels != 0 || size != 16) throw new InvalidDataException("Exactly one 16-byte PCM format chunk is required.");
                ReadBlock(input, header);
                channels = U16(header[2..]);
                var hz = U32(header[4..]);
                var align = U16(header[12..]);
                if (U16(header) != 1 || U16(header[14..]) != 16 || channels is < 1 or > 2
                    || hz is < 8000 or > 192000 || align != channels * 2 || U32(header[8..]) != hz * align)
                    throw new InvalidDataException("Only PCM16 mono/stereo WAV at 8..192 kHz is supported.");
                frequency = (int)hz;
            }
            else if (Tag(header, "data"))
            {
                if (dataAt != -1) throw new InvalidDataException("Multiple WAV data chunks are unsupported.");
                dataAt = checked((int)input.Position);
                dataLength = checked((int)size);
            }
            input.Position = next;
        }
        if (channels == 0 || dataAt < 0 || dataLength <= 0 || dataLength % (channels * 2) != 0)
            throw new InvalidDataException("WAV has missing or unaligned sample data.");
        token.ThrowIfCancellationRequested();
        return new(dataAt, dataLength, channels, frequency);
    }

    internal static void ReadBlock(Stream input, Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            var count = input.Read(buffer);
            if (count == 0) throw new InvalidDataException("Truncated WAV file.");
            buffer = buffer[count..];
        }
    }

    internal static void DecodeSamples(ReadOnlySpan<byte> bytes, Span<float> samples, CancellationToken token = default)
    {
        if (bytes.Length != samples.Length * 2L) throw new InvalidDataException("Incomplete PCM16 sample block.");
        for (var i = 0; i < samples.Length; ++i)
        {
            if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes[(i * 2)..]) / 32768f;
        }
        token.ThrowIfCancellationRequested();
    }

    private static bool Tag(ReadOnlySpan<byte> bytes, string tag) =>
        bytes[0] == tag[0] && bytes[1] == tag[1] && bytes[2] == tag[2] && bytes[3] == tag[3];
    private static ushort U16(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);
    private static uint U32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32LittleEndian(bytes);
}
