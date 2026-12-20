namespace RizToolbox.Sdk;

public static class PackageCapabilityIds
{
    public const string Catalog = "riz.packages.catalog";
}

/// <summary>A single inbox entry. Names are relative to the provider, never absolute paths.
/// The local provider inspects directory metadata only until an entry is selected.</summary>
public sealed record PackageArchive(string Name, long Bytes, long ModifiedUtcTicks);

/// <summary>An imported mod with a Player ownership receipt. Does not include bundled,
/// manually copied or Creator-managed packages.</summary>
public sealed record ManagedModPackage(string Id, Version Version, string ReceiptSha256);

public enum PackageChange { Import, Update, Remove }

/// <summary>An unapproved proposal. This is not an installation or permission to execute code.</summary>
public sealed record PackageRequest(Guid Id, string RequestedBy, PackageChange Change, PackageArchive? Archive,
    string? ArchiveSha256, ManagedModPackage? Target);

public sealed record PackageCatalogSnapshot(IReadOnlyList<PackageArchive> Archives,
    IReadOnlyList<ManagedModPackage> ManagedMods, IReadOnlyList<PackageRequest> Pending, int Skipped);

/// <summary>Start operations on the main thread. I/O runs in the background. An accepted proposal
/// persists until withdrawn or separately reviewed in Player. No game files are replaced here.</summary>
public interface IPackageCatalogService
{
    Task<OperationResult<PackageCatalogSnapshot>> QueryAsync(CancellationToken cancellation = default);

    /// <summary>Import needs an archive, update needs both values, removal needs only the target.
    /// Pass records from QueryAsync. Player rechecks the exact file before asking for confirmation.</summary>
    Task<OperationResult<PackageRequest>> RequestAsync(PackageChange change, PackageArchive? archive,
        ManagedModPackage? target = null, CancellationToken cancellation = default);

    /// <summary>Withdraw a pending request made by this mod. A completed change cannot be undone here.</summary>
    Task<OperationResult<PackageRequest>> WithdrawAsync(PackageRequest request, CancellationToken cancellation = default);
}
