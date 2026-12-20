using RizToolbox.Sdk;
using ToggleResult = RizToolbox.Sdk.OperationResult<RizToolbox.Sdk.IModToggle>;
using ChoiceResult = RizToolbox.Sdk.OperationResult<RizToolbox.Sdk.IModChoice>;
using Rows = RizToolbox.Sdk.OperationResult<System.Collections.Generic.IReadOnlyList<RizToolbox.Sdk.ModSettingSnapshot>>;

namespace RizToolbox.Core;

public sealed partial class InstalledModManager
{
    // One identity space per owner. Views expose immutable data, never another
    // plugin's live handle, configuration, path or callback.
    private readonly Dictionary<(string Plugin, string Key), Setting> _settings = new();

    private static bool ValidId(string? id) => id is { Length: >= 1 and <= 40 } &&
        id.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');

    private static bool Plain(string? label, int limit) => !string.IsNullOrWhiteSpace(label) &&
        label.Length <= limit && label.Trim() == label && !label.Any(c => char.IsControl(c) ||
            c is '<' or '>' || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format or
            System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator);

    private sealed partial class View
    {
        private OperationError? CheckSetting(string id, string label)
        {
            Context.MainThread.VerifyAccess();
            if (Expired) return new(ErrorCode.ScopeExpired, "Mod disabled.");
            if (!ValidId(id) || !Plain(label, 40))
                return new(ErrorCode.InvalidArgument, "A local ID and a short, plain label are required.");
            if (_owner._settings.ContainsKey((Context.PluginId, id.ToLowerInvariant())))
                return new(ErrorCode.Conflict, "A setting with this ID already exists.");
            if (_owner._settings.Keys.Count(x => x.Plugin == Context.PluginId) >= 32)
                return new(ErrorCode.QuotaExceeded, "A mod can publish up to 32 settings.");
            return null;
        }

        public ToggleResult AddToggle(string id, string label, bool defaultValue = false)
        {
            if (CheckSetting(id, label) is { } error) return ToggleResult.Fail(error);
            string key = "toggle-" + id.ToLowerInvariant();
            var initial = Context.Configuration.Load(key, () => defaultValue);
            if (!initial.Success) return ToggleResult.Fail(initial.Error!);
            var toggle = new Toggle(this, key, new(Context.PluginId, id, label, initial.Value, Guid.NewGuid(), 0), defaultValue);
            _owner._settings.Add(toggle.Key, toggle);
            return ToggleResult.Ok(toggle);
        }

        public ChoiceResult AddChoice(string id, string label, string defaultValue, params ModChoiceItem[] items)
        {
            if (CheckSetting(id, label) is { } error) return ChoiceResult.Fail(error);
            if (items is not { Length: >= 2 and <= 4 })
                return ChoiceResult.Fail(ErrorCode.InvalidArgument, "The original menu supports two to four choices.");
            var options = Array.AsReadOnly((ModChoiceItem[])items.Clone());
            if (options.Any(i => i is null || !ValidId(i.Id) || !Plain(i.Label, 32)) ||
                options.Select(i => i.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count ||
                options.Select(i => i.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count ||
                !options.Any(i => i.Id == defaultValue))
                return ChoiceResult.Fail(ErrorCode.InvalidArgument, "Use distinct IDs and plain labels, and an exact default ID.");
            string key = "choice-" + id.ToLowerInvariant();
            var initial = Context.Configuration.Load(key, () => defaultValue);
            if (!initial.Success) return ChoiceResult.Fail(initial.Error!);
            if (!options.Any(i => i.Id == initial.Value))
                return ChoiceResult.Fail(ErrorCode.ConfigInvalid, "Saved selection is not an available option.");
            var choice = new Choice(this, key,
                new(Context.PluginId, id, label, initial.Value!, options, Guid.NewGuid(), 0), defaultValue);
            _owner._settings.Add(choice.Key, choice);
            return ChoiceResult.Ok(choice);
        }

        public Rows ReadSettings(InstalledMod expected)
        {
            Context.MainThread.VerifyAccess();
            if (Expired) return Rows.Fail(ErrorCode.ScopeExpired, "Mod disabled.");
            if (expected is null) return Rows.Fail(ErrorCode.InvalidArgument, "Read an installed mod first.");
            if (!_owner._host.ReadInstalled().Any(x => Same(x, expected)))
                return Rows.Fail(ErrorCode.TargetExpired, "The selected package changed.");
            return Rows.Ok(_owner._settings.Values.Where(x => x.IsActive && x.Row.PluginId == expected.Id &&
                expected.State == InstalledModState.Enabled).Select(x => x.Row).ToArray());
        }

        public Task<OperationResult<ModToggleSnapshot>> RequestToggleAsync(ModToggleSnapshot expected)
            => RequestSetting<Toggle, ModToggleSnapshot>(expected, (toggle, row, before) =>
                _owner.Confirm(this, before, Prompt(row, row.Value ? "开 → 关" : "关 → 开"),
                    () => toggle.Save(row, row.Value, !row.Value,
                        row with { Value = !row.Value, Revision = checked(row.Revision + 1) }), toggle));

        public Task<OperationResult<ModChoiceSnapshot>> RequestChoiceAsync(ModChoiceSnapshot expected, string itemId)
            => RequestSetting<Choice, ModChoiceSnapshot>(expected, (choice, row, before) =>
            {
                var selected = row.Items.SingleOrDefault(item => item.Id == itemId);
                if (selected is null || selected.Id == row.Value)
                    return Task.FromResult(OperationResult<ModChoiceSnapshot>.Fail(ErrorCode.InvalidArgument,
                        "Select a different registered option."));
                string prior = row.Items.Single(item => item.Id == row.Value).Label;
                return _owner.Confirm(this, before, Prompt(row, $"{prior} → {selected.Label}"),
                    () => choice.Save(row, row.Value, selected.Id,
                        row with { Value = selected.Id, Revision = checked(row.Revision + 1) }), choice);
            });

        private UiChoicePrompt Prompt(ModSettingSnapshot row, string change) => new("setting-confirm", "确认更改设置",
            $"{row.PluginId}    {row.Id}\n{row.Label}    {change}\n请求来自 {Context.PluginId}");

        private Task<OperationResult<TRow>> RequestSetting<TSetting, TRow>(TRow expected,
            Func<TSetting, TRow, IReadOnlyList<InstalledMod>, Task<OperationResult<TRow>>> request)
            where TRow : ModSettingSnapshot where TSetting : Setting
        {
            Context.MainThread.VerifyAccess();
            if (Expired) return Task.FromResult(OperationResult<TRow>.Fail(ErrorCode.ScopeExpired, "Mod disabled."));
            // Check the host row first. Never display a caller's label or accept
            // its choice list as the source of allowed values.
            if (expected is not null && ValidId(expected.Id) &&
                _owner._settings.TryGetValue((expected.PluginId, expected.Id.ToLowerInvariant()), out var any) &&
                any is TSetting setting && setting.IsActive && any.Row is TRow row && row.Equals(expected))
            {
                var before = _owner._host.ReadInstalled();
                if (before.Any(x => x.State == InstalledModState.Enabled && x.Id == row.PluginId))
                    return request(setting, row, before);
            }
            return Task.FromResult(OperationResult<TRow>.Fail(ErrorCode.TargetExpired, "The selected option changed."));
        }

        internal void Remove(Setting option)
        {
            _owner._settings.Remove(option.Key);
            if (_owner._pending is { } pending && ReferenceEquals(pending.Option, option))
                _owner.Cancel(pending, new(ErrorCode.TargetExpired, "Option withdrawn."));
        }
    }

    private abstract class Setting : IDisposable
    {
        internal readonly View Owner;
        internal readonly (string Plugin, string Key) Key;
        private bool _withdrawn;
        internal ModSettingSnapshot Row { get; private protected set; }
        public bool IsActive => !_withdrawn && !Owner.Expired;

        protected Setting(View owner, ModSettingSnapshot row)
            => (Owner, Key, Row) = (owner, (row.PluginId, row.Id.ToLowerInvariant()), row);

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
            Owner.Remove(this);
        }
    }


    private abstract class Setting<T, TRow> : Setting where TRow : ModSettingSnapshot
    {
        private readonly string _storageKey;
        private readonly T _defaultValue;

        protected Setting(View owner, string storageKey, TRow row, T defaultValue)
            : base(owner, row) => (_storageKey, _defaultValue) = (storageKey, defaultValue);

        internal OperationResult<TRow> Save(TRow expected, T priorValue, T value, TRow next)
        {
            if (!IsActive || !ReferenceEquals(Row, expected))
                return OperationResult<TRow>.Fail(ErrorCode.TargetExpired, "Option changed before confirmation.");
            var config = Owner.Context.Configuration;
            var prior = config.Load(_storageKey, () => _defaultValue);
            if (!prior.Success) return OperationResult<TRow>.Fail(prior.Error!);
            if (!EqualityComparer<T>.Default.Equals(prior.Value, priorValue))
                return OperationResult<TRow>.Fail(ErrorCode.Conflict, "Saved option changed. Reload the mod.");
            var saved = config.Save(_storageKey, value);
            if (!saved.Success) return OperationResult<TRow>.Fail(saved.Error!);
            Row = next;
            return OperationResult<TRow>.Ok(next);
        }
    }

    private sealed class Toggle : Setting<bool, ModToggleSnapshot>, IModToggle
    {
        internal Toggle(View owner, string key, ModToggleSnapshot row, bool initial) : base(owner, key, row, initial) { }
        public bool Value => IsActive && ((ModToggleSnapshot)Row).Value;
    }

    private sealed class Choice : Setting<string, ModChoiceSnapshot>, IModChoice
    {
        internal Choice(View owner, string key, ModChoiceSnapshot row, string initial) : base(owner, key, row, initial) { }
        public string? Value => IsActive ? ((ModChoiceSnapshot)Row).Value : null;
    }
}
