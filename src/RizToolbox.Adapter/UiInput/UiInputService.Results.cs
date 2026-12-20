using RizToolbox.Core.Input;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.UiInput;

// Unsupported backends never receive a request to build a debug window.
internal interface IStockResultBackend
{
    bool SupportsResultSections { get; }
    IDisposable MountResultText(string text);
}

internal sealed partial class UiInputService
{
    internal Func<RunFinished?>? CurrentResult { get; init; }
    private readonly Dictionary<string, Section> _sections = new(StringComparer.Ordinal);
    private IDisposable? _resultLabel;
    private RunFinished? _displayed;
    private bool _formatting;

    internal sealed partial class View
    {
        public OperationResult<IDisposable> AddResultSection(string id, Func<RunFinished, string?> format)
        {
            if (Check() is { } error) return OperationResult<IDisposable>.Fail(error);
            if (!UiLocalIds.IsValid(id) || format is null)
                return OperationResult<IDisposable>.Fail(ErrorCode.InvalidArgument, "Expected a local ID and result formatter.");
            if (_owner.CurrentResult is null || _owner._backend is not IStockResultBackend { SupportsResultSections: true })
                return OperationResult<IDisposable>.Fail(ErrorCode.OperationUnsupported, "Stock result layout unavailable for this build.");
            var key = UiLocalIds.Qualify(PluginId, id);
            if (_owner._sections.ContainsKey(key) || _owner._sections.Count >= 8)
                return OperationResult<IDisposable>.Fail(ErrorCode.Conflict, "Result section ID in use or registration limit reached.");
            var section = Own(new Section(this, _owner, key, format));
            _owner._sections.Add(key, section);
            _owner.ClearResult();
            return OperationResult<IDisposable>.Ok(section);
        }

        // Called through the host's private view when a LOCAL result owns the stock popup.
        internal string LocalSummary(RunFinished result)
            => Active ? _owner.FormatLocalResult(result) : "";
    }

    internal string FormatLocalResult(RunFinished result) => FormatSections(result, 36);

    private sealed class Section : IDisposable
    {
        private readonly View _view;
        private readonly UiInputService _owner;
        private readonly string _key;
        private Func<RunFinished, string?>? _format;
        private RunFinished? _previous;
        private string? _text;
        internal Section(View view, UiInputService owner, string key, Func<RunFinished, string?> format)
            => (_view, _owner, _key, _format) = (view, owner, key, format);

        internal string? Read(RunFinished copy)
        {
            if (!_view.Active || _format is null) return null;
            if (ReferenceEquals(_previous, copy)) return _text;
            _previous = copy;
            _text = null;
            try
            {
                var value = _format(copy);
                if (_view.Active && _format is not null && !string.IsNullOrWhiteSpace(value) &&
                    value.Length <= 64 && !value.Any(c => char.IsControl(c) || c is '<' or '>'))
                    _text = value.Trim();
            }
            catch (Exception ex) { _owner.Report(LogLevel.Warning, $"Result section {_key} failed.", ex); }
            return _text;
        }

        public void Dispose()
        {
            _owner._main.VerifyAccess();
            if (_format is null) return;
            _format = null;
            _previous = null;
            _text = null;
            _owner._sections.Remove(_key);
            _view.Forget(this);
            _owner.ClearResult();
        }
    }

    private string FormatSections(RunFinished copy, int max)
    {
        if (_sections.Count == 0 || _formatting) return "";
        _formatting = true;
        try
        {
            var parts = new List<string>();
            foreach (var item in _sections.Values.ToArray())
            {
                if (item.Read(copy) is not { } text) continue;
                if (text.Length + (parts.Count == 0 ? 0 : 3) > max) continue;
                max -= text.Length + (parts.Count == 0 ? 0 : 3);
                parts.Add(text);
            }
            return string.Join("   ", parts);
        }
        finally { _formatting = false; }
    }

    private void TickResult()
    {
        if (_sections.Count == 0 || _formatting) return;
        try
        {
            var copy = CurrentResult!();
            if (ReferenceEquals(copy, _displayed)) return;
            ClearResult();
            if (copy is null) return;
            _displayed = copy;
            var text = FormatSections(copy, 64);
            // A formatter can unregister itself or disable another mod.
            if (text.Length != 0 && ReferenceEquals(_displayed, copy) && !_disposed)
                _resultLabel = ((IStockResultBackend)_backend).MountResultText(text);
        }
        catch (Exception ex) { Report(LogLevel.Warning, "Original result area unavailable for this result.", ex); }
    }

    private void ClearResult()
    {
        _displayed = null;
        var label = _resultLabel;
        _resultLabel = null;
        try { label?.Dispose(); }
        catch (Exception ex) { Report(LogLevel.Warning, "Original result area cleanup failed.", ex); }
    }
}
