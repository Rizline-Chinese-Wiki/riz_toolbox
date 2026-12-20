using System.Text.Json;
using System.Text.Json.Nodes;

namespace RizToolbox.Creator;

internal static partial class Program
{
    private static readonly string[] SongExtensions = [".ogg", ".flac", ".mp3", ".wav"];
    private static readonly string[] ChartSlots = ["easy", "hard", "insane"];

    // These are author inputs only. Neither a downloaded manifest nor a ZIP
    // selects an encoder or an input path in the Player.
    private static string LocalAudio(string path)
    {
        path = Ordinary(path);
        Require(File.Exists(path) && SongExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase),
            "Choose an existing local OGG, FLAC, MP3 or WAV file.");
        return path;
    }

    private static string? SongAudio(string source, string? selected, bool mono)
    {
        if (selected != null) return LocalAudio(selected);
        var names = SongExtensions.Select(ext => "music" + ext).Prepend("song.wav")
            .Where(name => File.Exists(Path.Combine(source, name))).ToArray();
        Require(names.Length != 0, "Supply song.wav (PCM16), music.ogg, music.flac, music.mp3, music.wav or use --audio <file>.");
        Require(names.Length == 1, $"Multiple audio files found ({string.Join(", ", names)}). Select one with --audio <file>.");
        // Keep the direct PCM16 path byte-for-byte, without an FFmpeg dependency.
        if (!mono && names[0] == "song.wav") return null;
        return LocalAudio(Path.Combine(source, names[0]));
    }

    private static void CreateSong(string path, string? layout, string? audio)
    {
        var slots = layout?.ToLowerInvariant().Split(',', StringSplitOptions.TrimEntries);
        if (slots != null)
            Require(slots.All(slot => ChartSlots.Contains(slot)) && slots.Distinct().Count() == slots.Length,
                "List each difficulty at most once, for example --charts easy,hard,insane.");
        var input = audio == null ? null : LocalAudio(audio);
        var sample = Tool("samples/LocalLibrary/Charts/tide-signal");
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(sample, "song.json")))!;
        var chart = manifest["charts"]![0]!;
        var files = new List<string>();
        if (slots is null) files.Add(chart["file"]!.GetValue<string>());
        else
        {
            var charts = new JsonArray();
            foreach (var slot in slots)
            {
                var entry = chart.DeepClone();
                entry["id"] = slot;
                entry["name"] = char.ToUpperInvariant(slot[0]) + slot[1..];
                entry["difficultyIndex"] = Array.IndexOf(ChartSlots, slot);
                entry["file"] = slot + ".json";
                charts.Add(entry);
                files.Add(slot + ".json");
            }
            manifest["charts"] = charts;
        }
        Directory.CreateDirectory(path);
        File.Copy(input ?? Path.Combine(sample, "song.wav"), Path.Combine(path,
            input == null ? "song.wav" : "music" + Path.GetExtension(input).ToLowerInvariant()));
        File.Copy(Path.Combine(sample, "cover.png"), Path.Combine(path, "cover.png"));
        foreach (var file in files) File.Copy(Path.Combine(sample, "chart.json"), Path.Combine(path, file));
        using var output = File.Open(Path.Combine(path, "song.json"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(output, manifest, new JsonSerializerOptions { WriteIndented = true });
    }
}
