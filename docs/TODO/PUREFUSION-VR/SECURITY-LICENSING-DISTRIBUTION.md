# PureFusion VR — security, entitlements, licensing and distribution

Planning only (2026-11-28). Back to [README](README.md) · [MASTER-ROADMAP](MASTER-ROADMAP.md). Nothing here registers
an account, pays a fee or submits an application.

### PFVR-020 · Security and entitlement policy
- **Priority / Status:** P2 · PLANNED.
- **Requirements:**
  - Ownership is decided by the store at launch. Discovery never implies ownership; no entitlement bypass, no
    patching of game or runtime files, no injection into games by PureFusion itself.
  - No platform passwords or tokens stored or read; no extraction of authentication material from Meta or Steam.
  - Companion processes (dashboard, overlay, future Link server) get the least authority: they request actions from
    the tray over authenticated pipes; only the tray mutates settings, and only through owned, restorable paths
    (Phase 2 transaction / ownership model, Phase 3 mutation gate).
  - Imported content (profiles, commands, community data) stays behind the SEC-008 review gate.
  - Privacy: no telemetry leaves the PC unless the user exports it; exports use per-run identifier tokens.
  - Automatic interventions are bounded (circuit breakers) and can be suspended (observe-only).
- **Phase 2 implementation:** The library uses the authenticated dashboard pipe with bounded requests and freshly
  issued game/profile identities. Steam launch uses the verified normal-user Valve client. Meta launching remains
  unavailable through the library. The game profile transaction accepts only an installed Windows scheme and
  compares before restoring the recorded plan. [Security controls](../../SECURITY.md#performance-overlay)
- **Desktop Phase 1 implementation:** Single-window grants belong to a visible dashboard visit. The unelevated
  companion verifies the target and respects OS capture protections. Capture has no privileged or input
  command route. [Desktop privacy boundary](../../VR-DESKTOP.md#privacy-and-follow-on-scope)
- **Desktop Phases 2 and 3:** One selected, explicitly authorized foreground panel can request scoped Windows
  UI Automation actions. Credentials, elevated and protected targets, unidentified controls and raw input are
  outside the action boundary. Workspace files contain no window identities or authorization. [Workspaces](../../VR-WORKSPACES.md#interaction-and-privacy)
- **Desktop Phase 4:** Full-monitor viewing uses separate visit-bound consent and fails closed on display
  invalidation. The application keeps monitor input unavailable. [Monitor consent](../../VR-WORKSPACES.md#monitor-identity-and-consent)
- **Dependencies:** SEC-xxx items in [18-SECURITY-AND-RELIABILITY.md](../18-SECURITY-AND-RELIABILITY.md).
- **Acceptance:** threat model per milestone; security review before each public module.

### PFVR-021 · Licensing and dependency policy
- **Priority / Status:** P2 · PLANNED.
- **Project licence:** decide and document before Milestone 3 (developer decision; today's repository licence
  applies to the tray).
- **Rules:** permissive dependencies (MIT, BSD, Apache-2.0, BSL-1.0, Unlicense) may be used with notices; GPL code
  (Desktop+, OpenComposite) is a reference or a separately installed program, never copied into non-GPL modules;
  proprietary SDKs (Meta SDKs, NVIDIA Video Codec SDK, SteamVR runtime) are used only under their terms and never
  redistributed without permission; no proprietary source copied.
- **Known licences (verified 2026-11-28, see RESEARCH-SOURCES):** OpenVR SDK BSD-3-Clause; OpenXR SDK Apache-2.0;
  ALVR MIT; Quest3-Pyrowave MIT; Revive MIT; OculusKiller Unlicense (archived); Desktop+ GPL-3.0;
  OpenComposite GPL-3.0+; Monado BSL-1.0 core; PresentMon MIT; AMD AMF MIT-style with codec notice; Intel libvpl MIT.
- **Desktop Phase 1 dependencies:** The companion packages MIT-licensed Vortice and SharpGen bindings with
  the overlay notices. Windows supplies WGC, DXGI and the Direct3D runtime. Vortice stays out of the tray and bridge.
- **Acceptance:** a third-party notices file per installer; licence check in CI before a module ships.

### PFVR-022 · Distribution channel research
- **Priority / Status:** P4 · RESEARCH.
- **Steam (Official, partner.steamgames.com/steamdirect, read 2026-11-28):** US$100 Steam Direct fee per product,
  non-refundable, recoupable after US$1,000 adjusted gross revenue; bank, tax and identity verification (15–30 days);
  review of store page and build (1–5 days); for early titles a 21-day wait after paying and a public "coming soon"
  page for at least two weeks. Open questions for a VR utility: overlay / dashboard software categories, a free
  product's eligibility for the recoup rule (irrelevant for free software), whether one listing with optional
  DLC-style modules (Lite / Full presets) fits better than two products, redistributable and external installer
  rules, how experimental hardware settings are presented. One listing with optional modules is the working
  preference (one community, one update path) — to confirm against Steamworks documentation before any decision.
- **Meta (Official, Meta developer docs, read 2026-11-28):** the PC store is now the "Link PC-VR Store (formerly Rift
  Store)"; new apps can be created for it and every app is reviewed before hosting; PC VRCs (VRC.PC.*) apply. Quest
  apps go through the Meta Horizon Store (App Lab merged in 2024). Windows software (the tray, a dashboard) and a
  native headset APK (a future PureFusion Link client) are different submissions with different rules. An
  alternative dashboard or an ADB-based hardware utility may not be accepted — no assumption of approval.
- **GitHub and alternatives:** GitHub Releases remain the primary channel (installers, source, optional modules,
  portable packages where they make sense); SideQuest for a headset client if appropriate; a Steam account is never
  required for a GitHub install.
- **Acceptance:** a written channel comparison before any account is created (developer decision).

### PFVR-023 · Product positioning (provisional)
- **Priority / Status:** P4 · PROPOSED.
- **Themes:** free and open source; lightweight PCVR management; unified Meta and Steam library; dual-controller
  navigation; modular; transparent, measured optimization; user choice of runtime; serious diagnostics; no
  background overhead. Working phrase **"Your VR. Your Rules."** is provisional branding.
- **Rules:** nothing is published or promised; claims only for features that exist and are measured; no adoption
  promises.
