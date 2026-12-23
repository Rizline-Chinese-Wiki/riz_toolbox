using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LocalLibrary;

// This file is also compiled into the offline author tool. Keep the folder
// contract independent of both the game and the plugin host.
internal sealed record SongManifest(string Title, string Artist, string ThemeColor, SongChart[] Charts, string Illustrator = "")
{
    internal const int MaxBytes = 65536;
    internal const int MaxCharts = 16;
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, MaxDepth = 8 };

    internal static bool ValidName(string? name) => name is { Length: > 0 and <= 64 }
        && Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9._-]*\z") && !name.EndsWith('.')
        && !Regex.IsMatch(name, @"\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|\z)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static SongManifest Read(ReadOnlySpan<byte> bytes, out uint rgb)
    {
        if (bytes.Length is < 1 or > MaxBytes) throw new InvalidDataException("song.json must be 1..65536 bytes.");
        if (bytes.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) bytes = bytes[3..];
        var pack = JsonSerializer.Deserialize<SongManifest>(bytes, Json);
        if (pack?.Charts is not { Length: >= 1 and <= MaxCharts })
            throw new InvalidDataException("song.json needs 1..16 charts.");
        if (!Text(pack.Title) || !Text(pack.Artist) || !Text(pack.Illustrator, empty: true))
            throw new InvalidDataException("Provide a title and artist. Credits must be at most 256 characters without controls.");
        if (pack.ThemeColor is not { Length: 7 } || pack.ThemeColor[0] != '#'
            || !uint.TryParse(pack.ThemeColor.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb))
            throw new InvalidDataException("themeColor must be #RRGGBB.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < pack.Charts.Length; ++i)
        {
            var chart = pack.Charts[i];
            if (chart is null || !ValidName(chart.Id) || !ids.Add(chart.Id))
                throw new InvalidDataException($"charts[{i}].id must be a distinct plain ID.");
            if (!ValidName(chart.File) || !chart.File.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                || chart.File.Equals("song.json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"charts[{i}].file must name a chart JSON in the same folder.");
            if (!Text(chart.Name) || !Text(chart.Designer))
                throw new InvalidDataException($"charts[{i}] needs a name and designer of 1..256 characters without controls.");
            if (chart.DifficultyIndex is < 0 or > 2 || !float.IsFinite(chart.Rating) || chart.Rating is < 0 or > 1000)
                throw new InvalidDataException($"charts[{i}] needs difficultyIndex 0..2 and rating 0..1000.");
            if (chart.Level is { } level && !Regex.IsMatch(level, @"\A[0-9]{1,2}\+?\z", RegexOptions.CultureInvariant))
                throw new InvalidDataException($"charts[{i}].level must be a short display level such as \"5\" or \"12+\".");
            if (chart.MaxHit is < 1 or > 1_000_000 || chart.MaxScore is < 1 or > 1_000_000_000)
                throw new InvalidDataException($"charts[{i}] needs authored maxHit (1..1000000) and maxScore (1..1000000000).");
        }
        return pack;
    }

    private static bool Text(string? value, bool empty = false) => value is not null && value.Length <= 256
        && (empty || !string.IsNullOrWhiteSpace(value)) && !value.Any(char.IsControl);
}

internal sealed record SongChart(string Id, string Name, string File, int DifficultyIndex, string Designer,
    int MaxHit, int MaxScore, float Rating = 0, string? Level = null);
