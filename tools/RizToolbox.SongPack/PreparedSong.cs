using LocalLibrary;
using RizToolbox.Adapter.AudioContent;

namespace RizToolbox.SongPack;

internal sealed class PreparedSong
{
    internal SongManifest Manifest { get; private init; } = null!;
    internal Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
    internal List<object> Charts { get; } = new();
    internal List<string> Warnings { get; } = new();
    internal object Audio { get; private set; } = null!;
    internal object Cover { get; private set; } = null!;
    internal long UploadBytes { get; private set; }
    internal long RetainedBytes { get; private set; }
    internal int Items => 2 + Manifest.Charts.Length;

    internal static PreparedSong Read(string source, string? audioPath = null, bool mono = false, bool estimateOnly = false)
    {
        SongOutput.CheckPath(source);
        return ReadAssets((name, limit) => ReadFile(Path.Combine(source, name), limit),
            estimateOnly ? Path.Combine(source, "song.wav") : null, audioPath, mono);
    }

    internal static PreparedSong ReadAssets(Func<string, int, byte[]> read, string? estimateWave = null,
        string? audioPath = null, bool mono = false)
    {
        var raw = read("song.json", SongManifest.MaxBytes);
        var pack = Inspect("song.json", () => SongManifest.Read(raw, out _));
        var result = new PreparedSong { Manifest = pack };
        result.Files.Add("song.json", raw);
        foreach (var chart in pack.Charts)
        {
            if (!result.Files.TryGetValue(chart.File, out var bytes))
            {
                if (result.Files.Keys.Contains(chart.File, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Use one spelling for chart file {chart.File}.");
                bytes = read(chart.File, ChartJsonValidator.MaximumBytes);
                result.Files.Add(chart.File, bytes);
            }
            var parsed = Inspect(chart.File, () => ChartJsonValidator.Validate(bytes));
            if (parsed.PlaybackLineError != null) throw new InvalidDataException($"{chart.File}: {parsed.PlaybackLineError}");
            if (parsed.Notes == 0) throw new InvalidDataException($"{chart.File}: at least one playable note is required.");
            result.Charts.Add(new { id = chart.Id, file = chart.File, name = chart.Name, bpm = parsed.Bpm,
                lines = parsed.Lines, notes = parsed.Notes, maxHit = chart.MaxHit, maxScore = chart.MaxScore });
            // Two difficulties may share a file, but receive distinct registrations.
            result.Reserve(LocalContentFormat.ChartBytes(bytes.Length), chart.File);
        }

        var cover = read("cover.png", LocalContentFormat.MaximumFileBytes);
        var image = Inspect("cover.png", () => LocalContentFormat.DecodeCover(cover));
        result.Cover = new { width = image.Width, height = image.Height };
        result.Files.Add("cover.png", cover);
        result.Reserve(LocalContentFormat.CoverBytes(image), "cover.png");

        WaveLayout pcm;
        long length;
        if (estimateWave != null)
        {
            // The deployment quota check never copies a neighbouring song.
            SongOutput.CheckPath(estimateWave);
            using var existing = File.OpenRead(estimateWave);
            pcm = Inspect("song.wav", () => WavDecoder.Inspect(existing, LocalContentFormat.MaximumWaveBytes));
            length = existing.Length;
        }
        else
        {
            byte[] wav;
            if (audioPath is null)
            {
                wav = read("song.wav", LocalContentFormat.MaximumWaveBytes);
                using var buffer = new MemoryStream(wav, writable: false);
                pcm = Inspect("song.wav", () => WavDecoder.Inspect(buffer, LocalContentFormat.MaximumWaveBytes));
            }
            else
            {
                var budget = LocalContentFormat.MaximumUploadBytes - LocalContentFormat.UploadBytes(0, image);
                var limit = Math.Min(LocalContentFormat.MaximumWaveBytes, budget / 2 + 44);
                (wav, pcm) = AudioConversion.ConvertFile(audioPath, mono, limit);
            }
            length = wav.Length;
            result.Files.Add("song.wav", wav);
        }
        result.UploadBytes = LocalContentFormat.UploadBytes(pcm.DecodedBytes, image);
        if (result.UploadBytes > LocalContentFormat.MaximumUploadBytes)
            throw new InvalidDataException("song.wav and cover.png exceed the 64 MiB upload limit. Use -Audio or a smaller cover.");
        result.Reserve(LocalContentFormat.WaveIndexBytes, "song.wav");
        result.Audio = new { sampleRate = pcm.Frequency, channels = pcm.Channels,
            seconds = Math.Round((double)pcm.SampleFrames / pcm.Frequency, 6), bytes = length, converted = audioPath != null };
        return result;
    }

    private void Reserve(long size, string file)
    {
        RetainedBytes = checked(RetainedBytes + size);
        if (RetainedBytes > LocalContentFormat.MaximumOwnerBytes || Items > LocalContentFormat.MaximumOwnerItems)
            throw new InvalidDataException($"{file}: song exceeds the retained LOCAL library budget. Reduce the cover or chart count.");
    }

    private static byte[] ReadFile(string path, int limit)
    {
        SongOutput.CheckPath(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length == 0 || file.Length > limit)
            throw new InvalidDataException($"{Path.GetFileName(path)} must be 1..{limit} bytes."
                + (Path.GetFileName(path) == "song.wav" ? " Use -Audio to convert it to bounded PCM16." : ""));
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        if (file.ReadByte() != -1) throw new InvalidDataException($"{path} changed during validation.");
        return bytes;
    }

    private static T Inspect<T>(string file, Func<T> read)
    {
        try { return read(); }
        catch (Exception error) when (error is InvalidDataException or System.Text.Json.JsonException
            or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException($"{file}: {error.Message}", error);
        }
    }
}
