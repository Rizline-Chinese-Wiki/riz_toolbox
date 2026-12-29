using RizToolbox.Core.Input;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.UiInput;

internal readonly record struct HudRun(string SessionId, long SceneGeneration, string RunId, bool Paused = false)
{
    internal bool Matches(GameStateSnapshot? state)
        => state is { Scene: "Level", Live: not null } && state.Paused == Paused && state.IsPlaying == !Paused &&
           state.SessionId == SessionId && state.SceneGeneration == SceneGeneration && state.RunId == RunId;
}

internal interface IStockHudBackend
{
    bool SupportsHudSections { get; }
    // A null result means only that PauseUIControl has already switched
    // surfaces ahead of the observed lifecycle. Real mount failures throw.
    IStockHudLabel? TryMountHudText(string text, bool paused);
}

internal interface IStockHudLabel : IDisposable
{
    // Called at the sample cadence, even for unchanged text. An expired
    // controller or destroyed Canvas invalidates the lease before any write.
    bool Present(string text);
}

internal sealed partial class UiInputService
{
    private readonly Dictionary<string, HudSection> _hudSections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HudSection> _pauseSections = new(StringComparer.Ordinal);
    private bool HasHudSections => _hudSections.Count != 0 || _pauseSections.Count != 0;
    internal Func<HudRun?>? HudRun { get; init; }
    internal Func<GameStateSnapshot?>? HudSnapshot { get; init; }
    private HudRun? _hudRun;
    private IStockHudLabel? _hudLabel;
    private double _nextHud;
    private bool _readingHud, _reportedHud, _awaitingHudPhase;
    private long _hudRevision;

    internal sealed partial class View
    {
        public OperationResult<IDisposable> AddHudSection(string id, Func<GameStateSnapshot, string?> format)
            => RegisterSection(id, format, false);
        public OperationResult<IDisposable> AddPauseSection(string id, Func<GameStateSnapshot, string?> format)
            => RegisterSection(id, format, true);
        private OperationResult<IDisposable> RegisterSection(string id, Func<GameStateSnapshot, string?> format, bool paused)
        {
            if (Check() is { } error) return OperationResult<IDisposable>.Fail(error);
            if (!UiLocalIds.IsValid(id) || format is null)
                return OperationResult<IDisposable>.Fail(ErrorCode.InvalidArgument, "Expected a local HUD ID and formatter.");
            if (_owner.HudRun is null || _owner.HudSnapshot is null ||
                _owner._backend is not IStockHudBackend { SupportsHudSections: true })
                return OperationResult<IDisposable>.Fail(ErrorCode.OperationUnsupported, "No verified gameplay HUD for this build.");
            if (!_context.GetCapability(AdapterOperationCapabilityIds.RunRead).Available &&
                !_context.GetCapability(GameCapabilityIds.Runs).Available)
                return OperationResult<IDisposable>.Fail(ErrorCode.CapabilityUnavailable,
                    "Declare riz.runs.read or riz.runs for gameplay statistics.", AdapterOperationCapabilityIds.RunRead);
            string key = UiLocalIds.Qualify(PluginId, id);
            var entries = paused ? _owner._pauseSections : _owner._hudSections;
            if (entries.ContainsKey(key))
                return OperationResult<IDisposable>.Fail(ErrorCode.Conflict, "HUD section ID already in use.");
            if (entries.Count >= 4)
                return OperationResult<IDisposable>.Fail(ErrorCode.QuotaExceeded, "The gameplay HUD has four lines.");
            var section = Own(new HudSection(this, _owner, key, id, format, paused));
            entries.Add(key, section);
            _owner._hudRevision++;
            if (_owner._hudRun?.Paused == paused) _owner._nextHud = 0;
            return OperationResult<IDisposable>.Ok(section);
        }
    }

    private sealed class HudSection : IDisposable
    {
        private readonly View _view;
        private readonly UiInputService _owner;
        private readonly string _key;
        private Func<GameStateSnapshot, string?>? _format;
        private bool _reported;
        private readonly bool _paused;
        internal string PluginId => _view.PluginId;
        internal string Id { get; }
        internal bool Active => _format is not null && _view.Active;
        internal TextOutcome Display;
        internal HudSection(View view, UiInputService owner, string key, string id, Func<GameStateSnapshot, string?> format, bool paused)
            => (_view, _owner, _key, Id, _format, _paused) = (view, owner, key, id, format, paused);

        internal string[]? Read(GameStateSnapshot sample)
        {
            if (!_view.Active || _format is null) return null;
            try
            {
                var text = _format(sample);
                if (!_view.Active || _format is null) return null;
                if (string.IsNullOrWhiteSpace(text))
                {
                    Display = new(UiTextState.Hidden);
                    _reported = false;
                    return null;
                }
                if (text.Length > 140 || text.Any(c => c is '<' or '>' || char.IsControl(c) && c is not ('\n' or '\r')))
                    throw new ArgumentException("Expected plain HUD text.");
                var lines = text.Replace("\r\n", "\n").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length is < 1 or > 3 || lines.Any(line => line.Length > 44 || line.Contains('\r')))
                    throw new ArgumentException("Use up to three HUD lines of 44 characters each.");
                _reported = false;
                return lines;
            }
            catch (Exception error)
            {
                Display = new(UiTextState.FormatFailed, Failure: error is ArgumentException
                    ? ErrorCode.InvalidArgument : ErrorCode.InternalError);
                if (!_reported) _owner.Report(LogLevel.Warning, $"HUD section {_key} failed.", error);
                _reported = true;
                return null;
            }
        }

        public void Dispose()
        {
            _owner._main.VerifyAccess();
            if (_format is null) return;
            _format = null;
            (_paused ? _owner._pauseSections : _owner._hudSections).Remove(_key);
            _owner._hudRevision++;
            _view.Forget(this);
            if (_owner._hudRun?.Paused == _paused) _owner.ClearHud();
        }
    }

    internal void TickHud(double now)
    {
        if (_readingHud || _disposed || !HasHudSections) return;
        _readingHud = true;
        try
        {
            // This identity comes from the existing lifecycle observer. Check it
            // every frame so a pause, retry or lost source removes stale text.
            var current = HudRun!();
            if (_hudRun != current)
            {
                ClearHud();
                _hudRun = current;
                _reportedHud = false;
            }
            if (current is not { } run || now < _nextHud) return;
            var entries = run.Paused ? _pauseSections : _hudSections;
            if (entries.Count == 0) return;
            _nextHud = now + .25;
            var revision = _hudRevision;
            foreach (var item in entries.Values) item.Display = default;
            var sample = HudSnapshot!();
            bool Valid() => !_disposed && revision == _hudRevision && HudRun!() == run;
            if (!run.Matches(sample) || !Valid()) { ReleaseHudLabel(); return; }
            var sections = new List<(HudSection Item, string[] Lines)>();
            foreach (var item in entries.Values.ToArray())
            {
                if (item.Read(sample!) is { } lines) sections.Add((item, lines));
                if (!Valid()) { ClearHud(); return; }
            }
            if (sections.Count == 0) { ReleaseHudLabel(); return; }
            // Keep at least one line for each contributing owner, preserving
            // per-section line order when the shared four-line area is full.
            int spare = 4 - sections.Count;
            var visible = new List<string>(4);
            foreach (var (item, lines) in sections)
            {
                int extra = Math.Min(spare, lines.Length - 1);
                visible.AddRange(lines.Take(extra + 1));
                // Queries are blocked during this pass. A failed or invalidated
                // mount below must withdraw every provisional attachment.
                item.Display = new(UiTextState.Attached, lines.Length, extra + 1);
                spare -= extra;
            }
            var text = string.Join("\n", visible);
            if (_hudLabel is not null && !_hudLabel.Present(text)) ReleaseHudLabel();
            if (!Valid()) { ClearHud(); return; }
            _hudLabel ??= ((IStockHudBackend)_backend).TryMountHudText(text, run.Paused);
            if (!Valid()) { ClearHud(); return; }
            if (_hudLabel is null)
            {
                // The pause command can take effect during the same host tick.
                // Withdraw provisional attachments without formatting against
                // the other surface. A new HudRun resets the sample deadline.
                if (_awaitingHudPhase)
                    throw new InvalidOperationException("The controller pause state still differs from the observed HUD.");
                _awaitingHudPhase = true;
                foreach (var (item, _) in sections) item.Display = default;
                return;
            }
            _awaitingHudPhase = false;
            _reportedHud = false;
        }
        catch (Exception error)
        {
            ReleaseHudLabel();
            if (_hudRun is { } run)
            {
                var failure = FailureCode(error);
                foreach (var item in (run.Paused ? _pauseSections : _hudSections).Values)
                    item.Display = item.Display.FailedMount(failure);
            }
            _nextHud = now + 2;
            if (!_reportedHud) Report(LogLevel.Warning, "Original gameplay HUD unavailable.", error);
            _reportedHud = true;
        }
        finally { _readingHud = false; }
    }

    private void ClearHud()
    {
        _hudRun = null;
        _awaitingHudPhase = false;
        _nextHud = 0;
        foreach (var item in _hudSections.Values) item.Display = default;
        foreach (var item in _pauseSections.Values) item.Display = default;
        ReleaseHudLabel();
    }

    private void ReleaseHudLabel()
    {
        var slot = _hudLabel;
        _hudLabel = null;
        try { slot?.Dispose(); }
        catch (Exception error) { Report(LogLevel.Warning, "Original gameplay HUD cleanup failed.", error); }
    }
}
