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

### DOC-010 · Meta Horizon Link Update Recovery Center
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · isolated packaged companion exercised at standard integrity · installed desktop and elevated acceptance pending
- **Scope:** On-demand, unelevated companion with authenticated tray launch, separate status for sampled healthy, resolved, active and unsupported installations, bounded log and DLL checks, official support and project links, recovery history, verified restore availability and report export.
- **Acceptance:** Exercise the packaged module from medium and elevated trays, single-window focus, direct-launch denial, host and child termination, export, and title-specific field-log detection. Exercise recovery journals and restoration only with synthetic files until a procedure is approved.
- **Evidence:** Phase 2 exercised the packaged companion and launcher assembly with an isolated host fixture. Phase 3 exercised the authenticated Debug consent, update, and restoration controls with isolated app data. Installer upgrade and uninstall, main tray startup, and elevated-to-standard launch remain staged for an isolated Windows desktop. [Phase 3 evidence](../investigations/2026-12-05-rec001-phase-3.md)
- **Phase 4:** The dashboard distinguishes active and historical update outcomes from synthetic operations. The isolated Debug UI exercised fresh consent, failed update, verified restoration and success. The fixture tests cover missing and damaged backups, changed targets, interrupted runs and low staging capacity. [Recovery workflow and compatibility](../UPDATE-RECOVERY-CENTER.md)
- **Installed acceptance:** The candidate package checksum was verified. The current desktop has the owner's earlier installed tray and no disposable Windows desktop or elevated test token. Installed launch, upgrade, uninstall and mixed integrity still need qualified evidence. [Owner acceptance checklist](../research/RECOVERY-INSTALLED-ACCEPTANCE.md)
- **2026-12-05:** The owner deferred execution of installed-system acceptance. The documented release gates and the separate live REC-001 authorization and qualification remain open.
- **Relationship:** This focused companion can provide evidence for DOC-002 and DOC-008. Those broader PCVR Doctor items retain their original scope and priorities.

### REC-001 · Meta Daybreak hot-swap failure
- **Priority / Status:** P2 · full supplied field signature covered · December 4 signed original authenticated · live repair BLOCKED by procedure approval and live acceptance
- **Scope:** Correlate the Windows, Meta PTC version, and Daybreak failure evidence reported on November 29 and December 4, 2026. Preserve the owner’s two reported recoveries as research observations.
- **Evidence:** The supplied December 4 excerpt includes the full signature and rollback. The separately retained original validates as signed by Meta and matches the logged pre-change hash. The modified research DLL and working post-update DLL have distinct fingerprints. [Retained original and compatibility](../investigations/2026-12-05-rec001-retained-original.md)
- **Remaining:** Reproduce and bind the known original to the affected installation. Verify independent provenance before approving additional environments. Approve a trusted procedure and validate licensing, package signing, transactions, service and active-PCVR interlocks, and restoration on disposable Windows before enabling live recovery. The diagnostic release has its own acceptance gates. [Installed acceptance](../research/RECOVERY-INSTALLED-ACCEPTANCE.md)
