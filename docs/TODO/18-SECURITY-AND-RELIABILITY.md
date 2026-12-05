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

### SEC-015 · Start system programs by their full path
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · real-PC acceptance still open
- **Description (found in the `experimental` SEC-013 audit, 2026-11-30):** the tray, which normally runs elevated,
  started `sc.exe` (OVRService boot setting) and `powercfg.exe` (power plans) by bare name, and `nvidia-smi` (Performance
  page) by bare name; elevated Setup started `taskkill.exe` and `schtasks.exe` by bare name. CreateProcess looks for a bare
  name in the current directory before System32, and nvidia-smi could fall through to PATH, which can hold user folders,
  so a planted program could run as Administrator.
- **Fix:** `Path.Combine(Environment.SystemDirectory, …)` for `sc.exe` and `powercfg.exe`; `PcTelemetry.ResolveNvidiaSmi`
  uses only System32 or `Program Files\NVIDIA Corporation\NVSMI` (else the GPU probe is unavailable) and an explicit
  path must be fully qualified; Setup's `Exec` calls use `{sys}\…`. Nothing else changes.
- **Tests:** `ProgramPathTests` (no bare program name in `src`, the two System32 paths, nvidia-smi resolution and
  rejection), `InstallerScriptTests` (every `Exec` by `{sys}` path; Setup sets no `Permissions:`; all-users default).
- **Acceptance:** OVRService boot setting, power-plan switching, the Performance page GPU sample and an upgrade or
  uninstall with Setup still work on a real PC. That PC check has not been run.
- **Where it is (2026-12-04):** GitHub `main` has the source (`e9a47c1`, PR #38). The published v1.2.2 installer does
  not (`1f24c53`). GitHub `beta` is `191126b` and does not have this carry; the local `beta` commits do. No Beta
  release has been published. The published Experimental installer v1.3.0-experimental.1 (`4414219`) also predates
  these path checks.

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
