using System.Text.Json.Nodes;
using RizToolbox.Adapter;
using RizToolbox.Adapter.AudioContent;
using RizToolbox.Core;
using RizToolbox.Core.Storage;
using RizToolbox.Sdk;

internal static partial class LocalCatalogScreenRegression
{
    internal static void FolderChanges() => WithLibrary((scene, read, folders, counts) =>
    {
        var initial = read().Songs.Single();
        Verify(initial.Song.Id == "tide" && initial.Charts.Single() is { Id: "easy", HasPlaybackContent: true },
            "read the bundled folder on the first scene sample");
        Verify(initial.Audio is { Format: "wav.pcm16", FormatVersion: 2 }, "folder songs register indexed PCM");
        scene.Scene("LevelList");
        Verify(read().Songs.Single().Revision == initial.Revision, "unchanged folder kept its registration");

        var path = Path.Combine(folders, "tide", "song.json");
        var text = File.ReadAllText(path);
        var priorSize = new FileInfo(path).Length;
        var previousTime = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, text.Replace("Tide Signal", "Tide Waves!"));
        File.SetLastWriteTimeUtc(path, previousTime.AddSeconds(10));
        Verify(new FileInfo(path).Length == priorSize, "same byte count in the changed manifest");
        scene.Scene("Level");
        Verify(read().Songs.Single().Revision == initial.Revision, "no gameplay scan");
        scene.Scene("LevelList");
        Verify(read().Songs.Single().Title == "Tide Waves!", "same-size edit was refreshed");

        var pack = JsonNode.Parse(text)!;
        var next = JsonNode.Parse(pack["charts"]![0]!.ToJsonString())!;
        next["id"] = "hard"; next["name"] = "Hard"; next["difficultyIndex"] = 1; next["file"] = "hard.json";
        pack["charts"]!.AsArray().Add(next);
        File.Copy(Path.Combine(folders, "tide", "chart.json"), Path.Combine(folders, "tide", "hard.json"));
        File.WriteAllText(path, pack.ToJsonString());
        scene.Scene("MainMenu");
        var song = read().Songs.Single();
        Verify(song.Charts.Count == 2 && song.Charts.All(x => x.HasPlaybackContent)
            && song.Charts[1].Playback?.DifficultyIndex == 1 && song.Charts[1].Id == "hard", "two independent chart assets");
        var bound = counts();
        for (var i = 0; i < 20; i++)
        {
            var title = $"Folder update {i}";
            pack["title"] = title;
            File.WriteAllText(path, pack.ToJsonString());
            File.SetLastWriteTimeUtc(path, previousTime.AddMinutes(i + 1));
            scene.Scene(i % 2 == 0 ? "LevelList" : "MainMenu");
            Verify(read().Songs.Single().Title == title && counts() == bound, "each replacement retires the previous scopes");
        }
        File.Delete(path);
        scene.Scene("LevelList");
        Verify(read().Songs.Count == 0 && counts().Scopes == 1, "deleted manifest removed song and resources");
    });

    internal static void FolderFailures() => WithLibrary((scene, read, folders, counts) =>
    {
        var path = Path.Combine(folders, "tide", "song.json");
        var source = File.ReadAllText(path);
        var original = read().Songs.Single();
        var sibling = Directory.CreateDirectory(Path.Combine(folders, "second")).FullName;
        foreach (var asset in Directory.GetFiles(Path.GetDirectoryName(path)!))
            File.Copy(asset, Path.Combine(sibling, Path.GetFileName(asset)));
        File.WriteAllText(path, "{");
        scene.Scene("LevelList");
        Verify(read().Songs.Count == 2 && read().Songs.Single(x => x.Song.Id == "tide").Revision == original.Revision,
            "a corrupt replacement did not block a new sibling");
        var pack = JsonNode.Parse(source)!;
        var chart = pack["charts"]![0]!;
        chart["file"] = "../second/chart.json";
        File.WriteAllText(path, pack.ToJsonString());
        scene.Scene("MainMenu");
        Verify(read().Songs.Single(x => x.Song.Id == "tide").Revision == original.Revision, "cannot borrow a sibling file");
        var bound = counts();
        chart["file"] = "chart.json"; chart["maxHit"] = 0;
        File.WriteAllText(path, pack.ToJsonString());
        scene.Scene("LevelList");
        Verify(read().Songs.Count == 2 && read().Songs.Single(x => x.Song.Id == "tide").Charts.Single().Playback?.MaxHit == 1,
            "catalog validation failure restored the existing assets and metadata");
        var saved = Path.Combine(folders, "tide", "chart.json");
        File.WriteAllText(path, source);
        File.WriteAllText(saved, "{}");
        scene.Scene("MainMenu");
        Verify(read().Songs.Count == 2 && read().Songs.All(x => x.Charts.Single().HasPlaybackContent) && counts() == bound,
            "invalid chart batch kept both previous songs");
    });

    private static void WithLibrary(Action<GameEventState, Func<LocalCatalogSnapshot>, string, Func<PluginResourceCounts>> check)
    {
        var root = Directory.CreateTempSubdirectory("RizToolbox.FolderSongs.");
        try
        {
            using var f = new Fixture(root.FullName);
            var storage = new PluginStorageManager(root.FullName);
            using var content = new LocalContentService(f.Main, new(_ => null, storage.GetDataDirectory));
            content.SetChartParser(new Parser());
            var play = new Dispatch { Accept = true };
            using var catalog = new LocalCatalogService(f.Main, content, f.Log, play);
            var scene = new GameEventState();
            scene.BindPublisher(f.Events, change => f.Events.Publish(change));
            scene.SetAvailability(scenes: true, runs: true);
            f.Registry.RegisterScoped<IGameLifecycleService>(GameLifecycleCapabilityIds.Lifecycle, scene.ForPlugin);
            f.Registry.RegisterScoped<IPluginStorageService>(StorageCapabilityIds.Storage, storage.ForPlugin);
            f.Registry.RegisterScoped<ILocalContentBatchProviderService>(AudioContentCapabilityIds.LocalContentBatch, content.BatchForPlugin);
            f.Registry.RegisterScoped<ILocalCatalogProviderService>(AudioContentCapabilityIds.LocalCatalog, catalog.ForPlugin);
            var reader = catalog.ForPlugin(f.Contexts["b"]);
            LocalCatalogSnapshot Read() => reader.Read().Value!;
            var plugin = new LocalLibrary.Plugin();
            var id = plugin.Manifest.Id;
            var folders = Path.Combine(storage.GetDataDirectory(id), "Charts");
            var target = Directory.CreateDirectory(Path.Combine(folders, "tide"));
            foreach (var asset in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "LocalSong")))
                File.Copy(asset, Path.Combine(target.FullName, Path.GetFileName(asset)));
            Verify(f.Host.Register(plugin).Success && f.Host.Enable(id).Success, "enable SDK-only library");
            scene.Scene("MainMenu");
            Verify(Read().Songs.Count == 1, "catalog after initial scan. " + string.Join(" / ", f.Log.Messages.TakeLast(4)));
            check(scene, Read, folders, () => f.Host.GetResourceCounts().Single(x => x.PluginId == id));
            Verify(f.Host.Disable(id).Success && Read().Songs.Count == 0, "withdraw all songs with the plugin scope");
            scene.Scene("FakeMainMenu");
            Verify(Read().Songs.Count == 0 && play.Calls == 0, "no callback after disable and no automatic play");
        }
        finally { root.Delete(true); }
    }
}
