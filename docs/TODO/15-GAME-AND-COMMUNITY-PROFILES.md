# 15 — Game profiles and community profiles

Current: personal game profiles (process names, ODT overrides, Link overrides, custom CLI/ADB commands, OpenXR runtime, launch arguments, experimental MSFS launch helper, PCVR provider preferences), presets (`ProfilePresetCatalog`), auto-apply on process start and restore on exit, settings backup/import. Import now disables experimental opt-ins and lists command-capable content (`18a2ec0`).

Profiles describe user preferences and verified capabilities. Do not hardcode speculative "best settings" for games.

---

### PRF-007 · Steam and Meta personal profiles apply automatically again
- **Priority / Status:** P0 · AUTOMATED TESTS PASSED (in-app check with a real game by the owner pending)
- **Category:** Regression (found 2026-12-06 while restoring desktop Steam launch, local `experimental`)
- **Description:** `d8446d5` (PCVR Game Library, unreleased) made the process watcher apply only custom-platform
  profiles (`PcvrGameLibrary.ShouldUseLegacyProfile`), excluded custom profiles whose process the library tracks, and
  skipped automatic profiles whenever the library observed any game or had a pending restoration. It also renamed
  **Auto-apply profiles** to "Auto-apply custom process profiles". Steam and Meta personal profiles therefore never
  applied when their game started, contrary to v1.2.2 and v1.3.0-experimental.1 and without a CHANGELOG entry. Personal
  profiles of every storefront now apply when their process starts and restore the global defaults on exit, however the
  game was started, and the published names of the controls are back.
- **Compatibility / safety:** Personal profiles write the Debug Tool, Link, OpenXR, headset (`PcvrProfiles`) and process
  priority settings and never the Windows power plan; `PcvrGameProfileTransaction` writes and restores only the Windows
  power plan. Neither can overwrite or restore the other's settings, and both run in the same serialized watcher poll.
  A managed library launch is still refused while a personal profile is active (one profiled game at a time), and Observe
  Only, the ignore list and the auto-apply switch still gate personal profiles.
- **Tests:** `PersonalProfileOwnershipTests` (Steam, Meta and custom profiles match; ignore list, blank and stopped
  processes; no session or storefront gate in the watcher poll; the two profile kinds write disjoint settings; published
  control names), `PcvrGameSessionTests.AnActivePersonalProfileRefusesAManagedLaunchBeforeAnyChange`. A red check with
  the custom-only and session gates put back fails four of the new tests.
- **Files:** `Services/ProcessWatcherService.cs`, `Services/PcvrGameLibrary.cs`, `Views/Pages/GameSettingsPage.xaml`,
  `Tray/TrayIconHost.cs`

### PRF-001 · Profile export/import format with schema version
- **Priority / Status:** P2 · PLANNED
- **Description:** Single-profile export (`.mqtprofile.json`) with `schemaVersion`, app version, headset model, provider, and optional benchmark metadata. Import validates the schema, rejects unknown fields that would be applied, and shows a diff before saving.
- **Security:** Treat as untrusted. Custom CLI/ADB command lines and launch arguments are **not imported** by default. The user must reveal and accept each one. Experimental opt-ins are never imported (same rule as SEC-002).
- **Acceptance:** A profile carrying `adb shell` commands imports with commands stripped and a notice.

### PRF-002 · Benchmark metadata on profiles
- **Priority / Status:** P3 · PLANNED
- **Description:** Attach the BEN-001 result that justified the profile, so a shared profile says on which hardware it was measured.

### PRF-003 · Settings backup review UI
- **Priority / Status:** P3 · IN PROGRESS (first stage implemented with SEC-008)
- **Description:** Imported command lines and process names are now held back and listed by **Review imported commands…** with an all-or-nothing approval; editing a box approves that box. Remaining: a pre-import review with per-item accept, and launch arguments in the same list.

### PRF-004 · Game identification
- **Priority / Status:** P3 · PLANNED
- **Description:** Multiple executable names per profile, launcher vs game process, Steam app id from the library service, and start/stop timing tolerances. Handle two concurrent games deterministically (first-started wins, logged).
- **Titles to verify with users:** Half-Life: Alyx, Microsoft Flight Simulator 2020/2024, DCS World, Assetto Corsa / ACC, iRacing, Beat Saber, VRChat, Skyrim VR, Fallout 4 VR, No Man's Sky, UEVR-injected games. Record executable names and OpenXR vs OpenVR usage only from user reports.

### PRF-005 · Community profile repository (optional)
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** Optional GitHub-hosted index of reviewed profiles. Read-only fetch with a pinned repository and signed or hashed index; no account; never auto-apply. Contributions go through pull requests.
- **Dependencies:** PRF-001, PRF-002.

### PRF-006 · Profile rollback
- **Priority / Status:** P3 · PLANNED
- **Description:** Keep the previous version of each profile on edit or import; one-click revert.
