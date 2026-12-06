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
| Installation location and elevation (SEC-013, 2026-11-30) | The tray runs elevated only from a folder only administrators can change (same ACL rules as SEC-011); programs started by fixed name use full System32 paths; the current directory is out of the DLL search order. Design and audit: [../INSTALLATION-SECURITY.md](../INSTALLATION-SECURITY.md). |
| Resource use (2026-11-30) | Watchers use shared idle cadences; optional modules hold nothing until used (RES-004); one shared PC collector (RES-005); baseline of the installed tray measured. [../RESOURCE-EFFICIENCY.md](../RESOURCE-EFFICIENCY.md). |
| PCVR Game Library (2026-12-05, local Experimental) | Typed authenticated SEC-012 library requests; Valve-signed unelevated Steam dispatch; Windows plan transaction restricted to the unelevated tray. Cached inventory, existing process watcher and existing companion; active-game measurements remain open under PFVR-024 and HW-037. [Security](../SECURITY.md#performance-overlay) · [Resources](../RESOURCE-EFFICIENCY.md#pcvr-game-library) |
| VR Desktop Phase 1 (2026-12-05, local Experimental) | SEC-012 carries bounded Desktop heartbeats and a tray-issued, visible-visit grant. Unelevated WGC uses a revalidated same-session target. Titles, paths and pixels stay off the pipe. This adds a System32 DWM query for target visibility. Physical acceptance, SEC-013 and SEC-015 gates remain open. [Security](../SECURITY.md#performance-overlay) · [Resources](../RESOURCE-EFFICIENCY.md#vr-desktop-phase-1) |
| VR Desktop Phases 2 and 3 (2026-12-06, local Experimental) | Typed workspace commands, bounded local labels, validated candidate and panel identities, exact foreground-only UI Automation targets and disposable input consent. Saved layouts retain presentation preferences only. [Workspace authorization](../VR-WORKSPACES.md#interaction-and-privacy) |
| VR Desktop Phase 4 (2026-12-06, local Experimental) | Same-surface one-shot monitor consent, exact display/topology checks in both local processes, view-only monitor interaction and capped metadata. Saved monitor preferences contain no handles or grants. Physical privacy and teardown checks remain pending. [Monitor consent](../VR-WORKSPACES.md#monitor-identity-and-consent) |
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

### SEC-013 · Never run elevated from a user-writable installation
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HW pending (HW-036) · on `experimental` (not released)
- **Description (pre-existing; phase 2 review finding P-1, Medium):** the elevated tray and its elevated logon task ran
  `MetaQuestTrayTool.exe` and loaded its runtime, assemblies and native libraries (some lazily) from wherever it was
  installed. From Setup's "Install for me only" folder, a copied portable build or a development build, any program
  running as the user could replace them and gain Administrator at the next start or inside the running tray. The audit
  also found programs started by bare name from elevated code — `sc.exe`, `powercfg.exe` (tray), `taskkill.exe`,
  `schtasks.exe` (Setup) and `nvidia-smi` (tray, could fall through to PATH) — which CreateProcess also looks for in the
  current directory, and the current directory in the DLL search order.
- **Decision (made in this task, within the owner's brief):** keep the per-user installation as a legitimate
  **unelevated** install instead of removing it; refuse elevation and the elevated logon task from any unprotected
  folder; step an elevated start down to an unelevated copy; explain it in Setup and in the tray. No ACL is changed, no
  service is added, the whole application is not moved.
- **Implementation:** `InstallLocationTrustPolicy` (`Services/InstallationTrust.cs`) over the SEC-011 rules now shared
  as `FileSystemProtection`: real owners and DACLs of every file and folder in the installation and every folder above
  it, no junction or symbolic link on or inside the path, resolved path equal to the requested one, local fixed drive,
  entry limit; unreadable means not protected. `ElevationLocationGate`: protected → unchanged; otherwise no UAC request,
  no logon task, *Restart as Administrator* refused with the reason, an elevated start removes the logon task only if
  it starts this executable, keeps Start with Windows as the standard Startup entry and hands over to an unelevated copy
  before anything starts (still elevated afterwards = no lower token exists, for example UAC off: keeps running without
  the task). Development builds may run elevated for one run with `--dev-allow-unprotected-elevation` (never the logon
  task); official releases ignore it. Both start-up hand-overs exit without the exit sequence. Hardening: full System32
  paths, nvidia-smi only from the driver's folders, `SetDllDirectory("")`, the tray's current directory set to its
  folder, `DefaultDllImportSearchPaths(System32)` on the tray and the bridge. Setup: `{sys}\…` for every program it runs
  and a page for "Install for me only". Service & Startup, System info and the support bundle show the verdict.
- **Measured (read-only, owner's PC):** the installed all-users folder is protected (692 entries, 112 ms); the repository
  and development build folders on `I:\` are not (Everyone can re-permission folders in `I:\`).
- **Tests:** `InstallationTrustTests` (fake trees for per-user installs, one writable DLL, add-file right, writable
  ancestor, misleading "Program Files" names, junctions on and inside the path, redirection, UNC / removable / relative
  paths, unreadable ACLs, entry limit, inherit-only and deny entries, early stop; every gate combination; refusals before
  any registry or schtasks write; task ownership; start-up ordering; System32-only imports and no bare program names
  by source scan; nvidia-smi resolution; a real user folder and a real junction; a read-only report of this machine),
  `InstallerScriptTests` (System32 paths, no `Permissions:`, the per-user page).
- **Acceptance:** the tray never runs elevated from a folder a standard user can modify (except the explicit
  development switch), and the user is told why; HW-036 has not been run. The program-path subset is in GitHub `main`
  (`e9a47c1`) and, as of 2026-12-04, in the local `beta` carry; GitHub `beta` (`191126b`) does not have it yet
  (SEC-015). The installation-folder gate itself is on GitHub `experimental` and is not in a published installer.
- **Files:** `Services/InstallationTrust.cs`, `Services/FileSystemProtection.cs`, `Services/ProcessHardening.cs`,
  `Services/StartupRegistrationService.cs`, `Services/StartupUiHelper.cs`, `Services/UnelevatedProcessLauncher.cs`,
  `Services/OpenXrRuntimeTrust.cs`, `Services/OculusRuntimeService.cs`, `Services/PowerPlanService.cs`,
  `Services/Advanced/PcTelemetry.cs`, `App.xaml.cs`, `AssemblyInfo.cs`, `MetaQuestTrayTool.Bridge/AssemblyInfo.cs`,
  `installer/MetaQuestTrayTool.iss`. Design: [../INSTALLATION-SECURITY.md](../INSTALLATION-SECURITY.md).

### SEC-014 · Elevated tray falls back to ADB from user folders
- **Priority / Status:** P3 · PLANNED (found in the SEC-013 audit; Low)
- **Description:** `AdbService` uses the bundled `platform-tools\adb.exe`, and only when it is missing falls back to the
  Android SDK or SideQuest folders under the user profile, which the user can change. In a protected installation the
  bundled file cannot be removed without Administrator, so this is defense in depth.
- **Implementation:** while elevated, use only the bundled ADB (or a protected location) and say so when it is
  missing; keep the fallback for unelevated runs.
- **Acceptance:** an elevated tray never starts an `adb.exe` from a folder a standard user can change.

### SEC-015 · Carry the SEC-013 program-path hardening to Stable and Beta
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · real-PC acceptance still open
- **Description:** The published v1.2.2 installer still starts `sc.exe`, `powercfg.exe` and `nvidia-smi` (tray) and
  `taskkill.exe` / `schtasks.exe` (elevated Setup) by bare name. The fixes are the program-path subset of SEC-013
  (commits `62287d4` for Setup, part of `d116b19` and `22a0b5a` for the tray). They were merged to GitHub `main` in
  PR #38 (`e9a47c1`). The local `beta` and `experimental` carries include them; see Where it is below for what GitHub
  and the published installers actually contain. `experimental` already had those path checks inside SEC-013,
  including the installation-folder gate, DLL search hardening and the shared PC collector; this carry does not remove
  them.
- **Fix on Stable and Beta:** `Path.Combine(Environment.SystemDirectory, …)` for `sc.exe` and `powercfg.exe`;
  `PcTelemetry.ResolveNvidiaSmi` uses only System32 or `Program Files\NVIDIA Corporation\NVSMI` (else the GPU probe is
  unavailable) and an explicit path must be fully qualified; Setup's `Exec` calls use `{sys}\…`.
- **Tests:** `ProgramPathTests` (no bare program name in `src`, the two System32 paths, nvidia-smi resolution and
  rejection), `InstallerScriptTests` (every `Exec` by `{sys}` path; Setup sets no `Permissions:`; all-users default;
  the per-user page).
- **Acceptance:** OVRService boot setting, power-plan switching, the Performance page GPU sample and an upgrade or
  uninstall with Setup still work on a real PC. That PC check has not been run.
- **Local checkpoint (2026-12-05):** Confirmed main `e9a47c1` is an ancestor of beta `5214a0c`, and beta is an ancestor
  of experimental `eecb9b6`. The targeted Debug run found all three outstanding elevated bridge tests. The test host
  skipped all three because it ran with a standard token. Elevated bridge evidence and SEC-015 real-PC acceptance remain open.
- **Recovery Center Phase 2:** Debug and Release again discovered the three elevated cases under a standard test token. The isolated packaged companion exercise covers the standard-token launch path. Elevated tray, installer upgrade and uninstall, and SEC-015 real-PC acceptance still require an isolated Windows desktop. [Acceptance evidence](../investigations/2026-12-05-recovery-center-phase-2.md)
- **REC-001 Phase 3:** The isolated Debug companion exercised consent and synthetic restoration at standard integrity. The same three elevated bridge tests remained skipped on this host. [Phase 3 evidence](../investigations/2026-12-05-rec001-phase-3.md)
- **REC-001 Phase 4:** Restoration history verifies the active artifact and backup before offering an action. Restoration revalidates them after fresh consent. Tests cover missing or damaged backups, read-only access, insufficient staging capacity and a completed update replacing an interrupted operation. Live repair and restore remain disabled. The outstanding elevated bridge and installed Windows acceptance gates stay open. [Recovery Center security boundaries](../UPDATE-RECOVERY-CENTER.md#companion-and-recovery-boundaries)
- **Installed acceptance:** The Release test filter selects exactly the three outstanding elevated tests. This host had a standard token. Real-PC program-path acceptance and elevated tests remain open. The handoff contains the exact UAC and test commands, with a separate checklist for installing the candidate on disposable Windows. [Installed-system acceptance](../research/RECOVERY-INSTALLED-ACCEPTANCE.md)
- **Where it is (2026-12-04):** GitHub `main` has the hotfix source (`e9a47c1`, PR #38). GitHub `experimental` at
  `5ba7e18` already has the SEC-013 path checks, the installation-folder gate, DLL search hardening and the shared PC
  collector; `ProgramPathTests` and this note are in the local carry and were not on GitHub `experimental` yet. GitHub
  `beta` is `191126b` and does not have the hotfix; the local `beta` commits do. Published installers do not: v1.2.2
  is `1f24c53`, and v1.3.0-experimental.1 is `4414219` (before SEC-013). No release has been cut from the carry.

## Resource use (tray runs all day)

### RES-001 · Measure idle CPU and memory
- **Priority / Status:** P2 · IN PROGRESS (on `experimental`; first measurement done, full runs pending)
- **Description:** Measure idle CPU % and working set over 30 minutes with the main window closed, with and without a PCVR session, and record the numbers in this file. Watchers are `DispatcherTimer`s with idle cadences (`IdleCadence`); verify none spins faster than its documented interval.
- **Done (2026-11-30):** source audit — no watcher runs faster than its cadence; `scripts/Measure-TrayResources.ps1`
  (read-only sampler); 3-minute sample of the owner's running v1.3.0-experimental.1 tray (Ryzen 7 5700X, RTX 4070 SUPER,
  no SteamVR): **0.063 % average CPU of the machine (peak 0.505 %), 138.7 MB private, 198 MB working set, 23–26
  threads**; session helper 0 % CPU, 16 MB. Full table and method: [../RESOURCE-EFFICIENCY.md](../RESOURCE-EFFICIENCY.md#measured-baseline).
- **Remaining:** 30-minute runs with and without a PCVR session, main window open/closed, the current build (HW-037).
- **Acceptance:** Idle CPU < 0.5 % average on a mid-range PC; no working-set growth over 8 hours.

### RES-002 · Process spawn budget
- **Priority / Status:** P3 · PLANNED
- **Description:** Count external process launches per minute (adb, nvidia-smi, powercfg, ODT CLI) when idle and when in a session. Target: zero adb launches while idle (already the v1.1.37 goal; see GPU-009 for the remaining exception).

### RES-003 · Long-session stability
- **Priority / Status:** P3 · PLANNED
- **Description:** 8-hour soak with Link sessions starting and stopping every 20 minutes. Check handle count, GDI objects, timers, and log file size.

### RES-004 · On-demand module lifecycle
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · on `experimental` (not released)
- **Description:** optional modules hold nothing until a consumer needs them and release everything when the last one
  leaves. `OnDemandModuleHost` / `IOnDemandModule` / `ModuleRegistry` (`Services/Modules/OnDemandModule.cs`): lease-counted
  activation, Disabled, Suspended, Faulted with delayed retry, Unavailable, single instance, serialized transitions,
  events outside the lock, release at exit, `Module:` lines in the support bundle. No plugin loading, no DI container.
- **Tests:** `ModuleLifecycleTests`. **Hardware:** HW-037 (repeated activation does not grow resources).
- **Design:** [../RESOURCE-EFFICIENCY.md](../RESOURCE-EFFICIENCY.md#module-lifecycle).

### RES-005 · One shared collector per telemetry source
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED (first source) · on `experimental` (not released)
- **Description:** `SharedTelemetryHub` (`Services/Modules/SharedTelemetryHub.cs`), first instance `App.Telemetry` (PC GPU
  through nvidia-smi): no subscribers → nothing runs; one timer at the shortest requested interval (1–60 s); one sample
  at a time; bounded history; one-off readers reuse recent results. The Performance page and the benchmark use it
  instead of their own nvidia-smi probes.
- **Remaining:** headset ADB telemetry, SteamVR frame timing, status pages and future consumers (VR menus, Doctor,
  analyzer, AI) on shared collectors.
- **Tests:** `ModuleLifecycleTests` (hub part). **Not measured:** the saving (by construction only).

### RES-006 · Idle handle-count drift
- **Priority / Status:** P3 · PLANNED (observed 2026-11-30)
- **Description:** the installed v1.3.0-experimental.1 tray's handle count rose from 1,230 to ~1,380 over ~35 idle
  minutes while private memory stayed flat. Every process-snapshot site disposes its `Process` objects; the cause is
  unknown (handles may be released only at a later GC). Not claimed as a leak.
- **Implementation:** handle-type breakdown of the running tray (Sysinternals Handle, elevated, by the owner) at start
  and after 8 h (RES-003); fix what grows.
- **Acceptance:** no continuing handle growth over 8 hours idle.

### RES-007 · Application resource profiles
- **Priority / Status:** P3 · PLANNED (mechanism exists, not exposed)
- **Description:** Minimal, Balanced, PCVR Performance and Full Experience profiles for the tray's own resources
  ([../RESOURCE-EFFICIENCY.md](../RESOURCE-EFFICIENCY.md#application-resource-profiles-planned)). Built on RES-004
  (`Enabled`, leases, `Suspend`). No UI until at least the VR menu and one analysis module use the lifecycle.
- **Acceptance:** each profile's effect measured (HW-037); essential safety and session functions never suspended.

### RES-008 · Defer and share remaining startup and polling work
- **Priority / Status:** P3 · PLANNED
- **Description:** from the 2026-11-30 audit: run the two Oculus Debug Tool CLI probes (headset list, ASW mode; log
  only, up to 8 s each, on the UI thread before the tray icon) after the tray is responsive, once a review shows they
  cannot overlap the baseline's ODT commands; one shared process snapshot for the watchers that each list processes
  (with PFVR-002); release the hidden main window after a long idle period (needs a single-window design review,
  WIN-001); start the session helper on first use instead of at startup.
- **Acceptance:** time to tray icon and idle wake-ups measured before and after (HW-037).
