# PureFusion VR — master roadmap

Planning began 2026-11-28. Local Experimental development has delivered host-tested slices of Milestones 2–4.
Back to [README](README.md).

## Milestones

| # | Milestone | Items | Depends on | Exit criteria |
| --- | --- | --- | --- | --- |
| 0 | Reliable MetaQuestTrayTool foundation | PFVR-001 | Phase 3 fixes, HW-019…HW-024 | Provider detection, session lifecycle, runtime, audio and shutdown behavior accepted on hardware; v1.2.1 released |
| 1 | Shared provider and runtime interfaces | PFVR-002, PFVR-003 | 0 | Provider / runtime / transport model used by every service; read-only capability discovery per runtime |
| 2 | Unified desktop game library | PFVR-004, PFVR-005 | 1 | Meta + Steam + standalone discovery in the tray; launches through platform mechanisms only |
| 3 | SteamVR dashboard prototype | PFVR-006 | 1, 2 | Out-of-process OpenVR dashboard overlay showing the library and essential settings; zero GPU work while hidden (measured) |
| 4 | Dual-controller interaction | PFVR-007 | 3 | Independent left/right pointers on PureFusion overlays, hardware-accepted on Quest over Link and Steam Link |
| 5 | Lightweight dashboard product (Lite) | PFVR-008, PFVR-009, PFVR-010 | 3, 4 | Lite preset meets the measured budgets of PFVR-009 |
| 6 | Meta-native dashboard feasibility | PFVR-011 | 1 | Written answer, with evidence, on what a third party can show inside the Meta runtime |
| 7 | OpenXR expansion | PFVR-012 | 1, 6 | Overlay path for runtimes that support it; documented fallback where they do not |
| 8 | Advanced desktop and productivity | PFVR-013 | 3, 4 | Desktop capture, windows, keyboard, audio mixer as optional modules |
| 9 | PureFusion VR Full | PFVR-014 | 5, 8 | Modular install; unused modules measured at ~zero cost |
| 10 | AutoTune and PCVR Doctor | PFVR-015, PFVR-016 | 0, 5 | See 11-AUTOTUNE and 12-PCVR-DOCTOR acceptance |
| 11 | Runtime dependency minimization | PFVR-017 | 7 | Compatibility-layer report with per-game evidence; nothing installed or modified automatically |
| 12 | PureFusion Link research and development | PFVR-018 | 0, 10 | See 17-PUREFUSION-LINK-RESEARCH |
| 13 | Potential independent runtime | PFVR-019 | 11, 12 | Feasibility decision only |

Cross-cutting from Milestone 1 on: PFVR-020 (security and entitlements), PFVR-021 (licensing policy), PFVR-022
(distribution research), PFVR-023 (positioning), PFVR-024 (testing and acceptance), PFVR-025 (project organization).

## Item index

| ID | Title | Priority | Status | File |
| --- | --- | --- | --- | --- |
| PFVR-001 | MetaQuestTrayTool reliability foundation | P1 | PLANNED (Phase 3 code done, hardware pending) | [PRODUCT-AND-ARCHITECTURE](PRODUCT-AND-ARCHITECTURE.md) |
| PFVR-002 | Shared provider and runtime interfaces | P2 | PLANNED | [PRODUCT-AND-ARCHITECTURE](PRODUCT-AND-ARCHITECTURE.md) |
| PFVR-003 | Read-only runtime capability discovery | P2 | PLANNED | [RUNTIME-INTEGRATION](RUNTIME-INTEGRATION.md) |
| PFVR-004 | Unified local VR library | P2 | IN PROGRESS · shared inventory and both surfaces implemented locally · installed acceptance open | [DASHBOARD-INPUT-AND-LIBRARY](DASHBOARD-INPUT-AND-LIBRARY.md) |
| PFVR-005 | Runtime-aware game launching | P2 | IN PROGRESS · Steam dispatch, session lifecycle and Windows power recovery implemented locally · Meta launch and installed acceptance open | [DASHBOARD-INPUT-AND-LIBRARY](DASHBOARD-INPUT-AND-LIBRARY.md) |
| PFVR-006 | SteamVR dashboard prototype | P3 | IN PROGRESS · Phase 1 host tests passed · Game Library added locally · headset acceptance open | [DASHBOARD-INPUT-AND-LIBRARY](DASHBOARD-INPUT-AND-LIBRARY.md) |
| PFVR-007 | Independent dual-controller interaction | P3 | IN PROGRESS · SteamVR laser fixture tests passed on `experimental` | [DASHBOARD-INPUT-AND-LIBRARY](DASHBOARD-INPUT-AND-LIBRARY.md) |
| PFVR-008 | Lite edition preset | P3 | PLANNED | [PRODUCT-AND-ARCHITECTURE](PRODUCT-AND-ARCHITECTURE.md) |
| PFVR-009 | Resource budgets and measurement methodology | P2 | RESEARCH | [PRODUCT-AND-ARCHITECTURE](PRODUCT-AND-ARCHITECTURE.md) |
| PFVR-010 | Performance Mode | P3 | RESEARCH | [PRODUCT-AND-ARCHITECTURE](PRODUCT-AND-ARCHITECTURE.md) |
| PFVR-011 | Meta-native dashboard feasibility | P3 | RESEARCH | [RUNTIME-INTEGRATION](RUNTIME-INTEGRATION.md) |
| PFVR-012 | OpenXR overlay and runtime expansion | P3 | RESEARCH | [RUNTIME-INTEGRATION](RUNTIME-INTEGRATION.md) |
| PFVR-013 | VR desktop and productivity modules | P4 | IN PROGRESS · native application and monitor viewing, foreground application control, and four-panel mixed workspaces implemented locally · physical acceptance and virtual displays open | [DASHBOARD-INPUT-AND-LIBRARY](DASHBOARD-INPUT-AND-LIBRARY.md) |
| PFVR-014 | Full edition modular installation | P4 | PLANNED | [PRODUCT-AND-ARCHITECTURE](PRODUCT-AND-ARCHITECTURE.md) |
| PFVR-015 | AutoTune integration | P3 | PLANNED | [LINK-AUTOTUNE-DOCTOR](LINK-AUTOTUNE-DOCTOR.md) |
| PFVR-016 | PCVR Doctor integration | P2 | PLANNED | [LINK-AUTOTUNE-DOCTOR](LINK-AUTOTUNE-DOCTOR.md) |
| PFVR-017 | Runtime dependency minimization research | P4 | RESEARCH | [RUNTIME-INTEGRATION](RUNTIME-INTEGRATION.md) |
| PFVR-018 | PureFusion Link streaming engine | P4 | RESEARCH | [LINK-AUTOTUNE-DOCTOR](LINK-AUTOTUNE-DOCTOR.md) |
| PFVR-019 | Independent runtime feasibility | P4 | RESEARCH | [RUNTIME-INTEGRATION](RUNTIME-INTEGRATION.md) |
| PFVR-020 | Security and entitlement policy | P2 | PLANNED | [SECURITY-LICENSING-DISTRIBUTION](SECURITY-LICENSING-DISTRIBUTION.md) |
| PFVR-021 | Licensing and dependency policy | P2 | PLANNED | [SECURITY-LICENSING-DISTRIBUTION](SECURITY-LICENSING-DISTRIBUTION.md) |
| PFVR-022 | Distribution channel research | P4 | RESEARCH | [SECURITY-LICENSING-DISTRIBUTION](SECURITY-LICENSING-DISTRIBUTION.md) |
| PFVR-023 | Product positioning (provisional) | P4 | PROPOSED | [SECURITY-LICENSING-DISTRIBUTION](SECURITY-LICENSING-DISTRIBUTION.md) |
| PFVR-024 | Testing and hardware acceptance | P2 | PLANNED | [TESTING-AND-HARDWARE-ACCEPTANCE](TESTING-AND-HARDWARE-ACCEPTANCE.md) |
| PFVR-025 | Incremental project organization | P3 | PROPOSED | [PRODUCT-AND-ARCHITECTURE](PRODUCT-AND-ARCHITECTURE.md) |
| PFVR-026 | Optional AI: provider-independent BYOK architecture | P3 | PLANNED | [AI-INTEGRATION](AI-INTEGRATION.md) |
| PFVR-027 | AI Provider Setup Center and provider catalog | P3 | PLANNED | [AI-INTEGRATION](AI-INTEGRATION.md) |
| PFVR-028 | AI free-only mode and spending controls | P3 | PLANNED | [AI-INTEGRATION](AI-INTEGRATION.md) |
| PFVR-029 | Local and LAN AI inference | P4 | RESEARCH | [AI-INTEGRATION](AI-INTEGRATION.md) |
| PFVR-030 | Hardware and performance profile (works without AI) | P3 | PLANNED | [AI-INTEGRATION](AI-INTEGRATION.md) |
| PFVR-031 | AI-assisted optimization through deterministic validation | P4 | RESEARCH | [AI-INTEGRATION](AI-INTEGRATION.md) |
| PFVR-032 | AI credentials and privacy | P2 | PLANNED | [AI-INTEGRATION](AI-INTEGRATION.md) |
| PFVR-033 | Headset Resource Analyzer (read-only) | P3 | PLANNED | [HEADSET-RESOURCE-OPTIMIZATION](HEADSET-RESOURCE-OPTIMIZATION.md) |
| PFVR-034 | PCVR Resource Optimization Mode (temporary, validated allowlist) | P4 | RESEARCH | [HEADSET-RESOURCE-OPTIMIZATION](HEADSET-RESOURCE-OPTIMIZATION.md) |

## What Phase 3 already delivered toward Milestones 0–1

- Provider / runtime / transport separation (`PcvrSessionState`, `PcvrSessionTracker`) — the seed of PFVR-002.
- SteamVR lifecycle coordination with ownership, generations and a circuit breaker (`SteamVrExitCoordinator`).
- One-at-a-time OVRService mutations with restoration on cancel (`OvrLinkDropSequence`, `ServiceMutationGate`).
- Provider-aware audio with owned-role restore (`ProviderAudioPlanner`).
- Observe-only troubleshooting and identifier redaction — inputs for PCVR Doctor (PFVR-016).

None of this is accepted on hardware yet (HW-019…HW-024).

## Delivered after Phase 3 toward Milestones 3 and 6 (on `experimental`, unreleased)

- Privileged IPC bridge between unelevated clients and the elevated tray, with the unelevated Bridge Control window (SEC-010, [PRIVILEGED-BRIDGE.md](../../PRIVILEGED-BRIDGE.md)) — the backend a SteamVR (PFVR-006) or Meta (PFVR-011) menu will call. Phase 2 (2026-11-30) added protocol 2 (OVRService start / stop / startup type, PreventDashLaunch), the `BridgeSnapshot` / `BridgeStatusMonitor` client API that tells a menu what it may offer and why, the shared OpenXR trust policy (SEC-011), a verified overlay companion endpoint that the SteamVR overlay host can build on (SEC-012), and a mixed-integrity test harness. No menu, renderer or headset component exists; HW-034 and HW-035 (including SteamVR desktop and Meta Dash interaction) have not been run. No PFVR item changes status.

## Delivered on 2026-11-30 toward every milestone (on `experimental`, unreleased)

- **Installation security (SEC-013, [../../INSTALLATION-SECURITY.md](../../INSTALLATION-SECURITY.md)):** the elevated
  backend that every VR menu will call through the bridge runs only from an administrator-only folder.
- **Resource-efficiency architecture ([../../RESOURCE-EFFICIENCY.md](../../RESOURCE-EFFICIENCY.md)):** permanent rules,
  an audit and a measured baseline of the tray, the on-demand module lifecycle (RES-004) and one shared telemetry
  collector per source (RES-005) — the mechanism PFVR-009, PFVR-010 and PFVR-014 need. Application resource profiles
  are designed (RES-007), not exposed.
- **Future plans recorded:** optional BYOK AI (PFVR-026…PFVR-032) and the headset resource analyzer and optimization
  mode (PFVR-033, PFVR-034). No PFVR item changes status; no menu, renderer or AI code exists.
