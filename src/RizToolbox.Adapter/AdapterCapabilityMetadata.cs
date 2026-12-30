using RizToolbox.Adapter.AudioContent;
using RizToolbox.Core;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter;

/// <summary>Describes the adapter without creating providers or granting access to them.</summary>
internal static class AdapterCapabilityMetadata
{
    internal static void Declare(CapabilityRegistry catalog, bool hasLocalPlayback = false)
    {
        DescribeCore(catalog);
        DescribeGameplay(catalog);
        DescribeCallbacks(catalog);
        DescribeVisuals(catalog);
        DescribeUi(catalog);
        DescribeAudio(catalog, hasLocalPlayback);
        DescribeAliases(catalog);
    }

    private static readonly Version DefaultVersion = new(1, 0);
    private static readonly Version Version01 = new(0, 1);

    private static void Add(this CapabilityRegistry catalog, string id, params CapabilityOperationInfo[] operations)
        => catalog.Add(id, DefaultVersion, operations);

    private static void Add(this CapabilityRegistry catalog, string id, Version version, params CapabilityOperationInfo[] operations)
        => catalog.DeclareMetadata(id, version, CapabilityStability.Experimental, operations);

    // "*" means scene-independent. An empty array leaves the supported scenes unspecified.
    private static CapabilityOperationInfo Op(string id, string description, ObservationMode mode = ObservationMode.Snapshot,
        CleanupResponsibility cleanup = CleanupResponsibility.None, double? interval = null, bool modifiesGameplay = false,
        string[]? scenes = null)
        => new(id, OperationThread.MainThread, mode, cleanup, modifiesGameplay, scenes ?? new[] { "*" }, description, interval);

    private static CapabilityOperationInfo Scoped(string id, string description,
        ObservationMode mode = ObservationMode.NotApplicable, double? interval = null, bool modifiesGameplay = false,
        string[]? scenes = null)
        => Op(id, description, mode, CleanupResponsibility.EnableScope, interval, modifiesGameplay, scenes);

    private static void DescribeCore(CapabilityRegistry catalog)
    {
        catalog.Add(CapabilityIds.Catalog, Op("read", "Official chart catalog snapshot after game data is ready."));
        catalog.Add(CapabilityIds.Scores, Op("read", "Official best scores snapshot; raw completion retains game units."));
        catalog.Add(CapabilityIds.Ui, Scoped("create-panel", "Persistent simple tool UGUI panel; no input-routing API."));
        catalog.Add(CapabilityIds.Resources, Scoped("override-tool-icon", "Only the tool's bounded PNG panel icon; not arbitrary game textures."));
        catalog.Add(GameCapabilityIds.Resources,
            Op("enumerate", "Eligible live game Image.color and separately validated TMP_Text.color targets; instance IDs are session-local."),
            Scoped("override-color", "Priority color layers per live Image/TMP receiver; each owned baseline restores on scope release after getter read-back."));
        catalog.Add(GameAppearanceCapabilityIds.Appearance,
            Op("describe-properties", "Build-specific game appearance roles, value types, external-write policy and evidence."),
            Op("enumerate", "Current run-bound track/note properties in the shared typed registry; missing objects return an empty result."),
            Scoped("override-color", "Priority RGBA overrides for one unique game role and observed run/scene generation, with scoped read-back and owned baseline restoration."));
        catalog.Add(TargetCapabilityIds.Targets,
            Scoped("resolve", "Shared typed registry for independent UI and current-run game appearance providers: canonical generations, aliases and missing/ambiguous matches. The registry stays available when empty; each bounded provider owns discovery, refresh and cleanup of its own targets.",
                ObservationMode.Snapshot, scenes: Array.Empty<string>()));
        catalog.Add(TargetCapabilityIds.Mutations,
            Scoped("override-color", "Registered ResourceColor/color priority channels for UI and concrete game appearance properties; adopts external baselines and verifies read-back. Provider withdrawal releases only its own channels. No transforms/exclusive strategy is declared for color.",
                scenes: Array.Empty<string>()));
        catalog.Add(DataCapabilityIds.Read,
            Op("refresh", "Single synchronous chart/score traversal; immutable bounded revisions. Module refreshes every 2 s; callers may request a fresh capture."),
            Op("read-pages", "Session/revision-bound chart, score, actual-result and verified-setting snapshots; optional sources follow independently probed modules and may be unavailable."));
    }

    private static void DescribeGameplay(CapabilityRegistry catalog)
    {
        catalog.Add(GameCapabilityIds.Scenes, Op("snapshot", "Sampled active Unity scene state."),
            Scoped("observe", "Scene transitions sampled on the main thread.", ObservationMode.Sampled, .25));
        catalog.Add(GameCapabilityIds.Runs, Op("snapshot", "Sampled normal-mode state; start/finish correlation remains under gameplay validation."),
            Scoped("observe", "Normal-mode flags and new result objects sampled every 250 ms; short states can be missed.", ObservationMode.Sampled, .25));
        catalog.Add(CapabilityIds.Extensions, Scoped("subscribe", "Exact type/version observation points; no argument or return-value mutation."));
        catalog.Add(CapabilityIds.Practice);
        catalog.Add(CapabilityIds.Metadata, Op("describe", "Current capability semantics and provider generations; does not activate services."));
        catalog.Add(GameplayCapabilityIds.Clock,
            Op("read", "Per-reading game clock units, fixed-profile chart conversion and bounded observations of game, DSP and host clocks. Three continuous samples may describe a recent observed interval; runtime calibration and audio latency remain unverified."),
            Op("convert", "Convert chart coordinates and game progress seconds using the current run's verified formula and source identity."),
            Op("convert-observed", "Interpolate only within the latest observed game/DSP/host interval and its age limit. Pauses, changed sources and discontinuities require a new segment; no extrapolation or latency correction is implied."));
        catalog.Add(RunModificationCapabilityIds.Read, Op("read", "Bounded read-only control/audio/content audit; only real lifecycle identities are associated. Active effects and null-RunId records are distinct; result/submission flags retain actual verification state."));
        catalog.Add(GameplayCapabilityIds.Controls,
            Op("get-state", "Latest host control observation, with sample sequence and time. Returns NotReady before publication and TargetExpired after a known boundary."),
            Scoped("observe", "Atomic registration with the latest publication, followed by semantic changes after playback maintenance. Each revision includes sampled per-action support and unavailable reasons. Intermediate states can be missed.", ObservationMode.Sampled),
            Scoped("acquire-execute", "Explicit experimental, exclusive live-run control; per-action value, unit, generation and readiness guards. Each action reports its actual support; Dispose releases access and does not undo Retry/Skip.",
                modifiesGameplay: true),
            Scoped("submit-command", "Queue one command on the current control lease. Its immutable record distinguishes queued, executing and terminal outcomes. A queued command can be cancelled before host execution.",
                modifiesGameplay: true));
        catalog.Add(GameSettingsCapabilityIds.Read, Op("describe-read", "Only verified static SettingsControl float getters; original game units and nullable live slider bounds."));
        catalog.Add(GameSettingsCapabilityIds.Changes, Scoped("snapshot-subscribe", "Atomic initial settings snapshot and subsequent complete value/descriptor revisions; activation and provider-generation guarded. Intermediate setter calls between samples are not reported.", ObservationMode.Sampled, 1));
        catalog.Add(GameSettingsCapabilityIds.Override, Scoped("override", "Scoped priority float overrides within actual live game Slider ranges; adopts game-owned baseline changes. Arbitrary save writes are unsupported."));
    }

    private static void DescribeCallbacks(CapabilityRegistry catalog)
    {
        catalog.Add(HookCapabilityIds.Observe,
            Scoped("observe-exact", "Build-verified exact GetJudge/Pause/Resume machine entries, read-only before/after delivery. Unsupported mutation policies are rejected.",
                ObservationMode.DirectCallback, scenes: Array.Empty<string>()));
        catalog.Add(GameLifecycleCapabilityIds.Lifecycle,
            Scoped("snapshot-subscribe", "Shared session/revision/scene generation; atomic initial snapshot and subsequent observed state. Pause requires the live pause flag; unknown result association stays null.", ObservationMode.Sampled, .25));
        catalog.Add(GameLifecycleCapabilityIds.RetryCancellation,
            Scoped("observe-accepted-retry", "Exact Retry after-return observation with retained original info activeSelf edge and observed-run token. Other cancellation paths and late results remain separately limited.", ObservationMode.DirectCallback));
        catalog.Add(GameLifecycleCapabilityIds.BackCancellation,
            Scoped("observe-accepted-back", "Exact Back request and matching original Update terminal edge with retained controller/pause identity. The request alone never ends a run; late-result origin remains separately limited.", ObservationMode.DirectCallback));
        catalog.Add(GameLifecycleCapabilityIds.SkipTermination,
            Scoped("observe-accepted-skip", "Exact original Skip returning across the controller skip flag and owned PauseUI disable edge. Ends the current observed run as Skipped without inventing an actual result.", ObservationMode.DirectCallback));
        catalog.Add(GameLifecycleCapabilityIds.ResultOrigin,
            Scoped("observe-original-result-origin", "Original ControllerOver result objects retain their entry run origin. Sampled results close only the matching observed run; missing or withdrawn provenance remains unassociated.", ObservationMode.DirectCallback));
        catalog.Add(JudgementCapabilityIds.Observe, Version01,
            Scoped("subscribe", "Pinned caller note identity, retained observed-run origin and actual inner original-return counter snapshots. Raw timing units and runtime source coverage remain explicit.",
                ObservationMode.DirectCallback, scenes: Array.Empty<string>()));
    }

    private static void DescribeVisuals(CapabilityRegistry catalog)
    {
        var enumerate = Scoped("enumerate", "Bounded live game UI targets; independent provider generation and invalidation.",
                ObservationMode.Sampled, scenes: Array.Empty<string>());
        catalog.Add(VisualCapabilityIds.Sprites,
            enumerate,
            Op("resolve", "Resolve the adapter's existing eligible live UI Image sprite targets; queries do not scan the game."),
            Scoped("load-png", "Decode bounded RGB/RGBA8 noninterlaced PNG into a scope-owned Texture2D."),
            Scoped("create-sprite", "Create a scope-owned Sprite from this plugin's live Texture2D lease."),
            Scoped("override", "Apply a priority Sprite layer to one target generation through the common mutation coordinator."),
            Scoped("bind-override", "Maintain a same-scope Sprite override intent across verified discovery boundaries; missing and ambiguous matches wait, while provider, scope or asset withdrawal stops the intent."),
            Op("binding-state", "Read the current binding revision, semantic identity and target generation without discovery."));
        catalog.Add(VisualCapabilityIds.Fonts,
            enumerate,
            Op("resolve", "Resolve eligible live UI Text font targets from the existing adapter registry."),
            Scoped("load-builtin-font", "Acquire only the adapter-declared Arial.ttf or LegacyRuntime.ttf built-in font."),
            Scoped("override", "Apply a priority Font layer to one target generation through the common mutation coordinator."),
            Scoped("bind-override", "Maintain a same-scope Font intent with a fixed semantic identity; old handles never revive after target reconstruction."),
            Op("binding-state", "Read the last binding revision and structured waiting, ambiguity or stop reason without backend access."));
        catalog.Add(VisualCapabilityIds.Materials,
            enumerate,
            Op("resolve", "Resolve eligible live UI Graphic and separately verified TMP material slots."),
            Scoped("clone-material", "Clone a live source material; parameter changes require a verified shader schema and read-back."),
            Scoped("override", "Apply a priority Material layer to one target generation with native assignment lifetime tracking."),
            Scoped("bind-override", "Maintain a same-scope Material intent using the common coordinator; a failed old-layer release prevents acquiring a replacement."),
            Op("binding-state", "Read the current semantic identity, revision and target generation; an acquired layer need not win arbitration."));
        catalog.Add(GamePostProcessingCapabilityIds.PostProcessing,
            Scoped("read-target", "Current menu main-camera blur target and its integer range.",
                ObservationMode.Sampled, scenes: Array.Empty<string>()),
            Scoped("override-downsample", "Scoped integer downsampling through the shared mutation coordinator. External changes end the leases and remain in place.",
                scenes: Array.Empty<string>()),
            Scoped("bind-downsample", "Scope-owned blur override that follows replacement targets in the explicitly selected scene.",
                ObservationMode.Sampled, scenes: Array.Empty<string>()));
    }

    private static void DescribeUi(CapabilityRegistry catalog)
    {
        catalog.Add(UiInputCapabilityIds.Windows, Version01,
            Scoped("create", "Scope-owned UGUI windows and controls. Each observed scene boundary retires owned windows.", ObservationMode.Sampled),
            Op("read-ui-children", "Developer only. Read eight children from a verified UI root. Requires riz.developer.inspect.",
                scenes: new[] { "MainMenu", "FakeMainMenu", "LevelList", "Level", "LevelOver" }),
            Scoped("add-song-select-button", "Steam 27110683 stock disc tabs. Requires scenes. Registration waits for the visible card.",
                ObservationMode.Sampled, scenes: new[] { "LevelList" }),
            Scoped("add-settings-button", "Register a button on the original settings selector. Requires scenes. Rebuilt when the active canvas changes.",
                ObservationMode.Sampled, scenes: new[] { "MainMenu", "FakeMainMenu", "LevelList" }),
            Op("read-menu-buttons", "Read this plugin's button registrations. Inspecting other plugins requires a developer session."),
            Scoped("show-choice", "Use Menu.ShowMessage for an automatic release on reply or UI.ShowChoice to keep a handle. Requires an idle stock popup stack.",
                scenes: Array.Empty<string>()),
            Scoped("show-menu", "Open a stock list of one to four options. Only player cancellation sends a null answer.",
                scenes: Array.Empty<string>()),
            Scoped("add-hud-section", "Stock live HUD text. Requires an observed, unpaused normal run and original gameplay labels.",
                ObservationMode.Sampled, .25, scenes: new[] { "Level" }),
            Scoped("add-pause-section", "Stock pause menu text. Requires a confirmed pause on an observed normal run.",
                ObservationMode.Sampled, .25, scenes: new[] { "Level" }),
            Scoped("add-result-section", "One short line on a supported original result surface. Requires observed runs.", ObservationMode.Sampled));
        catalog.Add(UiInputCapabilityIds.Actions, Version01,
            Scoped("register-observe", "Registered keyboard/mouse and declared gamepad button edges captured after verified original input updates; bounded copies dispatch on host FrameUpdate with capture and current focus/context checks. Device presence and mappings are probed independently. Overlapping framework bindings conflict. Game input suppression and analog axes are unsupported; gamepad hardware acceptance remains separate.", ObservationMode.Sampled));
        catalog.Add(UiInputCapabilityIds.Navigation, new Version(0, 4),
            Scoped("activate-selected", "Guarded native MainMenuControl.EnterCurrentButton. Observe the destination independently.",
                ObservationMode.Sampled, scenes: new[] { "MainMenu", "FakeMainMenu" }),
            Op("open-settings", "game.level-list.open-settings presses the original Settings button. Wait for actual slider descriptors.",
                ObservationMode.NotApplicable, scenes: new[] { "LevelList" }),
            Op("submit-selected-play", "Guarded native Button.OnSubmit on the selected official Play button. Observe the new run independently.",
                ObservationMode.NotApplicable, modifiesGameplay: true, scenes: new[] { "LevelList" }),
            Op("submit-observed-play", "Submit the selected stock Play button if the observed chart, scene, list and card still match.",
                ObservationMode.NotApplicable, modifiesGameplay: true, scenes: new[] { "LevelList" }));
        catalog.Add(UiInputCapabilityIds.OfficialChartSelection, Version01,
            Scoped("read-current", "Caller-driven official chart ID independent of focus, with separate UGUI and EventSystem facts for a uniquely observed stock Play button.",
                ObservationMode.Sampled, scenes: new[] { "LevelList" }),
            Scoped("read-song-scores", "Steam 27110683 current song only. On demand, no Play submission, no collection of other songs.",
                ObservationMode.Sampled, scenes: new[] { "LevelList" }));
    }

    private static void DescribeAudio(CapabilityRegistry catalog, bool hasLocalPlayback)
    {
        void Audio(string capability, string operation, string description, bool modifiesGameplay = false)
            => catalog.Add(capability, Scoped(operation, description, ObservationMode.Snapshot,
                modifiesGameplay: modifiesGameplay, scenes: Array.Empty<string>()));

        Audio(AudioContentCapabilityIds.Playback, "load-play",
            "Bounded synchronous cancellable PCM16 WAV upload and owned AudioSource playback; no streaming or latency promise.");
        Audio(AudioContentCapabilityIds.Replacement, "replace",
            "Priority clip replacement on eligible live game AudioSources; no restart, sample alignment or unchanged-results promise.", modifiesGameplay: true);
        Audio(AudioContentCapabilityIds.Mix, "override",
            "Scoped per-source volume/pitch priority overrides; no mixer bus or global mixer control.", modifiesGameplay: true);
        Audio(AudioContentCapabilityIds.Clock, "read",
            "Independent Unity DSP and host-monotonic seconds; no verified chart-time mapping.");
        Audio(AudioContentCapabilityIds.LocalContent, "register-list",
            "Atomic host-side validated content registration. Registration alone does not make content game-resolvable; formats and actual game binding are separate operations.");
        Audio(AudioContentCapabilityIds.LocalContentBatch, "register-batch",
            "Atomic publication of a bounded group of validated CPU content with versioned dependencies, including forward references within the group. One owned registration withdraws the whole group while existing consumers retain their dependencies. This does not add songs to the game catalog or adapt music/cover resolution.");
        Audio(AudioContentCapabilityIds.LocalCatalog, "register-read-song",
            "Bounded LOCAL IDs and exact validated resource revisions with optional provider-authored playback metadata. Withdrawal removes future listing while retained runs keep their resources. Publication alone does not grant native play permission.");
        Audio(AudioContentCapabilityIds.WorkshopChartReplacement, "bind-existing-workshop-chart",
            "Experimental exclusive local fileVersion0 chart replacement at a verified WorkshopLevel.LoadChart entry. Only existing workshop IDs; no new library or original-loading-failure bypass. Runtime gameplay/result behavior remains unverified.", modifiesGameplay: true);

        catalog.Add(AudioContentCapabilityIds.LocalCatalogSelection, new Version(1, 1),
            Scoped("select-request-play", hasLocalPlayback
                    ? "CheckPlaySupport identifies the configured LOCAL backend. RequestPlay independently checks current admission."
                    : "Browse and select only. LOCAL playback needs a verified LOCAL Player or the verified profile with --riztoolbox-local-play.",
                modifiesGameplay: true, scenes: Array.Empty<string>()),
            Scoped("request-play-with-result", "Uses the same admitted LOCAL launch and returns a scoped observation of that one request. Releasing the observation does not cancel gameplay.",
                modifiesGameplay: true, scenes: Array.Empty<string>()),
            Scoped("read-request-result", "Reads the exact copied LOCAL result when captured. The copy remains available through native retirement in the requesting scope.",
                ObservationMode.Snapshot, scenes: Array.Empty<string>()));
        catalog.Add(LocalRunProtectionModule.Capability, Version01,
            Op("read-isolation-status", "Internal host prerequisite: copied exact-gate counters and admission state. No LOCAL play, unbound result classification, or stock-save isolation acceptance is declared.",
                ObservationMode.Snapshot, CleanupResponsibility.Process, scenes: Array.Empty<string>()));
    }

    private static void DescribeAliases(CapabilityRegistry catalog)
    {
        // An alias describes one operation, even after its parent gains more.
        void Alias(string id, string sourceId, string operationId)
        {
            var source = catalog.Describe(sourceId).Value!;
            var operation = source.Operations.Single(item => item.Id == operationId);
            catalog.DeclareMetadata(id, source.Version, source.Stability, new[] { operation });
        }

        Alias(AdapterOperationCapabilityIds.CatalogRead, CapabilityIds.Catalog, "read");
        Alias(AdapterOperationCapabilityIds.ScoresRead, CapabilityIds.Scores, "read");
        Alias(AdapterOperationCapabilityIds.UiCreate, CapabilityIds.Ui, "create-panel");
        Alias(AdapterOperationCapabilityIds.ToolTextureOverride, CapabilityIds.Resources, "override-tool-icon");
        Alias(AdapterOperationCapabilityIds.GameResourceRead, GameCapabilityIds.Resources, "enumerate");
        Alias(AdapterOperationCapabilityIds.GameResourceOverride, GameCapabilityIds.Resources, "override-color");
        Alias(AdapterOperationCapabilityIds.SceneRead, GameCapabilityIds.Scenes, "snapshot");
        Alias(AdapterOperationCapabilityIds.SceneObserve, GameCapabilityIds.Scenes, "observe");
        Alias(AdapterOperationCapabilityIds.RunRead, GameCapabilityIds.Runs, "snapshot");
        Alias(AdapterOperationCapabilityIds.RunObserve, GameCapabilityIds.Runs, "observe");
    }
}
