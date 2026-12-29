using System.IO.Compression;
using System.Text.RegularExpressions;
using LocalLibrary;
using RizToolbox.Adapter;
using RizToolbox.Adapter.AudioContent;

namespace RizToolbox.SongPack;

// A song ZIP is a transport for one LOCAL manifest. No archive entry is
// extracted or used as a destination path. PreparedSong requests just the
// same simple asset names that it would read from an ordinary song folder.
internal static class SongArchive
{
    internal static PreparedSong Read(string source, out string id)
    {
        SongOutput.CheckPath(source);
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        // 32 MiB WAV, 16 MiB cover and at most 8 MiB of registered chart JSON,
        // with space for the manifest, compression overhead and ZIP directory.
        if (input.Length is < 1 or > 64L * 1024 * 1024)
            throw new InvalidDataException("A single-song ZIP must fit within 64 MiB.");
        using var archive = new ZipArchive(input, ZipArchiveMode.Read);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        var directories = new List<string>();
        string? prefix = null;
        var root = SongOutput.Library + "/";
        if (archive.Entries.Count > SongManifest.MaxCharts + 3 + root.Count(c => c == '/') + 1)
            throw new InvalidDataException("Too many entries for one LOCAL song ZIP.");
        foreach (var entry in archive.Entries)
        {
            var full = entry.FullName;
            var kind = (entry.ExternalAttributes >> 16) & 0xf000;
            var directory = full.EndsWith('/');
            if (full.Length == 0 || full.Contains('\\') || full.Contains('\0') || full.StartsWith('/')
                || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0
                || (kind != 0 && kind != (directory ? 0x4000 : 0x8000))
                || (!directory && (entry.ExternalAttributes & (int)FileAttributes.Directory) != 0))
                throw new InvalidDataException("Song ZIP entries must be plain, relative files or their parent folders.");
            if (!names.Add(full)) throw new InvalidDataException("Duplicate name in song ZIP, including a case-only duplicate.");
            if (directory)
            {
                if (entry.Length != 0) throw new InvalidDataException("Unexpected data in a song ZIP directory.");
                directories.Add(full);
                continue;
            }
            var start = full.LastIndexOf('/') + 1;
            prefix ??= full[..start];
            var name = full[start..];
            if (!full.AsSpan(0, start).SequenceEqual(prefix) || !SongManifest.ValidName(name)
                || !(name is "cover.png" or "song.wav" || name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("A LOCAL ZIP may contain one song only, with no other files.");
            entries.Add(name, entry);
        }
        if (prefix is null || !entries.ContainsKey("song.json") ||
            directories.Any(d => !prefix.StartsWith(d, StringComparison.Ordinal)))
            throw new InvalidDataException("Expected one song.json and its assets in the same ZIP folder.");
        if (prefix.Length == 0)
        {
            // Browsers append copy numbers to downloads. Only a flat ZIP takes
            // its ID from this name. Authors can still override it with -Id.
            var stem = Path.GetFileNameWithoutExtension(source);
            var original = Regex.Replace(stem, @" \([0-9]+\)\z", "");
            id = SongManifest.ValidName(original) ? original : stem;
        }
        else
        {
            var folder = prefix.StartsWith(root, StringComparison.Ordinal) ? prefix[root.Length..] : prefix;
            id = folder.TrimEnd('/');
            if (!SongManifest.ValidName(id) || folder.Length != id.Length + 1)
                throw new InvalidDataException("Use a single plain song folder or the game-relative path made by New-RizSong.");
        }

        byte[] ReadEntry(string name, int limit)
        {
            if (!entries.TryGetValue(name, out var entry))
                throw new InvalidDataException($"Missing song ZIP file: {name}.");
            if (entry.Length <= 0 || entry.Length > limit)
                throw new InvalidDataException($"{name} must be 1..{limit} bytes.");
            using var stream = entry.Open();
            var bytes = new byte[(int)entry.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1 || PngDecoder.Crc32(bytes) != entry.Crc32)
                throw new InvalidDataException($"Song ZIP checksum or length mismatch: {name}.");
            return bytes;
        }

        var result = PreparedSong.ReadAssets(ReadEntry);
        if (result.Files.Count != entries.Count)
            throw new InvalidDataException("A file in the song ZIP is not referenced by song.json.");
        return result;
    }
}
