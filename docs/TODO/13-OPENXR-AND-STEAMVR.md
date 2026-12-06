# 13 — OpenXR, SteamVR, and the overlay companion

## Current state (audited 2026-11-25)

- **OpenXR:** active runtime read and switched through the 64-bit and 32-bit registry views (`OpenXrRuntimeService`); per-profile runtime (`GameProfile.OpenXrRuntime`). API layers are not enumerated. Since SEC-011 (2026-11-30, `experimental`) every switch goes through one trust policy (`OpenXrRuntimeTrustPolicy`): runtime sources trusted by their registry key's real ACL, manifest and library path rules, no junctions or redirection, and file and folder ACLs; refused runtimes are never written and the reason is shown ([../PRIVILEGED-BRIDGE.md](../PRIVILEGED-BRIDGE.md#openxr-runtime-trust-policy-sec-011)). Since SEC-011 (2026-11-30, `experimental`) every switch goes through one trust policy (`OpenXrRuntimeTrustPolicy`): runtime sources trusted by their registry key's real ACL, manifest and library path rules, no junctions or redirection, and file and folder ACLs; refused runtimes are never written and the reason is shown ([../PRIVILEGED-BRIDGE.md](../PRIVILEGED-BRIDGE.md#openxr-runtime-trust-policy-sec-011)).
- **SteamVR:** detection, start, compositor-health check, Dash → SteamVR, read-only `steamvr.vrsettings` hints. No settings writes.
- **Overlay companion (Phase 1, 2026-12-05):** Performance → **Start PureFusion VR** enables one unelevated `MetaQuestTrayTool.Overlay.exe`. In SteamVR, select the PureFusion VR dashboard tab. The companion waits for an existing SteamVR runtime, then uses Valve's unmodified OpenVR v2.5.1 C# binding (`IVROverlay_027`). The tray and companion use the existing SEC-012 verified pipe and a token passed on stdin. **Physical acceptance is pending.**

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
- **Description:** Check the dashboard tile, Home/Performance/Quick Settings/System, both controllers with a single-laser fallback, focus and disconnect during a press/drag, the native close/reopen path, SteamVR quit/restart, and installed upgrade with the companion running.
- **Acceptance:** HARDWARE-ACCEPTANCE overlay checklist passed on two PCs.

### OVL-002 · Recovery after SteamVR restart
- **Priority / Status:** P3 · AUTOMATED TESTS PASSED · HW pending (OVL-001 / HW-014)
- **Description:** While explicitly enabled, the same companion destroys the old overlay and shuts down OpenVR on runtime quit or process exit. It checks for an already running runtime at two-second intervals and registers fresh overlay handles when SteamVR returns. A companion process crash releases dashboard sampling and offers a fresh start from Performance.

### OVL-003 · Overlay content roadmap
- **Priority / Status:** P4 · PLANNED
- **Description:** Live FPS and frame timing (TEL-008), headset and controller battery, streaming bitrate when a provider exposes it, profile and audio quick controls, screenshot and benchmark controls, wrist-mounted mode. Every value keeps its provenance label.
- **Phase 1:** Frame interval and compositor counters plus cancellation of an existing desktop PC benchmark are wired. The broader content and controls remain open under OVL-003 and the [PureFusion VR roadmap](PUREFUSION-VR/MASTER-ROADMAP.md).
- **VR Desktop Phase 1:** The same companion submits one GPU-composited, explicitly authorized window in the
  active Desktop tab. Float uses a view-only OpenVR handle owned by the active dashboard. Docked hover, scale,
  Stop Viewing and cleanup use the existing dashboard renderer and controller lifecycle. Physical
  presentation, focus, teardown and resource checks stay under OVL-001 and PFVR-024. [VR Desktop](../VR-DESKTOP.md)
- **Desktop Phases 2 and 3:** The companion owns independent OpenVR handles for up to four workspace panels.
  It supports headset-relative and standing placement and routes controller events to the one authorized panel.
  The management page shares its workspace and selections with the tray. [Workspaces](../VR-WORKSPACES.md)
- **Desktop Phase 4:** Existing floating overlays present application or monitor textures from the same
  compositor path. The dashboard offers separate monitor selection and confirmation, monitor hover and
  immediate panel stop. Installed presentation and mixed-display acceptance remain pending. [Workspaces](../VR-WORKSPACES.md)
