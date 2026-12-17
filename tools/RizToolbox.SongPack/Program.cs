using System.Text.Json;
using LocalLibrary;

namespace RizToolbox.SongPack;

internal static class Program
{
    // The PowerShell entry point resolves paths relative to the caller.
    // The source manifest never supplies destinations, programs or options.
    public static int Main(string[] args)
    {
        try
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < args.Length; i += 2)
            {
                if (i + 1 == args.Length || args[i] is not ("--source" or "--id" or "--audio" or "--mono" or "--folder" or "--archive" or "--game")
                    || string.IsNullOrWhiteSpace(args[i + 1]) || !options.TryAdd(args[i], args[i + 1]))
                    throw new ArgumentException("Expected a source folder and distinct option/value pairs.");
            }
            if (!options.TryGetValue("--source", out var source))
                throw new ArgumentException("Provide --source with a LOCAL song folder.");
            source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
            var folder = options.GetValueOrDefault("--folder");
            var archive = options.GetValueOrDefault("--archive");
            var game = options.GetValueOrDefault("--game");
            var audio = options.GetValueOrDefault("--audio");
            var mono = options.ContainsKey("--mono");
            if (mono && audio is null) throw new ArgumentException("Use -Mono with -Audio to explicitly convert audio.");
            if (new[] { folder, archive, game }.Count(x => x != null) > 1)
                throw new ArgumentException("Choose one output destination.");
            var id = options.GetValueOrDefault("--id") ?? Path.GetFileName(
                folder == null ? source : Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
            if (!SongManifest.ValidName(id))
                throw new InvalidDataException("Use -Id with 1..64 letters, digits, dots, dashes or underscores, starting with a letter or digit.");
            var song = PreparedSong.Read(source, audio, mono);
            string? destination = null;
            if (folder != null) destination = SongOutput.Folder(song, folder, id);
            if (archive != null) destination = SongOutput.Archive(song, archive, id);
            if (game != null) destination = SongOutput.Deploy(song, game, id);
            var result = new
            {
                id, title = song.Manifest.Title, artist = song.Manifest.Artist, charts = song.Charts,
                audio = song.Audio, cover = song.Cover, retainedBytes = song.RetainedBytes, uploadBytes = song.UploadBytes,
                registeredItems = song.Items, files = song.Files.Count,
                action = archive != null ? "archive" : game != null ? "deploy" : folder != null ? "folder" : "check",
                destination, warnings = song.Warnings
            };
            Console.WriteLine(JsonSerializer.Serialize(result));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }
}
