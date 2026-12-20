using System.Buffers;
using System.Security.Cryptography;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.AudioContent;

// An idle catalog retains the approved file identity and layout only. It
// owns neither an open file nor an array of samples. Recheck the exact bytes
// before a new run. A retry retains the original open file across withdrawal.
internal sealed class IndexedWave
{
    private readonly ContentFileAccess _files;
    private readonly string _owner;
    private readonly ContentFile _file;
    private readonly byte[] _digest;
    internal WaveLayout Layout { get; }
    internal string ContentDigest => Convert.ToHexString(_digest);

    internal IndexedWave(ContentFileAccess files, string owner, ContentFile file, CancellationToken token,
        ContentFileAccess? playbackFiles = null)
    {
        // Background indexing uses a snapshot. Opening a new playback lease
        // must consult the current host approval again, even after a reload.
        _files = playbackFiles ?? files;
        _owner = owner;
        _file = file;
        using var input = files.OpenWave(owner, file, token);
        Layout = WavDecoder.Inspect(input, file.MaximumBytes, token);
        _digest = Digest(input, token);
    }

    private static byte[] Digest(Stream input, CancellationToken token)
    {
        input.Position = 0;
        var buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int count;
            while ((count = input.Read(buffer, 0, 65536)) > 0)
            {
                token.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, count);
            }
            token.ThrowIfCancellationRequested();
            return hash.GetHashAndReset();
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    internal Playback Open(CancellationToken token)
    {
        var input = _files.OpenWave(_owner, _file, token);
        try
        {
            if (WavDecoder.Inspect(input, _file.MaximumBytes, token) != Layout
                || !_digest.AsSpan().SequenceEqual(Digest(input, token)))
                throw new InvalidDataException("Song audio changed since registration. Refresh the LOCAL library.");
            return new Playback(this, input);
        }
        catch { input.Dispose(); throw; }
    }

    internal sealed class Playback
    {
        // Unity SetData takes the offset in sample frames, not scalar values.
        // One buffer is reused synchronously. Never pad the tail or wrap it
        // past the end of the newly created clip.
        internal const int BlockSamples = 256 * 1024;
        private readonly FileStream _input;
        private int _references = 1;
        private bool _reading;
        internal IndexedWave Source { get; }
        internal bool Closed => _references == 0;
        internal Playback(IndexedWave source, FileStream input) => (Source, _input) = (source, input);

        internal Playback Retain(IndexedWave source)
        {
            if (!ReferenceEquals(Source, source) || Closed) throw new InvalidOperationException("Wrong or closed LOCAL audio revision.");
            _references = checked(_references + 1);
            return this;
        }

        internal void Release()
        {
            if (Closed) throw new ObjectDisposedException(nameof(Playback));
            if (--_references == 0) _input.Dispose();
        }

        internal void Upload(Action<float[], int> consume)
        {
            ArgumentNullException.ThrowIfNull(consume);
            if (Closed || _reading) throw new InvalidOperationException("Audio upload requires an idle retained file.");
            _reading = true;
            Retain(Source);
            try
            {
                var layout = Source.Layout;
                _input.Position = layout.DataAt;
                var samples = new float[Math.Min(BlockSamples, layout.DataBytes / 2)];
                var bytes = new byte[samples.Length * 2];
                var frame = 0;
                while (frame < layout.SampleFrames)
                {
                    var count = Math.Min(BlockSamples, checked((layout.SampleFrames - frame) * layout.Channels));
                    if (samples.Length != count) samples = new float[count];
                    var block = bytes.AsSpan(0, count * 2);
                    WavDecoder.ReadBlock(_input, block);
                    WavDecoder.DecodeSamples(block, samples);
                    consume(samples, frame);
                    frame += count / layout.Channels;
                }
            }
            finally { _reading = false; Release(); }
        }
    }
}
