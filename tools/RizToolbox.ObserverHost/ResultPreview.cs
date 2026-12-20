using RizToolbox.Adapter.UiInput;
using RizToolbox.Core;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

namespace RizToolbox.Creator.ObserverHost;

internal static partial class Program
{
    // Check the same two files the CLI built, before any author constructors run.
    // The host is short-lived to reset static state between edits, not a sandbox.
    private static int Preview(string folder, string dllHash, string manifestHash)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var stage = Directory.GetParent(folder);
        if (stage?.Parent?.Name != "riz-stage" || !Guid.TryParseExact(stage.Name, "N", out _))
            throw new InvalidDataException("Expected a fresh Creator build.");
        var discovery = PluginPackageLoader.DiscoverDirectory(stage.FullName, new ConsoleLog());
        if (discovery.Diagnostics.Count != 0 || discovery.Packages.Count != 1)
            throw new InvalidDataException("Preview requires exactly one SDK package.");
        var package = discovery.Packages[0];
        var metadata = package.Metadata;
        if (!string.Equals(package.DirectoryPath, folder, StringComparison.OrdinalIgnoreCase) ||
            metadata.Manifest.Id != Path.GetFileName(folder) || !metadata.Reloadable ||
            package.Fingerprints.Count != 2 ||
            !string.Equals(package.Fingerprints[metadata.EntryAssembly], dllHash, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(package.Fingerprints["plugin.json"], manifestHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The SDK preview package changed after compilation.");
        var session = Directory.CreateTempSubdirectory("riz-preview-");
        try { return Run(session.FullName, metadata.Manifest.Id, discovery, null); }
        finally { session.Delete(recursive: true); }
    }

    // All registration, caching, size limits and cleanup use the managed Player code.
    // Only the native backend is replaced. It never opens a window or submits input.
    private sealed class ResultPreview : IDisposable
    {
        private readonly UiInputService _ui;
        private readonly TextBackend _backend;
        private RunFinished? _current;

        internal ResultPreview(CapabilityRegistry caps, MainThreadDispatcher main, ConsoleLog log, Snapshots state)
        {
            _backend = new(state);
            _ui = new(main, log, _backend) { CurrentResult = () => _current };
            caps.RegisterScoped<IOwnedUiService>(UiInputCapabilityIds.Windows, c => _ui.ForPlugin(c));
        }

        internal void Show(RunFinished result)
        {
            _current = result;
            try
            {
                _ui.Tick();
                var local = _ui.FormatLocalResult(result);
                Console.WriteLine($"[{result.RunId}] result: {_backend.Text ?? "(empty)"}");
                Console.WriteLine($"[{result.RunId}] LOCAL: {(string.IsNullOrEmpty(local) ? "(empty)" : local)}");
            }
            finally
            {
                _current = null;
                _ui.Tick();
            }
        }
        public void Dispose() => _ui.Dispose();

        private sealed class TextBackend(Snapshots state) : IUiInputBackend, IStockResultBackend
        {
            public string SceneIdentity => state.Current.Scene;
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
            public IReadOnlyList<UiMountInfo> GetMounts() => [];
            public IReadOnlyList<InputDeviceInfo> GetDevices() => [];
            public IReadOnlyList<GameNavigationTarget> GetNavigationTargets() => [];
            public Result Navigate(string id) => Result.Fail(new(ErrorCode.OperationUnsupported, "No navigation in preview."));
            public IUiNativeWindow Create(string id, UiWindowDefinition definition) => throw new NotSupportedException();
            public UiInputFrame Capture(IReadOnlyList<InputBindingOwner> bindings) => throw new NotSupportedException();
            public void Dispose() => Text = null;
        }
    }
}
