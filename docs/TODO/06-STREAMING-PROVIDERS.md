# 06 — Streaming providers

This app does not own any streaming engine. It detects providers, reads and writes a few documented or observed settings, and keeps provider guards so that one provider's settings are not written while another provider is streaming.

## Provider integration matrix (audited 2026-11-25)

Levels: **1** provider detection · **2** session detection · **3** settings readback · **4** configuration writing · **5** telemetry · **6** automatic profile application · **7** recovery/restoration · **8** native streaming control.

| Provider | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **Meta Link (USB)** | Yes (OVRService, Meta install) | Yes (`LinkConnectionProbeService`, device cache) | Yes ("Read live registry", ODT CLI) | Yes: Link registry (bitrate, DBR/DBRMax, encode width, sharpening, codec H.264/HEVC override, sliced encoding) and ODT CLI (SS, ASW, FOV) | Headset logcat only; no Link encode/latency stats | Yes (game profiles) | Yes (globals re-applied on profile exit) | No |
| **Air Link** | Yes | Yes (classified separately from wired) | Same as Link | Same registry as Link | Same as Link | Yes | Yes | No |
| **Virtual Desktop** | Yes (processes) | Yes (session classification) | No | No (Link writes are skipped while VD streams) | Headset ADB only | Profiles apply headset/PC settings, not VD settings | n/a | No |
| **SteamVR** | Yes | Yes (processes, compositor health) | Read-only `steamvr.vrsettings` hints | Starts SteamVR; Dash → SteamVR uses `PreventDashLaunch` and the OpenXR runtime switch; no `steamvr.vrsettings` writes | None yet (TEL-008) | Per-profile OpenXR runtime | Restores SteamVR only by relaunch | No |
| **Steam Link (app)** | Yes | Yes (distinct from SteamVR-over-Link) | No | No | Headset ADB only | Link writes skipped | n/a | No |
| **OpenXR** | Active runtime (64/32-bit registry views) | n/a | Yes | Runtime switch (global and per profile) | n/a | Yes (`OpenXrRuntimeKind` per profile) | Profile exit restores global runtime | n/a |
| **ALVR** | Library only (`PcvrProviders`) | Library only | Library only | Library only: existing preferred FPS, `ConstantMbps`, and resolution leaf while the server is stopped, plus backup restore. **No page calls it.** | No | No | Library backup restore | No |
| **Quest3-Pyrowave** | Library only (`PyrowaveDiscovery`) | Library only | Session JSON check | Library only: builds a dashboard `SetValues` body. **No page posts it.** `RestartSteamvr` refused | No | No | No | No |

"Library only" means the code and tests exist, but no user-facing control reaches it. Do not describe these as integrations in release notes.

## Architecture recommendation

The current split works: per-provider services, a session classifier, and write guards. Extend it incrementally rather than rewriting it.
1. Introduce a small `IPcvrProvider` interface (detect, classify session, describe capabilities, optional read/write/restore) and adapt the existing Link, VD, SteamVR, and Steam Link logic behind it (PRV-001).
2. Keep provider writes behind capability flags and an "active provider" guard, as the Link registry writes already are.
3. Wire ALVR and Pyrowave only after PRV-002/PRV-003 acceptance.

---

### PRV-001 · Provider interface and capability descriptors
- **Priority / Status:** P3 · PLANNED
- **Description:** Define `IPcvrProvider` with `Detect()`, `ClassifySession()`, `Capabilities` (the eight levels above as flags plus notes), and optional `Read/Write/Restore` for a typed setting set. Adapt existing services without behavior change.
- **Acceptance:** The Status page and the matrix above are generated from the descriptors; existing Link detection tests unchanged.
- **Files:** `Services/LinkConnectionProbeService.cs`, `Services/Advanced/PcvrProviders.cs`, `Services/StatusDashboardService.cs`

### PRV-002 · ALVR editor in the UI
- **Priority / Status:** P3 · PLANNED
- **Description:** Expose the existing stopped-server editor (preferred FPS, ConstantMbps, resolution leaf) with backup and restore.
- **Hardware:** ALVR server + Quest (HW-010).
- **Acceptance:** Refuses while the server runs; backup restored on demand; changes visible after the next ALVR start.

### PRV-003 · Pyrowave dashboard control in the UI
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** Post the verified `SetValues` body to `127.0.0.1:8082` only for a verified Pyrowave session. Pyrowave is a preview project; its schema can change.
- **Hardware:** Pyrowave install + Quest 3 (HW-011).

### PRV-004 · Use `ProviderClassifier` or remove the duplicate
- **Priority / Status:** P3 · PLANNED (Phase 3 review: still used only by tests; the production path is now PRV-008's `PcvrSessionModel`, so removing `ProviderClassifier` or folding its ALVR/Pyrowave signals into PRV-008 is the remaining decision)
- **Description:** `ProviderClassifier` in `PcvrProviders.cs` duplicates part of `LinkConnectionProbeService` classification and is used only by tests. Either route the Status page through it (with PRV-001) or delete it with its tests. Do not keep two classifiers that can disagree.

### PRV-005 · Meta Link encode telemetry
- **Priority / Status:** P3 · RESEARCH REQUIRED
- **Description:** Find a read-only source for Link encode bitrate, encode latency, and dropped frames (ODT performance HUD modes, Meta logs) without injecting into the runtime.

### PRV-006 · Meta Link setting reference
- **Priority / Status:** P2 · PLANNED
- **Description:** For each Link/ODT setting the app writes, record: supported runtime versions, headset models, interface (registry vs CLI), valid values, whether OVRService restart is needed, whether it applies mid-session, readback method, restore reliability, and conflicts with ODT/other tools. `docs/ODT-REGISTRY.md` covers part of this; extend it to a table and link it from here.
- **Acceptance:** Every control on the Quest Link page has a row; any value not observed in Meta's own tools is marked unverified.

### PRV-007 · Virtual Desktop and Steam Link read-only status
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** Determine whether VD or Steam Link expose any documented local status (files, logs) for codec, bitrate, or frame rate. Read-only only; never write their configuration.

### PRV-008 · Streaming provider, rendering runtime and transport as separate dimensions
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HW pending (HW-021, HW-022)
- **Root cause (November 26):** session logic used one probe kind for provider, runtime and transport; Meta DeviceCache fields leaked into Steam Link sessions (a charging cable or a DeviceCache refresh changed "transport"), and SteamVR presence was treated as proof of who owned the session.
- **Correction:** `Services/PcvrSessionModel.cs` — `PcvrSessionState` (live, provider, runtime, transport, kind) built from `VrConnectionStatus`; Steam Link confirmed only when a Steam Streaming playback endpoint is the Windows default (Steam installs these endpoints once and they stay listed between sessions, so presence is not evidence), otherwise `SteamVrUnconfirmed` (ambiguous, no provider-specific mutations); `PcvrSessionTracker` generations and transitions. Used by `LinkSessionWatchService`, audio routing and the SteamVR exit coordinator's inputs.
- **Limitations:** Steam Link evidence is a heuristic (endpoint names); Virtual Desktop runtime mode (SteamVR vs VDXR) is not distinguished beyond SteamVR presence; the probe's own classification order is unchanged.
- **Tests:** `PcvrSessionModelTests` (27). **Commit:** `9baaf1a` (its message says PRV-005 by mistake).
