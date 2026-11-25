# 12 — PCVR Doctor and troubleshooting center

Existing foundations: PCVR Ready checklist (`PcvrReadyService`), Meta runtime compatibility check (`MetaRuntimeCompatibilityService`), session recover (`SessionRecoverService`), session flight recorder, sanitized support ZIP (`SupportBundleService`), OpenXR runtime service, Info page diagnostics.

Principles: one-click scan, categorized findings with severity and plain explanation, individual repair actions that are reversible and confirmed, no destructive automatic repairs, privacy-preserving exports.

---

### DOC-001 · Findings model and scan runner
- **Priority / Status:** P2 · PLANNED
- **Description:** `DiagnosticFinding` (id, category, severity, evidence, explanation, optional repair action with preview and undo). A runner executes read-only checks in parallel with timeouts. The existing PCVR Ready and compatibility checks become the first providers.
- **Acceptance:** A full scan finishes within 10 s with no ADB unless a session is active or the user ticks "include headset".

### DOC-002 · Runtime and service checks
- **Priority / Status:** P2 · PLANNED
- **Description:** OVRService state and start mode, Meta Horizon Link app presence, SteamVR install, OpenXR active runtime vs installed runtimes, implicit/explicit OpenXR API layers (OXR-002), and stale VR processes (vrserver without compositor, OVRServer without client).

### DOC-003 · Connection checks
- **Priority / Status:** P3 · PLANNED
- **Description:** ADB availability and authorization, USB speed (USB-001), wireless snapshot (NET-001), firewall rules for ALVR/VD ports (read-only via the Windows Firewall COM API).

### DOC-004 · Configuration integrity
- **Priority / Status:** P2 · PLANNED
- **Description:** settings.json backup state, corrupt property recovery file, pending thermal latch, stale snapshots for another serial, unsupported saved values (e.g. refresh rate not valid for the trusted model). Each with a guided fix.

### DOC-005 · Conflicting utilities
- **Priority / Status:** P3 · PLANNED
- **Description:** Detect running tools that also write Link/ODT settings or headset properties (e.g. Oculus Tray Tool, ODT GUI, SideQuest, Quest Games Optimizer). Report only.

### DOC-006 · Performance regressions
- **Priority / Status:** P4 · PLANNED
- **Description:** Compare the latest benchmark for a profile with its history; flag regressions above noise and list what changed (driver, firmware, settings).
- **Dependencies:** BEN-004.

### DOC-007 · Repair actions
- **Priority / Status:** P3 · PLANNED
- **Description:** Restart OVRService, restore saved OpenXR runtime, restore headset snapshot, clear stale latch after confirmation, reset documented headset defaults (GPU-008). Each action previews its effect and logs an undo record.

### DOC-008 · Exportable support report
- **Priority / Status:** P2 · PLANNED
- **Description:** Extend the existing support ZIP with the findings list. Keep the current redaction (IPv4/IPv6, MAC/BSSID, emails, user paths, serials) and add a preview step listing included files.
- **Security:** Never include tokens, the overlay pipe token, Wi-Fi passwords, or full settings without redaction of custom command lines (they can contain secrets).

### DOC-009 · Diagnostic history
- **Priority / Status:** P4 · PLANNED
- **Description:** Keep the last 20 scan results locally for comparison; bounded size.
