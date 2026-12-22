using RizToolbox.Sdk;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class UiInputService
{
    // A display outcome carries no formatter, Unity reference or formatted text.
    internal readonly record struct TextOutcome(UiTextState State, int Requested = 0, int Attached = 0,
        ErrorCode? Failure = null)
    {
        internal TextOutcome FailedMount(ErrorCode error)
            => State == UiTextState.Attached ? new(UiTextState.Unavailable, Requested, 0, error) : this;

        internal UiTextSectionSnapshot Copy(string owner, string id, UiTextLocation location)
            => new(owner, id, location, State, Requested, Attached, Failure);
    }

    internal sealed partial class View
    {
        public OperationResult<IReadOnlyList<UiTextSectionSnapshot>> ReadTextSections(bool includeOtherMods = false)
        {
            if (Check() is { } error) return OperationResult<IReadOnlyList<UiTextSectionSnapshot>>.Fail(error);
            if (includeOtherMods && !_context.GetCapability(DeveloperCapabilityIds.Inspect).Available)
                return OperationResult<IReadOnlyList<UiTextSectionSnapshot>>.Fail(ErrorCode.CapabilityUnavailable,
                    "Reading other mods' text status requires a Developer session.", DeveloperCapabilityIds.Inspect);
            if (_owner._readingHud || _owner._formatting)
                return OperationResult<IReadOnlyList<UiTextSectionSnapshot>>.Fail(ErrorCode.NotReady,
                    "Read section status after the current UI update.");

            var rows = new List<UiTextSectionSnapshot>();
            AddHud(_owner._hudSections, UiTextLocation.GameplayHud);
            AddHud(_owner._pauseSections, UiTextLocation.PauseMenu);
            var report = _owner._localText ?? _owner._stockText;
            foreach (var item in _owner._sections.Values)
            {
                if (!item.Active || (!includeOtherMods && item.PluginId != PluginId)) continue;
                var state = report?.Read(item.Ticket) ?? default;
                rows.Add(state.Copy(item.PluginId, item.Id, _owner._localText is null
                    ? UiTextLocation.Result : UiTextLocation.LocalResult));
            }
            return OperationResult<IReadOnlyList<UiTextSectionSnapshot>>.Ok(rows.AsReadOnly());

            void AddHud(Dictionary<string, HudSection> items, UiTextLocation location)
            {
                foreach (var item in items.Values)
                    if (item.Active && (includeOtherMods || item.PluginId == PluginId))
                        rows.Add(item.Display.Copy(item.PluginId, item.Id, location));
            }
        }
    }

    // The LOCAL presenter confirms its popup separately from the stock result
    // label. A registration gets a fresh ticket even if a mod immediately
    // registers the same ID. An old popup can neither claim nor clear a new one.
    private ResultTextReport? _stockText, _localText;

    internal sealed class ResultTextReport : IDisposable
    {
        private UiInputService? _owner;
        private readonly Dictionary<object, TextOutcome> _outcomes = new();
        private ErrorCode? _failure;
        internal ResultTextReport(UiInputService owner) => _owner = owner;
        internal void Add(object ticket, TextOutcome outcome) => _outcomes.Add(ticket, outcome);
        internal TextOutcome Read(object ticket)
        {
            var outcome = _outcomes.GetValueOrDefault(ticket);
            return _failure is { } error ? outcome.FailedMount(error) : outcome;
        }
        internal void Publish(bool local, ErrorCode? failure)
        {
            if (_owner is not { } owner || owner._disposed) return;
            _failure = failure;
            if (local) owner._localText = this;
            else owner._stockText = this;
        }
        public void Dispose()
        {
            if (_owner is not { } owner) return;
            if (ReferenceEquals(owner._localText, this)) owner._localText = null;
            if (ReferenceEquals(owner._stockText, this)) owner._stockText = null;
            _owner = null;
        }
    }
}
