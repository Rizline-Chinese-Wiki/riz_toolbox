namespace RizToolbox.Sdk;

public static class ModManagementCapabilityIds
{
    public const string Installed = "riz.mods.installed";
}

public enum InstalledModState { Disabled, Enabling, Enabled, Disabling, Faulted, Waiting }

/// <summary>One registered managed package. A dependency can be running without an explicit
/// enable request. InstanceId changes on replacement, even for a same-version rebuild.</summary>
public sealed record InstalledMod(string Id, Version Version, Guid InstanceId, InstalledModState State,
    bool DesiredEnabled, bool ExplicitlyDisabled, IReadOnlyList<string> Requires, ErrorCode? Failure);

/// <summary>The state observed after reconciliation. Waiting is a recorded request, not a running mod.
/// Storage or cleanup failures are returned as operation failures. Read again to see the live state.</summary>
public sealed record ModActivationReceipt(InstalledMod Current, bool RequestedEnabled);

/// <summary>Replacement has completed. Current has a new InstanceId and remains explicitly
/// disabled. Sha256 identifies the entry assembly approved in the stock dialog.</summary>
public sealed record ModReloadReceipt(InstalledMod Current, string Sha256);

/// <summary>A live, read-only switch owned by the registering scope. Read it when the
/// feature is used. Dispose to withdraw it early. Disabled switches do not lose their saved value.</summary>
public interface IModToggle : IDisposable
{
    bool IsActive { get; }
    bool Value { get; }
}

/// <summary>A persistent list selection. Value is the exact option ID, or null after withdrawal.</summary>
public interface IModChoice : IDisposable
{
    bool IsActive { get; }
    string? Value { get; }
}

/// <summary>Identify choices with stable, non-localized IDs. The label is used only for display.</summary>
public sealed record ModChoiceItem(string Id, string Label);

/// <summary>RegistrationId changes on re-enable. Revision protects against an older menu,
/// even if a setting has since changed back. Pass the selected snapshot back unchanged.</summary>
public abstract record ModSettingSnapshot(string PluginId, string Id, string Label, Guid RegistrationId, long Revision);

public sealed record ModToggleSnapshot(string PluginId, string Id, string Label, bool Value,
    Guid RegistrationId, long Revision) : ModSettingSnapshot(PluginId, Id, Label, RegistrationId, Revision);

/// <summary>The selected value is an ID from the read-only list. Display order does not affect persistence.</summary>
public sealed record ModChoiceSnapshot(string PluginId, string Id, string Label, string Value,
    IReadOnlyList<ModChoiceItem> Items, Guid RegistrationId, long Revision)
    : ModSettingSnapshot(PluginId, Id, Label, RegistrationId, Revision);

/// <summary>Player-facing management of registered packages on the main thread. Does not install files.</summary>
public interface IInstalledModService
{
    OperationResult<IReadOnlyList<InstalledMod>> Read();

    /// <summary>Expose one persistent switch for the calling mod. No UI or file paths required.
    /// IDs use 1–40 ASCII letters, digits, hyphens or underscores and ignore letter case.</summary>
    OperationResult<IModToggle> AddToggle(string id, string label, bool defaultValue = false);
    /// <summary>Register two to four labeled choices. Each item ID is unique ignoring case.
    /// The default and selection must use the exact ID spelling. A mod may register up to
    /// 32 controls in total. The host copies and validates the list during registration.</summary>
    OperationResult<IModChoice> AddChoice(string id, string label, string defaultValue, params ModChoiceItem[] items);
    /// <summary>Only returns controls explicitly registered by this running instance.</summary>
    OperationResult<IReadOnlyList<ModSettingSnapshot>> ReadSettings(InstalledMod expected);
    /// <summary>Ask the player to invert one option in the main menu or song selection. Same confirmation,
    /// scene and cancellation rules as activation. A successful receipt includes the saved value.</summary>
    Task<OperationResult<ModToggleSnapshot>> RequestToggleAsync(ModToggleSnapshot expected);
    /// <summary>Ask for stock confirmation before changing a list selection. Requires a fresh
    /// row and a different registered option ID. Does not write when cancelled.</summary>
    Task<OperationResult<ModChoiceSnapshot>> RequestChoiceAsync(ModChoiceSnapshot expected, string itemId);

    /// <summary>Request a stock confirmation in the main menu or song selection. Requires riz.scenes and riz.ui.windows.
    /// The host alone handles the player's answer. The task finishes at a later host boundary, or
    /// fails on cancel, withdrawal, stale data or persistence errors. Never wait on the game thread.</summary>
    Task<OperationResult<ModActivationReceipt>> RequestActivationAsync(InstalledMod expected, bool enable);

    /// <summary>Developer only. Request a new managed instance for a disabled, reloadable external
    /// mod in the main menu or song selection. Requires riz.developer.inspect, riz.scenes and riz.ui.windows. Stages the
    /// changed DLL before stock confirmation and never edits disk or activates the replacement.
    /// Call from the main thread and observe completion asynchronously.</summary>
    Task<OperationResult<ModReloadReceipt>> RequestReloadAsync(InstalledMod expected);
}
