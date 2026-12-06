# 19 — Testing and hardware validation

Host-side tests use simulated stores, parsers, and offscreen WPF rendering. **None of them are physical headset acceptance.** The existing physical checklist is [../research/HARDWARE-ACCEPTANCE.md](../research/HARDWARE-ACCEPTANCE.md); items below add what this audit introduced or found.

## Automated coverage added on 2026-11-25

| Area | Test class | Cases |
| --- | --- | --- |
| Theme resources, Expander, ScrollBar, Headset section, label and check box wrapping | `ThemeResourceTests` | 14 |
| Updater installer trust | `UpdateInstallerTrustTests` | 18 |
| Restore clear, unsafe values, thermal status, latch, refresh release | `PropertyRestoreHardeningTests`, `ExperimentalRefreshReleaseTests` | 31 |
| Thermal disclosure text | `ThermalDisclosureTests` | 1 |
| Settings import review | `SettingsImportReviewTests` | 4 |
| Restore ownership for unset originals | `AbsentOriginalOwnershipTests` | 1 |

### Added in Phase 2 (2026-11-28)

| Area | Test class | Cases |
| --- | --- | --- |
| Second-review regressions (AUD-027…029) | `ReviewRegressionTests` | 11 |
| Standard CPU/GPU pin watch, stepped background watch, serialized applies | `PerformanceOverrideCoordinatorTests` | 43 |
| Import trust boundary, SetProp validation, process identity | `ImportTrustBoundaryTests` | 40 |
| Headset CPU/GPU telemetry, Quest/codename classification | `HeadsetHardwareTelemetryTests` | 33 |
| SteamVR frame timing and pipe protocol | `SteamVrFrameTimingTests` | 25 |
| USB Link diagnostics (incl. host reader smoke) | `UsbLinkDiagnosticsTests` | 21 |
| Network diagnostics (incl. host reader smoke) | `NetworkDiagnosticsTests` | 28 |
| Rift / Rift S recognition | `LegacyHeadsetTests` | 10 |
| Test data isolation | `TestIsolationTests` | 6 |
| Numeric release policy (v1.2.1 path) | `NumericReleasePolicyTests` | 16 |

### Added in Phase 3 (2026-11-28)

| Area | Test class | Cases |
| --- | --- | --- |
| SteamVR exit coordination, latch, circuit, observe-only, shutdown | `SteamVrExitCoordinatorTests` | 33 |
| November 26 replay (released rules vs new rules) | `November26IncidentReplayTests` | 4 |
| OVRService link-drop ownership and cancellation | `OvrLinkDropSequenceTests` | 9 |
| OVRService single-flight gate | `ServiceMutationGateTests` | 3 |
| Provider / runtime / transport model, session transitions, announcement ledger | `PcvrSessionModelTests` | 27 |
| Provider-aware audio, owned-role restore, endpoint classification | `ProviderAudioPlannerTests` | 32 |
| Shutdown logging and recovery drain | `ShutdownCoordinationTests` | 4 |
| Identifier redaction in logs, trace, exports | `DiagnosticPrivacyTests` | 13 |
| Troubleshooting Mode — Observe Only | `ObserveOnlyModeTests` | 4 |

### Added in Phase 4 (2026-11-28)

| Area | Test class | Cases |
| --- | --- | --- |
| SteamVR exit coordination after the Phase 4 review | `SteamVrExitCoordinatorTests` | 37 (+4) |
| November 26 replay and Steam Link → Air Link closing-SteamVR scenario | `November26IncidentReplayTests` | 6 (+2) |
| SteamVR launch policy (starting SteamVR never stopped) | `SteamVrStartupReliabilityTests` | 9 |
| Automatic OpenXR switch during live sessions | `OpenXrInterferenceTests` | 10 |
| Helper fallback rule and start notification wording | `SteamVrStartNotificationTests` | 14 |
| Persistent override report | `PersistentOverrideReportTests` | 7 |
| Session effects for SteamVR-only sessions | `PcvrSessionModelTests` | 32 (+5) |
| Audio for SteamVR-only sessions | `ProviderAudioPlannerTests` | 33 (+1) |
| One window per tray window type (real HWND count) | `SingleWindowSlotTests` | 8 |
| Primary-instance mutex across real processes | `SingleInstanceGuardTests` | 5 |

Totals after the final review: 714 tests (481 at the Phase 2 baseline, +233). Release build line coverage 24.14 %, branch coverage 24.56 % (coverlet, `scripts/Test-Coverage.ps1`, floor 8 %). Baseline coverage was not re-measured at the start of Phase 2; the first audit reported 19.22 %.

## Physical validation requests for community testers

Each request needs: headset model, Horizon OS build (`getprop ro.build.version.incremental`), Meta Horizon Link version, PC GPU and driver, connection (USB 2/3, Air Link), the app's support ZIP, and the exact steps run. Report failures as well as passes.

| ID | Priority | What to verify | Hardware |
| --- | --- | --- | --- |
| HW-001 | P2 | Model strings and capability report for each headset variant | Quest 2, Pro, 3, 3S |
| HW-002 | P1 | Standard CPU/GPU levels 0–4 apply, read back, and clear after reboot | Any Quest |
| HW-003 | P1 | Restore of an originally unset `debug.oculus.gpuLevel`: after apply 7 → restore, `getprop` is empty and VrApi shows dynamic levels | Quest 3 |
| HW-004 | P1 | `dumpsys thermalservice` contains `Thermal Status: N`. Record N and battery temperature every minute during 20 min of GPU-heavy play at level 4 and at level 7 | Quest 3 |
| HW-005 | P1 | GPU level 7 full acceptance script (GPU-011) | 2× Quest 3, 2 builds |
| HW-006 | P2 | `adb shell cat /sys/class/kgsl/kgsl-3d0/devfreq/cur_freq` readable without root; value changes with load | Quest 2, 3, 3S |
| HW-007 | P3 | Pins of GPU 5/6 and CPU 5/6/8: readback, `cur_freq`, VrApi level | Quest 2, Pro, 3, 3S |
| HW-008 | P2 | Experimental 144/207 Hz: property, panel rate in `dumpsys display`, release when the option is turned off | Quest 3 |
| HW-009 | P2 | Advanced & Experimental Options and all pages readable at 100/125/150/200 % scaling in all themes (UI-005) | Windows PC |
| HW-010 | P3 | ALVR stopped-server edits and backup restore (PRV-002) | ALVR + Quest |
| HW-011 | P4 | Pyrowave SetValues against a live dashboard (PRV-003) | Pyrowave + Quest 3 |
| HW-012 | P2 | Negotiated USB speed detection (USB-001): Check USB connection with the headset on a USB 3 port with a USB 3 cable (expect SuperSpeed), the same port with a USB 2 cable (expect USB 2.0 and the "socket has a USB 3 side" hint), a USB 2-only port, and through a hub; confirm the trusted-headset association and that nothing is reset | Any Quest + PC |
| HW-013 | P2 | Rift / Rift S: run the eight tests R1–R8 in docs/wiki/Rift-and-Rift-S.md (notice on Headset and Quest Link pages, USB check, OVRService restart, ODT supersampling/ASW, game profile, OpenXR switch, audio switch, ADB message) and report USB IDs (LEG-001…LEG-004) | Rift CV1, Rift S |
| HW-014 | P1 | PureFusion VR tab, four pages, native open/close, either tracked controller, second laser where routed, focus/device loss, and reconnect after SteamVR restart (OVL-001/OVL-002, PFVR-006/007) | SteamVR + any headset |
| HW-015 | P2 | Updater from an installed build to the next published tag (REL-003) | Windows PC |
| HW-016 | P1 | Standard CPU/GPU pin thermal watch: pin GPU 4 / CPU 4, confirm the Headset page shows "Thermal watch active" with live battery and thermal status; force a trip (status ≥ 3 or 45 °C battery) or unplug USB ADB, and confirm both pins are restored, apply-on-connect does not re-pin, and an explicit apply does (GPU-006) | Any Quest |
| HW-017 | P2 | With SteamVR and a game running, start PureFusion VR. Desktop Performance shows application FPS, GPU percentiles and reprojection. The VR page shows an app frame interval and available compositor counters. A 60 s benchmark appends a SteamVR section with a 1% low; verify capture resumes without replay and stops across SteamVR quit (TEL-008, BEN-002). | SteamVR + any PCVR headset |
| HW-018 | P2 | Network check (NET-001): on Air Link or Virtual Desktop, Check network connection with the PC on Ethernet and on Wi-Fi; confirm the PC interface toward the headset, the headset's band/channel/RSSI/link speed from `cmd wifi status`, the 2.4 GHz and different-subnet findings, and that no packets are sent (Wireshark or router counters); record whether Horizon OS answers ICMP for NET-002 | Any Quest + Wi-Fi router |
| HW-019 | P1 | SteamVR over Meta Link / Air Link with PreventDashLaunch: start a SteamVR game, quit SteamVR while Link streams; expect exactly one "SteamVR exit recovery #1" (OVRService stop, ~10 s hold, start) and Quest Home; then start SteamVR again during a live stream and confirm it is not stopped (LIFE-001…003) | Quest + Link or Air Link + SteamVR |
| HW-020 | P1 | Exit the tray during the 10 s hold of a SteamVR exit recovery; OVRService is running afterwards and the log shows "recovery was running at exit … CancelledDuringHoldRestored"; a manual Oculus Service → Restart during a recovery answers "skipped … still running" (SVC-001, SVC-002, EXIT-001) | Quest + Link + SteamVR |
| HW-021 | P1 | Steam Link → Air Link and Air Link → Steam Link without closing the tray: no OVRService stop, no SteamVR stop, one connect announcement per session, a "PCVR provider changed" line when there is no idle gap; plug a charging cable during Steam Link: no new connection (SES-001, SES-002, LIFE-001) | Quest + Steam Link + Air Link |
| HW-022 | P1 | Audio: note the desktop defaults; Steam Link uses Steam Streaming Speakers/Microphone, Air Link uses Oculus audio, VD its endpoints; after each session the desktop devices return; change the default by hand during a session and confirm it is left alone; repeat once on a non-English Windows (AUDIO-001…004) | Quest + Steam Link + Air Link (+ VD) |
| HW-023 | P2 | Exit timing: "Shutdown finished in N s" is logged; no Link/SteamVR watcher lines after "Meta Quest Tray Tool exiting" except tagged "[session helper pid …]" lines (EXIT-001, EXIT-003) | Any PC with the tray |
| HW-024 | P2 | Observe Only on during a Steam Link and an Air Link session: no OVRService, SteamVR, audio, OpenXR, profile, ADB or overlay changes, "Observe-only: would …" lines instead; with a CPU/GPU pin applied first, the thermal watch keeps sampling (DIAG-001) | Quest + any provider |
| HW-025 | P1 | Steam Link cold start and reconnect with the tray running (PreventDash on and off): the connection establishes, SteamVR is not stopped or started twice, no OVRService action, Steam Streaming audio (LIFE-005, SES-003) | Quest + Steam Link |
| HW-026 | P1 | SteamVR over Meta Air Link and over wired Link: provider stays Meta Air Link / Meta wired Link with runtime SteamVR; no provider change when SteamVR starts; Oculus audio kept (LIFE-006, PRV-008) | Quest + Link cable + Air Link + SteamVR |
| HW-027 | P1 | SteamVR started on Windows without a headset stream, Quest on a charging cable: log says "no headset stream is confirmed"; no automatic ADB apply, overlay close, announcement, audio switch or OVRService action (SES-003) | PC with SteamVR + Quest on USB |
| HW-028 | P2 | Dash → SteamVR and Start SteamVR from the tray: notification says "Started SteamVR as the normal user" (or "Warning:" when the fallback was used), no repeated phrases, OVRService sentence only during Meta Link; one SteamVR start only (HELPER-001, NOTE-001) | PC with Steam + SteamVR |
| HW-029 | P0 | Single tray and single main window: with the installed tray closed, start the build, then launch it again several times, double-click and click the tray icon repeatedly while the first window opens; afterwards one main window exists (window-count script in research/HARDWARE-ACCEPTANCE.md) and the process list shows the tray, at most one session helper and the overlay companion only when enabled (WIN-001, INST-001) | Any Windows PC |
| HW-030 | P1 | Air Link Stability (Workaround): apply the preset from Global defaults with the headset disconnected; snapshot shows `HEVC=0`, `NumSlices=5`, `EncodeWidth=2912`, `DBR=1`, `DBRMax=150`, `DistortionCurve=0`, `LinkSharpeningEnabled=2`, no `BitrateMbps` / `DBROffsetMbps`; reopened ODT (same account) shows H.264, Sliced Encoding On and the other values; accept the OVRService restart and confirm the post-restart read-back still matches; reconnect Air Link and report whether shaking/judder is gone; with Air Link connected, Restart OVRService… is refused; after a tray restart and a Windows reboot the values are unchanged and Balanced's 200 Mbps does not return; during Steam Link the registry is not written; a profiled game keeps its overrides and the workaround returns at game exit; PCVR Ready Fix all leaves it in place (steps in research/HARDWARE-ACCEPTANCE.md; ENC-006). **2026-11-29, owner's Quest 3 / RTX 4070 SUPER / NVIDIA 621.40 / Meta Horizon Link 210.0.0.99.541 / Windows 11 build 26320.10022:** apply verified, restart and post-restart read-back matched, registry still correct after a forced exit, and the owner reported Air Link without the earlier shaking; ODT display, restart refusal during a session, tray/Windows restart persistence, Steam Link, profile, Fix all and non-elevated steps not yet run | Quest 3 + Air Link (+ Steam Link) |
| HW-032 | P2 | Automatic monitor sleep during PCVR (WIN-009): run the 17-step checklist in research/HARDWARE-ACCEPTANCE.md with Meta Air Link, Steam Link and wired Meta Link where available; monitors enter power saving after the delay, headset rendering, audio and tracking continue, mouse or keyboard wakes them without an immediate re-sleep, optional return to sleep works, disconnect and tray exit restore normal desktop use, multiple monitors / USB display adapters / virtual displays and desktop viewing from inside the headset behave, sleep/resume is clean, and disabled mode changes nothing. Record which monitors and adapters were used | Quest + multi-monitor PC (+ USB display adapter) |
| HW-033 | P2 | Update channels (REL-006, REL-009): run the 13-step checklist in research/HARDWARE-ACCEPTANCE.md once an authorized Beta or Experimental prerelease exists; Stable stays the default and persists, prerelease opt-in needs Yes, each channel is offered only eligible newer releases, an in-app update keeps settings and profiles, switching back to Stable never downgrades, a download is discarded after a channel change, no install during a PCVR session, About / support bundle show installed and selected channels, a network failure is not "up to date", and GitHub Latest stays on Stable | PC with the tray (+ Quest for step 9) |
| HW-034 | P2 | Privileged bridge and unelevated control (SEC-010, protocol 2): run the 24-step checklist in research/HARDWARE-ACCEPTANCE.md; Bridge Control runs unelevated and the tray elevated, the client verifies the elevated backend, capability discovery and read-only status work, an owner-chosen OpenXR change is verified by read-back and in the registry, another Windows account's client is refused, backend-unavailable / UAC-refused / not-elevated / restart / reconnect / duplicate-window / clean-exit behaviour, SteamVR desktop interaction with Bridge Control and, separately, Meta Dash, Observe Only and active-session refusals, and an update keeping the bridge and its settings; protocol 2: OVRService stop / start with the shared 60 s cooldown, startup type and PreventDashLaunch with read-back, the overlay companion receiving telemetry (SEC-012), and the support bundle's OpenXR runtime check (SEC-011) | PC with the tray (+ Quest for steps 14, 15, 17 and 23; + a second Windows account for step 8) |
| HW-036 | P2 | Protected installation and elevation (SEC-013): run the 10-step checklist in research/HARDWARE-ACCEPTANCE.md; the all-users install stays elevated and reports the check time, a copy in a user folder and a per-user install run unelevated with an explanation and no UAC prompt, *Run as administrator* hands over to an unelevated copy without touching another installation's logon task, the development switch allows one elevated run without a task, Setup's per-user page, a leftover elevated logon task is replaced at logon, per-user updates and the move to all users keep settings, and the start-up hand-over is quick | PC with the tray |
| HW-037 | P2 | Module lifecycle and idle resources (RES-001, RES-004, RES-005): run the 8-step checklist in research/HARDWARE-ACCEPTANCE.md with the measurement procedure in RESOURCE-EFFICIENCY.md; idle CPU and memory against the targets, the shared PC collector starts and stops with its consumers and never runs two probes, repeated monitoring cycles leave no growth, an active-session measurement, the support bundle's module lines, a clean exit | PC with the tray (+ Quest for step 6) |

The [installed-system acceptance checklist](../research/RECOVERY-INSTALLED-ACCEPTANCE.md) coordinates the open HW-036 and HW-037 cases with Recovery Center and SEC-015. The owner deferred execution on 2026-12-05. Standard-token packaged-file coverage and the passive process sample from an older installation leave candidate installation, elevation, and headset measurements open.

[PFVR-024 PCVR library and session cases](../research/HARDWARE-ACCEPTANCE.md#purefusion-vr-library-and-game-session-acceptance)
extend dashboard and resource checks. Installed Steam launch, power plan recovery, controller confirmation, and
in-game measurements remain open.
| HW-035 | P2 | Privileged bridge Windows boundaries (SEC-010 to SEC-012): run the 7-step checklist in research/HARDWARE-ACCEPTANCE.md; the mixed-integrity tests pass from an elevated terminal on the owner's PC, another Windows account (fast user switching and Remote Desktop) and a second PC cannot use the tray's bridge, a SteamVR install in a custom Steam folder is trusted when SteamVR registered it and refused with the remedy when not, Bridge Control reconnects after sleep / lock, and the support bundle names no accounts | PC with the tray (+ a second Windows account, a second PC, a custom Steam folder) |
| HW-031 | P0 | Exit with the session helper running: start the build elevated (normal hands-free start), wait 20 s; the log has "Started session helper" or "Session helper already running"; Exit from the tray menu completes within a few seconds with "Shutdown cleanup completed"; no MetaQuestTrayTool process remains; no "did not finish within" line. The SteamVR-through-helper start is checked under HW-028 (EXIT-004, EXIT-005). **Passed 2026-11-29, owner's PC, installed v1.2.1:** `Started session helper in 2.2s (normal user)` at start; Exit sent the helper its quit and `Shutdown cleanup completed in 0.1s`; the tray restarted normally; no `did not finish within` line | Any Windows PC with the tray elevated |

---

### TST-001 · Promote the page layout scan to a committed test
- **Priority / Status:** P2 · READY FOR IMPLEMENTATION · same as UI-006.

### TST-002 · Coverage floor
- **Priority / Status:** P3 · PLANNED
- **Description:** `scripts/Test-Coverage.ps1` enforces 8 %; measured coverage was ~16 % in the previous review. Raise the floor gradually, starting with `Services/Advanced`, with per-namespace targets rather than one number.
- **2026-11-30 (`experimental`):** the bridge phase 2 commits (`3581d10`) added an optional parameter with a WPF enum default (`MessageBoxImage image = MessageBoxImage.Question`). Coverlet could not resolve `PresentationFramework` while writing the instrumented module, skipped `MetaQuestTrayTool.dll` with only a diagnostic message, and CI reported 38.7 % for the Bridge and Overlay assemblies alone. Fixed: the test project sets `PreserveCompilationContext` so coverlet can resolve framework assemblies, and `Test-Coverage.ps1` now fails when the report lacks the `MetaQuestTrayTool` assembly. Measured after the fix (Release): 34.4 % overall; MetaQuestTrayTool 33.8 %, MetaQuestTrayTool.Bridge 90.5 %, MetaQuestTrayTool.Overlay 8.0 %.
- **2026-11-30, required assemblies on every branch:** the gate now requires **every project under `src\`** by default (`main` / `beta`: MetaQuestTrayTool and MetaQuestTrayTool.Overlay; `experimental`: also MetaQuestTrayTool.Bridge), with `CoverageGateTests` running the real script on synthetic reports; no production code is excluded from coverage (tested). Promoted to Stable (owner-authorized infrastructure promotion, pull request [#36](https://github.com/Eliminater74/MetaQuestTrayTool/pull/36), merge `f5f17fd`) and carried to `beta` (`78b63d4`) and `experimental` (`7c7e778`); `PreserveCompilationContext` was not needed there (their main assembly was already measured). CI after the promotion: `main` 27.16 % (993 tests), `experimental` 33.94 % (1,702 passed, 2 skipped). The 8 % floor is unchanged; earlier figures that did not include every assembly are not comparable.

### TST-003 · Thermal guard timing tests without sleeps
- **Priority / Status:** P3 · COMPLETED
- **Description:** `PerformanceOverrideGuard` takes an optional clock and wait function used by the background watch and both retry loops. `PerformanceOverrideCoordinatorTests` steps the real background watch one sample at a time with a semaphore, so no test waits 20 s.
- **Commit:** Phase 2 Stage 2 (thermal protection commit).

### TST-004 · Settings import end-to-end without touching %AppData%
- **Priority / Status:** P3 · COMPLETED (isolation); end-to-end import test still optional
- **Description:** `AppPaths` honors `METAQUESTTRAYTOOL_DATA_DIR` when it names an absolute folder (unset = installed default, unchanged). The test assembly sets it to a per-process temp folder in a module initializer before any test runs, and `TestsNeverUseTheRealAppDataFolder` fails if a test run would resolve to the real folder. The app logs a warning at startup when the variable is in use. The single-instance mutex is not changed, so an isolated development build still refuses to start beside the installed tray (no shared ADB, runtime, or headset ownership); an in-app UI smoke run therefore needs the installed tray closed first.
- **Tests:** `TestIsolationTests`.

### TST-005 · WPF STA tests run in one non-parallel collection
- **Priority / Status:** P2 · COMPLETED
- **Description:** `WpfTestCollection` (`DisableParallelization = true`) holds every test class that creates WPF objects on its own STA thread. New WPF tests must join it, or the test host can deadlock intermittently.
- **Commit:** `1ec16f3`
