# 13 — OpenXR, SteamVR, and the overlay companion

## Current state (audited 2026-11-25)

- **OpenXR:** active runtime read and switched through the 64-bit and 32-bit registry views (`OpenXrRuntimeService`); per-profile runtime (`GameProfile.OpenXrRuntime`). API layers are not enumerated. Since SEC-011 (2026-11-30, `experimental`) every switch goes through one trust policy (`OpenXrRuntimeTrustPolicy`): runtime sources trusted by their registry key's real ACL, manifest and library path rules, no junctions or redirection, and file and folder ACLs; refused runtimes are never written and the reason is shown ([../PRIVILEGED-BRIDGE.md](../PRIVILEGED-BRIDGE.md#openxr-runtime-trust-policy-sec-011)). Since SEC-011 (2026-11-30, `experimental`) every switch goes through one trust policy (`OpenXrRuntimeTrustPolicy`): runtime sources trusted by their registry key's real ACL, manifest and library path rules, no junctions or redirection, and file and folder ACLs; refused runtimes are never written and the reason is shown ([../PRIVILEGED-BRIDGE.md](../PRIVILEGED-BRIDGE.md#openxr-runtime-trust-policy-sec-011)).
- **SteamVR:** detection, start, compositor-health check, Dash → SteamVR, read-only `steamvr.vrsettings` hints. No settings writes.
- **Overlay companion:** separate `MetaQuestTrayTool.Overlay.exe` using Valve's unmodified OpenVR C# binding (tag v2.5.1); the tray does not load OpenVR. The pipe token goes to the companion's stdin, with a current-user ACL, a 128-bit token compared in fixed time, and a 1024-byte line limit. An elevated tray starts the companion with the interactive Explorer token. A missing SteamVR exits the companion only. **Not accepted inside a headset.**

---

### OXR-001 · Installed runtime inventory
- **Priority / Status:** P3 · PLANNED
- **Description:** List `AvailableRuntimes` (HKLM\SOFTWARE\Khronos\OpenXR\1\AvailableRuntimes, both views) with JSON manifest validity and library path existence.

### OXR-002 · API layer inventory and conflict detection
- **Priority / Status:** P2 · PLANNED
- **Description:** Enumerate implicit layers (`ApiLayers\Implicit` in HKLM and HKCU, both views) and explicit layers; read each manifest; flag missing DLLs, disabled-environment variables, and known-conflicting overlays. Read-only.
- **Motivation:** Broken implicit layers are a common cause of OpenXR games failing to start.
- **Acceptance:** Shows each layer's name, path, enabled state, and manifest errors.

### OXR-003 · Extension discovery
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** Listing runtime extensions requires `xrEnumerateInstanceExtensionProperties`, which loads the runtime. Do it in a short-lived helper process, never in the tray. Useful for showing whether `XR_FB_display_refresh_rate`, `XR_EXT_performance_settings`, `XR_META_performance_metrics`, and `XR_FB_foveation` are available.

### OXR-004 · Optional OpenXR API layer (separate project)
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** Deeper instrumentation (frame timing, refresh requests) would need an API layer injected into games. Evaluate anti-cheat compatibility, application compatibility, signing, maintenance burden, and security before any code. Keep it a separate optional component.

### OXR-005 · Automatic OpenXR switch only for the runtime rendering a live session
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-021)
- **Root cause (Phase 4):** `AllowsOpenXrSwitch` was never false, so the global baseline's "apply preferred OpenXR runtime" (tray start, automatic ADB apply — a charging cable during Steam Link) could move OpenXR to Meta in the middle of a Steam Link session.
- **Correction:** `OpenXrRuntimeService.AutomaticSwitchAllowed`: no live session → allowed; live → only the rendering runtime; VD-only and unknown → left alone. Explicit user actions unchanged.
- **Tests:** `OpenXrInterferenceTests` (10). **Commit:** `778f49b`.

### OVL-001 · Overlay companion physical acceptance
- **Priority / Status:** P1 (before promoting the feature) · HARDWARE VALIDATION REQUIRED
- **Description:** CreateDashboardOverlay, mouse input, laser click, SteamVR quit handling, restart after SteamVR restarts, and installer upgrade with the companion running.
- **Acceptance:** HARDWARE-ACCEPTANCE overlay checklist passed on two PCs.

### OVL-002 · Recovery after SteamVR restart
- **Priority / Status:** P3 · PLANNED
- **Description:** The companion exits on SteamVR quit and does not restart itself. Since Phase 2 it also refuses to start while SteamVR is not running (it never launches SteamVR). Offer a tray-side restart when SteamVR comes back, if the user enabled the overlay.

### OVL-003 · Overlay content roadmap
- **Priority / Status:** P4 · PLANNED
- **Description:** Live FPS and frame timing (TEL-008), headset and controller battery, streaming bitrate when a provider exposes it, profile and audio quick controls, screenshot and benchmark controls, wrist-mounted mode. Every value keeps its provenance label.
