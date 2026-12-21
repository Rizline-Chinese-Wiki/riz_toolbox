namespace RizToolbox.Sdk;

/// <summary>Creator entry point. The host takes identity, versions and dependencies solely from plugin.json.</summary>
public abstract class RizMod : IRizPlugin
{
    private PluginManifest? _manifest;

    // Keep the actual mod as the host entry, including its collectible assembly
    // identity. Only discovery can bind the already validated manifest.
    internal void BindManifest(PluginManifest manifest)
    {
        if (_manifest is not null) throw new InvalidOperationException("Mod metadata is already bound.");
        _manifest = manifest;
    }
    PluginManifest IRizPlugin.Manifest => _manifest ??
        throw new InvalidOperationException("Load this mod from a package with plugin.json.");
    void IRizPlugin.Enable(IPluginContext context) => OnEnable(new ModContext(context));
    void IRizPlugin.Disable() => OnDisable();

    public abstract void OnEnable(ModContext context);
    public virtual void OnDisable() { }
}

/// <summary>A typed view of the existing enable scope. No lookup happens before a property is read.
/// Declare services you need in requiredCapabilities. Use Optional for an optional operation.</summary>
public sealed partial class ModContext
{
    private readonly IPluginContext _context;
    public ModContext(IPluginContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        Results = new(context);
        Menu = new(context);
        Settings = new(this);
    }
    public string Id => _context.PluginId;
    public ILogger Log => _context.Log;
    public IEventBus Events => _context.Events;
    public GameBuildDescriptor Build => _context.GameBuild;
    public IMainThreadDispatcher MainThread => _context.MainThread;
    public IPluginConfiguration Configuration => _context.Configuration;
    public CancellationToken Lifetime => (_context as IScopedPluginContext)?.Lifetime ?? CancellationToken.None;
    public T Own<T>(T value) where T : IDisposable => _context.Own(value);
    public ServiceLookup<T> Optional<T>(string id) where T : class => _context.GetService<T>(id);
    /// <summary>Existing SDK scope for a shared component that accepts IPluginContext.
    /// Carries this mod's identity, declared services and cleanup lifetime.</summary>
    public IScopedPluginContext Scope => _context as IScopedPluginContext ??
        throw new NotSupportedException("This host has no child scopes.");
    public IPluginScope CreateScope(string name, ScopeLifetime lifetime = ScopeLifetime.Manual)
        => Scope.CreateScope(name, lifetime);
    public IGameStateService Game => Get<IGameStateService>(GameCapabilityIds.Scenes);
    public IGameStateService Run => Get<IGameStateService>(GameCapabilityIds.Runs);
    /// <summary>Read the current run through the narrower riz.runs.read declaration.</summary>
    public IGameStateService LiveRun => Get<IGameStateService>(AdapterOperationCapabilityIds.RunRead);
    public IGameLifecycleService Lifecycle => Get<IGameLifecycleService>(GameLifecycleCapabilityIds.Lifecycle);
    public ICatalogService Songs => Get<ICatalogService>(CapabilityIds.Catalog);
    public IOfficialChartSelectionService Selection => Get<IOfficialChartSelectionService>(UiInputCapabilityIds.OfficialChartSelection);
    public IScoreService Scores => Get<IScoreService>(CapabilityIds.Scores);
    public IGameplayControlService Gameplay => Get<IGameplayControlService>(GameplayCapabilityIds.Controls);
    public IGameplayClockService Clock => Get<IGameplayClockService>(GameplayCapabilityIds.Clock);
    public IGameplayJudgementService Judgements => Get<IGameplayJudgementService>(JudgementCapabilityIds.Observe);
    public ModResults Results { get; }
    public ModMenu Menu { get; }
    public IOwnedUiService UI => Get<IOwnedUiService>(UiInputCapabilityIds.Windows);
    public IGameNavigationService Navigation => Get<IGameNavigationService>(UiInputCapabilityIds.Navigation);
    public IInputActionService Input => Get<IInputActionService>(UiInputCapabilityIds.Actions);
    public IAudioPlaybackService Audio => Get<IAudioPlaybackService>(AudioContentCapabilityIds.Playback);
    public IGameAppearanceService Visuals => Get<IGameAppearanceService>(GameAppearanceCapabilityIds.Appearance);
    public IGameCameraService Camera => Get<IGameCameraService>(GameCameraCapabilityIds.Camera);
    public ModSettings Settings { get; }
    internal IGameSettingsReadService GameSettings => Get<IGameSettingsReadService>(GameSettingsCapabilityIds.Read);
    public ILocalCatalogSelectionService LocalSongs => Get<ILocalCatalogSelectionService>(AudioContentCapabilityIds.LocalCatalogSelection);
    public ILocalContentProviderService Content => Get<ILocalContentProviderService>(AudioContentCapabilityIds.LocalContent);
    public IPluginStorageService Storage => Get<IPluginStorageService>(StorageCapabilityIds.Storage);
    public IPluginLocalizationService Localization => Get<IPluginLocalizationService>(StorageCapabilityIds.Localization);
    public IPackageCatalogService Packages => Get<IPackageCatalogService>(PackageCapabilityIds.Catalog);
    public IInstalledModService InstalledMods => Get<IInstalledModService>(ModManagementCapabilityIds.Installed);
    public IPluginServices Mods => Get<IPluginServices>(InterPluginCapabilityIds.Services);
    /// <summary>Shared host status, only available in a valid Developer session.</summary>
    public IDeveloperDiagnosticsService Developer => Get<IDeveloperDiagnosticsService>(DeveloperCapabilityIds.Inspect);
    public IPerformanceService Diagnostics => Get<IPerformanceService>(PerformanceCapabilityIds.Read);
    public IHookService Hooks => Get<IHookService>(HookCapabilityIds.Observe);
    internal T Get<T>(string id) where T : class
    {
        var result = _context.GetService<T>(id);
        return result.Available && result.Service is not null ? result.Service :
            throw new InvalidOperationException($"Cannot use {id}: {result.Error?.Message ?? "declare the capability in plugin.json"}");
    }
}

/// <summary>Counts copied from the game's InsideLevelResult.early and late. These are not inferred from input timing.</summary>
public sealed record ResultTiming(int Fast, int Late);

/// <summary>Player options for this mod and read-only access to game settings are
/// independently available. Adding a mod option does not activate game setting readers.</summary>
public sealed class ModSettings : IGameSettingsReadService
{
    private readonly ModContext _context;
    internal ModSettings(ModContext context) => _context = context;

    /// <summary>Game settings samples. Requires riz.settings.changes.</summary>
    public IGameSettingsChangeService Changes => _context.Get<IGameSettingsChangeService>(GameSettingsCapabilityIds.Changes);
    /// <summary>Temporary game settings layers. Requires riz.settings.override.</summary>
    public IGameSettingsOverrideService Overrides => _context.Get<IGameSettingsOverrideService>(GameSettingsCapabilityIds.Override);

    /// <summary>Requires riz.mods.installed. A missing manager leaves optional features free
    /// to use their own defaults. Only the owning mod can register a control under its ID.</summary>
    public OperationResult<IModToggle> AddToggle(string id, string label, bool defaultValue = false)
        => Register(manager => manager.AddToggle(id, label, defaultValue));

    /// <summary>Register a persistent two-to-four item choice in the original settings menu.
    /// Requires riz.mods.installed. Read the returned handle's Value when using the setting.</summary>
    public OperationResult<IModChoice> AddChoice(string id, string label, string defaultValue, params ModChoiceItem[] items)
        => Register(manager => manager.AddChoice(id, label, defaultValue, items));

    private OperationResult<T> Register<T>(Func<IInstalledModService, OperationResult<T>> register)
    {
        if (!_context.MainThread.IsMainThread)
            return OperationResult<T>.Fail(ErrorCode.WrongThread, "Register settings on the game thread.");
        if (_context.Lifetime.IsCancellationRequested)
            return OperationResult<T>.Fail(ErrorCode.ScopeExpired, "Mod disabled.");
        var manager = _context.Optional<IInstalledModService>(ModManagementCapabilityIds.Installed);
        return manager.Available && manager.Service is not null
            ? register(manager.Service)
            : OperationResult<T>.Fail(manager.Error ?? new(ErrorCode.CapabilityUnavailable,
                "Declare riz.mods.installed in plugin.json.", ModManagementCapabilityIds.Installed));
    }

    public Result<IReadOnlyList<GameFloatSettingDescriptor>> Describe() => _context.GameSettings.Describe();
    public Result<IReadOnlyList<GameFloatSettingValue>> GetSettings() => _context.GameSettings.GetSettings();
    public Result<GameFloatSettingValue> Read(string id) => _context.GameSettings.Read(id);
}

public sealed class ModResults
{
    private readonly IPluginContext _context;
    internal ModResults(IPluginContext context) => _context = context;

    /// <summary>Register one short line in the stock result area. Requires riz.runs and riz.ui.windows.
    /// The host releases it on disable. The formatter should be fast and side-effect free.</summary>
    public OperationResult<IDisposable> AddSection(string id, Func<RunFinished, string?> format)
    {
        if (_context is IScopedPluginContext scope && scope.Lifetime.IsCancellationRequested)
            return OperationResult<IDisposable>.Fail(ErrorCode.ScopeExpired, "Mod disabled.");
        if (!_context.MainThread.IsMainThread)
            return OperationResult<IDisposable>.Fail(ErrorCode.WrongThread, "Register result sections on the main thread.");
        var runs = _context.GetCapability(GameCapabilityIds.Runs);
        if (!runs.Available)
            return OperationResult<IDisposable>.Fail(ErrorCode.CapabilityUnavailable, runs.UnavailableReason ??
                "Declare riz.runs in plugin.json.", GameCapabilityIds.Runs);
        var ui = _context.GetService<IOwnedUiService>(UiInputCapabilityIds.Windows);
        if (!ui.Available || ui.Service is null)
            return OperationResult<IDisposable>.Fail(ui.Error ?? new(ErrorCode.CapabilityUnavailable,
                "Declare riz.ui.windows in plugin.json.", UiInputCapabilityIds.Windows));
        return ui.Service.AddResultSection(id, format);
    }
}

/// <summary>Entry points on original game menus. The host owns their scene lifecycle.</summary>
public sealed class ModMenu
{
    private readonly IPluginContext _context;
    internal ModMenu(IPluginContext context) => _context = context;

    /// <summary>Read the last known state of buttons registered by this mod, including pending mounts.
    /// Pass includeOtherMods only with riz.developer.inspect in a Developer session.</summary>
    public OperationResult<IReadOnlyList<MenuButtonSnapshot>> ReadButtons(bool includeOtherMods = false)
    {
        if (!_context.MainThread.IsMainThread)
            return OperationResult<IReadOnlyList<MenuButtonSnapshot>>.Fail(ErrorCode.WrongThread, "Read menu buttons on the main thread.");
        var ui = _context.GetService<IOwnedUiService>(UiInputCapabilityIds.Windows);
        if (!ui.Available || ui.Service is null)
            return OperationResult<IReadOnlyList<MenuButtonSnapshot>>.Fail(ui.Error ?? new(ErrorCode.CapabilityUnavailable,
                "Declare riz.ui.windows in plugin.json.", UiInputCapabilityIds.Windows));
        return ui.Service.ReadMenuButtons(includeOtherMods);
    }

    /// <summary>Register a button in the song selection disc bar. Requires riz.scenes and
    /// riz.ui.windows. Success means registered. The tab appears when LevelList is ready.</summary>
    public OperationResult<IDisposable> AddSongSelectButton(string id, string title, Action clicked)
        => Add(id, title, clicked, settings: false);

    /// <summary>Register a button in the original settings selector on MainMenu, FakeMainMenu and LevelList.
    /// Requires riz.scenes and riz.ui.windows. The game owns opening and closing settings.</summary>
    public OperationResult<IDisposable> AddSettingsButton(string id, string title, Action clicked)
        => Add(id, title, clicked, settings: true);

    private OperationResult<IDisposable> Add(string id, string title, Action clicked, bool settings)
    {
        if (!_context.MainThread.IsMainThread)
            return OperationResult<IDisposable>.Fail(ErrorCode.WrongThread, "Register song buttons on the main thread.");
        var ui = _context.GetService<IOwnedUiService>(UiInputCapabilityIds.Windows);
        if (!ui.Available || ui.Service is null)
            return OperationResult<IDisposable>.Fail(ui.Error ?? new(ErrorCode.CapabilityUnavailable,
                "Declare riz.ui.windows in plugin.json.", UiInputCapabilityIds.Windows));
        return settings ? ui.Service.AddSettingsButton(id, title, clicked) : ui.Service.AddSongSelectButton(id, title, clicked);
    }
}
