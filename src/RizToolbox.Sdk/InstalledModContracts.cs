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

/// <summary>Player-facing management of registered packages on the main thread. Does not install files.</summary>
public interface IInstalledModService
{
    OperationResult<IReadOnlyList<InstalledMod>> Read();

    /// <summary>Request a stock confirmation in LevelList. Requires riz.scenes and riz.ui.windows.
    /// The host alone handles the player's answer. The task finishes at a later host boundary, or
    /// fails on cancel, withdrawal, stale data or persistence errors. Never wait on the game thread.</summary>
    Task<OperationResult<ModActivationReceipt>> RequestActivationAsync(InstalledMod expected, bool enable);
}
