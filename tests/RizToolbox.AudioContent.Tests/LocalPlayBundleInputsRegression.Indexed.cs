using System.Buffers.Binary;
using RizToolbox.Adapter.AudioContent;
using RizToolbox.Sdk;
using static Assert;

internal static partial class LocalPlayBundleInputsRegression
{
    private static void IndexedLifetime()
    {
        using var f = new RealCatalog(Wav());
        var playback = f.Request.Playback!;
        using var inputs = LocalPlayBundleInputs.CaptureBorrowing(f.Main, f.Request, f.Descriptor);
        f.Request.Dispose();
        f.Provider.Dispose(); f.Selection.Dispose(); f.Catalog.Dispose(); f.Content.Dispose();
        using var retry = inputs.Request.Retain();
        Check(ReferenceEquals(playback, retry.Playback));
        Throws<InvalidOperationException>(() => _ = inputs.Audio);
        Equal(4, inputs.AudioLayout.SampleFrames);
        Equal(4L * sizeof(float) + 4 + 1024, inputs.EstimatedNativeUploadBytes);
        CheckUpload(inputs);
        inputs.Dispose();
        Check(!playback.Closed);
        using var again = LocalPlayBundleInputs.CaptureBorrowing(f.Main, retry, f.Descriptor);
        retry.Dispose();
        CheckUpload(again);
        using var child = again.Fork();
        Check(ReferenceEquals(again.Chart, child.Chart));
        Check(!ReferenceEquals(again.Request, child.Request));
        Check(ReferenceEquals(playback, child.Request.Playback));
        again.Dispose();
        Equal(1, f.Catalog.PreparedRequestCount);
        Check(!playback.Closed);
        CheckUpload(child);
        CheckUpload(child);
        child.Dispose();
        Check(playback.Closed);
        Throws<InvalidOperationException>(() => playback.Upload((_, _) => { }));
        Equal(0, f.Catalog.PreparedRequestCount);
        using var writable = File.Open(f.AudioPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        static void CheckUpload(LocalPlayBundleInputs source)
        {
            int blocks = 0;
            source.UploadAudio((values, offset) =>
            {
                Equal(0, offset); Equal(4, values.Length);
                Equal(-1f, values[0]); Equal(32767f / 32768, values[^1]);
                ++blocks;
            });
            Equal(1, blocks);
        }
    }

    private static void IndexedReplacement()
    {
        using var f = new RealCatalog(Wav());
        f.Request.Dispose();
        var timestamp = File.GetLastWriteTimeUtc(f.AudioPath);
        var changed = Wav(); changed[^1] ^= 1;
        File.WriteAllBytes(f.AudioPath, changed);
        File.SetLastWriteTimeUtc(f.AudioPath, timestamp);
        Equal(ErrorCode.ContentInvalid, f.Catalog.Prepare(f.Selection).Error!.Code);
        Equal(0, f.Catalog.PreparedRequestCount);
        File.Delete(f.AudioPath);
        Equal(ErrorCode.ContentInvalid, f.Catalog.Prepare(f.Selection).Error!.Code);
        File.WriteAllBytes(f.AudioPath, Wav());
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        Equal(ErrorCode.Cancelled, f.Catalog.Prepare(f.Selection, cancelled.Token).Error!.Code);
        Equal(0, f.Catalog.PreparedRequestCount);
        using var fresh = Need(f.Catalog.Prepare(f.Selection));
        Check(!ReferenceEquals(fresh.Playback, f.Request.Playback));
        using var other = new RealCatalog(Wav());
        Throws<InvalidOperationException>(() => fresh.Playback!.Retain(other.Request.Playback!.Source));
    }

    private static byte[] Stereo(int frames)
    {
        var wave = new byte[44 + 4 * frames];
        Wav().AsSpan(0, 44).CopyTo(wave);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4), wave.Length - 8);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(22), 2);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24), 44100);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), 44100 * 4);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(32), 4);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(40), wave.Length - 44);
        return wave;
    }

    private static void IndexedBlocks()
    {
        const int block = IndexedWave.Playback.BlockSamples;
        var wave = Stereo(block + 1);
        for (int i = 0; i < (wave.Length - 44) / 2; ++i)
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(44 + i * 2), unchecked((short)(i * 31 + (i >> 12))));
        using var f = new RealCatalog(wave);
        using var inputs = LocalPlayBundleInputs.CaptureBorrowing(f.Main, f.Request, f.Descriptor);
        Equal(block + 1, inputs.AudioLayout.SampleFrames);
        Equal(2, inputs.AudioLayout.Channels);
        Throws<IOException>(() => inputs.UploadAudio((_, frame) =>
        {
            if (frame != 0) throw new IOException("Second block refused");
            Throws<InvalidOperationException>(() => inputs.UploadAudio((_, _) => { }));
        }));
        int count = 0, next = 0;
        float[]? first = null;
        inputs.UploadAudio((values, frame) =>
        {
            Equal(next, frame * 2);
            Equal(count < 2 ? block : 2, values.Length);
            if (count == 0) first = values;
            if (count == 1) Check(ReferenceEquals(first, values));
            foreach (var value in values)
                Equal(BinaryPrimitives.ReadInt16LittleEndian(wave.AsSpan(44 + 2 * next++)) / 32768f, value);
            ++count;
        });
        Equal(3, count); Equal(2 * block + 2, next);
    }

    private static void IndexedLimits()
    {
        var wave = Stereo(44100 * 120);
        Throws<InvalidDataException>(() => WavDecoder.Decode(wave));
        using var f = new RealCatalog(wave);
        using var inputs = LocalPlayBundleInputs.CaptureBorrowing(f.Main, f.Request, f.Descriptor);
        Equal(44100 * 120, inputs.AudioLayout.SampleFrames);
        Check(inputs.EstimatedNativeUploadBytes > WavDecoder.MaximumDecodedBytes);
        Check(inputs.EstimatedNativeUploadBytes < LocalContentFormat.MaximumUploadBytes);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        Throws<OperationCanceledException>(() => f.Request.Playback!.Source.Open(cancelled.Token));
        using var input = new MemoryStream(wave);
        Throws<InvalidDataException>(() => WavDecoder.Inspect(input, wave.Length - 1));
        Throws<InvalidDataException>(() => WavDecoder.Inspect(input, LocalContentFormat.MaximumWaveBytes + 1));
    }
}
