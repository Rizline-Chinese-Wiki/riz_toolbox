using RizToolbox.Core;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

internal static class PracticePackageChecks
{
    public static int Run(string directory)
    {
        using var package = PluginPackageLoader.LoadDirectory(directory, new Logger());
        Require(package.Diagnostics.Count == 0, "practice ZIP did not load: " + string.Join(", ", package.Diagnostics));
        var plugin = package.Plugins.Single();
        var id = plugin.Manifest.Id;
        Require(id == "riz.practice-tools", "unexpected practice mod");
        var root = Directory.CreateTempSubdirectory("riz-practice-").FullName;
        var config = Path.Combine(root, "config", "plugin-" + id);
        try
        {
            var local = new GameplayLocalAttempt("controlled-session", "controlled-run", 1, "local", 1, new("catalog","pulse"), 2, "easy");
            GameplayLocalAttempt? active = null;
            using var f = new Fixture(values:true, localAttempt:(_,_) => active);
            var registry = new CapabilityRegistry(new("test","test","test","test"));
            var log = new Logger();
            var changes = new EventHub(log);
            using var host = new PluginHost(registry, f.Main, changes, log, root);
            var manager = new InstalledModManager(host);
            var reader = new Judgements();
            registry.RegisterScoped<IInstalledModService>(ModManagementCapabilityIds.Installed, manager.ForPlugin);
            registry.RegisterScoped<IGameplayControlService>(GameplayCapabilityIds.Controls, f.Service.ControlsForPlugin);
            registry.Register<IGameplayJudgementService>(JudgementCapabilityIds.Observe, reader);
            Require(host.Register(plugin).Success && host.Enable(id).Success, "practice enable");
            var miss = new GameplayJudgementObservation(1, -1, float.NaN, null, "test", GameplayClockUnit.Unknown, "test")
            {
                RuntimeNote = new(local.SessionId, local.ObservedRunId, 1), SceneGeneration = 1,
                OriginalReturned = true, CountersBefore = new(0,0,0,0,0,0,0), CountersAfter = new(0,1,0,0,0,0,0)
            };
            var bad = miss with { CountersAfter = new(1,0,0,0,0,0,0) };
            int frames = 0;
            void Tick() => changes.Publish(new FrameUpdate(++frames));
            void CheckNote(GameplayJudgementObservation note, bool expectPause, Action? beforePump = null)
            {
                f.SampleControls();
                int prior = f.Backend.Dispatches.Count;
                reader.Emit(note);
                reader.Emit(note);
                Require(f.Backend.Dispatches.Count == prior, "called stock controller inside judgement callback");
                Tick();
                Require(f.Backend.Dispatches.Count == prior, "ignored command queue");
                beforePump?.Invoke();
                f.Service.PumpControlCommand(); Tick();
                Require(f.Backend.Dispatches.Count == prior + (expectPause ? 1 : 0),
                    $"unexpected dispatch after frame {frames}, expected pause {expectPause}, got {f.Backend.Dispatches.Count - prior}");
                if (expectPause)
                    Require(f.Backend.Dispatches.Last() == GameplayControlAction.Pause && f.Backend.Paused, "not stock pause");
                // Simulate the player's choice to resume in the original menu.
                f.Backend.Playing = true;
                f.Backend.Paused = false;
                f.SampleControls();
                Require(f.Controls.GetState().Value?.CurrentOwner is null, "held gameplay lease");
            }

            CheckNote(miss, false); // ordinary song
            active = local;
            CheckNote(bad, false);
            CheckNote(miss with { OriginalReturned = false }, false);
            CheckNote(miss with { RuntimeNote = null }, false);
            CheckNote(miss with { RuntimeNote = new("foreign", local.ObservedRunId, 1) }, false);
            CheckNote(miss with { RuntimeNote = new(local.SessionId, "old-run", 1) }, false);
            CheckNote(miss with { SceneGeneration = 2 }, false);
            CheckNote(miss with { CountersAfter = miss.CountersBefore }, false);
            CheckNote(miss with { CountersBefore = null }, false);
            f.Backend.PauseError = new(ErrorCode.InvalidGameState, "already pausing");
            CheckNote(miss, false);
            f.Backend.PauseError = null;
            CheckNote(miss, false, () => active = null);
            active = local;
            CheckNote(miss, true);
            CheckNote(miss, false);
            active = local with { RunGeneration = 2 };
            CheckNote(miss, true);
            active = local with { RunGeneration = 3 };
            CheckNote(miss, false, () => Require(host.Disable(id).Success, "disable before dispatch"));
            Require(reader.Count == 0, "handler retained on disable");
            Directory.CreateDirectory(config);
            File.WriteAllText(Path.Combine(config,"config-toggle-pausemiss.json"),"false");
            File.WriteAllText(Path.Combine(config,"config-toggle-pausebad.json"),"true");
            File.WriteAllText(Path.Combine(config,"config-toggle-once.json"),"false");
            PluginResourceCounts? baseline = null;
            for (int i=0; i<20; ++i)
            {
                Require(host.Enable(id).Success && reader.Count == 1, "duplicate callback");
                baseline ??= host.GetResourceCounts().Single();
                CheckNote(miss, false);
                CheckNote(bad, true);
                CheckNote(bad, true);
                Require(host.GetResourceCounts().Single() == baseline, "resources increased");
                Require(host.Disable(id).Success && reader.Count == 0, "handler did not retire");
            }
            Require(f.Backend.Dispatches.Count == 42 && f.Backend.Dispatches.All(x => x == GameplayControlAction.Pause),
                "unexpected original calls");
            Console.WriteLine($"PASS Creator practice mod: protected stock pause, 20 restarts, 42 dispatches, cancellation and settings. {baseline}");
            return 0;
        }
        finally
        {
            if (Directory.Exists(config))
            {
                foreach (var name in new[] { "pausemiss", "pausebad", "once" })
                    File.Delete(Path.Combine(config,"config-toggle-"+name+".json"));
                Directory.Delete(config);
                Directory.Delete(Path.GetDirectoryName(config)!);
            }
            Directory.Delete(root);
        }
    }

    private static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
    }

    private sealed class Judgements : IGameplayJudgementService
    {
        private event Action<GameplayJudgementObservation>? Handler;
        public int Count => Handler?.GetInvocationList().Length ?? 0;
        public void Emit(GameplayJudgementObservation item) => Handler?.Invoke(item);
        public Result<JudgementObserverStatus> GetStatus() => throw new NotSupportedException();
        public Result<IDisposable> Subscribe(Action<GameplayJudgementObservation> observer, int priority = 0)
        {
            Handler += observer;
            return Result<IDisposable>.Ok(new Registration(() => Handler -= observer));
        }

        private sealed record Registration(Action Remove) : IDisposable
        {
            public void Dispose() => Remove();
        }
    }
}
