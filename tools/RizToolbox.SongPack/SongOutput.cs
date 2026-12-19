using System.IO.Compression;
using LocalLibrary;
using RizToolbox.Adapter.AudioContent;

namespace RizToolbox.SongPack;

internal static class SongOutput
{
    internal const string Library = "BepInEx/RizToolbox/plugin-storage/storage/plugin-sample.local-library/data/Charts";

    // Walk from the root both for existing input files and for destinations
    // whose last directories do not exist yet.
    internal static void CheckPath(string path)
    {
        var full = Path.GetFullPath(path);
        var chain = new Stack<string>();
        for (string? part = full; part != null; part = Path.GetDirectoryName(part)) chain.Push(part);
        foreach (var part in chain)
        {
            try
            {
                if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException($"Linked paths are not supported: {part}");
            }
            catch (FileNotFoundException) { break; }
            catch (DirectoryNotFoundException) { break; }
        }
    }

    private static string FreshDestination(string path)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        CheckPath(path);
        if (Path.Exists(path)) throw new IOException($"Already exists. Pick a different ID or output path: {path}");
        var parent = Path.GetDirectoryName(path) ?? throw new ArgumentException("Choose a directory below the volume root.");
        Directory.CreateDirectory(parent);
        CheckPath(parent);
        return path;
    }

    internal static string Archive(PreparedSong song, string path, string id)
        => ArchiveFiles(path, song.Files.Select(pair => ($"{Library}/{id}/{pair.Key}", pair.Value)));

    internal static string ArchiveFiles(string path, IEnumerable<(string Name, byte[] Bytes)> files)
    {
        if (!string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("-ArchivePath must end with .zip.");
        path = FreshDestination(path);
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp");
        using var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (name, payload) in files)
                {
                    using var item = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
                    item.Write(payload);
                }
            }
            stream.Dispose();
            File.Move(temp, path, overwrite: false);
            return path;
        }
        catch
        {
            stream.Dispose();
            File.Delete(temp);
            throw;
        }
    }

    internal static string Folder(PreparedSong song, string target, string id)
    {
        target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        if (Path.GetFileName(target) != id)
            throw new InvalidDataException("The output folder name must be the selected song ID.");
        target = FreshDestination(target);
        // A dot-prefixed staging name is not a LocalLibrary song ID. Publish
        // the complete set once. Never overlay an existing song directory.
        var temp = Path.Combine(Path.GetDirectoryName(target)!, $".{Guid.NewGuid():N}.tmp");
        Directory.CreateDirectory(temp);
        var created = new List<string>();
        try
        {
            CheckPath(temp);
            foreach (var (name, payload) in song.Files)
            {
                var path = Path.Combine(temp, name);
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                created.Add(path);
                output.Write(payload);
            }
            Directory.Move(temp, target);
            return target;
        }
        catch
        {
            CheckPath(temp);
            foreach (var file in created) File.Delete(file);
            Directory.Delete(temp, recursive: false);
            throw;
        }
    }

    internal static (string Id, string Path) Deploy(PreparedSong song, string game, string id, bool keepBoth)
    {
        game = Path.GetFullPath(game);
        foreach (var relative in new[] { "BepInEx/plugins/RizToolbox/RizToolbox.Loader.dll",
            "BepInEx/RizToolbox/mods/sample.local-library/LocalLibrary.dll",
            "BepInEx/RizToolbox/mods/sample.local-library/plugin.json" })
        {
            var required = Path.Combine(game, relative);
            CheckPath(required);
            if (!File.Exists(required)) throw new InvalidDataException($"Install the framework and LOCAL Folders demo first. Missing {relative}.");
        }
        var library = Path.Combine(game, Library);
        CheckPath(library);
        var bytes = song.RetainedBytes;
        var items = song.Items;
        var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(library))
        {
            foreach (var sibling in Directory.EnumerateFileSystemEntries(library))
            {
                var name = Path.GetFileName(sibling);
                occupied.Add(name);
                if (!keepBoth && name.Equals(id, StringComparison.OrdinalIgnoreCase))
                    throw new IOException($"The library already contains {name}. Use another -Id or -KeepBoth.");
                if (!SongManifest.ValidName(name) || !Directory.Exists(sibling)) continue;
                CheckPath(sibling);
                if (!File.Exists(Path.Combine(sibling, "song.json"))) continue;
                PreparedSong existing;
                try { existing = PreparedSong.Read(sibling, estimateOnly: true); }
                catch (Exception error) when (error is InvalidDataException or FileNotFoundException or DirectoryNotFoundException)
                {
                    // The live folder provider also isolates bad songs. Report
                    // them instead of treating their estimate as a guarantee.
                    song.Warnings.Add($"Not counted in the library estimate: {name}. {error.Message}");
                    continue;
                }
                bytes = checked(bytes + existing.RetainedBytes);
                items = checked(items + existing.Items);
            }
        }
        // Include all valid siblings so the reported total is independent of enumeration order.
        if (bytes > LocalContentFormat.MaximumOwnerBytes || items > LocalContentFormat.MaximumOwnerItems)
            throw new InvalidDataException($"This library would need {items} assets and {bytes} retained bytes. "
                + $"The provider permits {LocalContentFormat.MaximumOwnerItems} assets and {LocalContentFormat.MaximumOwnerBytes} bytes. "
                + "Use -ArchivePath to save this song separately.");
        // Reserve nothing on disk until the complete song has passed validation.
        // Folder still refuses to overwrite if a second writer wins the race.
        var chosen = id;
        for (long index = 2; keepBoth && occupied.Contains(chosen); index++)
        {
            var suffix = "-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            chosen = id[..Math.Min(id.Length, 64 - suffix.Length)] + suffix;
        }
        if (!SongManifest.ValidName(chosen)) throw new InvalidDataException("Invalid LOCAL song ID.");
        return (chosen, Folder(song, Path.Combine(library, chosen), chosen));
    }
}
