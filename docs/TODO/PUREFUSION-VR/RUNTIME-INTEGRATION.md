# PureFusion VR — Meta, SteamVR and OpenXR integration, compatibility and independence

Planning only (2026-11-28). Back to [README](README.md) · [MASTER-ROADMAP](MASTER-ROADMAP.md). Non-negotiable:
PureFusion VR must not depend only on SteamVR — some PCVR titles exist only on Meta, others only on Steam.

## Meta backend (research findings)

| Question | Finding | Evidence |
| --- | --- | --- |
| Supported API for new PC VR apps | OpenXR is "the only supported API for new application development" on Meta devices; LibOVR (CAPI) remains only for PC VR apps targeting Rift hardware | Official (Meta developer docs, read 2026-11-28) |
| Public third-party system overlay on the Meta PC runtime | None found in public documentation. Dash and Meta Horizon Link UI are Meta's own software | Researched; absence of documentation is not proof — PFVR-011 must confirm |
| Ordinary app rendering | Yes: an OpenXR (or legacy LibOVR) application renders its own scene | Official |
| Coexisting launcher next to a native Meta game | A launcher app is itself a VR app; only one app has focus on the Meta runtime. Running a dashboard *inside* a Meta game is not a documented capability | Researched / Hypothesis |
| Tracking, input, telemetry for third parties | Through OpenXR (actions, spaces); performance data via the tray's existing ODT/registry paths (not a public API) | Official / Source (tray code) |
| Game discovery | Local library manifests (read-only), already used by the tray | Source |
| Store integration | No public API for third-party library or launch control was found; use the Meta client's own launch path | Researched |

Rules: no entitlement bypass, no extraction of authentication material, no redistribution of Meta libraries, no
patching of Meta runtime files.

## SteamVR / OpenVR backend (research findings)

| Capability | Finding | Evidence |
| --- | --- | --- |
| Dashboard and standalone overlays | `IVROverlay`: dashboard overlays (tab in the SteamVR dashboard), world/HMD overlays, up to 128 per app | Source (openvr.h, SDK v2.15.6) |
| Controller interaction | Laser-mouse events to overlays; `VROverlayFlags_MultiCursor` adds secondary-laser events (`cursorIndex`); `ComputeOverlayIntersection` for own pointers | Source |
| Application launching | `steam://run/<appid>` (tray uses it today); OpenVR application manifests (`.vrmanifest`) for registering apps | Source (tray) / Official |
| Library discovery | `libraryfolders.vdf`, `appmanifest_*.acf` (tray reads them) | Source |
| Runtime lifecycle | vrstartup / vrserver / vrcompositor processes; the tray's coordinator now treats SteamVR without a Meta stream as someone else's session | Source (tray) |
| Overlay performance | Overlay textures are composited by SteamVR; cost depends on texture size and update rate | Researched — measure (PFVR-009) |
| Desktop interaction | Desktop+ shows it is practical in an overlay | Researched (GPL-3.0 project) |
| Licence | BSD-3-Clause; latest SDK v2.15.6 (2026-03-27) | Source (GitHub API) |

Rule kept from Phase 2: OpenVR native components load only in a companion process, never in the WPF tray.

## OpenXR backend (research findings)

| Capability | Finding | Evidence |
| --- | --- | --- |
| Active runtime discovery | `ActiveRuntime` registry value (tray reads and sets it today); setting it does not prove which runtime a running game uses | Source (tray) |
| Sessions, composition layers, action input, graphics bindings | Core OpenXR 1.x | Official (Khronos) |
| Extension discovery | `xrEnumerateInstanceExtensionProperties` per runtime | Official |
| Overlay sessions (`XR_EXTX_overlay`) | Experimental extension for compositing a second app over the main one. The Khronos OpenXR Inventory lists Monado (Windows, Linux, Android), PICO and Snapdragon Spaces; SteamVR does not support it; Meta's PC runtime is not listed | Researched (Khronos inventory, Phoronix, a 2026 EyeTrackVR PR) |
| API layers | Implicit/explicit API layers can inject into OpenXR apps (OpenXR Toolkit precedent); invasive and per-game risky | Official / Researched |

No claim of universal system-wide OpenXR overlays: they exist only where the active runtime supports them.

## Runtime compatibility matrix (2026-11-28)

| Runtime | Game launch | Tracking / input | Custom dashboard | In-game overlay | Desktop access | Telemetry | Config control | Dependencies | Licence | Main limits | Physical tests |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Meta PC runtime (OVRService) | Meta client launch path; Steam games via SteamVR | Via OpenXR in own app | Own VR app only (no documented system overlay) | Not documented for third parties | Meta's own; third-party only as own app | ODT/registry (tray), not public API | Registry, ODT CLI (tray today) | Meta Horizon Link app | Proprietary | Third-party UI cannot sit over Meta games (to confirm, PFVR-011) | Link, Air Link |
| SteamVR / OpenVR | `steam://run`, vrmanifest | OpenVR / OpenXR | Yes — dashboard overlay | Yes — overlays over any SteamVR app | Yes (Desktop+ precedent) | Frame timing (TEL-008) | steamvr.vrsettings (Valve UI preferred) | Steam, SteamVR | OpenVR SDK BSD-3; SteamVR proprietary | Single-laser native dashboard; MultiCursor behavior unverified | Link+SteamVR, Steam Link, VD |
| Meta OpenXR | Game picks runtime at start | OpenXR actions | Own app only | Not listed for `XR_EXTX_overlay` | — | Runtime-specific | ActiveRuntime | Meta runtime | Proprietary | As Meta runtime | Link, Air Link |
| SteamVR OpenXR | As SteamVR | OpenXR actions | Via OpenVR overlays (SteamVR) | Via OpenVR overlays, not `XR_EXTX_overlay` | Via OpenVR overlay | SteamVR | ActiveRuntime | SteamVR | Proprietary runtime | Overlay through OpenVR only | Link+SteamVR, Steam Link |
| Virtual Desktop | VD's own launcher; SteamVR or VDXR modes | Forwarded by VD | In SteamVR mode as above | In SteamVR mode as above | VD's own desktop | VD UI | VD settings (not touched by tray) | VD (paid) | Proprietary | Runtime differs by mode | VD both modes |
| Monado (OpenXR) | Native OpenXR apps | Depends on driver; Quest support via streaming projects | Possible via `XR_EXTX_overlay` (as service) | Yes where the main app runs on Monado | Research | Runtime | Monado config | Service mode | BSL-1.0 core | Windows PCVR headset support limited | Research only |
| Future PureFusion runtime | — | — | — | — | — | — | — | — | — | PFVR-019 | — |

## Items

### PFVR-003 · Read-only runtime capability discovery
- **Priority / Status:** P2 · PLANNED. **Motivation:** capability-driven UI needs facts, not assumptions.
- **Requirements:** per runtime: installed, version, active OpenXR runtime, supported OpenXR extensions (query only
  from a companion), SteamVR present, overlay capability; all read-only, cached, refreshed on demand.
- **Dependencies:** PFVR-002. **Security:** no writes. **Performance:** no OpenXR/OpenVR load in the tray process.
- **Acceptance:** capability report shown in System info and support bundles; no runtime started by the report.

### PFVR-011 · Meta-native dashboard feasibility (Milestone 6)
- **Priority / Status:** P3 · RESEARCH.
- **Questions:** can a third-party OpenXR app render a launcher while no game runs (yes, as an app — verify);
  can anything be shown over a running Meta-runtime game (no documented way found); what happens to focus when a
  launcher starts a Meta game; does the PreventDash path (Dash blocked, SteamVR launched) remain the only way to
  replace the Meta UI.
- **Acceptance:** written answer with evidence per question; no reverse engineering of Meta components.
- **Licensing:** Meta SDK terms reviewed before any Meta SDK component is used.

### PFVR-012 · OpenXR overlay and runtime expansion (Milestone 7)
- **Priority / Status:** P3 · RESEARCH.
- **Requirements:** portable dashboard core with an OpenVR backend (PFVR-006) and an OpenXR backend that uses
  `XR_EXTX_overlay` only when the runtime reports it; standalone OpenXR launcher app otherwise; action-based input
  shared with PFVR-007.
- **Acceptance:** extension detection on each runtime in the matrix; documented fallback.

### PFVR-017 · Runtime dependency minimization research (Milestone 11, independence Level 2)
- **Priority / Status:** P4 · RESEARCH. Findings so far (2026-11-28):

| Project | What it does | Maintenance | Licence | Caveats |
| --- | --- | --- | --- | --- |
| OpenComposite (OpenOVR) | Runs OpenVR (SteamVR) games on an OpenXR runtime without SteamVR | Active (GitLab activity 2026-11-22) | GPL-3.0+ | Per-game compatibility varies; GPL |
| Revive | Runs Meta (Oculus) games on SteamVR / OpenXR headsets | Low (last release 3.2.0, 2023-03; last push 2024-02) | MIT | Hooks game processes — anti-cheat and entitlement concerns; ownership still required |
| OculusKiller | Replaces Dash to launch SteamVR (the tray's PreventDash approach is registry-only) | **Archived** (2025-11) | Unlicense | Modified files approach; tray must not install it |
| Desktop+ | OpenVR desktop overlay | Active (v3.7, 2026-11-18) | GPL-3.0 | Reference only for non-GPL code |
| ALVR | Streams SteamVR to standalone headsets | Active (push 2026-11-23; release v20.14.1, 2025-07) | MIT | Runs as a SteamVR driver — does not remove SteamVR |
| Monado | Open-source OpenXR runtime | Active (2026-11-28) | BSL-1.0 core | Quest-over-PC support depends on other projects |

- **Rules:** never install or modify a compatibility layer automatically; never claim a runtime is unnecessary for
  a game without per-game evidence; never bypass ownership.
- **Acceptance:** per-game compatibility table with evidence class; anti-cheat notes.

### PFVR-019 · Independent runtime feasibility (Milestone 13, independence Level 3)
- **Priority / Status:** P4 · RESEARCH (no implementation).
- **Scope:** streaming engine (PFVR-018), optional Android headset client, OpenXR runtime, OpenVR compatibility,
  compositor, tracking and controller input, frame scheduling and reprojection, network transport, audio, encode /
  decode. The headset's own OS and device services are separate from replacing PC software.
- **Barriers:** headset tracking and input data access on Quest; reprojection quality; per-GPU encoder work;
  OpenXR conformance; game compatibility testing at scale; long-term maintenance.
- **Acceptance:** a go / no-go document with effort estimates.

## Independence levels

1. **Replace the user-facing experience** (preferred first direction): own dashboard, library, menus, dual-controller
   input, VR desktop, settings, monitoring, runtime management — on top of the existing runtimes and streaming
   engines (Milestones 1–9).
2. **Minimize proprietary runtime dependencies:** optional, user-chosen compatibility layers with per-game evidence
   (PFVR-017). No automatic modification of installed runtimes, no ownership bypass.
3. **Independent PCVR platform:** long-term research only (PFVR-018, PFVR-019).
