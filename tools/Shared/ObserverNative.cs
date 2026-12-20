using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RizToolbox.Creator;

// Shared by the CLI and its offline child only. Reading or packing a project
// inspects PE headers and metadata without loading an author's DLL.
internal sealed record ObserverNative(string FileName, string Sha256)
{
    internal const string Folder = "native/win-x64";
    private const int MaxSize = 16 * 1024 * 1024;

    internal static ObserverNative[] Parse(JsonElement field)
    {
        if (field.ValueKind != JsonValueKind.Array || field.GetArrayLength() > 8)
            throw new InvalidDataException("List up to 8 nativeDependencies.");
        var items = new List<ObserverNative>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in field.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || entry.EnumerateObject().Count() != 2 ||
                !entry.TryGetProperty("file", out var file) || file.ValueKind != JsonValueKind.String ||
                !entry.TryGetProperty("sha256", out var hash) || hash.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("Each native dependency needs file and sha256.");
            var name = file.GetString()!;
            var digest = hash.GetString()!;
            if (!Regex.IsMatch(name, @"^[a-zA-Z][a-zA-Z0-9_-]{0,62}\.dll\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
                Regex.IsMatch(name, @"^(con|prn|aux|nul|com[0-9]|lpt[0-9])\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
                !names.Add(name) || File.Exists(Path.Combine(Environment.SystemDirectory, name)))
                throw new InvalidDataException("Use a unique private DLL name with no paths or system names: " + name);
            if (!Regex.IsMatch(digest, @"^[0-9A-Fa-f]{64}\z"))
                throw new InvalidDataException("Expected a SHA-256 digest for " + name);
            items.Add(new(name, digest.ToUpperInvariant()));
        }
        return items.ToArray();
    }

    // Keep this handle open while copying or executing, so another writer
    // cannot substitute a different Windows DLL after validation.
    internal FileStream Open(string project)
    {
        var parent = new DirectoryInfo(project);
        foreach (var segment in Folder.Split('/'))
        {
            parent = new DirectoryInfo(Path.Combine(parent.FullName, segment));
            Check(parent);
        }
        var file = new FileInfo(Path.Combine(parent.FullName, FileName));
        Check(file);
        var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (stream.Length is <= 0 or > MaxSize)
                throw new InvalidDataException($"Native DLL must be non-empty and at most 16 MiB: {FileName}");
            if (Convert.ToHexString(SHA256.HashData(stream)) != Sha256)
                throw new InvalidDataException($"Native SHA-256 mismatch: {FileName}");
            stream.Position = 0;
            using var reader = new PEReader(stream, PEStreamOptions.LeaveOpen);
            var headers = reader.PEHeaders;
            if (!headers.IsDll || headers.CoffHeader.Machine != Machine.Amd64 ||
                headers.PEHeader is not { Magic: PEMagic.PE32Plus, ExportTableDirectory.Size: > 0, CorHeaderTableDirectory.Size: 0 } ||
                headers.CorHeader != null || reader.HasMetadata)
                throw new InvalidDataException($"Expected a native Windows x64 DLL with exports: {FileName}");
            stream.Position = 0;
            return stream;
        }
        catch { stream.Dispose(); throw; }

        static void Check(FileSystemInfo item)
        {
            if (item.LinkTarget != null || !item.Exists || (item.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Missing or linked native dependency: {item.FullName}");
        }
    }

    // Direct P/Invokes are an authoring contract, not a sandbox for untrusted code.
    internal static Guid CheckImports(Stream plugin, ObserverNative[] declared)
    {
        using var image = new PEReader(plugin, PEStreamOptions.LeaveOpen);
        var metadata = image.GetMetadataReader();
        var names = declared.Select(item => item.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var handle in metadata.MethodDefinitions)
        {
            var method = metadata.GetMethodDefinition(handle);
            if ((method.Attributes & MethodAttributes.PinvokeImpl) == 0) continue;
            var module = metadata.GetModuleReference(method.GetImport().Module);
            var name = metadata.GetString(module.Name);
            if (!names.Contains(name)) throw new InvalidDataException("Undeclared DllImport: " + name);
            used.Add(name);
        }
        if (!used.SetEquals(names))
            throw new InvalidDataException("Unused native dependencies: " + string.Join(", ", names.Except(used, StringComparer.OrdinalIgnoreCase)));
        return metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
    }
}
