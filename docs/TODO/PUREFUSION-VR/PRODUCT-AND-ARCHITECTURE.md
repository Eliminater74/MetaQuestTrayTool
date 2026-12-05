# PureFusion VR — product, architecture and resource budgets

Planning only (2026-11-28). Back to [README](README.md) · [MASTER-ROADMAP](MASTER-ROADMAP.md).

## Vision

A free, open-source, modular PCVR environment that can eventually manage Meta PCVR games, SteamVR games, OpenXR
applications, standalone PCVR apps, VR utilities and Windows desktop apps, plus headset, graphics, streaming, audio
and performance settings, benchmarking, USB and network diagnostics, game profiles, recovery and measured
optimization — from one consistent interface wherever the underlying runtime allows it. The user should not have
to move between unrelated Meta and Steam interfaces. Dependence on proprietary runtime components is reduced
progressively, never at the cost of legitimate game compatibility.

## Permanent design principles

1. Performance first. 2. Minimal resource consumption. 3. Modular architecture. 4. Free and open source.
5. No mandatory subscriptions. 6. No mandatory PureFusion account. 7. No advertisements.
8. Native Meta game compatibility where possible. 9. Native Steam game compatibility where possible.
10. OpenXR compatibility. 11. Independent left and right controller interaction. 12. Runtime-aware game launching.
13. Capability-driven settings. 14. Reversible configuration changes. 15. Transparent performance measurement.
16. Hardware safety. 17. User choice of streaming provider. 18. Progressive runtime independence.
19. Legitimate game ownership and entitlement handling. 20. Compatibility before unnecessary architectural complexity.

Lessons already learned (November 26 incident, [incident report](../../investigations/2026-11-26-pcvr-session-transition.md)):
automation must know which provider owns a session, must be bounded (no unbounded retry or kill loops), must restore
only what it owns, and must be switchable to observe-only so users can tell the tool's effect from the runtime's.

## Editions: one codebase, two install presets

Both editions are free and open source and built from the same modules; an edition is an installation preset plus
default module set, not a fork.

| Area | Lite | Full | Optional module |
| --- | --- | --- | --- |
| Immersive dashboard (2D panels) | yes | yes | — |
| Unified Meta + Steam library, launcher | yes | yes | — |
| Independent left / right pointers | yes | yes | — |
| Essential VR, audio, streaming settings | yes | yes | — |
| Basic virtual desktop (one monitor) | yes | yes | — |
| Essential performance HUD | yes | yes | — |
| Runtime management, game profiles, session recovery | yes | yes | — |
| Basic diagnostics (Doctor read-only checks) | yes | yes | — |
| Multiple monitors, floating / resizable windows | — | yes | Desktop+ style module |
| Virtual keyboard, two-handed typing | basic | yes | — |
| Advanced audio mixer | — | yes | yes |
| Detailed analytics, advanced benchmarking | — | yes | yes |
| AutoTune, full PCVR Doctor | — | yes | yes |
| Advanced USB / network diagnostics | — | yes | yes |
| Custom / 3D environments | — | optional | yes |
| Screenshot and recording tools | basic | yes | yes |
| Community profiles | — | yes | yes (opt-in, no account) |
| Wrist HUD | — | yes | yes |

Lite avoids: elaborate 3D environments, heavy animation, background capture, permanently running diagnostics, unused
runtime dependencies, mandatory online services.

## Modular architecture requirements

**Authoritative architecture since 2026-11-30:** [../../RESOURCE-EFFICIENCY.md](../../RESOURCE-EFFICIENCY.md)
(rules, lifecycle, execution model, shared telemetry, resource profiles). Implemented on `experimental`: the on-demand
module lifecycle (`OnDemandModuleHost`, RES-004) and the shared telemetry collector (RES-005).

The Full edition must not cost more than Lite while its extra modules are unused. Mechanisms to evaluate:
lazy initialization; on-demand module loading; optional modules in separate processes (crash and resource
isolation, as `MetaQuestTrayTool.Overlay` already does for OpenVR); explicit component lifecycle with disposal;
dashboard suspension while hidden; desktop capture and telemetry only on demand; modular installation; capability
negotiation per runtime; native libraries loaded only by the module that needs them; independent provider adapters.

**Privilege boundary (implemented foundation, 2026-11-30, on `experimental`):** VR menus must run unelevated, because SteamVR's desktop and overlay input cannot drive elevated windows. The privileged IPC bridge (SEC-010,
[../../PRIVILEGED-BRIDGE.md](../../PRIVILEGED-BRIDGE.md)) gives any unelevated module a runtime-independent client (`MetaQuestTrayTool.Bridge`, no WPF / OpenVR / Meta dependency) to the elevated tray: capability discovery with reasons, live status (`BridgeStatusMonitor` keeps one `BridgeSnapshot` that answers "may I offer this control, and if not, why"), typed results with read-back, and a small allowlist of changes (protocol 2: OpenXR runtime, OVRService start / stop / restart / startup type, PreventDashLaunch). New privileged actions for the dashboard are added there, reviewed against its threat model; per-user actions (Link encoding, audio, profiles) belong in the unelevated frontend and never cross the bridge. The overlay companion already references the bridge library and verifies the tray before sending its token (SEC-012). The desktop UI itself has not been migrated (see its migration inventory).

### Phase 1 implementation

The tray enables one unelevated overlay companion through the existing Performance controls. The companion owns
`IVROverlay_027`, both overlay handles and its reusable 768 × 480 RGBA main buffer. SteamVR owns selection and
visibility of the dashboard tab. A 64 × 64 thumbnail is submitted once per runtime attachment. While the tab is
active, the loop polls routed input about every 33 ms and redraws on changed controls or displayed data. When the
tab leaves focus, it clears pointer state and releases the main CPU buffer and the OpenVR main texture. While
attached and hidden it checks runtime events about every 200 ms. Only the opt-in companion polls for a returning
runtime after disconnect.

An IPC worker handles bounded authenticated exchanges off the OpenVR thread, with backoff on pipe failure.
The tray uses one shared PC telemetry subscription while the active Performance page requests live PC metrics.
Hiding the page or disabling metrics releases the lease. Companion exit releases it as well, with an eight-second
expiry if status stops arriving. The existing frame-timing path samples the compositor at 500 ms only for an active
VR Performance page, visible desktop timing or a running desktop benchmark. GPU driver information reuses the
existing NVIDIA query. Windows CPU utilization and RAM are read within the same shared sample. Runtime detach
destroys both overlay handles, shuts down OpenVR and releases the runtime process handle. The tray remains usable
if the companion exits.

### Rendering technology for future expansion

| Option | Strengths | Costs / risks |
| --- | --- | --- |
| C# management + WPF (today's tray) | Existing code, testable, fast to build | Not for in-headset rendering; WPF must never load OpenVR |
| Native C++ renderer (D3D11) in a companion process | Lowest overhead, direct OpenVR texture submission, mature tooling | Native maintenance, memory safety, build complexity |
| D3D12 | Explicit control | More code for 2D panels than they need |
| C# + D3D11 interop (e.g. a thin native layer) | One language for logic | Interop cost, GC pauses must stay out of the render path |
| Desktop capture: Windows Graphics Capture | Per-window capture, GPU textures | Windows 10 1903+; capture borders/consent rules |
| Desktop capture: DXGI Desktop Duplication | Whole-monitor, GPU-resident | One monitor per duplication, protected content |

Phase 1 keeps C# and the existing small software renderer. Revisit the D3D11 path and desktop capture after
PFVR-009 measurements justify them.

## Items

### PFVR-001 · MetaQuestTrayTool reliability foundation (Milestone 0)
- **Priority / Status:** P1 · PLANNED — Phase 3 code changes done; hardware acceptance pending.
- **Motivation:** Everything later builds on correct provider detection, bounded automation and safe restoration.
- **Requirements:** LIFE-001…003, SVC-001…002, SES-001…002, PRV-005, AUDIO-001…004, EXIT-001…003, LOG-001…002,
  DIAG-001 (see [MASTER-TODO](../MASTER-TODO.md)); v1.2.1 release per REL-002.
- **Dependencies:** HW-019…HW-024. **Interfaces:** existing services. **Compatibility:** v1.1.37 / beta.1 settings.
- **Security / licensing:** unchanged. **Performance:** no new polling.
- **Acceptance:** hardware checklist rows for Link, Air Link, Steam Link, SteamVR over Link, handoffs and shutdown
  pass on community hardware. **References:** incident report.

### PFVR-002 · Shared provider and runtime interfaces (Milestone 1)
- **Priority / Status:** P2 · PLANNED.
- **Motivation:** Today each service probes and interprets runtime state itself; the incident came from services
  disagreeing about who owned the session.
- **Requirements:** promote `PcvrSessionState` / `PcvrSessionTracker` to the single source of session truth
  (provider, runtime, transport, generation, confidence, freshness); services subscribe to transitions instead of
  probing; one mutation owner per runtime (the OVRService gate generalized); read-only adapters first.
- **Dependencies:** PFVR-001. **Interfaces:** `IPcvrProvider` (detect, capabilities, session evidence),
  `IRuntimeAdapter` (lifecycle, capability discovery, mutations behind ownership). **Compatibility:** incremental
  inside MetaQuestTrayTool; no rename.
- **Security:** adapters never read platform credentials. **Licensing:** no new dependency.
- **Performance:** one shared probe replaces several (expected saving; measure).
- **Acceptance:** all session consumers driven by tracker events; replay tests for every provider transition.
- **Hardware:** HW-019…HW-022 rerun. **References:** PRV-004 (ProviderClassifier, still library-only).

### PFVR-008 · Lite edition preset (Milestone 5)
- **Priority / Status:** P3 · PLANNED.
- **Motivation:** Users who want maximum game performance with a usable dashboard.
- **Requirements:** module set from the feature matrix; installer preset; nothing optional loaded or running.
- **Dependencies:** PFVR-006, PFVR-007, PFVR-009. **Interfaces:** installer components. **Compatibility:** coexists
  with the tray. **Security / licensing:** no network services by default; only permissive or compatible deps.
- **Performance / acceptance:** meets PFVR-009 budgets measured per its methodology. **Hardware:** PFVR-024 matrix.
  **References:** —.

### PFVR-009 · Resource budgets and measurement methodology
- **Priority / Status:** P2 · RESEARCH.
- **Motivation:** "Lightweight" must be measured, not claimed.
- **First measurement (2026-11-30, installed v1.3.0-experimental.1 tray, one PC):** 0.063 % average idle CPU,
  138.7 MB private memory — see [../../RESOURCE-EFFICIENCY.md](../../RESOURCE-EFFICIENCY.md#measured-baseline).
- **Provisional targets (not verified results, not acceptance thresholds yet):** idle CPU below 0.5 %; near-zero
  added GPU work while the dashboard is hidden; basic dashboard memory below ~100 MB and added VRAM below ~100 MB
  where practical; no background network traffic; minimal processes; no unneeded runtime starts; low pointer latency.
- **Methodology to define before any threshold:** fixed scenes and hardware tiers; PresentMon (MIT) for frame time
  and presentation; SteamVR frame timing (TEL-008 path) for compositor timing; Windows performance counters per
  process for CPU / working set; DXGI adapter memory budget queries for VRAM; ABBA ordering (BEN-001) to separate
  the module's cost from run-to-run noise; report medians and 1 % lows, never a single run.
- **Dependencies:** BEN-001/BEN-002, TEL-008. **Acceptance:** written methodology, reproducible on two hardware
  tiers; thresholds set from measurements. **References:** PresentMon repository (see RESEARCH-SOURCES).

### PFVR-010 · Performance Mode
- **Priority / Status:** P3 · RESEARCH.
- **Behavior:** while a VR game runs, suspend hidden dashboard rendering, unused capture, animations and unused
  modules; keep input handling, thermal safety monitoring (never suspended), session ownership and explicitly
  requested monitoring. Never suspend compositor, tracking or audio paths.
- **Acceptance:** measured savings per PFVR-009, published with the method; no claimed FPS gain without data.
- **Dependencies:** PFVR-009. **Security / licensing:** —. **Hardware:** PFVR-024.

### PFVR-014 · Full edition modular installation (Milestone 9)
- **Priority / Status:** P4 · PLANNED.
- **Requirements:** optional modules installable / removable independently; each module declares its processes,
  native libraries, settings ownership and data; disabled module = not loaded.
- **Acceptance:** with every Full module installed but idle, PFVR-009 measurements equal Lite within noise.
- **Dependencies:** PFVR-008, PFVR-013. **Licensing:** per-module licence review (PFVR-021).

### PFVR-025 · Incremental project organization
- **Priority / Status:** P3 · PROPOSED (developer decision needed before any project is created).
- **Conceptual layout** (names provisional, nothing created): `MetaQuestTrayTool` (unchanged), `MetaQuestTrayTool.Overlay`
  (unchanged), later `PureFusionVR.Core`, `.Dashboard`, `.Input`, `.Library`, `.Runtime.Meta`, `.Runtime.OpenVR`,
  `.Runtime.OpenXR`, `.Desktop`, `.Diagnostics`, `.AutoTune`, `PureFusionLink.Server`, `PureFusionLink.Client`,
  `PureFusionVR.Runtime`.
- **Recommendation:** grow by extraction, not by scaffolding. Step 1 — move the pure, already-tested models
  (`PcvrSessionModel`, `ProviderAudioPlanner`, `SteamVrExitCoordinator`, library parsers) into one `PureFusionVR.Core`
  class library referenced by the tray, when a second consumer exists. Step 2 — the OpenVR dashboard becomes a
  sibling of the overlay companion, sharing its pipe authentication. Keep one repository; keep native code in its own
  processes; configuration owned by Core with per-module sections; every module testable without hardware.
- **Evaluate per step:** shared interfaces, process boundaries, IPC, configuration ownership, installer and runtime
  dependencies, packaging, licensing, testability, upgrade compatibility of `settings.json`.
- **Acceptance:** developer approval per extraction; MetaQuestTrayTool still ships and updates in-app.
