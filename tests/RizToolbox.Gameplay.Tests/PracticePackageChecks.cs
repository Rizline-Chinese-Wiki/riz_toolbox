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
        Require(plugin.Manifest.OptionalCapabilities?.Contains(UiInputCapabilityIds.Windows) == true &&
            plugin.Manifest.OptionalCapabilities.Contains(AdapterOperationCapabilityIds.RunRead),
            "pause hint must use optional stock UI and read-only run access");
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
            var ui = new PauseUi();
            registry.RegisterScoped<IInstalledModService>(ModManagementCapabilityIds.Installed, manager.ForPlugin);
            registry.RegisterScoped<IGameplayControlService>(GameplayCapabilityIds.Controls, f.Service.ControlsForPlugin);
            registry.Register<IGameplayJudgementService>(JudgementCapabilityIds.Observe, reader);
            registry.Register<IOwnedUiService>(UiInputCapabilityIds.Windows, ui);
            registry.Register<object>(AdapterOperationCapabilityIds.RunRead, new());
            Require(host.Register(plugin).Success && host.Enable(id).Success, "practice enable");
            var miss = new GameplayJudgementObservation(1, -1, float.NaN, null, "test", GameplayClockUnit.Unknown, "test")
            {
                RuntimeNote = new(local.SessionId, local.ObservedRunId, 1), SceneGeneration = 1,
                OriginalReturned = true, CountersBefore = new(0,0,0,0,0,0,0), CountersAfter = new(0,1,0,0,0,0,0)
            };
            var bad = miss with { CountersAfter = new(1,0,0,0,0,0,0) };
            int frames = 0;
            void Tick() => changes.Publish(new FrameUpdate(++frames));
            void Resume() => changes.Publish(new GameLifecycleChange(GameLifecycleChangeKind.Resumed, RunLifecyclePhase.Paused,
                new(local.SessionId, frames + 1, 1, "Level", local.ObservedRunId, local.ChartId,
                    RunLifecyclePhase.Playing, false, true, true, true, Array.Empty<OperationError>()),
                new(DateTimeOffset.UtcNow, LifecycleObservationSource.SampledGameState, 250, "test")));
            void CheckNote(GameplayJudgementObservation note, bool expectPause, Action? beforePump = null,
                bool disableWhilePaused = false, bool resumedBeforeReceipt = false)
            {
                f.SampleControls();
                int prior = f.Backend.Dispatches.Count;
                reader.Emit(note);
                reader.Emit(note);
                Require(f.Backend.Dispatches.Count == prior, "called stock controller inside judgement callback");
                Tick();
                Require(f.Backend.Dispatches.Count == prior, "ignored command queue");
                Require(ui.Render is null, "unconfirmed pause was labelled");
                beforePump?.Invoke();
                f.Service.PumpControlCommand();
                if (resumedBeforeReceipt) Resume();
                Tick();
                Require(f.Backend.Dispatches.Count == prior + (expectPause ? 1 : 0),
                    $"unexpected dispatch after frame {frames}, expected pause {expectPause}, got {f.Backend.Dispatches.Count - prior}");
                if (expectPause)
                    Require(f.Backend.Dispatches.Last() == GameplayControlAction.Pause && f.Backend.Paused, "not stock pause");
                if (expectPause && !f.Backend.ReadbackError && !ui.Full && !resumedBeforeReceipt)
                {
                    var format = ui.Render ?? throw new InvalidOperationException("confirmed pause has no reason");
                    var paused = new GameStateSnapshot("Level", local.ObservedRunId, local.ChartId, false)
                        { SessionId = local.SessionId, SceneGeneration = 1, Revision = frames, Paused = true };
                    Require(format(paused with { RunId = "another" }) is null &&
                        format(paused with { SessionId = "another" }) is null &&
                        format(paused with { SceneGeneration = 2 }) is null &&
                        format(paused with { Paused = false, IsPlaying = true }) is null, "foreign pause was labelled");
                    var kind = note.CountersAfter!.Miss > note.CountersBefore!.Miss ? "Miss" : "Bad";
                    var count = kind == "Miss" ? note.CountersAfter.Miss : note.CountersAfter.Bad;
                    var expected = $"练习工具 · {kind} 后自动暂停   本局 {kind} {count}";
                    Require(format(paused) == expected && format(paused) == expected && expected.Length <= 44,
                        "wrong practice explanation");
                    Require(format(paused with { Revision = frames + 2 }) is null, "manual pause reused an old reason");
                    if (disableWhilePaused)
                        Require(host.Disable(id).Success && ui.Render is null, "disabled practice kept its pause reason");
                }
                else Require(ui.Render is null, "unexpected pause reason");
                // Simulate the player's choice to resume in the original menu.
                f.Backend.Playing = true;
                f.Backend.Paused = false;
                if (!resumedBeforeReceipt) Resume();
                Require(ui.Render is null, "pause reason survived resume");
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
            ui.Full = true;
            CheckNote(miss, true);
            ui.Full = false;
            Require(ui.Rejections == 1, "full stock menu did not exercise optional UI");
            active = local with { RunGeneration = 4 };
            f.Backend.ReadbackError = true;
            CheckNote(miss, true);
            f.Backend.ReadbackError = false;
            CheckNote(miss, false);
            active = local with { RunGeneration = 5 };
            CheckNote(miss, true, resumedBeforeReceipt: true);
            CheckNote(miss, false);
            active = local with { RunGeneration = 6 };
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
                Require(host.GetResourceCounts().Single() == baseline, "a previous activation leaked its UI view");
                CheckNote(miss, false);
                Require(host.GetResourceCounts().Single() == baseline, "ignored Miss opened a UI service");
                CheckNote(bad, true);
                // The first confirmed pause resolves one optional service. Its
                // view lives until disable, but the text must retire on resume.
                var afterPause = baseline with { CachedServiceViews = baseline.CachedServiceViews + 1 };
                Require(host.GetResourceCounts().Single() == afterPause, "unexpected resources after first pause");
                CheckNote(bad, true);
                var current = host.GetResourceCounts().Single();
                Require(current == afterPause, $"resources changed after resume: {afterPause} -> {current}");
                Require(host.Disable(id).Success && reader.Count == 0, "handler did not retire");
                Require(host.GetResourceCounts().Single() is { Scopes: 0, RetainedOwnedResources: 0, CachedServiceViews: 0 },
                    "resources remained after disable");
            }
            Require(host.Enable(id).Success, "final restart");
            CheckNote(bad with { CountersBefore = new(1,0,0,0,0,0,0), CountersAfter = new(2,0,0,0,0,0,0) },
                true, disableWhilePaused: true);
            Require(f.Backend.Dispatches.Count == 46 && f.Backend.Dispatches.All(x => x == GameplayControlAction.Pause),
                "unexpected original calls");
            Console.WriteLine($"PASS Creator practice mod: 20 restarts, {f.Backend.Dispatches.Count} stock pauses, verified Miss/Bad labels, rejection, resume and disable. {baseline}");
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

    private sealed class PauseUi : IOwnedUiService
    {
        public Func<GameStateSnapshot, string?>? Render;
        public bool Full;
        public int Rejections;
        public OperationResult<IDisposable> AddPauseSection(string id, Func<GameStateSnapshot, string?> format)
        {
            Require(id == "reason" && Render is null, "unexpected stock pause registration");
            if (Full)
            {
                Rejections++;
                return OperationResult<IDisposable>.Fail(ErrorCode.QuotaExceeded, "No free line");
            }
            Render = format;
            return OperationResult<IDisposable>.Ok(new Line(this));
        }

        private sealed record Line(PauseUi Ui) : IDisposable
        {
            public void Dispose() => Ui.Render = null;
        }
        public IReadOnlyList<UiMountInfo> GetMounts() => throw new NotSupportedException();
        public Result<IUiWindowHandle> CreateWindow(UiWindowDefinition definition) => throw new NotSupportedException();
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
