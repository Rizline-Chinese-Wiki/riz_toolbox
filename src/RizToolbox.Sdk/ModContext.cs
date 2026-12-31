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
        Results = new(this);
        Menu = new(this);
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
    /// <summary>Require a successful registration and release its handle when the mod stops.
    /// Inspect the result first for optional features that can fail without disabling the mod.</summary>
    public T Own<T>(Result<T> registration) where T : IDisposable => Own(registration.OrThrow());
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
        var result = Optional<T>(id);
        return result.Available && result.Service is not null ? result.Service :
            throw new InvalidOperationException($"Cannot use {id}: {result.Error?.Message ?? "declare the capability in plugin.json"}");
    }

    // Keep all stock UI lookups lazy. A new scene or provider may change availability.
    internal ServiceLookup<T> ForUi<T>(string id, string? requires = null) where T : class
    {
        if (!MainThread.IsMainThread)
            return new(false, null, new(ErrorCode.WrongThread, "Use game UI on the main thread."));
        if (Lifetime.IsCancellationRequested)
            return new(false, null, new(ErrorCode.ScopeExpired, "Mod disabled."));
        if (requires != null && _context.GetCapability(requires) is { Available: false } missing)
            return new(false, null, new(ErrorCode.CapabilityUnavailable,
                missing.UnavailableReason ?? $"Declare {requires} in plugin.json.", requires));
        var result = Optional<T>(id);
        return result is { Available: true, Service: not null } ? result :
            new(false, null, result.Error ?? new(ErrorCode.CapabilityUnavailable, $"Declare {id} in plugin.json.", id));
    }

    internal Result<T> WithUi<T>(Func<IOwnedUiService, Result<T>> use, string? requires = null)
    {
        var ui = ForUi<IOwnedUiService>(UiInputCapabilityIds.Windows, requires);
        return ui.Service is { } service ? use(service) : Result<T>.Fail(ui.Error!);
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
    public Result<IModToggle> AddToggle(string id, string label, bool defaultValue = false)
        => Register(manager => manager.AddToggle(id, label, defaultValue));

    /// <summary>Register a persistent two-to-four item choice in the original settings menu.
    /// Requires riz.mods.installed. Read the returned handle's Value when using the setting.</summary>
    public Result<IModChoice> AddChoice(string id, string label, string defaultValue, params ModChoiceItem[] items)
        => Register(manager => manager.AddChoice(id, label, defaultValue, items));

    private Result<T> Register<T>(Func<IInstalledModService, Result<T>> register)
    {
        var manager = _context.ForUi<IInstalledModService>(ModManagementCapabilityIds.Installed);
        return manager.Service is { } service ? register(service) : Result<T>.Fail(manager.Error!);
    }

    public Result<IReadOnlyList<GameFloatSettingDescriptor>> Describe() => _context.GameSettings.Describe();
    public Result<IReadOnlyList<GameFloatSettingValue>> GetSettings() => _context.GameSettings.GetSettings();
    public Result<GameFloatSettingValue> Read(string id) => _context.GameSettings.Read(id);
}

public sealed class ModResults
{
    private readonly ModContext _context;
    internal ModResults(ModContext context) => _context = context;

    /// <summary>Register one short line in the stock result area. Requires riz.runs and riz.ui.windows.
    /// The host releases it on disable. The formatter should be fast and side-effect free.</summary>
    public Result<IDisposable> AddSection(string id, Func<RunFinished, string?> format)
        => _context.WithUi(ui => ui.AddResultSection(id, format), GameCapabilityIds.Runs);
}

/// <summary>Entry points on original game menus. The host owns their scene lifecycle.</summary>
public sealed class ModMenu
{
    private readonly ModContext _context;
    internal ModMenu(ModContext context) => _context = context;

    /// <summary>Read the last known state of buttons registered by this mod, including pending mounts.
    /// Pass includeOtherMods only with riz.developer.inspect in a Developer session.</summary>
    public Result<IReadOnlyList<MenuButtonSnapshot>> ReadButtons(bool includeOtherMods = false)
        => _context.WithUi(ui => ui.ReadMenuButtons(includeOtherMods));

    /// <summary>Register a button in the song selection disc bar. Requires riz.scenes and
    /// riz.ui.windows. Success means registered. The tab appears when LevelList is ready.</summary>
    public Result<IDisposable> AddSongSelectButton(string id, string title, Action clicked)
        => _context.WithUi(ui => ui.AddSongSelectButton(id, title, clicked));

    /// <summary>Register a button in the original settings selector on MainMenu, FakeMainMenu and LevelList.
    /// Requires riz.scenes and riz.ui.windows. The game owns opening and closing settings.</summary>
    public Result<IDisposable> AddSettingsButton(string id, string title, Action clicked)
        => _context.WithUi(ui => ui.AddSettingsButton(id, title, clicked));

    /// <summary>Show a one-shot stock popup. The prompt ID and modal focus are released
    /// before the optional reply runs. For explicit dismissal or read-back use UI.ShowChoice.</summary>
    public Result ShowMessage(UiChoicePrompt prompt, Action<UiChoiceAnswer>? answered = null)
    {
        var ui = _context.ForUi<IOwnedUiService>(UiInputCapabilityIds.Windows);
        if (ui.Service is null) return Result.Fail(ui.Error!);

        IUiChoiceHandle? handle = null;
        var opened = ui.Service.ShowChoice(prompt, answer =>
        {
            handle?.Dispose();
            answered?.Invoke(answer);
        });
        if (!opened.Success) return Result.Fail(opened.Error!);
        handle = opened.Value;
        return Result.Ok();
    }
}
