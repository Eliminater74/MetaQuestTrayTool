# 18 — Security, reliability, and resource use

Earlier reviews: [../research/SECURITY-REVIEW.md](../research/SECURITY-REVIEW.md), [../SECURITY.md](../SECURITY.md). This file tracks what remains after the 2026-11-25 audit.

## Reviewed in this audit

| Area | Result |
| --- | --- |
| External processes | `ArgumentList` everywhere for adb and tools; async waits with kill-on-timeout. |
| ADB shell construction | Fixed-name commands; property names and values validated for transactions; restore values now validated (SEC-001). Custom ADB lines are user-authored shell by design. |
| Unrelated Android devices | Commands only to the classified, trusted headset serial; no automatic disconnects of other devices; no `adb kill-server`. |
| Process termination | Only user-listed overlay names (with a never-kill list), owned child processes, and SteamVR runtime processes during a SteamVR restart. |
| Overlay IPC | Current-user pipe ACL, 128-bit token via stdin, fixed-time compare, 1024-byte line limit, no elevation of the companion. Since SEC-012 (2026-11-30, `experimental`): NETWORK denied, Medium label, one persistent instance, client tokens checked, and the companion verifies the tray before sending the token. |
| Privileged bridge (SEC-010, 2026-11-30) | Explicit SDDL, remote clients rejected, pre-created instances, token-based client identity, endpoint verification by clients, strict allowlist and parser, protocol 2 operations; self-reviews (phase 1 and 2) in [../PRIVILEGED-BRIDGE.md](../PRIVILEGED-BRIDGE.md#security-review). |
| OpenXR runtime registration (SEC-011, 2026-11-30) | One trust policy for every HKLM `ActiveRuntime` write: sources by real key ACL, manifest and library path rules, no redirection, file and folder ACLs. |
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
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HW pending (HW-034, HW-035) · on `experimental` (not released)
- **Category:** Security boundary, PureFusion VR foundation
- **Description:** A versioned, allowlisted named-pipe bridge between unelevated Meta Quest Tray Tool programs and the
  elevated tray, hosted by the tray itself (no new elevated process, service, task or UAC prompt), plus the unelevated
  **Bridge Control** window (`MetaQuestTrayTool.exe --bridge-client`, Service & Startup → *Unelevated control*).
  Protocol 2 (2026-11-30; the backend still serves protocol 1 clients at their version): read operations (backend
  status, capabilities, OVRService status, OpenXR and stored Link values, approved settings including OVRService
  startup type, PreventDashLaunch and a read-only CoreChannel, earlier outcomes) and the changes OpenXR active runtime,
  OVRService start, confirmed stop, confirmed restart, confirmed startup type (Automatic / Manual) and confirmed
  PreventDashLaunch (On / Off). Design, privilege classification, protocol, threat model, client API, migration
  inventory and review: [../PRIVILEGED-BRIDGE.md](../PRIVILEGED-BRIDGE.md).
- **Motivation:** SteamVR's desktop interaction cannot drive elevated windows (UIPI), so future VR menus must run
  unelevated and still reach the operations that need Administrator.
- **Implementation:** `src/MetaQuestTrayTool.Bridge` (protocol, strict serializer, framing, endpoint security, server
  core, client, `BridgeSnapshot` / `BridgeStatusMonitor`, self-test; no WPF / OpenVR / Meta dependency) and
  `src/MetaQuestTrayTool/Services/Bridge` (host, operations, tray adapter, client mode). Explicit SDDL (NETWORK
  denied, no instance creation for clients, Medium no-write-up/no-read-up label), `PIPE_REJECT_REMOTE_CLIENTS`,
  first-instance flag and all instances pre-created; client identity from the identification-level token (same user,
  same session, Medium or higher, not AppContainer, no restricting SIDs, not network or anonymous) with an advisory
  app-folder image filter; clients verify owner, session and image before sending and send changes only to an
  Administrators-owned endpoint; generic policy gate (protocol version, replay, changes allowed, Observe Only,
  elevation, confirmation, one change at a time), per-operation guards re-read immediately before acting, read-back
  for success, request journal against replay, a 60 s cooldown shared by stop and restart, bounded sizes and timeouts.
- **Security / safety:** Changes are **off by default** and never imported from a backup. Same-user Medium programs
  are authorized by design (Windows has no boundary between them) and `Confirmed` is the client's statement; the
  allowlist is limited accordingly (no CoreChannel writes, no generic execution, no names or paths). Self-reviews:
  phase 1 B-1 (High, fixed; generalized by SEC-011), B-2…B-5 (fixed), B-6 (fixed by SEC-012), B-7 (documented);
  phase 2 C-1 (High, SEC-011), C-2 and C-3 (Medium, SEC-012), C-4…C-6 (documented), C-7 (Low, fixed: early-closing clients not counted), pre-existing P-1 (SEC-013) and
  P-2 (documented).
- **Hardware:** HW-034 (unelevated/elevated check, SteamVR desktop and Meta Dash interaction, real changes with
  read-back, lifecycle) and HW-035 (other user, other session, remote machine, the owner's real mixed-integrity setup).
- **Acceptance:** HW-034 and HW-035 pass; no change is reported as done without its read-back; no UAC prompt from any
  client path.
- **Tests:** 328 in `PrivilegedBridge*Tests`, `OpenXrRuntimeTrustTests` and `OverlayEndpointTests` (protocol 1 and 2,
  authorization, real-pipe transport including OS-enforced ACL / label / impersonation-level checks, backend policy,
  expansion operations, shared cooldown and simultaneous requests, lifecycle, security-review regressions), including
  the **mixed-integrity harness** (`PrivilegedBridgeMixedIntegrityTests`): a separate test-only client process
  (`tests/MetaQuestTrayTool.BridgeProbe`) started with a reduced copy of the test token. Locally (unelevated): filtered
  Medium client authorized across processes, Low integrity refused by Windows, write-restricted token refused by the
  backend, real client image checked, SMB loopback refused. The Medium-client-to-High-backend tests run only on the
  elevated CI runner. Not automatable and **not tested**: another Windows user, another session, a real remote
  machine (HW-035).
- **Not done:** the tray's own desktop UI still runs elevated (migration inventory and the smallest next step in
  PRIVILEGED-BRIDGE.md); no VR menu.
- **Files:** `src/MetaQuestTrayTool.Bridge/**`, `src/MetaQuestTrayTool/Services/Bridge/**`,
  `src/MetaQuestTrayTool/Views/BridgeControlWindow.xaml(.cs)`, `App.xaml.cs`, `ServiceStartupPage.xaml(.cs)`,
  `SettingsService.cs`, `SupportBundleService.cs`, `OpenXrRuntimeService.cs`, `OculusRuntimeService.cs`,
  `GlobalPresetApplier.cs`, `SessionHelperClient.cs`, `tests/MetaQuestTrayTool.BridgeProbe/**`.

### SEC-011 · One trust policy for every OpenXR runtime registration
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HW pending (HW-035) · on `experimental` (not released)
- **Description (pre-existing, found in the SEC-010 review as B-1; phase 2 review C-1, High):** the elevated tray
  wrote OpenXR runtime paths derived from user-writable configuration (HKCU `SteamPath`, and Steam's HKLM
  `InstallPath`, whose key Steam makes writable by all users) to machine-wide HKLM `ActiveRuntime` — from the tray
  menu, hot keys, voice, profiles and their restore, PCVR Ready, recovery and the automatic Steam Link switch. A
  same-user program could plant a runtime there for every user's OpenXR applications.
- **Implementation:** `OpenXrRuntimeTrustPolicy` (`Services/OpenXrRuntimeTrust.cs`) over a testable environment
  (`WindowsOpenXrRuntimeEnvironment`), applied inside `OpenXrRuntimeService.SetResult` immediately before every write,
  so every caller — desktop, automation and the bridge — uses it; a source test fails if anything else writes the
  Khronos key. Sources are trusted by the real ACL of their registry key, not by hive; the current `ActiveRuntime` is
  never a candidate; restores reuse the captured runtime's kind, not its path. Checks: local fixed-drive `.json`
  path (no UNC, device, relative or stream forms), size limit, valid manifest with the `.dll` inside the manifest's
  folder, no junctions or symbolic links on any component and the resolved final path equal to the requested one,
  and owner / write / re-permission rights on the files, their folders and every ancestor limited to SYSTEM,
  Administrators and service SIDs. Verdicts Trusted / Trusted with warning (administrator-registered but
  user-writable, as Steam installs SteamVR) / Refused with the reason and a remedy. The policy never changes ACLs or
  moves files. The support bundle reports each runtime's verdict.
- **Real machine (read-only, owner's PC, 2026-11-30):** Meta 64- and 32-bit Trusted; SteamVR Trusted with warning
  (registered in `AvailableRuntimes`, Steam folder writable by Users). Switching keeps working.
- **Behaviour change:** a SteamVR install that is neither registered in `AvailableRuntimes` nor in a protected folder
  (for example a custom Steam folder found only through Steam's settings) is refused with an explanation instead of
  registered. Legitimate 8.3, junctioned or cloud-placeholder paths are refused too (finding C-5, fails closed).
- **Tests:** `OpenXrRuntimeTrustTests` (fake environment, real temporary folders and a real junction, source scan,
  read-only report of this machine's verdicts).
- **Hardware:** HW-035 step for a custom Steam library / Steam folder, registered and unregistered.
- **Acceptance:** no elevated HKLM write uses a path an unprivileged program could have chosen or changed, without
  the result saying so; Meta and a default SteamVR install keep switching.

### SEC-012 · Overlay companion verifies the tray before sending its token
- **Priority / Status:** P3 · AUTOMATED TESTS PASSED · HW pending (OVL-001 / HW-014) · on `experimental` (not released)
- **Description (pre-existing, SEC-010 review B-6; phase 2 review C-2 and C-3, Medium):** `OverlayIpcServer` recreated
  its single pipe instance after every connection and did not check clients' tokens, and the companion wrote its
  128-bit token on connect without checking who serves `MetaQuestTrayTool.PerformanceOverlay`, so a same-user process
  that took the name could capture it. While auditing it, the server was found to set `ReadTimeout` on an
  asynchronous pipe, which throws, so it dropped every connection: the overlay telemetry pipe never answered.
- **Implementation:** the companion (`OverlayPipeClient`, now referencing `MetaQuestTrayTool.Bridge`) verifies session,
  image (`..\MetaQuestTrayTool.exe`) and owner with the bridge's verifier before writing, at identification level,
  with bounded connect, I/O and reply size and a 1 s → 30 s back-off; problems are reported once per kind without the
  token. The tray creates one instance once (first-instance flag) and reuses it, denies NETWORK, sets a Medium
  no-write-up / no-read-up label, checks each client's token with the bridge's rules (same user and session, Medium or
  higher, not AppContainer or restricted, from the app folder) and still requires the token per line; timeouts use
  cancellation. Setup ships `MetaQuestTrayTool.Bridge.dll` beside the companion.
- **Tests:** `OverlayEndpointTests` (zero bytes to an unverified endpoint, verifier decisions, persistent instance,
  held name, NETWORK deny and label, rejected clients, back-off, no token in diagnostics) and
  `OverlayCompanionTests` (updated rules).
- **Limits:** a same-user process can read the token from either process's memory; the commands it protects are
  harmless. Physical SteamVR overlay acceptance remains OVL-001 / HW-014.

### SEC-013 · Per-user installation puts the elevated tray in a user-writable folder
- **Priority / Status:** P2 · PLANNED (pre-existing; phase 2 review finding P-1, Medium)
- **Description:** Setup's "only for me" choice installs into the user's profile, so the executable the elevated logon
  task and the UAC-approved start run — and the bridge's client and endpoint image checks — are writable by any
  same-user program, which could replace them and gain Administrator at the next start.
- **Implementation:** decide with the owner: refuse elevation (and the elevated logon task) from a user-writable
  install folder with an explanation, or offer per-machine installation only when elevation is enabled; never change
  ACLs automatically.
- **Acceptance:** the tray never runs elevated from a folder a standard user can modify, or the user is told plainly
  and chooses it.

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
