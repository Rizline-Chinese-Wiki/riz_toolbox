using RizToolbox.Adapter;
using RizToolbox.Core;
using RizToolbox.Sdk;

internal static class AdapterCatalogChecks
{
    internal static void OneDeclarationPerCapability()
    {
        var catalog = new CapabilityRegistry(new("test", "test", "test", "test"));
        int changes = 0;
        catalog.Changed += () => changes++;
        AdapterCapabilityMetadata.Declare(catalog);
        var all = catalog.GetAll();
        Require(changes == all.Count, "The adapter replaced an earlier declaration during startup.");
        Require(all.All(x => !x.Available), "Metadata must not publish a service.");

        string[] Ids(string id) => catalog.Describe(id).Value!.Operations.Select(op => op.Id).ToArray();
        foreach (var id in new[] { VisualCapabilityIds.Sprites, VisualCapabilityIds.Fonts, VisualCapabilityIds.Materials })
        {
            var ids = Ids(id);
            Require(new[] { "enumerate", "resolve", "override", "bind-override", "binding-state" }.All(ids.Contains), id);
        }
        Require(Ids(VisualCapabilityIds.Sprites).Contains("load-png"), "Missing PNG upload.");
        Require(Ids(VisualCapabilityIds.Fonts).Contains("load-builtin-font"), "Missing font acquisition.");
        Require(Ids(VisualCapabilityIds.Materials).Contains("clone-material"), "Missing material cloning.");
        Require(Ids(AdapterOperationCapabilityIds.GameResourceRead).SequenceEqual(new[] { "enumerate" }),
            "Read alias exposed a modification.");
        Require(Ids(AdapterOperationCapabilityIds.GameResourceOverride).SequenceEqual(new[] { "override-color" }),
            "Modification alias did not describe its exact operation.");
    }

    internal static void MenuAndPlayback()
    {
        var browse = new CapabilityRegistry(new("test", "test", "test", "test"));
        var local = new CapabilityRegistry(browse.GameBuild);
        AdapterCapabilityMetadata.Declare(browse);
        AdapterCapabilityMetadata.Declare(local, hasLocalPlayback: true);
        var ui = browse.Describe(UiInputCapabilityIds.Windows).Value!.Operations.ToDictionary(op => op.Id);
        Require(ui["add-settings-button"].SupportedScenes.SequenceEqual(new[] { "MainMenu", "FakeMainMenu", "LevelList" }),
            "Settings button scenes differ from the stock selector.");
        Require(ui["read-menu-buttons"].Observation == ObservationMode.Snapshot, "Button inspection is read-only.");
        foreach (var op in new[] { ui["show-choice"], ui["show-menu"] })
            Require(op.Thread == OperationThread.MainThread && !op.ModifiesGameplay &&
                op.Cleanup == CleanupResponsibility.EnableScope && op.SupportedScenes.Count == 0, op.Id);

        static CapabilityOperationInfo Play(CapabilityRegistry catalog) =>
            catalog.Describe(AudioContentCapabilityIds.LocalCatalogSelection).Value!.Operations.Single(op => op.Id == "select-request-play");
        Require(Play(browse).Description != Play(local).Description && Play(local).ModifiesGameplay,
            "The LOCAL backend and browse-only mode must be distinguishable.");
        Require(!local.Describe(AudioContentCapabilityIds.LocalCatalogSelection).Value!.Available,
            "Having a LOCAL backend is not permission to start a run.");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
