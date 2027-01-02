using RizToolbox.Adapter.UiInput;
using RizToolbox.Core;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

namespace RizToolbox.Creator.ObserverHost;

internal static partial class Program
{
    // Check the same two files the CLI built, before any author constructors run.
    // The host is short-lived to reset static state between edits, not a sandbox.
    private sealed record PreviewInput(string Folder, string DllHash, string ManifestHash);

    private static int Preview(PreviewInput[] inputs, string? setting, RecordedSession? replay)
    {
        var session = Directory.CreateTempSubdirectory("riz-preview-");
        try
        {
            // Only copy the explicitly named builds. Never scan sibling projects or
            // user-installed mods. Discovery checks both packages together before load.
            var root = session.CreateSubdirectory("mods").FullName;
            var expected = new Dictionary<string, PreviewInput>(StringComparer.OrdinalIgnoreCase);
            foreach (var input in inputs)
            {
                var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input.Folder));
                var stage = Directory.GetParent(folder);
                if (stage?.Parent?.Name != "riz-stage" || !Guid.TryParseExact(stage.Name, "N", out _) ||
                    Directory.EnumerateFileSystemEntries(stage.FullName).Count() != 1)
                    throw new InvalidDataException("Expected a fresh Creator build.");
                var source = PluginPackageLoader.InspectDirectory(folder);
                var id = source.Metadata.Manifest.Id;
                if (id != Path.GetFileName(folder) || !expected.TryAdd(id, input))
                    throw new InvalidDataException("Expected distinct SDK project IDs.");
                Verify(source, input);
                var copy = Directory.CreateDirectory(Path.Combine(root, id));
                foreach (var file in source.Fingerprints.Keys)
                    File.Copy(Path.Combine(folder, file), Path.Combine(copy.FullName, file));
            }
            var discovery = PluginPackageLoader.DiscoverDirectory(root, new ConsoleLog());
            if (discovery.Diagnostics.Count != 0 || discovery.Packages.Count != expected.Count)
                throw new InvalidDataException("Preview requires a complete set of SDK packages.");
            foreach (var package in discovery.Packages)
                Verify(package, expected[package.Metadata.Manifest.Id]);
            return Run(session.FullName, null, discovery, null, setting, replay);
        }
        finally { session.Delete(recursive: true); }

        static void Verify(DiscoveredPluginPackage package, PreviewInput input)
        {
            if (!package.Metadata.Reloadable || package.Fingerprints.Count != 2 ||
                !string.Equals(package.Fingerprints[package.Metadata.EntryAssembly], input.DllHash, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(package.Fingerprints["plugin.json"], input.ManifestHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The SDK preview package changed after compilation.");
        }
    }


    // All registration, caching, size limits and cleanup use the managed Player code.
    // Only the native backend is replaced. It never opens a window or submits input.
    private sealed partial class ResultPreview : IDisposable
    {
        private readonly UiInputService _ui;
        private readonly TextBackend _backend;
        private readonly List<UiInputService.View> _views = [];
        private readonly bool _showOwner;
        private RunFinished? _current;

        internal ResultPreview(CapabilityRegistry caps, MainThreadDispatcher main, ConsoleLog log, Snapshots state, bool showOwner)
        {
            _showOwner = showOwner;
            _backend = new(state);
            _ui = new(main, log, _backend)
            {
                CurrentResult = () => _current,
                HudRun = () => state.Current is { Scene: "Level", RunId: { } id, Paused: { } paused, Live: not null } live
                    ? new HudRun(state.Session, live.SceneGeneration, id, paused) : null,
                HudSnapshot = () => state.Current
            };
            caps.RegisterScoped<IOwnedUiService>(UiInputCapabilityIds.Windows, context =>
            {
                var view = _ui.ForPlugin(context);
                _views.Add(view);
                return view;
            });
        }

        // Synthetic scoreboard values are inputs to the real SDK formatters.
        // Keep the same counters while paused. No clock mapping or hits are fabricated.
        internal static RunStatistics Sample(int attempt, bool resumed)
            => new(resumed ? 9 : 6, 9, resumed ? 9 : 7, resumed ? 8 : 6, 0, 1,
                0, 1_000_000, resumed ? .3f : .2f, 1, resumed ? 16 : 12, attempt == 2)
            {
                LeftDisplay = new(0, resumed ? "250,000" : "123,456"),
                RightDisplay = attempt == 1 ? new(1, "98.23%") : null
            };

        internal void ShowHud(string run, string phase)
        {
            _ui.Tick();
            var area = phase == "pause" ? UiTextLocation.PauseMenu : UiTextLocation.GameplayHud;
            var rows = Sections(area);
            if (rows.Length == 0 && _backend.Hud == null) return;
            if (_backend.Hud is { } label && label.Paused != (area == UiTextLocation.PauseMenu))
                throw new InvalidOperationException("The previous HUD remained attached across a pause change.");
            Console.WriteLine($"[{run}] {phase}: {_backend.Hud?.Text ?? "(empty)"}");
            Describe(run, rows);
        }

        internal void LeaveLevel()
        {
            _ui.Tick();
            if (_backend.Hud is not null)
                throw new InvalidOperationException("The HUD remained attached after the sample run.");
        }

        private UiTextSectionSnapshot[] Sections(UiTextLocation area)
            => _views.Where(view => view.Active).DistinctBy(view => view.PluginId)
                .SelectMany(view => view.ReadTextSections().Value ??
                    throw new InvalidOperationException($"Could not read {view.PluginId} text status."))
                .Where(row => row.Location == area).ToArray();

        private void Describe(string? run, UiTextSectionSnapshot[] rows)
        {
            foreach (var row in rows)
            {
                var reason = row.FailureCode is { } code ? $" {code}" : "";
                var owner = _showOwner ? row.PluginId + " " : "";
                Console.WriteLine($"[{run}] {owner}{row.Location}/{row.Id} {row.State} {row.AttachedLines}/{row.RequestedLines}{reason}");
            }
        }

        internal void Show(RunFinished result)
        {
            _current = result;
            try
            {
                _ui.Tick();
                Console.WriteLine($"[{result.RunId}] result: {_backend.Text ?? "(empty)"}");
                Describe(result.RunId, Sections(UiTextLocation.Result));
                UiInputService.ResultTextReport? report = null;
                var local = _views.FirstOrDefault(v => v.Active) is { } view ? view.PrepareLocalSummary(result, out report)
                    : _ui.FormatLocalResult(result);
                using var localLayout = report;
                Console.WriteLine($"[{result.RunId}] LOCAL: {(string.IsNullOrEmpty(local) ? "(empty)" : local)}");
                // Only this offline display owns the report. Never run a game popup or its actions.
                localLayout?.Publish(local: true, failure: null);
                Describe(result.RunId, Sections(UiTextLocation.LocalResult));
            }
            finally
            {
                _current = null;
                _ui.Tick();
            }
        }
        internal void CheckReleased()
        {
            if (_views.Any(v => v.Active) || _modViews.Any(item => !item.Lifetime.IsCancellationRequested) ||
                _backend.Hud != null || _backend.Text != null || _backend.Choice != null)
                throw new InvalidOperationException("A preview mod retained UI or settings after shutdown.");
        }

        public void Dispose() => _ui.Dispose();

        private sealed partial class TextBackend(Snapshots state) : IUiInputBackend, IStockResultBackend, IStockHudBackend
        {
            public string SceneIdentity => state.Current.Scene;
            public bool SupportsHudSections => true;
            internal HudLabel? Hud { get; private set; }
            public IStockHudLabel? TryMountHudText(string text, bool paused)
            {
                if (Hud is not null) throw new InvalidOperationException("A preview HUD is still mounted.");
                return Hud = new(this, text, paused);
            }
            internal sealed class HudLabel(TextBackend owner, string text, bool paused) : IStockHudLabel
            {
                internal bool Paused => paused;
                internal string Text { get; private set; } = text;
                public bool Present(string value)
                {
                    if (owner.Hud != this) return false;
                    Text = value;
                    return true;
                }
                public void Dispose() { if (owner.Hud == this) owner.Hud = null; }
            }
            public bool SupportsResultSections => true;
            public bool HasPendingInput => false;
            public string? Text { get; private set; }
            public IDisposable MountResultText(string text)
            {
                Text = text;
                return new Label(this);
            }
            private sealed class Label(TextBackend owner) : IDisposable
            {
                public void Dispose() => owner.Text = null;
            }
            public IReadOnlyList<UiMountInfo> GetMounts(UiMountInfo? pendingSongList) => [];
            public IReadOnlyList<InputDeviceInfo> GetDevices() => [];
            public IReadOnlyList<GameNavigationTarget> GetNavigationTargets() => [];
            public Result Navigate(string id) => Result.Fail(new(ErrorCode.OperationUnsupported, "No navigation in preview."));
            public IUiNativeWindow Create(string id, UiWindowDefinition definition) => throw new NotSupportedException();
            public UiInputFrame Capture(IReadOnlyList<InputBindingOwner> bindings)
                => new([], null, false, false, false, InputActionContext.Menu);
            public void Dispose() { Hud?.Dispose(); Text = null; }
        }
    }
}
