using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text.Json;

namespace RizToolbox.Sdk;

/// <summary>Operations exposed by at least one method of a capability. Query current
/// availability and per-operation restrictions before calling a method.</summary>
[Flags]
public enum CapabilityAccess { None=0, Read=1, Observe=2, Execute=4, Modify=8 }

/// <summary>LocalPlay means selection can still be used in a browse-only installation.</summary>
public enum CapabilityMode { Runtime, LocalPlay, Experimental, Developer, Reserved }

/// <summary>Only describes use through this capability. Never authorizes score submission
/// or guarantees the behavior of a mod running in the same process.</summary>
public enum CapabilityScoreEffect { Neutral, Conditional, Isolated, Unknown }

/// <summary>Build-specific documentation, independent of the current provider generation.</summary>
public sealed record CapabilityGuideEntry(string Id, string? Service, string Area, string Usage, string Limit,
    string Provider, string Source, string Scenes, CapabilityAccess Access, CapabilityMode Mode,
    CapabilityScoreEffect Score, string Recovery, string? ContextMember);

/// <summary>Static reference shared with Creator and Player. This does not probe the game,
/// grant permissions or start modules. Query ICapabilityMetadataProvider for live operations.</summary>
public static class SdkCapabilityGuide
{
    private sealed record Catalog(string Target, string Hash,
        IReadOnlyList<CapabilityGuideEntry> Entries, IReadOnlyDictionary<string,CapabilityGuideEntry> Index);

    private static readonly Lazy<Catalog> Source = new(Load);
    public static string Target => Source.Value.Target;
    public static string Sha256 => Source.Value.Hash;
    public static IReadOnlyList<CapabilityGuideEntry> Entries => Source.Value.Entries;
    /// <summary>Null for an unknown ID. Reserved entries have no public service.</summary>
    public static CapabilityGuideEntry? Find(string id) =>
        Source.Value.Index.TryGetValue(id, out var entry) ? entry : null;

    private static Catalog Load()
    {
        using var stream = typeof(SdkCapabilityGuide).Assembly.GetManifestResourceStream(
            "RizToolbox.Sdk.CapabilityGuide.json") ?? throw new InvalidDataException("Missing SDK capability guide.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var data = buffer.ToArray();
        using var doc = JsonDocument.Parse(data);
        var root = doc.RootElement;
        if (root.GetProperty("schema").GetInt32() != 1) throw new InvalidDataException("Unknown guide schema.");
        var entries = new List<CapabilityGuideEntry>();
        foreach (var row in root.GetProperty("capabilities").EnumerateArray())
        {
            string Get(string name) => row.GetProperty(name).GetString()!;
            var access = CapabilityAccess.None;
            foreach (var verb in row.GetProperty("access").EnumerateArray())
                access |= Enum.Parse<CapabilityAccess>(verb.GetString()!);
            var service = Get("service");
            entries.Add(new(Get("id"), service.Length == 0 ? null : "RizToolbox.Sdk." + service, Get("area"),
                Get("usage"), Get("limit"), Get("provider"), Get("source"), Get("scenes"), access,
                Enum.Parse<CapabilityMode>(Get("mode")), Enum.Parse<CapabilityScoreEffect>(Get("score")), Get("recovery"), row.GetProperty("context").GetString()));
        }
        return new(root.GetProperty("target").GetString()!, Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(),
            entries.AsReadOnly(), new ReadOnlyDictionary<string,CapabilityGuideEntry>(
                entries.ToDictionary(x => x.Id, StringComparer.Ordinal)));
    }
}
