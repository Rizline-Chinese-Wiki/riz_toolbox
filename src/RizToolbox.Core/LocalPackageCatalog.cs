using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using RizToolbox.Sdk;

namespace RizToolbox.Core;

/// <summary>One provider shared by the game and Player. Merely constructing it never scans disk.
/// Only ZIP names, lengths and timestamps are listed. Only a selected file is hashed.</summary>
public sealed class LocalPackageCatalog
{
    internal const string Inbox = "Inbox";
    internal const string Receipts = "package-receipts";
    internal const string Requests = "package-requests";
    private const long MaxZip = 64L * 1024 * 1024;
    private const int MaxRequests = 32;
    private readonly string _root;
    private readonly object _gate = new();

    public LocalPackageCatalog(string dataDirectory) => _root = Path.GetFullPath(dataDirectory);
    public IPackageCatalogService ForPlugin(IPluginContext context) => new View(this, context);

    // Receipt details and file operations belong to the external installer.
    private sealed record Header(int Schema, string Id, Version Version);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 12 };
    private sealed class Changed : IOException { internal Changed(string text) : base(text) { } }

    private static bool Id(string? id) => id is { Length: > 0 and <= 128 } &&
        Regex.IsMatch(id, @"\A[a-z0-9][a-z0-9._-]*\z") && !id.EndsWith('.');
    private static bool Hash(string? hash) => hash is { Length:64 } && Regex.IsMatch(hash, @"\A[0-9a-f]+\z");
    internal static bool ValidArchive(string? name) => name is { Length: >4 and <=160 } &&
        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.IndexOfAny(new[]{'/', '\\', ':', '<', '>'}) < 0 &&
        !name.Any(x => char.IsControl(x) || char.GetUnicodeCategory(x) is
            System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or
            System.Globalization.UnicodeCategory.ParagraphSeparator) &&
        !Regex.IsMatch(name, @"\A(con|prn|aux|nul|com[1-9]|lpt[1-9]) *\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Digest(Stream bytes)
    {
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(bytes)).ToLowerInvariant();
    }

    private string DirectoryPath(string child, bool create = false)
    {
        var path = Path.Combine(_root, child);
        for (var d = new DirectoryInfo(path); d != null; d = d.Parent)
        {
            var attributes = d.Attributes;
            if (d.LinkTarget != null || (attributes != (FileAttributes)(-1) &&
                ((attributes & FileAttributes.ReparsePoint) != 0 || (attributes & FileAttributes.Directory) == 0)))
                throw new IOException("Invalid package folder.");
        }
        if (create) Directory.CreateDirectory(path);
        return path;
    }

    private static bool Ordinary(FileInfo file, long max) =>
        file.Exists && file.LinkTarget == null && (file.Attributes & FileAttributes.ReparsePoint) == 0 &&
        file.Length > 0 && file.Length <= max;

    private static PackageArchive Describe(FileInfo file)
    {
        if (!ValidArchive(file.Name) || !Ordinary(file, MaxZip))
            throw new InvalidDataException("Select an ordinary ZIP up to 64 MiB.");
        return new(file.Name, file.Length, file.LastWriteTimeUtc.Ticks);
    }

    private static ManagedModPackage ReadHeader(FileInfo receipt)
    {
        if (!Ordinary(receipt, 512*1024)) throw new InvalidDataException("Invalid package receipt.");
        using var stream = receipt.OpenRead();
        var header = JsonSerializer.Deserialize<Header>(stream, Json);
        if (header == null || header.Schema != 1 || !Id(header.Id) || header.Version == null ||
            receipt.Name != header.Id + ".json") throw new InvalidDataException("Invalid package identity.");
        stream.Position = 0;
        return new(header.Id, header.Version, Digest(stream));
    }

    private static bool Valid(PackageChange kind, PackageArchive? file, ManagedModPackage? mod)
        => (kind switch
        {
            PackageChange.Import => file != null && mod == null,
            PackageChange.Update => file != null && mod != null,
            PackageChange.Remove => file == null && mod != null,
            _ => false
        }) && (file == null || ValidArchive(file.Name) && file.Bytes is >0 and <=MaxZip && file.ModifiedUtcTicks > 0)
           && (mod == null || Id(mod.Id) && mod.Version != null && Hash(mod.ReceiptSha256));

    private static PackageRequest ReadRequest(FileInfo file)
    {
        if (!Ordinary(file,8192)) throw new InvalidDataException("Invalid pending change.");
        using var stream = file.OpenRead();
        var r = JsonSerializer.Deserialize<PackageRequest>(stream, Json);
        if (r == null || r.Id == Guid.Empty || file.Name != r.Id.ToString("N") + ".json" ||
            !Id(r.RequestedBy) || !Valid(r.Change,r.Archive,r.Target) ||
            (r.Archive == null ? r.ArchiveSha256 != null : !Hash(r.ArchiveSha256)))
            throw new InvalidDataException("Invalid pending change.");
        return r;
    }

    internal PackageCatalogSnapshot Read(CancellationToken cancellation, bool createInbox = false)
    {
        int skipped = 0;
        IReadOnlyList<T> List<T>(string folder, string mask, int max, Func<FileInfo,T> map)
        {
            var rows = new List<T>();
            var path = DirectoryPath(folder, createInbox && folder == Inbox);
            if (!Directory.Exists(path)) return rows.AsReadOnly();
            var entries = new List<FileInfo>();
            foreach (var entry in new DirectoryInfo(path).EnumerateFiles(mask))
            {
                cancellation.ThrowIfCancellationRequested();
                if (entries.Count == 4096)
                    throw new InvalidDataException("Package directory contains too many items.");
                entries.Add(entry);
            }
            foreach (var f in entries.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                cancellation.ThrowIfCancellationRequested();
                if (rows.Count == max) { ++skipped; continue; }
                try { rows.Add(map(f)); }
                catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or FormatException)
                { ++skipped; }
            }
            return rows.AsReadOnly();
        }
        return new(List(Inbox, "*.zip", 256, Describe), List(Receipts, "*.json", 512, ReadHeader),
            List(Requests, "*.json", MaxRequests, ReadRequest), skipped);
    }

    internal string RequestPath(PackageRequest expected)
    {
        var file = new FileInfo(Path.Combine(DirectoryPath(Requests), expected.Id.ToString("N") + ".json"));
        if (!file.Exists || ReadRequest(file) != expected) throw new Changed("Request has changed or expired.");
        return file.FullName;
    }

    internal string ArchivePath(PackageArchive expected)
    {
        if (!ValidArchive(expected.Name)) throw new InvalidDataException("Invalid archive name.");
        var file = new FileInfo(Path.Combine(DirectoryPath(Inbox),expected.Name));
        if (!file.Exists || Describe(file)!=expected) throw new Changed("Archive has changed. Refresh the catalog.");
        return file.FullName;
    }

    private PackageRequest Propose(string requester, PackageChange change, PackageArchive? archive,
        ManagedModPackage? mod, CancellationToken cancellation)
    {
        if (!Id(requester) || !Valid(change,archive,mod)) throw new ArgumentException("Invalid package change.");
        var state = Read(cancellation);
        if (mod != null && !state.ManagedMods.Contains(mod) || archive != null && !state.Archives.Contains(archive))
            throw new Changed("Refresh the package catalog.");
        if (state.Pending.Count >= MaxRequests) throw new InvalidOperationException("Too many pending requests.");
        if (state.Pending.Any(x => mod != null && x.Target?.Id == mod.Id || archive != null && x.Archive?.Name == archive.Name))
            throw new InvalidOperationException("Already pending.");
        string? sha = null;
        if (archive != null)
        {
            using var stream = File.OpenRead(ArchivePath(archive));
            if (stream.Length != archive.Bytes) throw new Changed("ZIP length changed.");
            sha = Digest(stream);
        }
        cancellation.ThrowIfCancellationRequested();
        var request = new PackageRequest(Guid.NewGuid(), requester, change, archive, sha, mod);
        string dir = DirectoryPath(Requests, true);
        string path = Path.Combine(dir, request.Id.ToString("N")+".json");
        string temp = path + ".tmp";
        bool staged = false;
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                staged = true;
                JsonSerializer.Serialize(output,request,Json);
                output.Flush(flushToDisk:true);
            }
            cancellation.ThrowIfCancellationRequested();
            File.Move(temp, path);
            staged = false;
        }
        finally { if (staged) File.Delete(temp); }
        return request;
    }

    private sealed class View : IPackageCatalogService
    {
        private readonly LocalPackageCatalog _catalog;
        private readonly IPluginContext _context;
        private readonly CancellationToken _lifetime;
        private readonly string _caller;
        private int _busy;
        internal View(LocalPackageCatalog catalog, IPluginContext context)
        {
            _catalog = catalog;
            _context = context;
            _caller = context.PluginId;
            _lifetime = ((IScopedPluginContext)context).Lifetime;
        }

        public Task<OperationResult<PackageCatalogSnapshot>> QueryAsync(CancellationToken cancellation = default)
            => Run(c => _catalog.Read(c, true), cancellation);

        public Task<OperationResult<PackageRequest>> RequestAsync(PackageChange change, PackageArchive? archive,
            ManagedModPackage? target = null, CancellationToken cancellation = default)
            => Run(c => _catalog.Propose(_caller,change,archive,target,c), cancellation);

        public Task<OperationResult<PackageRequest>> WithdrawAsync(PackageRequest request, CancellationToken cancellation = default)
            => Run(c =>
            {
                if (request == null || request.RequestedBy != _caller)
                    throw new ArgumentException("Only the requesting mod may withdraw its own proposal.");
                string file = _catalog.RequestPath(request);
                c.ThrowIfCancellationRequested();
                File.Delete(file);
                return request;
            }, cancellation);

        private Task<OperationResult<T>> Run<T>(Func<CancellationToken,T> work, CancellationToken cancellation)
        {
            OperationResult<T> Fail(ErrorCode code, string message) => OperationResult<T>.Fail(code,message,PackageCapabilityIds.Catalog);
            if (_lifetime.IsCancellationRequested)
                return Task.FromResult(Fail(ErrorCode.ScopeExpired, "Package view disabled."));
            _context.MainThread.VerifyAccess();
            if (Interlocked.Exchange(ref _busy,1) != 0)
                return Task.FromResult(Fail(ErrorCode.Conflict,"A catalog operation is pending."));
            return Task.Run(() =>
            {
                try
                {
                    using var token = CancellationTokenSource.CreateLinkedTokenSource(_lifetime,cancellation);
                    lock (_catalog._gate)
                    {
                        token.Token.ThrowIfCancellationRequested();
                        return OperationResult<T>.Ok(work(token.Token));
                    }
                }
                catch (OperationCanceledException)
                { return Fail(_lifetime.IsCancellationRequested ? ErrorCode.ScopeExpired : ErrorCode.Cancelled, "Package request cancelled."); }
                catch (Changed e) { return Fail(ErrorCode.TargetExpired,e.Message); }
                catch (ArgumentException e) { return Fail(ErrorCode.InvalidArgument,e.Message); }
                catch (InvalidOperationException e) { return Fail(ErrorCode.Conflict,e.Message); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                { return Fail(ErrorCode.ContentInvalid,"Cannot read or write the local package catalog."); }
                finally { Volatile.Write(ref _busy,0); }
            });
        }
    }
}
