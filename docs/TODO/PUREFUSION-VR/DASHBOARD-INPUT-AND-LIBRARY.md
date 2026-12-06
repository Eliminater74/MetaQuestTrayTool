# PureFusion VR — dashboard, dual-controller input, library and VR desktop

Planning began 2026-11-28. Dashboard and library work is implemented locally on `experimental` (2026-12-05).
Back to [README](README.md) · [MASTER-ROADMAP](MASTER-ROADMAP.md). Evidence classes as
defined in the README; sources in [RESEARCH-SOURCES](RESEARCH-SOURCES.md).

## Dashboard scope

Candidate screens: home; unified library with recent and favorite titles, store and runtime badges, artwork,
details and launch controls; desktop access and individual application windows; audio, graphics, streaming,
headset and controller settings; network and USB diagnostics; performance dashboard with live frame timing and
benchmark controls; game profiles; capture tools; virtual keyboard; session controls and recovery; customization;
accessibility (pointer size, contrast, seated/standing height, one-handed mode, captions for spoken announcements).

Providers do not expose equal control. The dashboard shows only settings the active provider and runtime actually
support (capability-driven, principle 13), and says so when a setting belongs to Meta's, Valve's or Virtual
Desktop's own UI. Example: Steam Link bitrate stays in Steam's UI (the tray already gates Meta registry/ODT writes
during Steam Link sessions).

## Items

### PFVR-006 · SteamVR dashboard prototype (Milestone 3)
- **Priority / Status:** P3 · IN PROGRESS · Phase 1 host tests passed · Game Library added locally · headset acceptance open.
- **Phase 1 entry point:** Start SteamVR, select **Performance → Start PureFusion VR**, then open the SteamVR dashboard
  and select **PureFusion VR**. Close with SteamVR's dashboard control or switch tabs. Stop the companion from the
  desktop button. Navigating away from the desktop Performance page leaves the enabled in-headset dashboard available.
- **Implemented pages:** Home shows OpenVR, headset, scene and tray/profile state. Performance shows available CPU,
  GPU, VRAM, RAM and frame timing. Scroll or select **VR Frame Details** for compositor GPU time and current scene
  drop/reprojection counters. Quick Settings controls PC sampling, pointer highlights and panel brightness for the
  enabled companion session and offers the existing PC benchmark cancellation only when a benchmark is active.
  System shows Windows, available graphics/headset drivers, SteamVR, controller connectivity, supported cached
  transport and the tray module state. CPU temperature has no source yet. NVIDIA graphics-driver version is available
  from a recent shared PC sample. A SteamVR scene alone cannot identify Steam Link or the underlying transport.
- **Game Library:** Uses typed, authenticated requests to the tray for listing, details, favorites, recently played
  titles, profile selection, launch confirmation and session status. The existing SteamVR laser and focus rules
  apply. Launch waits on the provider, and cancel is offered during preparation. SteamVR's dashboard close control
  returns controller interaction to the current game. See [PCVR Game Library](../../PCVR-GAME-LIBRARY.md).
- **Desktop:** The tray and SteamVR manage the same workspace, with independently placed floating application panels and separately authorized foreground actions. Headset Optimization and PureFusion Link remain on their roadmap items.
- **Motivation:** The first place a third-party dashboard can live today is OpenVR: dashboard overlays are a
  documented, public mechanism (Official/Source: `IVROverlay::CreateDashboardOverlay`, up to 128 overlays,
  `IsDashboardVisible`).
- **Requirements:** an out-of-process companion owns OpenVR, redraws on input or data change, and submits no main
  texture while hidden. Phase 1 uses OpenVR raw RGBA submission. D3D11 remains a candidate after PFVR-009 measurement.
  The SEC-012 overlay pipe carries status, sampling demand, bounded Library requests, and the existing benchmark
  cancellation. The tray validates and dispatches library launches; the companion handles dashboard input.
- **Dependencies:** PFVR-002, PFVR-004, PFVR-009. **Interfaces:** OpenVR `IVROverlay`, `IVRSystem` (poses),
  `IVRInput`; tray pipe protocol (extend the overlay companion's authenticated pipe, `Services/Advanced/OverlayCommands.cs`). **Compatibility:** SteamVR over Meta Link, Steam Link,
  Virtual Desktop (SteamVR mode); not the Meta runtime (see PFVR-011).
- **Security:** pipe authentication as today; the companion gets no settings-write or process-kill authority.
- **Licensing:** OpenVR SDK BSD-3-Clause. Today's companion loads SteamVR's own `openvr_api.dll` from the SteamVR
  install and redistributes nothing; keep that, or ship the BSD notice if a bundled copy is ever needed. **Performance:** PFVR-009 budget; measured hidden cost.
- **Acceptance:** opens from the SteamVR dashboard, launches a library title through PFVR-005, measured idle cost
  within budget, no input reaches the game while the dashboard is hidden.
- **Hardware:** Quest over Link + SteamVR, Steam Link, VD (SteamVR mode); Index or another native SteamVR headset if a
  tester has one.
- **Reuse from `MetaQuestTrayTool.Overlay`:** process isolation, pipe authentication, frame-timing collector,
  "never start SteamVR" guard. New: panel rendering, input, layout.

### PFVR-007 · Independent dual-controller interaction (Milestone 4)
- **Priority / Status:** P3 · IN PROGRESS · SteamVR laser fixture tests passed on `experimental`.
- **Phase 1 input:** The pinned v2.5.1 binding supports `VROverlayInputMethod.Mouse`, discrete scroll and
  `MultiCursor`. Each delivered cursor has its own hover and press. Matching press/release confirms buttons and
  toggles, and a pressed slider follows that cursor until release. Tab/dashboard loss and device disconnect clear
  affected input state. SteamVR owns laser focus and controller bindings. Cursor 0/1 is primary/secondary, so the SDK
  does not promise fixed left/right cursor IDs. Native controller roles are used only for connectivity status.
- **Motivation:** SteamVR's own dashboard drives menus with one laser at a time (developer observation, Community);
  the Meta dashboard lets either hand point. The developer wants both hands active.
- **What the API offers (Source, `headers/openvr.h`, SDK v2.15.6):**
  - `VROverlayFlags_MultiCursor`: "laser mouse pointer events may be sent for the secondary laser", with
    `cursorIndex` 0 (primary) or 1 (secondary) in mouse and scroll events. This is the path for PureFusion's own
    overlays when the SteamVR laser is used.
  - `ComputeOverlayIntersection`: an application can intersect its own rays (from each controller's pose via
    `IVRSystem` / `IVRInput`) with an overlay and draw its own pointers — fully independent left and right pointers,
    hover states and triggers, without depending on the laser at all.
  - Whether SteamVR actually renders and routes a secondary laser to an overlay with `MultiCursor` set is
    **Hypothesis** until tested on hardware.
- **Requirements:** independent left/right pointers, separate hover and trigger states, concurrent input, haptics
  per hand, drag/drop, window move/resize, scrolling, two-handed keyboard, controller- and wrist-mounted menus,
  dominant-hand preference, single-pointer compatibility mode.
- **Input boundaries:** PureFusion input only while its dashboard or a PureFusion overlay has focus; runtime-reserved
  input (system buttons) is never captured; game input is untouched while the dashboard is hidden; SteamVR's own
  dashboard behavior is not changed (no claim otherwise).
- **Dependencies:** PFVR-006. **Interfaces:** `IVROverlay` flags and intersection, `IVRInput` actions and haptics;
  later OpenXR actions (PFVR-012). **Compatibility:** per-controller pose availability differs by provider (Steam Link
  and VD forward Quest controllers as SteamVR devices; verify).
- **Security / licensing:** — / BSD-3-Clause. **Performance:** pointer latency target set in PFVR-009.
- **Acceptance:** both hands hover and click different controls in the same frame; no stray input to the game;
  single-pointer mode works.
- **Hardware:** Quest 2 / 3 / Pro controllers over Link, Steam Link, VD; hand tracking where the provider supports it.

### PFVR-004 · Unified local VR library (Milestone 2)
- **Priority / Status:** P2 · IN PROGRESS · shared local inventory and both surfaces implemented · installed acceptance open.
- **Delivered:** Installed Steam and Meta data and configured custom profile entries feed the same library. Both
  surfaces share favorites, recent sessions, profile association and launch capability. Third-party Meta entries
  are labeled for inspection. Standalone identity and additional provider adapters remain open.
- **Sources:** installed Meta PCVR apps (Meta library manifests), Steam apps (library folders, app manifests),
  standalone executables, user-defined entries, OpenXR apps, VR utilities.
- **Metadata:** identifier, display name, store, install location, executable or launch URI, artwork, runtime
  requirements, supported providers, last played, favorite, profile, installed status, compatibility status.
- **Rule:** installed is not owned. Discovery never implies entitlement; the platform decides at launch.
- **Dependencies:** PFVR-002. **Security:** read-only access to manifests; no tokens, no store APIs that need the
  user's credentials. **Licensing:** artwork from local caches only unless a source's terms allow otherwise.
- **Acceptance:** Meta, Steam and standalone titles in one list on a test PC with both stores; no write to either
  store's files. **Hardware:** none (desktop) plus PFVR-024 library rows.

### PFVR-005 · Runtime-aware game launching
- **Priority / Status:** P2 · IN PROGRESS · conditional Steam dispatch and reversible Windows power plans implemented locally.
- **Delivered:** Checks Steam VR launch metadata, installation, client trust and runtime compatibility before
  dispatch through unelevated Steam. One session manager observes launch and exit and holds an owned power
  plan until safe restoration. A Steam launch with a game power plan requires live scene observation through
  the dashboard companion. Profile policy defaults to Never. Meta inventory is present and safe Meta dispatch
  remains unavailable. See [session architecture](../../PCVR-GAME-LIBRARY.md#session-architecture-and-recovery).
- **Requirements:** identify the runtime a title needs; start only required components; never end an unrelated
  active session; apply compatible profiles; launch through platform mechanisms and use the storefront's own
  entitlement checks; track the game process; restore
  owned settings at exit; return to the dashboard where supported.
- **Never:** store passwords or platform tokens; bypass entitlement; switch the OpenXR runtime while an incompatible
  OpenXR application is running.
- **Compatibility scenarios to document per title class:** native Meta game over Meta Link; SteamVR game over Meta
  Link; SteamVR game over Steam Link; OpenXR game via Meta OpenXR; OpenXR game via SteamVR OpenXR; Meta game through
  a compatibility layer (PFVR-017, user-installed only); future PureFusion Link.
- **Dependencies:** PFVR-004, PFVR-002. **Acceptance:** each scenario launched on hardware without stopping a
  running session the user did not ask to stop. **Hardware:** PFVR-024.

### PFVR-013 · VR desktop and productivity modules (Milestone 8)
- **Priority / Status:** P4 · IN PROGRESS · Desktop Phases 1–4 implemented locally, physical acceptance open.
- **Delivered foundation:** Display and window enumeration contracts, selection and capture consent, pull-based
  frames, focused pointer mapping with revocable authorization, and cleanup on hide or cancellation. Candidate
  selection filters unknown and restricted surfaces. Three synthetic fixtures exercise selection, mapping,
  authorization and cleanup.
- **Phase 1 implementation:** Single-window Windows Graphics Capture, tray selection and revocable consent, Direct3D
  presentation in the existing SteamVR dashboard and optional floating view, presets, view-only hover, and
  visible-only lifecycle. The generated native fixture exercised protected-target rejection, GPU pixels,
  texture reuse, resize, minimize and closure. [Architecture and evidence](../../VR-DESKTOP.md)
- **Phase 2 and 3 implementation:** Foreground-only UI Automation actions and keyboard entry are scoped to
  the selected approved window. Four bounded capture sessions share one D3D11 device. Panels have independent
  placement, visibility and quality in tray-owned saved workspaces. [Workspaces](../../VR-WORKSPACES.md)
- **Phase 4 implementation:** Mixed application and physical display panels, separate monitor consent,
  topology invalidation, view-only monitor hover, layout duplication and hashed monitor preferences.
  [Phase 4 workspace details](../../VR-WORKSPACES.md#monitor-identity-and-consent)
- **Remaining:** Physical floating presentation, tracking and controller focus, disposable monitor capture
  and mixed-DPI/multi-GPU measurements, in-game resource impact, and persistent or pinned panels.
- **Requirements:** on-demand capture (Windows Graphics Capture per window; DXGI Desktop Duplication per monitor);
  GPU-resident textures shared with the renderer, no CPU copies; floating, movable, resizable windows; multiple
  monitors; virtual keyboard with two-handed input; audio mixer (per-app volume via Windows audio sessions).
- **Prior art:** Desktop+ (GPL-3.0, active, v3.7 on 2026-11-18) is the reference OpenVR desktop overlay. Its code
  cannot be copied into a non-GPL module; interoperability (users running both) is fine.
- **Dependencies:** PFVR-006, PFVR-007. **Performance:** capture stops when no desktop panel is visible.
- **Acceptance:** capture cost measured; zero capture while hidden. **Hardware:** PFVR-024; multi-monitor and
  mixed-DPI PCs.
