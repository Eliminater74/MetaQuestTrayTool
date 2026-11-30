# 18 — Security, reliability, and resource use

Earlier reviews: [../research/SECURITY-REVIEW.md](../research/SECURITY-REVIEW.md), [../SECURITY.md](../SECURITY.md). This file tracks what remains after the 2026-11-25 audit.

## Reviewed in this audit

| Area | Result |
| --- | --- |
| External processes | `ArgumentList` everywhere for adb and tools; async waits with kill-on-timeout. |
| ADB shell construction | Fixed-name commands; property names and values validated for transactions; restore values now validated (SEC-001). Custom ADB lines are user-authored shell by design. |
| Unrelated Android devices | Commands only to the classified, trusted headset serial; no automatic disconnects of other devices; no `adb kill-server`. |
| Process termination | Only user-listed overlay names (with a never-kill list), owned child processes, and SteamVR runtime processes during a SteamVR restart. |
| Overlay IPC | Current-user pipe ACL, 128-bit token via stdin, fixed-time compare, 1024-byte line limit, no elevation of the companion. |
| Privileged bridge (SEC-010, 2026-11-30) | Explicit SDDL, remote clients rejected, pre-created instances, token-based client identity, endpoint verification by clients, strict allowlist and parser; self-review in [../PRIVILEGED-BRIDGE.md](../PRIVILEGED-BRIDGE.md#security-review-2026-11-30). |
| Updater | GitHub API over HTTPS, asset name derived from the tag, exact release-download path, size and SHA-256 from GitHub's asset digest, private temp directory, file lock until launch. Beta name fix in `ec2336e`. |
| Recovery journals | Atomic replace with `.bak`; corrupt or unsafe files fail closed and are left in place. |
| Settings import | Now untrusted: experimental opt-ins off and a review of command-capable content (SEC-002). |
| Logging | Support ZIP redacts IPs, MAC/BSSID, emails, and user paths. Custom command lines are logged when applied; see SEC-004. |

---

### SEC-001 · Validate restore values before they reach the headset shell
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · **Commit:** `a317f2a`
- **Description:** Unsafe device originals are not snapshotted. Unsafe recovery entries count as corrupt. `ClearProp` accepts only plain `debug.*` names.

### SEC-002 · Untrusted settings import
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · **Commit:** `18a2ec0`, extended by SEC-008
- **Description:** Experimental opt-ins are turned off on import. Command lines, launch arguments, overlay kill names, and a disabled trust check are listed for review. Phase 2 made the listed content inert until approved (SEC-008).

### SEC-003 · Validate names and values in `AdbService.SetProp`
- **Priority / Status:** P3 · AUTOMATED TESTS PASSED
- **Description:** `SetProp` now refuses, before adb runs, any name that is not `debug.` + letters/digits/`.`/`_`, and any value outside `[A-Za-z0-9._:+-]{1,64}` (the transaction pattern). Every existing caller passes fixed `debug.oculus.*` names and numeric or 0/1 values.
- **Tests:** `ImportTrustBoundaryTests.SetPropSendsOnlyDebugNamesAndPlainValues` (space, `;`, `$()`, backtick, quote, newline, empty, `persist.*`, `ro.*`, name with a space).

### SEC-004 · Redact custom command lines in logs and support bundles
- **Priority / Status:** P3 · PLANNED
- **Description:** Custom ADB/CLI lines can contain secrets, such as Wi-Fi passwords sent with "paste text". Log a hash and length instead of the full line, and redact them from the support ZIP's settings copy.

### SEC-005 · Authenticode signing of releases
- **Priority / Status:** P3 · BLOCKED (budget)
- **Description:** Already tracked in root `TODO.md`. Prefer cloud signing with Actions secrets; never commit a key.

### SEC-006 · Keep ADB off the UI thread at startup
- **Priority / Status:** P3 · IMPLEMENTED
- **Description:** `App.OnStartup` now runs `RecoverPendingLease` and `PerformanceOverrideCoordinator.RecoverSnapshotWithoutWatch` on a background task, so a stored lease can no longer block the tray icon behind 20 s adb timeouts. A concurrent apply during recovery is refused by the property operation lock and can be retried.
- **Acceptance:** With a lease file present and no headset, the tray icon appears in under 2 s (manual check; not measured by agents).
- **Commit:** Phase 2 Stage 2 (thermal protection commit).

### SEC-007 · Dependency and supply-chain checks
- **Priority / Status:** P2 · IMPLEMENTED (keep)
- **Description:** CI runs locked restore, `dotnet list package --vulnerable --include-transitive`, CodeQL, and pinned action SHAs. Bundled `platform-tools/adb.exe` comes from Google. Record its version and hash in the release notes for each update.

### SEC-008 · Imported command lines and kill lists are inert until approved
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED
- **Description:** SEC-002 listed imported content but it still ran automatically on the next headset connect, game start, or Link connect (AUD-032). Import now stores it with review flags (`HeadsetSettings.CustomAdbCommandsRequireReview`, `CustomCommandSet.CliRequiresReview` / `AdbRequiresReview` for the global set and every profile, `AppSettings.OverlayCloseRequiresReview`). Every automatic path uses `RunnableCli` / `RunnableAdb` or checks the flag and reports what it held back: Headset apply (manual and on connect), global baseline (start, headset connect), profile activation, and overlay close (including the hotkey).
- **Approval:** Advanced page → **Review imported commands…** lists every held line with its location and asks before allowing them. A real edit of a command box (not an unchanged round-trip through the editor) also releases that box, because edited content is the user's own.
- **Other import hardening:** 5 MB file limit; bare `settings.json` vs exported wrapper detected explicitly (AUD-031); null lists and entries normalized; entries with embedded line breaks split so the review shows exactly what would run; control characters, lines over 2000 characters, and more than 200 lines per list dropped and reported; unknown numeric enum values reset; malformed wireless ADB host or port reset; start-with-Windows, start-as-administrator, and automatic elevation kept from this PC.
- **Compatibility:** Older backups without the flags are quarantined on import; settings saved by this build keep the flags. Restoring your own backup needs one approval.
- **Tests:** `ImportTrustBoundaryTests` (null entries, control characters, caps, enums, local startup choices, wireless target, round-trip, old backup format, malformed/oversized, bare vs wrapped), `SettingsImportReviewTests`.
- **Files:** `Services/SettingsService.cs`, `Models/CustomCommandSet.cs`, `Models/HeadsetSettings.cs`, `Models/AppSettings.cs`, `App.xaml.cs`, `Services/HeadsetSettingsService.cs`, `Services/OverlayCloseService.cs`, `Views/Pages/AdvancedPage.xaml(.cs)`, `Views/Pages/HeadsetPage.xaml.cs`, `Views/Pages/GameSettingsPage.xaml.cs`

### SEC-009 · Name-matched process termination requires identity
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED
- **Description:** Two paths end processes found only by name. Overlay close (`OverlayClosePolicy.MayClose`) now also requires the same Windows session, refuses this process, anything under `%WINDIR%` or this app's folder, and a longer never-close list (SteamVR, Meta, Virtual Desktop, ALVR, adb, shell and session processes). SteamVR restart (`DashToSteamVrService.IsSteamVrRuntimeProcess`) stops only same-session processes and, when `openvrpaths.vrpath` names the runtime, only executables inside that folder. Image paths come from `QueryFullProcessImageName` with limited query rights; an unreadable path in the same session is still allowed so elevated overlay tools can be closed. All other `Kill` calls end processes this app started or verified (`IsBundledProcess`, `IsOwnedHelper`, owned children).
- **Tests:** `OverlayCloseRequiresSessionAndPathOwnership`, `SteamVrRestartStopsOnlyRuntimeProcessesInThisSession`.
- **Manual:** confirm RTSS/Afterburner still close on Link connect and that a SteamVR restart still works from the default and a non-default Steam library folder.

### SEC-010 · Privileged IPC bridge for unelevated clients
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HW pending (HW-034) · on `experimental` (not released)
- **Category:** Security boundary, PureFusion VR foundation
- **Description:** A versioned, allowlisted named-pipe bridge between unelevated Meta Quest Tray Tool programs and the
  elevated tray, hosted by the tray itself (no new elevated process, service, task or UAC prompt), plus the unelevated
  **Bridge Control** window (`MetaQuestTrayTool.exe --bridge-client`, Service & Startup → *Unelevated control*). Read
  operations (backend status, capabilities, OVRService status, OpenXR and stored Link values, approved settings, earlier
  outcomes) and two changes (OpenXR active runtime, confirmed OVRService restart). Design, privilege classification,
  protocol, threat model and review: [../PRIVILEGED-BRIDGE.md](../PRIVILEGED-BRIDGE.md).
- **Motivation:** SteamVR's desktop interaction cannot drive elevated windows (UIPI), so future VR menus must run
  unelevated and still reach the operations that need Administrator.
- **Implementation:** `src/MetaQuestTrayTool.Bridge` (protocol, strict serializer, framing, endpoint security, server
  core, client, self-test; no WPF / OpenVR / Meta dependency) and `src/MetaQuestTrayTool/Services/Bridge` (host,
  operations, tray adapter, client mode). Explicit SDDL (NETWORK denied, no instance creation for clients, Medium
  no-write-up/no-read-up label), `PIPE_REJECT_REMOTE_CLIENTS`, first-instance flag and all instances pre-created;
  client identity from the identification-level token (same user, same session, Medium or higher, not AppContainer,
  no restricting SIDs, not network or anonymous) with an advisory app-folder image filter; clients verify owner,
  session and image before sending and send changes only to an Administrators-owned endpoint; generic policy gate
  (changes allowed, Observe Only, elevation, confirmation, one change at a time), per-operation guards re-read before
  acting, read-back for success, request journal against replay, 60 s restart cooldown, bounded sizes and timeouts.
- **Security / safety:** Changes are **off by default** and never imported from a backup. Same-user Medium programs
  are authorized by design (Windows has no boundary between them); the allowlist is limited accordingly. Self-review
  findings B-1 (High, fixed: HKCU-derived OpenXR runtime path), B-2…B-5 (fixed), B-6 (SEC-012), B-7 (documented).
- **Hardware:** HW-034 (unelevated/elevated check, SteamVR desktop and Meta Dash interaction, other-account refusal,
  real changes with read-back, lifecycle).
- **Acceptance:** HW-034 passes; no change is reported as done without its read-back; no UAC prompt from any client path.
- **Tests:** 194 in `PrivilegedBridge*Tests` (protocol, authorization, real-pipe transport including OS-enforced
  ACL / label / impersonation-level checks, backend policy, lifecycle, security-review regressions).
- **Not done:** the tray's own desktop UI still runs elevated (migration steps in PRIVILEGED-BRIDGE.md); no VR menu;
  the overlay companion does not use the bridge yet.
- **Files:** `src/MetaQuestTrayTool.Bridge/**`, `src/MetaQuestTrayTool/Services/Bridge/**`,
  `src/MetaQuestTrayTool/Views/BridgeControlWindow.xaml(.cs)`, `App.xaml.cs`, `ServiceStartupPage.xaml(.cs)`,
  `SettingsService.cs`, `SupportBundleService.cs`, `OpenXrRuntimeService.cs`, `GlobalPresetApplier.cs`,
  `SessionHelperClient.cs`.

### SEC-011 · Desktop and automatic OpenXR switches take SteamVR's runtime path from HKCU
- **Priority / Status:** P2 · PLANNED (pre-existing; found in the SEC-010 review, finding B-1)
- **Description:** When HKLM `AvailableRuntimes` does not list SteamVR, `OpenXrRuntimeService` falls back to
  `HKCU\Software\Valve\Steam\SteamPath` (writable by any program of the user) and the elevated tray writes the
  resulting JSON path to machine-wide HKLM `ActiveRuntime` — from the tray menu, hot keys, voice, profiles, PCVR Ready
  and the automatic Steam Link switch. A same-user program could plant a runtime there for every user's OpenXR apps.
  The bridge already uses administrator-controlled sources only (`includeUserConfiguredPaths: false`).
- **Implementation:** decide with the owner whether the desktop paths should also refuse user-configured paths, or
  accept them only when the JSON sits in a folder that only administrators can write, without breaking SteamVR in a
  non-default Steam folder that is not registered in `AvailableRuntimes`.
- **Acceptance:** no elevated HKLM write uses a path derived from HKCU without an explicit, informed user choice.

### SEC-012 · Overlay companion sends its pipe token without checking the server
- **Priority / Status:** P3 · PLANNED (pre-existing; SEC-010 review finding B-6)
- **Description:** `OverlayIpcServer` recreates its single pipe instance after every connection, and the companion
  writes its 128-bit token on connect without checking who serves `MetaQuestTrayTool.PerformanceOverlay`. A same-user
  process that takes the name between instances can capture the token (the commands behind it are harmless).
- **Implementation:** verify the server (owner, session, image) as `BridgeEndpointVerifier` does, or move the
  companion's telemetry onto the privileged bridge when the VR menu work starts.

## Resource use (tray runs all day)

### RES-001 · Measure idle CPU and memory
- **Priority / Status:** P2 · PLANNED
- **Description:** Measure idle CPU % and working set over 30 minutes with the main window closed, with and without a PCVR session, and record the numbers in this file. Watchers are `DispatcherTimer`s with idle cadences (`IdleCadence`); verify none spins faster than its documented interval.
- **Acceptance:** Idle CPU < 0.5 % average on a mid-range PC; no working-set growth over 8 hours.

### RES-002 · Process spawn budget
- **Priority / Status:** P3 · PLANNED
- **Description:** Count external process launches per minute (adb, nvidia-smi, powercfg, ODT CLI) when idle and when in a session. Target: zero adb launches while idle (already the v1.1.37 goal; see GPU-009 for the remaining exception).

### RES-003 · Long-session stability
- **Priority / Status:** P3 · PLANNED
- **Description:** 8-hour soak with Link sessions starting and stopping every 20 minutes. Check handle count, GDI objects, timers, and log file size.
