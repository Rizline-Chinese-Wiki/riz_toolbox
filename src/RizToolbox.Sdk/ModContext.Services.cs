namespace RizToolbox.Sdk;

/// <summary>Strongly typed accessors for required services. Each access goes through the
/// current plugin scope. Use Optional for features that can be missing.</summary>
public sealed partial class ModContext
{
    public IDataSnapshotService Data => Get<IDataSnapshotService>(DataCapabilityIds.Read);
    public IRunModificationService Modifications => Get<IRunModificationService>(RunModificationCapabilityIds.Read);
    public IBackgroundPlayService BackgroundPlay => Get<IBackgroundPlayService>(BackgroundPlayCapability.Id);
    public IPluginDependencyService Dependencies => Get<IPluginDependencyService>(PluginLifecycleCapabilityIds.Dependencies);
    public ICapabilityMetadataProvider Capabilities => Get<ICapabilityMetadataProvider>(CapabilityIds.Metadata);
    public IExtensionService Extensions => Get<IExtensionService>(CapabilityIds.Extensions);
    public ITargetService Targets => Get<ITargetService>(TargetCapabilityIds.Targets);
    public IMutationService Mutations => Get<IMutationService>(TargetCapabilityIds.Mutations);
    public ILocalContentBatchProviderService ContentBatch => Get<ILocalContentBatchProviderService>(AudioContentCapabilityIds.LocalContentBatch);
    public ILocalCatalogProviderService LocalCatalog => Get<ILocalCatalogProviderService>(AudioContentCapabilityIds.LocalCatalog);
    /// <summary>Experimental. Check availability before declaring as required.</summary>
    public ILocalChartReplacementService WorkshopCharts => Get<ILocalChartReplacementService>(AudioContentCapabilityIds.WorkshopChartReplacement);
    public IAudioClockService AudioClock => Get<IAudioClockService>(AudioContentCapabilityIds.Clock);
    public IAudioReplacementService AudioReplacement => Get<IAudioReplacementService>(AudioContentCapabilityIds.Replacement);
    public IAudioMixService AudioMix => Get<IAudioMixService>(AudioContentCapabilityIds.Mix);
    public IGamePostProcessingService PostProcessing => Get<IGamePostProcessingService>(GamePostProcessingCapabilityIds.PostProcessing);
    public IGameResourceService GameResources => Get<IGameResourceService>(GameCapabilityIds.Resources);
    public IVisualResourceService Sprites => Get<IVisualResourceService>(VisualCapabilityIds.Sprites);
    public IVisualResourceService Fonts => Get<IVisualResourceService>(VisualCapabilityIds.Fonts);
    public IVisualResourceService Materials => Get<IVisualResourceService>(VisualCapabilityIds.Materials);
    /// <summary>Basic tool panels only. Use UI or Menu for game-owned controls.</summary>
    public IUiService ToolPanels => Get<IUiService>(CapabilityIds.Ui);
    public IResourceService ToolResources => Get<IResourceService>(CapabilityIds.Resources);
}
