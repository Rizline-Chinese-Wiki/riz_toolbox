using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using RizToolbox.Adapter.AudioContent;

namespace RizToolbox.SongPack;

// Conversion is opt-in. Without -Audio the exact authored WAV is validated
// and copied byte for byte. The manifest cannot launch an external command.
internal static class AudioConversion
{
    private const string Formats = "wav,flac,mp3,ogg";
    private static readonly int[] Rates = { 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000 };

    internal static (byte[] FileBytes, WaveLayout Audio) ConvertFile(string input, bool mono, long limit)
    {
        input = Path.GetFullPath(input);
        SongOutput.CheckPath(input);
        if (!File.Exists(input) || Path.GetExtension(input).ToLowerInvariant() is not (".wav" or ".flac" or ".mp3" or ".ogg"))
            throw new InvalidDataException("Use a local WAV, FLAC, MP3 or OGG file with -Audio.");
        var probe = Run("ffprobe", "-v", "error", "-protocol_whitelist", "file", "-format_whitelist", Formats,
            "-select_streams", "a:0", "-show_entries", "stream=channels,sample_rate:format=duration", "-of", "json", "-i", input);
        using var document = JsonDocument.Parse(probe);
        var root = document.RootElement;
        if (root.GetProperty("streams").GetArrayLength() != 1
            || !root.GetProperty("format").TryGetProperty("duration", out var value)
            || !double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            || !double.IsFinite(seconds) || seconds <= 0)
            throw new InvalidDataException("An audio stream with a known positive duration is required.");
        var stream = root.GetProperty("streams")[0];
        var channels = mono ? 1 : stream.GetProperty("channels").GetInt32();
        if (channels is not (1 or 2))
            throw new InvalidDataException("Use mono or stereo audio. Specify -Mono to downmix explicitly.");
        var sourceRate = int.Parse(stream.GetProperty("sample_rate").GetString()!, CultureInfo.InvariantCulture);
        // Leave space for the RIFF header and final encoder packet. Never
        // increase the sample rate just to fill the budget.
        bool Fits(int hz) => hz is >= 8000 and <= 192000 && hz <= sourceRate &&
            Math.Ceiling(hz * seconds) * channels * 2 + 4096 <= limit;
        var rate = Fits(sourceRate) ? sourceRate : Rates.FirstOrDefault(Fits);
        if (rate == 0)
            throw new InvalidDataException("The complete audio cannot fit the WAV and cover budget at 8 kHz or higher."
                + (channels == 2 ? " Try -Mono." : ""));
        var temp = Directory.CreateTempSubdirectory("riz-song-");
        var wav = Path.Combine(temp.FullName, "converted.wav");
        try
        {
            // The emergency encoder stop is above the accepted size. A capped
            // file always fails the size check and is never published.
            Run("ffmpeg", "-nostdin", "-hide_banner", "-n", "-v", "error", "-xerror",
                "-protocol_whitelist", "file", "-format_whitelist", Formats, "-threads", "1", "-i", input,
                "-map", "0:a:0", "-map_metadata", "-1", "-vn", "-sn", "-dn", "-filter_threads", "1",
                "-ar", rate.ToString(CultureInfo.InvariantCulture), "-ac", channels.ToString(CultureInfo.InvariantCulture),
                "-c:a", "pcm_s16le", "-bitexact", "-fs", (limit + 65536).ToString(CultureInfo.InvariantCulture), wav);
            if (new FileInfo(wav).Length > limit)
                throw new InvalidDataException("Encoded WAV exceeded the audio and cover budget. No truncated song will be written.");
            var bytes = File.ReadAllBytes(wav);
            using var buffer = new MemoryStream(bytes, writable: false);
            var pcm = WavDecoder.Inspect(buffer, LocalContentFormat.MaximumWaveBytes);
            if (pcm.Channels != channels || pcm.Frequency != rate || Math.Abs((double)pcm.SampleFrames / rate - seconds) > 0.5)
                throw new InvalidDataException("The converted PCM geometry or duration differs from the source.");
            return (bytes, pcm);
        }
        finally
        {
            File.Delete(wav);
            temp.Delete(recursive: false);
        }
    }

    private static string Run(string name, params string[] args)
    {
        var executable = name + (OperatingSystem.IsWindows() ? ".exe" : "");
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Where(Path.IsPathFullyQualified).Select(dir => Path.Combine(dir, executable)).FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("Install FFmpeg and ffprobe on PATH to use -Audio.");
        var info = new ProcessStartInfo(path)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        };
        foreach (var argument in args) info.ArgumentList.Add(argument);
        using var child = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {name}.");
        var output = child.StandardOutput.ReadToEndAsync();
        var error = child.StandardError.ReadToEndAsync();
        if (!child.WaitForExit(120000))
        {
            child.Kill();
            child.WaitForExit();
            throw new TimeoutException($"{name} could not finish this audio in two minutes.");
        }
        var message = error.GetAwaiter().GetResult().Trim();
        if (child.ExitCode != 0)
            throw new InvalidDataException($"{name} failed to read or convert the audio. {message[..Math.Min(500, message.Length)]}");
        return output.GetAwaiter().GetResult();
    }
}
