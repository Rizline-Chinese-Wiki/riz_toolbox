using RizToolbox.Hosting;
using RizToolbox.Sdk;

namespace RizToolbox;

// Both author deployment and the offline Player importer check the same installed graph.
internal static class ModInstallPolicy
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    internal static void Check(PluginManifest m, string mods, Func<string, string> ordinary, bool allowUpdate)
    {
        var installed = new Dictionary<string,PluginManifest>(StringComparer.Ordinal);
        if (Directory.Exists(mods))
        {
            foreach (var directory in Directory.EnumerateDirectories(mods))
            {
                var path = ordinary(Path.Combine(directory, "plugin.json"));
                if (!File.Exists(path)) continue;
                var existing = PluginPackageLoader.ReadManifest(path).Manifest;
                Require(installed.TryAdd(existing.Id, existing), "Duplicate installed ID: " + existing.Id);
                if (existing.Id == m.Id)
                    Require(allowUpdate && Path.GetFileName(directory) == m.Id, $"ID {m.Id} already belongs to {directory}.");
            }
        }
        foreach (var dep in m.Dependencies!)
            Require(installed.TryGetValue(dep.Id, out var found) && found.Version >= dep.MinVersion &&
                (dep.MaxVersionExclusive is null || found.Version < dep.MaxVersionExclusive),
                $"Missing or incompatible required mod {dep.Id}.");
        static bool Conflicts(PluginManifest owner, PluginManifest candidate) => owner.Conflicts!.Any(x =>
            x.Id == candidate.Id && (x.MinVersion is null || candidate.Version >= x.MinVersion) &&
            (x.MaxVersionExclusive is null || candidate.Version < x.MaxVersionExclusive));
        foreach (var other in installed.Values)
            if (other.Id != m.Id)
                Require(!Conflicts(other, m) && !Conflicts(m, other),
                    $"Declared conflict between {m.Id} and {other.Id}.");
    }
}
