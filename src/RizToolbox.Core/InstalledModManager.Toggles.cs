using RizToolbox.Sdk;
using Registration = RizToolbox.Sdk.OperationResult<RizToolbox.Sdk.IModToggle>;
using Selection = RizToolbox.Sdk.OperationResult<RizToolbox.Sdk.ModToggleSnapshot>;
using Rows = RizToolbox.Sdk.OperationResult<System.Collections.Generic.IReadOnlyList<RizToolbox.Sdk.ModToggleSnapshot>>;

namespace RizToolbox.Core;

public sealed partial class InstalledModManager
{
    // Store only live registrations. Configuration stays in the owner's existing
    // directory. Menu clients never receive its context, paths or callbacks.
    private readonly Dictionary<(string Plugin, string Key), Toggle> _toggles = new();

    private sealed partial class View
    {
        public Registration AddToggle(string id, string label, bool defaultValue = false)
        {
            Context.MainThread.VerifyAccess();
            if (Expired) return Registration.Fail(ErrorCode.ScopeExpired, "Mod disabled.");
            if (id is not { Length: >= 1 and <= 40 } ||
                !id.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_') ||
                string.IsNullOrWhiteSpace(label) || label.Length > 40 || label.Trim() != label ||
                label.Any(c => char.IsControl(c) || c is '<' or '>' || char.GetUnicodeCategory(c) is
                    System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or
                    System.Globalization.UnicodeCategory.ParagraphSeparator))
                return Registration.Fail(ErrorCode.InvalidArgument, "A local ID and a short, plain label are required.");
            var key = (Context.PluginId, "toggle-" + id.ToLowerInvariant());
            if (_owner._toggles.ContainsKey(key))
                return Registration.Fail(ErrorCode.Conflict, "A toggle with this ID already exists.");
            if (_owner._toggles.Keys.Count(x => x.Plugin == Context.PluginId) >= 32)
                return Registration.Fail(ErrorCode.QuotaExceeded, "A mod can publish up to 32 switches.");
            var initial = Context.Configuration.Load(key.Item2, () => defaultValue);
            if (!initial.Success) return Registration.Fail(initial.Error!);
            var toggle = new Toggle(this, key, new(Context.PluginId, id, label, initial.Value, Guid.NewGuid(), 0), defaultValue);
            _owner._toggles.Add(key, toggle);
            return Registration.Ok(toggle);
        }

        public Rows ReadToggles(InstalledMod expected)
        {
            Context.MainThread.VerifyAccess();
            if (Expired) return Rows.Fail(ErrorCode.ScopeExpired, "Mod disabled.");
            if (expected is null) return Rows.Fail(ErrorCode.InvalidArgument, "Read an installed mod first.");
            if (!_owner._host.ReadInstalled().Any(x => Same(x, expected)))
                return Rows.Fail(ErrorCode.TargetExpired, "The selected package changed.");
            return Rows.Ok(_owner._toggles.Values.Where(x => x.IsActive && x.Row.PluginId == expected.Id &&
                expected.State == InstalledModState.Enabled).Select(x => x.Row).ToArray());
        }

        public Task<Selection> RequestToggleAsync(ModToggleSnapshot expected)
        {
            Context.MainThread.VerifyAccess();
            if (Expired) return Task.FromResult(Selection.Fail(ErrorCode.ScopeExpired, "Mod disabled."));
            var toggle = _owner._toggles.Values.FirstOrDefault(x => x.IsActive && x.Row == expected);
            var before = _owner._host.ReadInstalled();
            if (toggle is null || !before.Any(x => x.State == InstalledModState.Enabled && x.Id == toggle.Row.PluginId))
                return Task.FromResult(Selection.Fail(ErrorCode.TargetExpired, "The selected option changed."));
            // Use the registered value and label even if the caller supplied a reconstructed row.
            var row = toggle.Row;
            var prompt = new UiChoicePrompt("toggle-confirm", "确认更改设置",
                $"{row.PluginId}    {row.Id}\n{row.Label}    {(row.Value ? "开 → 关" : "关 → 开")}\n请求来自 {Context.PluginId}");
            return _owner.Confirm(this, before, prompt, () => toggle.Save(row), toggle);
        }

        internal void Remove(Toggle option, (string Plugin, string Key) key)
        {
            _owner._toggles.Remove(key);
            if (_owner._pending is { } pending && ReferenceEquals(pending.Option, option))
                _owner.Cancel(pending, new(ErrorCode.TargetExpired, "Option withdrawn."));
        }
    }

    private sealed class Toggle : IModToggle
    {
        internal readonly View Owner;
        private readonly (string Plugin, string Key) _key;
        private readonly bool _defaultValue;
        private bool _withdrawn;
        internal ModToggleSnapshot Row { get; private set; }
        public bool IsActive => !_withdrawn && !Owner.Expired;
        public bool Value => IsActive && Row.Value;

        internal Toggle(View owner, (string Plugin, string Key) key, ModToggleSnapshot row, bool defaultValue)
            => (Owner, _key, Row, _defaultValue) = (owner, key, row, defaultValue);

        internal Selection Save(ModToggleSnapshot expected)
        {
            if (!IsActive || Row != expected)
                return Selection.Fail(ErrorCode.TargetExpired, "Option changed before confirmation.");
            var config = Owner.Context.Configuration;
            var prior = config.Load(_key.Key, () => _defaultValue);
            if (!prior.Success) return Selection.Fail(prior.Error!);
            if (prior.Value != Row.Value)
                return Selection.Fail(ErrorCode.Conflict, "Saved option changed. Reload the mod.");
            var next = Row with { Value = !Row.Value, Revision = checked(Row.Revision + 1) };
            var saved = config.Save(_key.Key, next.Value);
            if (!saved.Success) return Selection.Fail(saved.Error!);
            Row = next;
            return Selection.Ok(next);
        }

        public void Dispose()
        {
            if (!IsActive) return;
            Owner.Context.MainThread.VerifyAccess();
            Withdraw();
        }

        internal void Withdraw()
        {
            if (_withdrawn) return;
            _withdrawn = true;
            Owner.Remove(this, _key);
        }
    }
}
