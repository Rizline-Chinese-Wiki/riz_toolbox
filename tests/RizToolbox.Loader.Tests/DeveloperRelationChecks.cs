using RizToolbox.Core;
using RizToolbox.Sdk;
using static Helpers;

internal static class DeveloperRelationChecks
{
    private sealed class Sample : IRizPlugin
    {
        public PluginManifest Manifest { get; }
        private readonly List<string> _stops;
        public Sample(PluginManifest manifest, List<string> stops) => (Manifest, _stops) = (manifest, stops);
        public void Enable(IPluginContext context) { }
        public void Disable() => _stops.Add(Manifest.Id);
    }

    public static void Run()
    {
        using var h = new HostHarness(false, false);
        Reflect.Call(h.Host, "RegisterDeveloperView");
        var host = (PluginHost)Reflect.Get(h.Host, "_plugins")!;
        var view = (IDeveloperDiagnosticsService)Reflect.Get(h.Host, "_developer")!;
        const string id = "test.provider";
        Check(view.ReadRelations(id).Error?.Code == ErrorCode.NotReady, "Early dependency data.");
        Check(view.ReadVolumes().Error?.Code == ErrorCode.NotReady, "Early volume inspection.");
        var stopped = new List<string>();
        var sdk = new Version(1,8);
        var v1 = new Version(1,0);
        var v2 = new Version(2,0);
        var v3 = new Version(3,0);
        void Register(PluginManifest m) => Check(host.Register(new Sample(m, stopped)).Success, "Registration " + m.Id);
        var optional = new[] { new PluginDependency("test.missing", v1) };
        Register(new(id, v2, sdk) { OptionalDependencies = optional, LoadAfter = new[] { "test.order" } });
        optional[0] = new PluginDependency("test.changed", v1);
        Register(new("test.direct", v1, sdk, Dependencies: new[] { new PluginDependency(id, v2, v3) }));
        Register(new("test.indirect", v1, sdk, Dependencies: new[] { new PluginDependency("test.direct", v1) }));
        Register(new("test.extra", v1, sdk) { OptionalDependencies = new[] { new PluginDependency(id, v1, v2) } });
        Register(new("test.block", v1, sdk) { Conflicts = new[] { new PluginConflict(id, v2, v3) } });
        Register(new("test.other", v1, sdk) { Conflicts = new[] { new PluginConflict(id, null, v2) } });

        Check(host.Enable("test.indirect").Success && host.Enable("test.extra").Success &&
            host.Enable("test.other").Success, "Valid graph blocked.");
        Check(host.Enable("test.block").Error?.Code == ErrorCode.Conflict, "Wrong conflict range.");
        h.WriteStatus();
        var reads = h.Adapter.SceneStatusReads;
        Check(view.ReadRelations("").Error?.Code == ErrorCode.InvalidArgument &&
            view.ReadRelations("test.missing").Error?.Code == ErrorCode.TargetMissing, "Unknown mod inspection.");
        Check(Task.Run(() => view.ReadRelations(id)).GetAwaiter().GetResult().Error?.Code == ErrorCode.WrongThread,
            "Off-thread graph read.");
        Check(view.ReadVolumes().Error?.Code == ErrorCode.NotReady, "No settings on the test adapter.");
        Check(Task.Run(() => view.ReadVolumes()).GetAwaiter().GetResult().Error?.Code == ErrorCode.WrongThread,
            "Off-thread volume read.");
        var before = view.ReadRelations(id).Value!;
        Check(before.Enabled && before.Version == v2 && before.Rules.Count == 6 &&
            before.ActiveDependents.SequenceEqual(new[] { "test.indirect", "test.direct" }), "Dependency chain.");
        Check(((IList<DeveloperModRule>)before.Rules).IsReadOnly && ((IList<string>)before.ActiveDependents).IsReadOnly,
            "Mutable relation rows.");
        Check(before.Rules.Single(x => x.TargetId == "test.missing") is
            { Kind:DeveloperModRuleKind.Optional, TargetVersion:null, MatchesVersion:null }, "Missing optional or manifest changed.");
        Check(before.Rules.Single(x => x.TargetId == "test.order") is
            { Kind:DeveloperModRuleKind.LoadAfter, MatchesVersion:null }, "Order-only rule.");
        Check(before.Rules.Single(x => x.OwnerId == "test.direct") is
            { Kind:DeveloperModRuleKind.Required, MatchesVersion:true, TargetEnabled:true, OwnerEnabled:true }, "Hard edge.");
        Check(before.Rules.Single(x => x.OwnerId == "test.extra") is
            { Kind:DeveloperModRuleKind.Optional, MatchesVersion:false, OwnerEnabled:true }, "Optional upper bound.");
        Check(before.Rules.Single(x => x.OwnerId == "test.block") is
            { Kind:DeveloperModRuleKind.Conflict, MatchesVersion:true, OwnerEnabled:false } &&
            before.Rules.Single(x => x.OwnerId == "test.other").MatchesVersion == false, "Inbound conflict bounds.");
        var blocker = view.ReadRelations("test.block").Value!;
        Check(blocker.Rules.Single().MatchesVersion == true && blocker.Rules.Single().TargetId == id,
            "Rule differs when inspected from the other side.");
        Check(h.Adapter.SceneStatusReads == reads && stopped.Count == 0, "Inspection touched game or plugin state.");

        Check(host.Disable(id).Success, "Could not disable provider.");
        Check(stopped.Where(x => before.ActiveDependents.Contains(x)).SequenceEqual(before.ActiveDependents),
            "Predicted order differs from lifecycle callbacks.");
        Check(!stopped.Contains("test.extra") && !stopped.Contains("test.other"), "Stopped independent mods.");
        var after = view.ReadRelations(id).Value!;
        Check(!after.Enabled && after.ActiveDependents.Count == 0 && before.Enabled && before.ActiveDependents.Count == 2,
            "Old relation report mutated, or new read stale.");
        Reflect.Call(h.Host, "Shutdown", false, "dependencies");
        Check(!view.ReadRelations(id).Success, "Stopped host served dependencies.");
        Check(!view.ReadVolumes().Success, "Stopped host served volumes.");
    }
}
