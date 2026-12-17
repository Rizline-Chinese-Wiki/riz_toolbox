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

    private sealed record Published(PluginStorageEntry[] Files, LocalSongRequest Request, IPluginScope Assets,
        IPluginScope Listing, ILocalSongRegistration Song);

    private sealed class Library
    {
        private readonly IScopedPluginContext _context;
        private readonly IPluginStorageService _storage;
        private readonly Dictionary<string, Published> _songs = new(StringComparer.Ordinal);
        private long _scannedScene = -1;
        private IPluginScope? _scan;

        internal Library(IScopedPluginContext context, IPluginStorageService storage)
            => (_context, _storage) = (context, storage);

        internal void Enter(GameLifecycleSnapshot state)
        {
            var browsing = state.ScenesAvailable && state.Scene is "MainMenu" or "FakeMainMenu" or "LevelList"
                && (state.RunId is null || state.Phase == RunLifecyclePhase.Finished);
            if (browsing && state.SceneGeneration == _scannedScene) return;
            _scan?.Dispose();
            _scan = null;
            _scannedScene = -1;
            if (!browsing) return;

            _scannedScene = state.SceneGeneration;
            var scan = _scan = _context.CreateScope("folder-scan");
            var steps = scan.Own(Scan(scan.Lifetime).GetEnumerator());
            Task? pending = null;

            // A single temporary subscription advances only completed tasks.
            // No waits on Unity's thread. Closing the scope cancels the active
            // read and runs the iterator's finally block for any staged song.
            void Advance()
            {
                if (!scan.IsActive || pending is { IsCompleted: false }) return;
                try
                {
                    if (steps.MoveNext()) { pending = steps.Current; return; }
                }
                catch (Exception error)
                {
                    _context.Log.Log(LogLevel.Warning, "LOCAL scan stopped. " + error.Message);
                }
                scan.Dispose();
                if (ReferenceEquals(_scan, scan)) _scan = null;
            }
            scan.Events.Subscribe<FrameUpdate>(_ => Advance());
            Advance();
        }

        private IEnumerable<Task> Scan(CancellationToken token)
        {
            var listing = _storage.ListAsync(PluginStorageArea.Data, token);
            yield return listing;
            var listed = listing.GetAwaiter().GetResult();
            if (!listed.Success || listed.Value is null)
            {
                _context.Log.Log(LogLevel.Warning, "LOCAL scan failed. Keeping previous songs. " + listed.Error?.Message);
                yield break;
            }

            // A failed directory listing must never look like an empty library.
            var folders = listed.Value.Select(file => (file, path: file.Name.Split('/')))
                .Where(x => x.path.Length == 3 && x.path[0] == "Charts" && SongManifest.ValidName(x.path[1]))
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
                var manifest = $"Charts/{id}/song.json";
                if (files.Single(item => item.Name == manifest).Bytes is < 1 or > SongManifest.MaxBytes)
                {
                    Reject(id, "song.json must be 1..65536 bytes.");
                    continue;
                }
                var manifestRead = _storage.ReadAsync(PluginStorageArea.Data, manifest, token);
                yield return manifestRead;
                var read = manifestRead.GetAwaiter().GetResult();
                if (!read.Success || read.Value is null)
                {
                    Reject(id, read.Error?.Message);
                    continue;
                }

                IPluginScope? staged = null;
                try
                {
                    LocalSongRequest request;
                    Task<Result<ILocalContentBatchRegistration>> loading;
                    try
                    {
                        staged = _context.CreateScope(id);
                        (request, loading) = Stage(id, staged, read.Value, token);
                    }
                    catch (Exception error) { Reject(id, error.Message); continue; }
                    yield return loading;
                    try
                    {
                        var assets = loading.GetAwaiter().GetResult();
                        if (!assets.Success || assets.Value is not { IsPublished: true })
                            throw new InvalidDataException(assets.Error?.Message ?? "Song assets were withdrawn.");
                        Publish(id, files, old, staged, request);
                        staged = null; // The catalog now owns this revision.
                    }
                    catch (Exception error) { Reject(id, error.Message); }
                }
                finally { staged?.Dispose(); }
            }
        }

        private void Reject(string id, string? reason) =>
            _context.Log.Log(LogLevel.Warning, $"LOCAL rejected Charts/{id}. {reason}");

        private (LocalSongRequest, Task<Result<ILocalContentBatchRegistration>>) Stage(
            string id, IPluginScope staged, byte[] manifest, CancellationToken token)
        {
            var root = $"Charts/{id}/";
            var pack = SongManifest.Read(manifest, out var rgb);
            var color = new ResourceColor((rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1);

            // Stage fresh asset IDs so a malformed replacement cannot withdraw
            // an existing song or redirect a previously selected revision.
            var revision = Guid.NewGuid().ToString("N");
            LocalContentId Asset(string key) => new(_context.PluginId, revision + "-" + key);
            var audio = Asset("audio");
            var cover = Asset("cover");
            var batch = new List<LocalContentRequest>
            {
                new(audio.Id, LocalContentKind.Audio, "wav.pcm16", 2,
                    new(ContentFileArea.PluginData, root + "song.wav") { MaximumBytes = 32 * 1024 * 1024 }),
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
            var batches = staged.GetService<ILocalContentBatchProviderService>(AudioContentCapabilityIds.LocalContentBatch);
            if (batches.Service is null) throw new InvalidOperationException(batches.Error?.Message);
            return (request, batches.Service.RegisterBatchAsync(batch, token));
        }

        private void Publish(string id, PluginStorageEntry[] files, Published? old, IPluginScope staged, LocalSongRequest request)
        {
            try
            {
                old?.Listing.Dispose();
                _songs[id] = Register(staged, files, request);
            }
            catch
            {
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
            _context.Log.Log(LogLevel.Info, $"LOCAL published {id} with {request.Charts.Count} chart(s).");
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
