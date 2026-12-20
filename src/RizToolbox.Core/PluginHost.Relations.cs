using RizToolbox.Sdk;

namespace RizToolbox.Core;

public sealed partial class PluginHost
{
    // Read the frozen manifests, never call back into a plugin to inspect it.
    // Nothing is collected during regular player frames or status publications.
    internal OperationResult<DeveloperModRelations> ReadRelations(string id)
    {
        if (!_dispatcher.IsMainThread)
            return OperationResult<DeveloperModRelations>.Fail(ErrorCode.WrongThread, "Inspect dependencies on the main thread.");
        if (_disposed)
            return OperationResult<DeveloperModRelations>.Fail(ErrorCode.ScopeExpired, "Plugin host is disposed.");
        if (string.IsNullOrWhiteSpace(id))
            return OperationResult<DeveloperModRelations>.Fail(ErrorCode.InvalidArgument, "Select a registered mod.");
        if (!_plugins.TryGetValue(id, out var selected))
            return OperationResult<DeveloperModRelations>.Fail(ErrorCode.TargetMissing, "Mod is no longer registered.");
        var rules = new List<DeveloperModRule>();
        foreach (var owner in _plugins.Values.OrderBy(x => x.Manifest.Id, StringComparer.Ordinal))
        {
            var manifest = owner.Manifest;
            bool Involves(string targetId) => owner == selected || targetId == id;
            void Add(DeveloperModRuleKind kind, string targetId, Version? min, Version? max, bool? matches)
            {
                _plugins.TryGetValue(targetId, out var target);
                rules.Add(new(kind, manifest.Id, manifest.Version, owner.State == PluginState.Enabled,
                    targetId, target?.Manifest.Version, target?.State == PluginState.Enabled, min, max, matches));
            }
            void Dependencies(IEnumerable<PluginDependency> items, DeveloperModRuleKind kind)
            {
                foreach (var rule in items)
                {
                    if (!Involves(rule.Id)) continue;
                    Add(kind, rule.Id, rule.MinVersion, rule.MaxVersionExclusive,
                        _plugins.TryGetValue(rule.Id, out var target) ? Compatible(target.Manifest.Version, rule) : null);
                }
            }
            Dependencies(manifest.Dependencies!, DeveloperModRuleKind.Required);
            Dependencies(manifest.OptionalDependencies!, DeveloperModRuleKind.Optional);
            foreach (var rule in manifest.Conflicts!)
            {
                if (!Involves(rule.Id)) continue;
                Add(DeveloperModRuleKind.Conflict, rule.Id, rule.MinVersion, rule.MaxVersionExclusive,
                    _plugins.TryGetValue(rule.Id, out var target) ? MatchesConflict(rule, target.Manifest) : null);
            }
            foreach (var target in manifest.LoadAfter!)
                if (Involves(target)) Add(DeveloperModRuleKind.LoadAfter, target, null, null, null);
        }
        var enabled = selected.State == PluginState.Enabled;
        var dependents = enabled ? ActiveStopOrder(id).Where(x => x != id).ToArray() : Array.Empty<string>();
        return OperationResult<DeveloperModRelations>.Ok(new(id, selected.Manifest.Version, enabled,
            rules.AsReadOnly(), Array.AsReadOnly(dependents)));
    }
}
