namespace RizToolbox.Sdk;

/// <summary>Additive experimental services. All operations and callbacks run on the Unity main thread.</summary>
public static class UiInputCapabilityIds
{
    public const string Windows = "riz.ui.windows";
    public const string Actions = "riz.input.actions";
    public const string Navigation = "riz.navigation.menu";
    public const string OfficialChartSelection = "riz.navigation.official-chart-selection";
}
public static class UiMountIds
{
    public const string Overlay = "framework.overlay";
    public const string MainMenu = "game.main-menu.canvas";
    /// <summary>The current stock song card's parent Canvas. Available only on a loaded LevelList.</summary>
    public const string SongSelect = "game.level-list.canvas";
}
/// <summary>Coordinates use reference pixels, origin at the upper left, positive Y downwards.</summary>
public sealed record UiRect(float X, float Y, float Width, float Height);
public sealed record UiPoint(float X, float Y);
public sealed record UiLayout(UiRect Rect, float ReferenceWidth = 1920, float ReferenceHeight = 1080);
public sealed record UiTheme(string Font = "LegacyRuntime.ttf", int FontSize = 20,
    ResourceColor? Foreground = null, ResourceColor? Background = null);
public sealed record UiWindowDefinition(string Id, string MountId, string Title, UiLayout Layout,
    bool Modal = false, UiTheme? Theme = null);
public sealed record UiControlDefinition(string Id, string Text, UiRect Rect)
{
    /// <summary>Use the original DiscTabControl template and layout. Only a button
    /// on a SongSelect window may request this. The game places the tab.</summary>
    public bool UseDiscTab { get; init; }
    /// <summary>Put this button in LevelList's original settings selector instead of the disc bar.</summary>
    public bool UseSettingsTab { get; init; }
}
public sealed record UiMountInfo(string Id, bool Available, string? Scene, string? Reason,
    long Generation, string Ownership, ErrorCode? FailureCode = null);

public enum MenuButtonLocation { Settings, SongSelect }

/// <summary>Waiting retries in this scene. Unavailable waits for a new scene.
/// Attached means the host has a registered stock control, not that a page is visible or focused.</summary>
public enum MenuButtonState { OutsideScene, Waiting, Attached, Unavailable }

/// <summary>Detached status at the last UI update. Id is local to PluginId.
/// FailureCode describes the last unsuccessful attempt in this scene and clears on attachment.</summary>
public sealed record MenuButtonSnapshot(string PluginId, string Id, string Title, MenuButtonLocation Location,
    string? MountId, MenuButtonState State, ErrorCode? FailureCode);

/// <summary>Result registrations can contribute to the stock result label or the current LOCAL popup.</summary>
public enum UiTextLocation { GameplayHud, PauseMenu, Result, LocalResult }

/// <summary>Waiting includes inactive locations and missing samples. Hidden means the formatter
/// returned no text. OutOfSpace means the complete result line did not fit. Unavailable means
/// that the host could not confirm the original control. Attached describes the last UI update,
/// without making any claim about pixel visibility, focus or occlusion.</summary>
public enum UiTextState { Waiting, Hidden, Attached, OutOfSpace, FormatFailed, Unavailable }

/// <summary>Only the registration identity and display outcome are shared. RequestedLines counts
/// valid nonempty lines. A shared HUD may use fewer lines. FailureCode never contains plugin text.</summary>
public sealed record UiTextSectionSnapshot(string PluginId, string Id, UiTextLocation Location,
    UiTextState State, int RequestedLines, int AttachedLines, ErrorCode? FailureCode);

/// <summary>Screen coordinates are physical pixels with a lower-left origin. DPI is reported only, never assumed.</summary>
public sealed record UiViewport(float ScreenWidth, float ScreenHeight, float? Dpi,
    float PixelX, float PixelY, float PixelWidth, float PixelHeight,
    float ReferenceWidth, float ReferenceHeight, float PixelsPerReferenceUnit,
    float LetterboxX, float LetterboxY);
/// <summary>Presentation on the game's existing LevelList. The host owns the UI,
/// the caller owns selection, authorization, music and independent scores.</summary>
public sealed record UiSongRow(LocalSongSnapshot Song, string Title, bool Favorite);
public sealed record UiSongList(IReadOnlyList<UiSongRow> Songs, int SelectedIndex,
    int ChartIndex, bool CanPlay, string Notice = "", RunFinished? LastResult = null)
{
    /// <summary>Optional independent record for the selected chart. The original card
    /// displays Best when present. LastResult remains the live, exact-revision receipt.</summary>
    public LocalScoreRecord? LocalRecord { get; init; }
}
public enum UiSongCommandKind { Select, Chart, Play, Favorite, Return }
/// <summary>Indices address the exact view passed to ShowSongList. Discard a stale view.</summary>
public sealed record UiSongCommand(UiSongCommandKind Kind, int Index = 0);

public interface IUiControlHandle : IDisposable
{
    string Id { get; }
    Result SetText(string text);
    Result<string> GetText();
    /// <summary>Only text fields accept focus. Other controls return OperationUnsupported.</summary>
    Result Focus();
}
public interface IUiWindowHandle : IDisposable
{
    string Id { get; }
    bool IsAlive { get; }
    Result<IUiControlHandle> AddLabel(UiControlDefinition definition);
    /// <summary>The owned native UGUI button's semantic activation queues a main-thread callback.
    /// Delivery rechecks window/scope/modal ownership; device mappings are reported separately.</summary>
    Result<IUiControlHandle> AddButton(UiControlDefinition definition, Action clicked);
    /// <summary>Creates a real game disc tab. It never registers a new official disc ID.</summary>
    Result<IUiControlHandle> AddDiscTab(string id, string title, Action clicked)
        => AddButton(new(id, title, new(0, 0, 1, 1)) { UseDiscTab = true }, clicked);
    /// <summary>Check whether the stock list can be presented now, without taking focus or changing selection.
    /// Conflict means a modal dialog or a different song list currently owns input.</summary>
    Result CheckSongListAccess()
        => Result.Fail(new(ErrorCode.OperationUnsupported, "Stock song list unavailable."));
    /// <summary>Borrow a stock list and card presentation. Only one scope may own this at a time.
    /// The callback is main-thread and scoped. It cannot submit a stock score or select a Steam item.</summary>
    Result ShowSongList(UiSongList list, Action<UiSongCommand> action)
        => Result.Fail(new(ErrorCode.OperationUnsupported, "Stock song list unavailable."));
    void HideSongList() { }
    /// <summary>Native UGUI InputField uses the game's existing EventSystem; changes are observed on the next host frame.</summary>
    Result<IUiControlHandle> AddTextField(UiControlDefinition definition, Action<string>? changed = null, int characterLimit = 1024);
    Result Focus();
    Result SetLayout(UiLayout layout);
    Result<UiViewport> GetViewport();
    Result<UiPoint> ScreenToUi(UiPoint screenPixels);
    Result<UiPoint> UiToScreen(UiPoint referencePixels);
}
/// <summary>Plain text in the game's two-choice popup. The original game owns the
/// layout, submit animation, input mapping, and confirm and cancel icons.</summary>
public sealed record UiChoicePrompt(string Id, string Title, string Message);
/// <summary>One to four plain-text rows in the game's title and two-choice popup.
/// Confirmation reports the zero-based selection. Cancel reports null.</summary>
public sealed record UiMenuPrompt(string Id, string Title, IReadOnlyList<string> Items, int Selected = 0);
public enum UiChoiceAnswer { Cancel, Confirm }
public interface IUiChoiceHandle : IDisposable
{
    string Id { get; }
    bool IsAlive { get; }
    /// <summary>Read the two displayed strings while the popup is visible.</summary>
    Result<UiChoicePrompt> ReadPrompt();
    /// <summary>Close without calling the answer handler. May return retryable NotReady
    /// during the game's entrance animation or if a different popup is on top.</summary>
    Result Dismiss();
}

public interface IOwnedUiService
{
    /// <summary>Read this mod's stock menu registrations without querying Unity.
    /// Including other mods requires the Developer inspection capability.</summary>
    OperationResult<IReadOnlyList<MenuButtonSnapshot>> ReadMenuButtons(bool includeOtherMods = false)
        => OperationResult<IReadOnlyList<MenuButtonSnapshot>>.Fail(ErrorCode.OperationUnsupported, "Menu diagnostics unavailable.");

    /// <summary>Read the last HUD, pause and result attachment outcomes on the main thread.
    /// This query never formats text, reads Unity objects or requests a new game snapshot.
    /// Other owners require riz.developer.inspect in a Developer session.</summary>
    OperationResult<IReadOnlyList<UiTextSectionSnapshot>> ReadTextSections(bool includeOtherMods = false)
        => OperationResult<IReadOnlyList<UiTextSectionSnapshot>>.Fail(ErrorCode.OperationUnsupported, "Text diagnostics unavailable.");

    /// <summary>Developer only. Read at most eight children of an original UI object on demand.
    /// Start with null to list known roots. Pass an unmodified node returned by this view
    /// for the next level or page. Switching scenes or replacing a parent invalidates it.</summary>
    OperationResult<DeveloperUiPage> ReadUiChildren(DeveloperUiNode? parent = null, int offset = 0)
        => OperationResult<DeveloperUiPage>.Fail(ErrorCode.OperationUnsupported, "UI hierarchy unavailable.");

    /// <summary>Register a short-lived disc tab each time LevelList becomes ready. Registration
    /// lasts until disposed or the mod is disabled. No fallback window is created.</summary>
    OperationResult<IDisposable> AddSongSelectButton(string id, string title, Action clicked)
        => OperationResult<IDisposable>.Fail(ErrorCode.OperationUnsupported, "Stock song buttons are unavailable.");
    /// <summary>Attach to the main menu and song selection settings selectors without changing the game's page arrays.</summary>
    OperationResult<IDisposable> AddSettingsButton(string id, string title, Action clicked)
        => OperationResult<IDisposable>.Fail(ErrorCode.OperationUnsupported, "Stock settings buttons are unavailable.");
    /// <summary>A transient list in a game-owned dialog. No answer is sent on release or scene change.</summary>
    Result<IUiChoiceHandle> ShowMenu(UiMenuPrompt menu, Action<int?> answered)
        => Result<IUiChoiceHandle>.Fail(new(ErrorCode.OperationUnsupported, "Stock menus are unavailable."));
    /// <summary>Supply up to three short plain-text lines on the game's HUD while an observed run
    /// is playing. Requires riz.runs.read or riz.runs. The service shares one sample up to four times
    /// a second. Return null to hide your lines. Registration lasts until disposal or disable.
    /// A missing stock layout never falls back to a separate window.</summary>
    OperationResult<IDisposable> AddHudSection(string id, Func<GameStateSnapshot, string?> format)
        => OperationResult<IDisposable>.Fail(ErrorCode.OperationUnsupported, "Stock gameplay HUD unavailable.");
    /// <summary>Supply up to three plain lines below the original pause menu artist, using
    /// the same sampling and ownership rules as AddHudSection. Only a confirmed pause is
    /// eligible. Its four lines are independent of the active gameplay HUD.</summary>
    OperationResult<IDisposable> AddPauseSection(string id, Func<GameStateSnapshot, string?> format)
        => OperationResult<IDisposable>.Fail(ErrorCode.OperationUnsupported, "Stock pause menu unavailable.");
    /// <summary>Single-line extension of a real result. Registration belongs to this enable scope.</summary>
    OperationResult<IDisposable> AddResultSection(string id, Func<RunFinished, string?> format)
        => OperationResult<IDisposable>.Fail(ErrorCode.OperationUnsupported, "Stock result sections are unavailable.");
    /// <summary>Ask once on an idle game popup stack. The caller owns the handle until
    /// disposal. An answer is dispatched once on the main thread while the scope is live.</summary>
    Result<IUiChoiceHandle> ShowChoice(UiChoicePrompt prompt, Action<UiChoiceAnswer> answered)
        => Result<IUiChoiceHandle>.Fail(new(ErrorCode.OperationUnsupported, "Game choices are unavailable."));
    IReadOnlyList<UiMountInfo> GetMounts();
    /// <summary>Scope owns the window and every control. Every scene boundary destroys windows, including overlay windows.</summary>
    Result<IUiWindowHandle> CreateWindow(UiWindowDefinition definition);
}

public enum InputDeviceKind { Unknown, Keyboard, Mouse, Gamepad }
public enum InputSupport { Unsupported, SymbolVerified, RuntimeAvailable }
[Flags] public enum InputActionContext { None = 0, Global = 1, Menu = 2, Gameplay = 4 }
/// <summary>Case-sensitive declared control name. Keyboard uses Unity KeyCode names; mouse uses Left/Right/Middle.
/// Single-control edges only; no modifier chords or injection. Gamepad uses positional ButtonSouth/East/West/North,
/// Left/RightShoulder, Left/RightTrigger, Left/RightStickButton, Start, Select and DpadUp/Down/Left/Right.
/// Gamepad triggers are digital Input System press-threshold edges, not analog values.</summary>
public sealed record InputBinding(InputDeviceKind Device, string Control);
public sealed record InputDeviceInfo(InputDeviceKind Device, InputSupport Support, string Mapping, string? Reason);
public sealed record InputActionDefinition(string Id, InputBinding Binding, InputActionContext Context = InputActionContext.Global,
    string? WindowId = null);
public sealed record InputBindingOwner(string PluginId, string ActionId, InputBinding Binding, InputActionContext Context, string? WindowId);
public sealed record InputActionEvent(string ActionId, InputBinding Binding, InputActionContext Context, long Frame);
public sealed record InputFocusInfo(string PluginId, string WindowId, bool Modal, bool TextEditing);
public interface IInputActionHandle : IDisposable
{
    string Id { get; }
    Result Rebind(InputBinding binding);
}
public interface IInputActionService
{
    IReadOnlyList<InputDeviceInfo> GetDevices();
    IReadOnlyList<InputBindingOwner> GetBindings();
    IReadOnlyList<InputFocusInfo> GetFocusStack();
    /// <summary>Conflicting bindings in overlapping contexts are refused with all owners in the error message.</summary>
    Result<IInputActionHandle> Register(InputActionDefinition definition, Action<InputActionEvent> callback);
}
public sealed record GameNavigationTarget(string Id, bool Available, string? UnavailableReason,
    string NativeMethod, IReadOnlyList<string> Preconditions, bool ChangesGameplay);
public interface IGameNavigationService
{
    IReadOnlyList<GameNavigationTarget> GetTargets();
    /// <summary>One-way command; success means the native menu command was accepted, not that its asynchronous destination loaded.</summary>
    Result Navigate(string targetId);
    /// <summary>Submits the stock Play button only while the observed chart ID, scene, list and card
    /// still match. Button focus and availability are checked again at dispatch. Success means the
    /// original button handler returned; observe the run to confirm gameplay started.</summary>
    Result SubmitOfficialPlay(OfficialChartSelectionSnapshot expected)
        => Result.Fail(new(ErrorCode.OperationUnsupported, "This navigation provider cannot submit an observed chart.",
            UiInputCapabilityIds.Navigation));
}

/// <summary>Copied state of the selected official card in LevelList. ChartId uses the official catalog identity.
/// The Unity scene handle and instance IDs are process-local observations. PlayButton can be absent even when a chart is selected.</summary>
public sealed record OfficialChartSelectionSnapshot(string ChartId, int SceneHandle, int LevelListInstanceId,
    int LevelCardInstanceId, OfficialChartPlayButtonSnapshot? PlayButton);

/// <summary>Ordinary UGUI state for the uniquely verified stock Play button. Focused means that the current
/// EventSystem selects this button's GameObject. These facts do not grant play, unlock or pointer reachability.</summary>
public sealed record OfficialChartPlayButtonSnapshot(int InstanceId, bool Active, bool Interactable, bool Focused);

/// <summary>A copied chart and its original best record. Null denotes a missing record, the stock Empty entry or an untouched chart placeholder.
/// A zero score is retained when the game actually supplied one.</summary>
public sealed record OfficialChartScore(ChartInfo Chart, ScoreRecord? Best);

/// <summary>Original UGUI text from the selected difficulty. Formatting, separators and rich text
/// belong to the game. Use OfficialChartScore.Best for numeric data and record presence.</summary>
public sealed record OfficialScoreDisplay(string Score, string Hit, string Bad, string Miss, string Completion);

/// <summary>Only the current song, in game order. No Unity references are retained.</summary>
public sealed record OfficialSongScores(OfficialChartSelectionSnapshot Selection, IReadOnlyList<OfficialChartScore> Charts)
{
    /// <summary>Copied only when requested. Applies to Selection.ChartId.</summary>
    public OfficialScoreDisplay? Display { get; init; }
}

public interface IOfficialChartSelectionService
{
    /// <summary>Reads the current LevelList chart on demand on the Unity main thread, independently of UI focus.
    /// PlayButton is supplied only when the current EventSystem and uniquely attributable stock listener can be verified.</summary>
    Result<OfficialChartSelectionSnapshot> ReadCurrent();
    /// <summary>Read the current song and its best scores together on demand. Never scans the
    /// catalog, submits Play or reads the hidden official card while a local list owns the view.
    /// Set includeDisplay to also copy the five current score labels. If a label is unavailable
    /// that request fails. The default numeric read does not depend on the text layout.</summary>
    Result<OfficialSongScores> ReadSongScores(bool includeDisplay = false)
        => Result<OfficialSongScores>.Fail(new(ErrorCode.OperationUnsupported, "Stock song scores are unavailable."));
}
