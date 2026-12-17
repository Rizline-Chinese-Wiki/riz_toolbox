using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using RizToolbox.Sdk;

namespace LocalLibrary;

/// <summary>Publish one LOCAL song per Charts/&lt;id&gt;/song.json. The separate
/// tools.local-catalog browser owns selection, play requests and result UI.</summary>
public sealed class Plugin : IRizPlugin
{
    public PluginManifest Manifest { get; } = new("sample.local-library", new(0, 1, 0), new(1, 8, 0),
        MaxSdkExclusive: new(2, 0, 0), RequiredCapabilities: new[]
        {
            StorageCapabilityIds.Storage, GameLifecycleCapabilityIds.Lifecycle,
            AudioContentCapabilityIds.LocalContentBatch, AudioContentCapabilityIds.LocalCatalog
        });

    public void Enable(IPluginContext context)
    {
        T Get<T>(string id) where T : class
        {
            var lookup = context.GetService<T>(id);
            return lookup.Service ?? throw new InvalidOperationException(lookup.Error?.Message ?? id);
        }
        var library = new Library((IScopedPluginContext)context, Get<IPluginStorageService>(StorageCapabilityIds.Storage));
        var events = Get<IGameLifecycleService>(GameLifecycleCapabilityIds.Lifecycle)
            .Subscribe(change => library.Enter(change.Snapshot));
        if (!events.Success || events.Value is null) throw new InvalidOperationException(events.Error?.Message);
        library.Enter(events.Value.InitialSnapshot);
    }

    // All leases and the subscription belong to the activation scope.
    public void Disable() { }

    private sealed record Pack(string Title, string Artist, string ThemeColor, Chart[] Charts, string Illustrator = "");
    private sealed record Chart(string Id, string Name, string File, int DifficultyIndex, string Designer,
        int MaxHit, int MaxScore, float Rating = 0);
    private sealed record Published(PluginStorageEntry[] Files, LocalSongRequest Request, IPluginScope Assets,
        IPluginScope Listing, ILocalSongRegistration Song);

    private sealed class Library
    {
        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, MaxDepth = 8 };
        private readonly IScopedPluginContext _context;
        private readonly IPluginStorageService _storage;
        private readonly Dictionary<string, Published> _songs = new(StringComparer.Ordinal);
        private long _scannedScene = -1;

        internal Library(IScopedPluginContext context, IPluginStorageService storage)
            => (_context, _storage) = (context, storage);

        internal void Enter(GameLifecycleSnapshot state)
        {
            if (!state.ScenesAvailable || state.SceneGeneration == _scannedScene
                || state.Scene is not ("MainMenu" or "FakeMainMenu" or "LevelList")
                || state.RunId is not null && state.Phase != RunLifecyclePhase.Finished) return;
            _scannedScene = state.SceneGeneration;
            var listed = _storage.List(PluginStorageArea.Data);
            if (!listed.Success || listed.Value is null)
            {
                _context.Log.Log(LogLevel.Warning, "LOCAL scan failed. Keeping previous songs. " + listed.Error?.Message);
                return;
            }

            // A failed directory listing must never look like an empty library.
            var folders = listed.Value.Select(file => (file, path: file.Name.Split('/')))
                .Where(x => x.path.Length == 3 && x.path[0] == "Charts" && ValidName(x.path[1]))
                .GroupBy(x => x.path[1], x => x.file, StringComparer.Ordinal)
                .Where(group => group.Any(file => file.Name == $"Charts/{group.Key}/song.json"))
                .ToDictionary(group => group.Key, group => group.OrderBy(f => f.Name, StringComparer.Ordinal).ToArray(),
                    StringComparer.Ordinal);
            foreach (var id in _songs.Keys.Except(folders.Keys, StringComparer.Ordinal).ToArray())
            {
                _songs[id].Assets.Dispose();
                _songs.Remove(id);
                _context.Log.Log(LogLevel.Info, $"LOCAL removed {id}.");
            }
            foreach (var (id, files) in folders)
            {
                _songs.TryGetValue(id, out var old);
                if (old is not null && old.Song.IsPublished && old.Files.SequenceEqual(files)) continue;
                try { Publish(id, files, old); }
                catch (Exception error)
                {
                    _context.Log.Log(LogLevel.Warning, $"LOCAL rejected Charts/{id}. {error.Message}");
                }
            }
        }

        private static bool ValidName(string? name) => name is { Length: > 0 and <= 64 }
            && Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9._-]*\z") && !name.EndsWith('.');

        private void Publish(string id, PluginStorageEntry[] files, Published? old)
        {
            var root = $"Charts/{id}/";
            var manifest = root + "song.json";
            if (files.Single(item => item.Name == manifest).Bytes is < 1 or > 65536)
                throw new InvalidDataException("song.json must be 1..65536 bytes.");
            var read = _storage.Read(PluginStorageArea.Data, manifest);
            if (!read.Success || read.Value is null) throw new InvalidDataException(read.Error?.Message);
            ReadOnlySpan<byte> bytes = read.Value;
            if (bytes.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) bytes = bytes[3..];
            var pack = JsonSerializer.Deserialize<Pack>(bytes, Json);
            if (pack?.Charts is not { Length: >= 1 and <= 16 }
                || string.IsNullOrWhiteSpace(pack.Title) || string.IsNullOrWhiteSpace(pack.Artist)
                || pack.Charts.Any(c => c is null || !ValidName(c.Id) || !ValidName(c.File)
                    || !c.File.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || c.File.Equals("song.json", StringComparison.OrdinalIgnoreCase))
                || pack.Charts.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != pack.Charts.Length)
                throw new InvalidDataException("Supply title, artist and 1..16 charts with distinct IDs and plain JSON filenames.");
            if (pack.ThemeColor is not { Length: 7 } || pack.ThemeColor[0] != '#'
                || !uint.TryParse(pack.ThemeColor.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
                throw new InvalidDataException("themeColor must be #RRGGBB.");
            var color = new ResourceColor((rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1);

            // Stage fresh asset IDs so a malformed replacement cannot withdraw
            // an existing song or redirect a previously selected revision.
            var revision = Guid.NewGuid().ToString("N");
            LocalContentId Asset(string key) => new(_context.PluginId, revision + "-" + key);
            var audio = Asset("audio");
            var cover = Asset("cover");
            var batch = new List<LocalContentRequest>
            {
                new(audio.Id, LocalContentKind.Audio, "wav.pcm16", 1, new(ContentFileArea.PluginData, root + "song.wav")),
                new(cover.Id, LocalContentKind.Cover, "png.rgba8", 1, new(ContentFileArea.PluginData, root + "cover.png"))
            };
            var charts = new List<LocalSongChartRequest>();
            foreach (var chart in pack.Charts)
            {
                var asset = Asset("chart-" + chart.Id);
                batch.Add(new(asset.Id, LocalContentKind.Chart, "rizline.chart.json", 0,
                    new(ContentFileArea.PluginData, root + chart.File), new LocalContentDependency[] { new(audio), new(cover) }));
                charts.Add(new(chart.Id, chart.Name, asset)
                {
                    Playback = new(chart.DifficultyIndex, chart.MaxHit, chart.MaxScore, chart.Name,
                        chart.Designer, color, chart.Rating, pack.Illustrator)
                });
            }
            var request = new LocalSongRequest(id, pack.Title, pack.Artist, audio, cover, charts);
            // Separate scopes let repeated hot reloads shed old registrations,
            // including a failed replacement attempt, before plugin disable.
            var staged = _context.CreateScope(id);
            try
            {
                var batches = staged.GetService<ILocalContentBatchProviderService>(AudioContentCapabilityIds.LocalContentBatch);
                if (batches.Service is null) throw new InvalidOperationException(batches.Error?.Message);
                var assets = batches.Service.RegisterBatch(batch);
                if (!assets.Success || assets.Value is null) throw new InvalidDataException(assets.Error?.Message);
                old?.Listing.Dispose();
                _songs[id] = Register(staged, files, request);
            }
            catch
            {
                staged.Dispose();
                if (old is not null && !old.Listing.IsActive)
                {
                    try { _songs[id] = Register(old.Assets, old.Files, old.Request); }
                    catch (Exception previous)
                    {
                        _songs.Remove(id);
                        old.Assets.Dispose();
                        _context.Log.Log(LogLevel.Warning, $"LOCAL could not restore {id}. {previous.Message}");
                    }
                }
                throw;
            }
            old?.Assets.Dispose();
            _context.Log.Log(LogLevel.Info, $"LOCAL published {id} with {charts.Count} chart(s).");
        }

        private static Published Register(IPluginScope assets, PluginStorageEntry[] files, LocalSongRequest request)
        {
            var listing = assets.CreateScope("catalog");
            try
            {
                var catalog = listing.GetService<ILocalCatalogProviderService>(AudioContentCapabilityIds.LocalCatalog);
                if (catalog.Service is null) throw new InvalidOperationException(catalog.Error?.Message);
                var next = catalog.Service.RegisterSong(request);
                if (!next.Success || next.Value is null) throw new InvalidDataException(next.Error?.Message);
                if (next.Value.Snapshot.Charts.Any(x => !x.HasPlaybackContent))
                    throw new InvalidDataException("Each difficulty needs a playable line and notes.");
                return new(files, request, assets, listing, next.Value);
            }
            catch { listing.Dispose(); throw; }
        }
    }
}
