# 21 · PCVR session reliability (Phase 3)

Runtime lifecycle, OVRService recovery, session transitions, provider-aware audio, shutdown, diagnostic privacy and
observe-only troubleshooting. Created 2026-11-28 from the November 26 incident
([../investigations/2026-11-26-pcvr-session-transition.md](../investigations/2026-11-26-pcvr-session-transition.md)).

Prefixes: `LIFE-` runtime lifecycle, `SVC-` service recovery, `SES-` session transitions, `AUDIO-` audio routing
(not the same as `AUD-`, the audit findings in 01), `EXIT-` shutdown, `LOG-` logging and privacy, `DIAG-` passive
diagnostics. Provider classification is PRV-008 in [06-STREAMING-PROVIDERS.md](06-STREAMING-PROVIDERS.md).

ID corrections: commit `9baaf1a` cites PRV-005 for the provider model, but PRV-005 is "Meta Link encode
telemetry"; the item is **PRV-008**. Commits `ae72772` and `12a7f2c` cite AUD-035 for the logging deadlock, but
AUD-035 was already used in Phase 2; the finding is **AUD-038**. History was not rewritten.

`AUTOMATED TESTS PASSED · HW pending` means the code is changed and covered by host tests and replays; nothing here
has been run on a headset.

The Experimental game library layers provider-specific game identity and a reversible game power-plan transaction
on this runtime lifecycle. See [PCVR game session architecture](../PCVR-GAME-LIBRARY.md#session-architecture-and-recovery)
for game ownership, startup recovery and current limits. The runtime and physical acceptance rows below remain open.

### LIFE-001 · Arm SteamVR exit handling only for SteamVR over a live Meta stream
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-019, HW-021)
- **Root cause:** `SyncSteamVrExitWatch` armed for any SteamVR process while PreventDashLaunch was preferred, so a
  Steam Link session armed it and its end stopped OVRService (Nov 26, 18:12:25 → 18:17:05).
- **Files:** `Services/SteamVrExitCoordinator.cs` (new), `Services/DashToSteamVrService.cs`.
- **Correction:** arm only when a poll sees SteamVR while Meta Link streams, or on an explicit tray start; recover
  only when SteamVR exits while Meta Link still streams and SteamVR ran over that stream (the PreventDash black-void
  case the 10 s hold exists for). Steam Link, Virtual Desktop and SteamVR-only exits leave OVRService alone.
- **Tests:** `SteamVrExitCoordinatorTests`, `November26IncidentReplayTests`. **Commit:** `72752ac`.

### LIFE-002 · Bounded post-recovery latch, no battle with Steam
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-019)
- **Root cause:** the latch cleared only after three idle polls; with Air Link reconnecting it never cleared and
  stopped SteamVR every 6 s while Air Link streamed (18:18:43 …).
- **Correction:** 90 s expiry; SteamVR started during a live Meta stream is a deliberate run (latch cleared, run
  armed); Steam Link evidence leaves SteamVR alone; at most two respawn stops, then the circuit opens and the tray
  stops intervening with a warning; an explicit tray start resets the circuit.
- **Tests:** as LIFE-001. **Commit:** `72752ac`.

### LIFE-003 · Own stops are not exits; no arming during a recovery; recovery circuit
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-019)
- **Root cause:** the re-armed watch counted the tray's own stops as a SteamVR exit (18:19:18) and re-armed during
  the recovery (18:19:29).
- **Correction:** one recovery at a time with an operation id (stale completions ignored); nothing arms while
  recovering or after shutdown begins; at most two automatic recoveries per 10 minutes.
- **Tests:** as LIFE-001. **Commit:** `72752ac`.

### SVC-001 · One OVRService mutation at a time
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-020)
- **Root cause:** a recovery could overlap a manual restart, Recover PCVR or the sleep-resume restart.
- **Files:** `Services/OculusRuntimeService.cs` (`ServiceMutationGate`).
- **Correction:** Start / Stop / Restart / link drop share a single-flight gate; others get a "busy" answer within
  2 s; the automatic recovery never waits.
- **Tests:** `ServiceMutationGateTests`. **Commit:** `a8e28d3`.

### SVC-002 · Recovery ownership: never start what it did not stop; restore on cancel
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-020)
- **Root cause:** cancellation during the hold threw after the stop (service left stopped); an already-stopped
  service was started at the end.
- **Files:** `Services/OvrLinkDropSequence.cs` (new), `OculusRuntimeService.cs`, `DashToSteamVrService.cs`.
- **Correction:** already stopped → left stopped; stop failure → report, no start; cancel before stop → nothing;
  cancel during hold → start with a 15 s bound; started externally during the hold → not started twice; start
  failure reported as "left stopped"; stop / hold / start durations logged.
- **Tests:** `OvrLinkDropSequenceTests`, `ShutdownCoordinationTests`. **Commits:** `a8e28d3`, `ae72772`.

### SES-001 · Metadata changes are not new connections
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-021)
- **Root cause:** any fingerprint change while live ran the connect path; Meta DeviceCache fields in a Steam Link
  fingerprint produced a second connection and announcement (18:16:31/34).
- **Files:** `Services/PcvrSessionModel.cs` (new), `LinkSessionWatchService.cs`.
- **Correction:** `PcvrSessionTracker` transitions; only Started and a confirmed ProviderChanged create a session
  generation; metadata and runtime changes are traced, not announced.
- **Tests:** `PcvrSessionModelTests`. **Commit:** `9baaf1a`.

### SES-002 · Provider handoffs and announcement dedupe by generation
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HW pending (HW-021)
- **Correction:** a provider change without an idle gap is confirmed over two polls, logged as a handoff and runs the
  connect path once; connect / disconnect announcements are claimed once per generation, and delayed events for an
  older generation are dropped.
- **Tests:** `PcvrSessionModelTests`. **Commits:** `9baaf1a`, `1eb35b8` (audio hook).

### AUDIO-001 · Provider-aware VR endpoints
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-022)
- **Root cause:** the auto-pick ignored the provider (Oculus Virtual Audio during Steam Link).
- **Files:** `Services/ProviderAudioPlanner.cs` (new), `AudioDeviceService.cs`, `AudioSwitchWatcher.cs`,
  `SessionRecoverService.cs`, `AudioEndpointClassifier.cs`.
- **Correction:** Meta Link → Meta audio, Steam Link → Steam Streaming, Virtual Desktop → VD endpoints, ambiguous →
  leave defaults; explicit devices remain the user's override unless they belong to another provider. Steam
  Streaming endpoints are targeted only while one is the Windows default (Steam Link sets it); they stay installed
  between sessions, so presence alone never routes a native SteamVR headset's audio to them (review fix).
- **Remaining:** manual "apply VR audio" buttons keep the previous Meta-oriented choice; endpoint families come from
  product names (verify on a non-English Windows, HW-022).
- **Tests:** `ProviderAudioPlannerTests`. **Commit:** `1eb35b8`.

### AUDIO-002 · Never store a streaming endpoint as the desktop fallback
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-022)
- **Root cause:** Steam Streaming endpoints, already made default by Steam Link, were captured as the fallback.
- **Correction:** `CaptureCurrentAsFallback` skips every session endpoint for all four roles; capture happens only
  when a switch will actually happen; no fallback is invented when none is known.
- **Tests:** `ProviderAudioPlannerTests`. **Commit:** `1eb35b8`.

### AUDIO-003 · Restore only owned roles
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HW pending (HW-022)
- **Correction:** a role is restored only if the tray set it, nobody changed it since, and a connected fallback is
  known; the reason is logged otherwise. Roles are independent.
- **Tests:** `ProviderAudioPlannerTests`. **Commit:** `1eb35b8`.

### AUDIO-004 · Re-target on provider handoff, keep the fallback
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HW pending (HW-021, HW-022)
- **Correction:** `NotifyPcvrProviderChanged` re-plans for the new provider without restoring the desktop between
  two live sessions and without re-capturing the fallback.
- **Tests:** `ProviderAudioPlannerTests` (merge, sequence). **Commit:** `1eb35b8`.

### AUDIO-005 · Show provider and audio state in the Audio settings
- **Priority / Status:** P3 · PLANNED
- **Reason unresolved:** UI work, not needed for correctness. **Requirements:** show active provider, current
  playback / microphone endpoints, configured fallback, last switch and restore result (with skip reasons).
- **Dependencies:** AUDIO-001…004. **Acceptance:** values match Windows Sound settings during Steam Link, Air Link and
  idle. **Next step:** add read-only fields to the Audio window bound to `AudioSwitchWatcher.LatchedProvider` and
  `OwnedRoles`.

### EXIT-001 · Drain a running recovery and stop watchers before restoring
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-020, HW-023)
- **Files:** `App.xaml.cs`, `DashToSteamVrService.cs`, `PowerWatchService.cs`, `SteamLinkAssistService.cs`,
  `LinkSessionWatchService.cs`.
- **Correction:** `IsShuttingDown`; `ShutdownAndDrain(20 s)` first; session watchers stopped before profile,
  thermal, HDR, audio and Meta exit steps; polls and resume restarts refuse new work; total shutdown time logged.
- **Tests:** `ShutdownCoordinationTests`, coordinator shutdown tests. **Commit:** `ae72772`.

### EXIT-002 · Logging never blocks a worker on the UI thread (AUD-038)
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED
- **Correction:** file line written on the calling thread under a lock; UI list updated with `BeginInvoke`.
- **Tests:** `ShutdownCoordinationTests` (concurrent writers). **Commit:** `ae72772`.

### EXIT-003 · Tag the session helper's and a second instance's log lines
- **Priority / Status:** P3 · AUTOMATED TESTS PASSED · HW pending (HW-023)
- **Root cause:** the helper's exit line read like the tray's (18:20:27).
- **Correction:** `[session helper pid N]` / `[second instance pid N]` on every line, with the exit reason.
- **Tests:** `ShutdownCoordinationTests`. **Commit:** `ae72772`.

### EXIT-004 · Tray ↔ session-helper pipe deadlock (Exit hang)
- **Priority / Status:** P0 · COMPLETED — shipped in v1.2.1; HW-031 passed on the owner's PC with the installed v1.2.1 (2026-11-29)
- **Report (2026-11-29):** the owner ran the development build from `bin`; Exit stopped after "Application shutting down." and the tray had to be ended in Task Manager. The log's previous clean exit spent exactly 4.0 s in the same stretch (two 2 s helper connect timeouts with no helper listening); the hung run had a live helper.
- **Root cause (confirmed by a deterministic reproduction):** the helper pipe is created with buffer sizes 0, so a write completes only when the other end reads. Both ends created `new StreamWriter(…, Encoding.UTF8) { AutoFlush = true }` before reading; setting `AutoFlush` flushes, which writes the UTF-8 BOM, so each end waited for the other forever. The tray's pipe was also opened synchronously, where `ReadLineAsync(token)` cannot cancel a blocking read. The pattern exists in v1.1.37 and v1.2.0-beta.1: the startup `PING` deadlocked on a background thread every elevated start (no "session helper" line is ever logged), the single-instance helper of those builds then refused other connections, so launches fell back after a connect timeout and Exit did not hang. HELPER-001 (`10e8809`) let the helper serve 4 instances, so Exit's `PID` / `QUIT` could connect and then deadlocked on the UI thread.
- **Correction:** shared BOM-free `SessionHelperHost.PipeEncoding`; no `AutoFlush` and no writer disposal on either end; complete lines written and flushed with cancellation (`WriteLineAsync` + `FlushAsync`, helper replies within 5 s); tray pipe opened with `PipeOptions.Asynchronous` so connect, write and read limits all hold. Launches from an elevated tray now actually run through the helper as the normal user (HW-028).
- **Tests:** `ExitHangTests`: the real `SessionHelperHost.HandleClient` and `SessionHelperClient.Send` over an unbuffered pipe complete `PID` and `PING` (fails against the old writer pattern in a mutation check); the reply carries no BOM; a peer that accepts and never answers, and a peer that writes a BOM first, cannot hold the client past its limits; a missing helper is reported within the connect limit.

### EXIT-005 · Shutdown watchdog
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-031)
- **Correction:** `ShutdownWatchdog` (background thread) gives each `OnExit` step a budget: SteamVR recovery drain 30 s, watchers 15 s, profile restore 30 s, CPU/GPU levels 20 s, HDR 10 s, session helper 15 s, watchers/input 15 s, owned sessions/overlay 15 s, Meta exit 45 s, power plan 15 s, tray icon/settings 15 s, and 20 s for the process to end after cleanup. An overrun logs the stuck step and ends the process; the restores run first and the abandoned single-instance mutex is taken over on the next start (INST-001). Steps over 3 s are logged.
- **Tests:** `ExitHangTests` (fires once on overrun and names the step, stays quiet when steps finish, logs slow steps, every `OnExit` step is announced and the helper quit runs after the restores).

### LOG-001 · Redact identifiers wherever they appear
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED
- **Root cause:** serials inside fingerprints and banners passed the label-only rule; the trace file was raw.
- **Files:** `Services/SensitiveIdentifiers.cs` (new), `LogService.cs`, `SessionFlightRecorder.cs`, sources in
  `LinkConnectionProbeService.cs`, `OculusDebugToolService.cs`, `AdbService.cs`.
- **Correction:** registered serials become per-run tokens (`<headset-xxxxxx>`) in logs, trace and exports; labels
  keep tokens; unknown labeled values stay `<redacted>`.
- **Tests:** `DiagnosticPrivacyTests`. **Commit:** `1d63e7a`.

### LOG-002 · Register the trusted serial early; older trace files
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED (trusted serial) · PLANNED (old files)
- **Correction:** the trusted serial is registered right after settings load (`12a7f2c`).
- **Reason unresolved (old files):** a `session-trace.log` written by a released build keeps raw serials until it is
  cleared. **Next step:** on first start of the fixed build, rewrite or rotate the old trace file through the
  redactor. **Acceptance:** no raw serial in any file under the data directory after one start.

### DIAG-001 · Troubleshooting Mode — Observe Only
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HW pending (HW-024)
- **Files:** `Services/AutomationPolicy.cs` (new), gates in DashToSteamVr, audio, Steam Link assist, power watch,
  overlay close, headset watch, game profiles; tray toggle in `Tray/TrayIconHost.cs`.
- **Behavior:** suspends automatic interventions and logs "would have" lines; never suspends thermal monitoring of
  owned pins or restoration of what the tray changed; not persisted.
- **Tests:** `ObserveOnlyModeTests`, coordinator suppression tests. **Commit:** `243bfde`.

## Open questions (evidence needed)

| Question | Evidence needed | Next step |
| --- | --- | --- |
| Which process wrote the 18:20:27 exit line | A log from a build with EXIT-003 | Read the tag on the next occurrence |
| What stopped OVRService for 1 s at 18:08:41 | Session-trace `ovrservice` lines with callers | Ask testers to attach `session-trace.log` (now redacted) |
| Does Steam Link always create Steam Streaming endpoints | HW-022 on several Steam versions | If not, add another Steam Link signal to PRV-008 |

## Phase 4 — connection reliability review (2026-11-28)

Independent review of the Phase 3 code found that the November 26 outcome could still happen through other event orders, that SteamVR startups could be interrupted, and that SteamVR alone counted as a PCVR session. Developer runtime finding of the same day: the Dash → SteamVR notification ("helper send failed (The operation has timed out.)") and shaky visuals with the tray closed.

### LIFE-004 · The post-recovery latch never stops SteamVR
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-019)
- **Root cause:** Phase 3 still stopped SteamVR that appeared while Link was down after a recovery (at most twice). That SteamVR is a new run: a deliberate relaunch, Steam Link starting its session before its audio switches, Steam or a game.
- **Correction:** the latch only holds auto-launch; SteamVR appearing clears it as a new run. `StopRespawnedRuntime` removed; the recovery circuit (two per 10 minutes) stays.
- **Tests:** `SteamVrExitCoordinatorTests`, `November26IncidentReplayTests` (recorded sequence: one recovery, no SteamVR stop). **Commit:** `316525f`.

### LIFE-005 · Never stop a SteamVR that is still starting
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-019, HW-025)
- **Root cause:** `LaunchSteamVr` stopped every SteamVR process that was not fully healthy before launching, so a starting SteamVR (vrstartup, or vrserver before its compositor) was killed as a "zombie" by a tray / hotkey / voice start or the auto-launch; the auto-launch's restart could hit Steam Link's SteamVR on a stale Meta classification.
- **Correction:** `SteamVrLaunchPolicy` — starting SteamVR (vrstartup, vrserver younger than 60 s or of unreadable age) is left alone; Steam Link evidence prevents restarts and leftover cleanup; only old leftovers are stopped; observe-only skips stops; every decision traced.
- **Tests:** `SteamVrStartupReliabilityTests` (9). **Commit:** `316525f`.

### LIFE-006 · Only SteamVR started during the current Meta stream is "SteamVR over Meta Link"
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-021, HW-026)
- **Root cause:** Steam Link → Air Link with Steam Link's SteamVR still closing armed the exit watch; when that SteamVR finished exiting, the OVRService drop ended the new Air Link session (scenario 10.1). Also: a recovery could run with PreventDash preferred but the registry value off (Dash would return by itself), or while Steam Link owned the session; and the first compositor-less poll stopped vrserver, which also hit a compositor crash-restart.
- **Correction:** observed arming refuses a vrserver that started more than 10 s before the Meta stream was first seen; recovery requires PreventDashLaunch actually set and no Steam Link evidence; compositor-less stop after 3 polls.
- **Tests:** `SteamVrExitCoordinatorTests` (+4), `November26IncidentReplayTests` (+2, including a control that reproduces the drop without the age check). **Commit:** `316525f`.

### SVC-003 · Automatic restarts never start a stopped OVRService
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED (logic) · HW pending (HW-020)
- **Root cause:** the sleep-resume restart used `Restart()`, which starts a stopped service.
- **Correction:** `RestartIfRunning(reason)` under the single-flight gate; PowerWatchService uses it.
- **Tests:** none on the host (ServiceController); one status check in the tested gate. **Commit:** `778f49b`.

### SES-003 · SteamVR alone is not a PCVR session
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HW pending (HW-027)
- **Root cause:** any healthy SteamVR counted as a live session: automatic headset ADB (and apply-on-connect for a Quest on a charging cable), overlay closing, a "Connected" announcement and a "PCVR session ended" toast for SteamVR without a headset; Air Link dropping with SteamVR still running was announced as a new connection.
- **Correction:** `PcvrSessionEffects` — SteamVR without Steam Link / Meta Link / Virtual Desktop evidence is Unconfirmed (no connect actions), confirmed later runs them once, a confirmed session ending into SteamVR-only ends normally, an unconfirmed one ends quietly; the audio planner leaves defaults alone for it.
- **Limitation:** Steam Link sessions whose audio stays on the PC are never confirmed (no announcements, overlay closing or automatic ADB for them).
- **Tests:** `PcvrSessionModelTests` (+5), `ProviderAudioPlannerTests` (+1). **Commit:** `d06e144`.

### HELPER-001 · Session-helper launch reliability, no duplicate start
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED (decision logic) · HW pending (HW-028)
- **Root cause:** "The operation has timed out." is the pipe-connect `TimeoutException`: the request was not delivered. The helper served one client at a time on a single pipe instance and re-armed only after answering; connect and reply timeouts were 800 ms; a reply arriving after 800 ms would have triggered the fallback after the helper had started SteamVR (duplicate start); the cold-start wait was unbounded in total.
- **Correction:** up to 4 pipe instances with per-client tasks and a 5 s request read limit; connect 2 s, PING reply 1 s, launch reply 10 s, startup budget 8 s; outcomes Ok / NotDelivered / RejectedByHelper / Unconfirmed; the Explorer-token fallback only after NotDelivered or RejectedByHelper; no second start after Unconfirmed; vrstartup.exe only if nothing started.
- **Not verified:** the pipe itself was not exercised (same pipe name as the installed tray). **Tests:** `SteamVrStartNotificationTests`. **Commit:** `10e8809`.

### NOTE-001 · Start notifications: severity and wording
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HW pending (HW-028)
- **Root cause:** keyword classification made "helper send failed" an error although SteamVR started; phrases repeated; "Will restart OVRService" appeared even for Steam Link.
- **Correction:** `SteamVrStartSummary` — fallback start = success with "Warning:" (fixed phrase), raw helper text in the log only, one setup line, OVRService sentence only when Dash is blocked, Meta Link streams and Steam Link does not own the session.
- **Tests:** `SteamVrStartNotificationTests` (14, through the production classifier). **Commit:** `10e8809`.

### PERSIST-001 · Report overrides that stay in effect with the tray closed
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED (report) · EVIDENCE NEEDED
- **Finding:** shaky visuals with the tray closed are not attributed to the tray. What can persist: Meta Link encoder registry overrides (every Meta Link session, not Steam Link), headset debug properties the tray applied (until reboot, every provider), PreventDash / CoreChannel / OpenXR. ODT settings end with OVRService.
- **Correction:** `PersistentOverrideReport` in support bundles (`persistent-overrides.txt`), read-only.
- **Required evidence:** a support bundle and the provider in use from a shaky session. **Acceptance:** report matches the registry and `getprop`. **Next step:** compare with a session after Reset live ADB overrides and Link defaults. **Commit:** `356b4ad`.

OXR-005 (automatic OpenXR switch only for the runtime rendering a live session) is in [13-OPENXR-AND-STEAMVR.md](13-OPENXR-AND-STEAMVR.md).

## Watcher inventory (Phase 4 review)

| Watcher | Purpose | Active when | Cadence | Mutations | Stops on |
| --- | --- | --- | --- | --- | --- |
| LinkSessionWatchService | Session tracking, connect / end actions | Always | 30 s idle, 12 s in a session | None itself; triggers ADB session, overlay close, announcements, audio restore (confirmed sessions only) | Exit (first step) |
| DashToSteamVrService session timer | PreventDash auto-launch, post-recovery latch, arming | PreventDash preferred or set | 5 s | SteamVR launch (auto), OpenXR → SteamVR | Exit (drain), PreventDash off |
| DashToSteamVrService exit watch | SteamVR exit over Meta Link | Only while Watching | 5 s | Leftover stop (bounded), OVRService recovery (bounded) | Exit, disarm |
| AudioSwitchWatcher | VR / desktop audio | Auto-switch on | 30 s idle, 5 s latched | Windows defaults (owned roles only) | Exit (owned restore), setting off |
| SteamLinkAssistService | OpenXR nudge for Steam Link | Always | 30 s / 12 s | OpenXR (its own switch, restored after) | Exit (first step) |
| HeadsetWatchService | Automatic headset ADB | Confirmed PCVR session only | Session-gated | Headset settings (thermal-gated) | Session end, exit |
| PowerWatchService | Power plan, resume restart | Settings on | Timer + resume event | Power plan, OVRService restart only if running | Exit (first step) |
| ProcessWatcherService | Game profiles | Auto-apply profiles on | Poll | Profile apply | Exit (first step) |
| Overlay companion | SteamVR dashboard overlay, frame timing | Performance page toggle only | 1 s UI refresh while visible | None (read-only telemetry) | Page unload, toggle, exit, SteamVR quit (acknowledged) |

No watcher subscribes twice (timers are created once per service); observe-only gates every automatic mutation; none starts SteamVR except the PreventDash auto-launch.

## Overlay companion review (Phase 4)

Started only from the Performance page toggle; attaches only when vrserver is already running (it never starts SteamVR; a sub-second race between the check and `OpenVR.Init` remains); acknowledges SteamVR's quit request and exits, so it does not hold SteamVR open; stopped on page unload, toggle and tray exit (quit line, then a bounded kill); never restarted automatically; loads SteamVR's own openvr_api.dll. It shows a dashboard overlay tab in SteamVR's dashboard and forwards frame timing; it is not involved in any recovery. No interference found. If vrserver crashes the companion keeps running until the tray stops it (harmless).

## Process and window lifecycle (P0, 2026-11-28)

Investigation: [../investigations/2026-11-28-duplicate-main-windows.md](../investigations/2026-11-28-duplicate-main-windows.md).

### WIN-001 · One main window per tray
- **Priority / Status:** P0 · AUTOMATED TESTS PASSED · HW pending (HW-029)
- **Root cause:** window openers checked `w is null || !w.IsLoaded`; IsLoaded is false while a window is still being built, and building the main window pumps messages, so a click or second launch during it built another window and orphaned the first (ten hidden main windows found in the installed tray). An orphan's Closed handler could also clear the reference to the current window.
- **Correction:** `Tray/SingleWindowSlot.cs` for the main, About, Profiles, Link, Audio, Power, Hot keys, Voice commands and notification history windows.
- **Tests:** `SingleWindowSlotTests` (8, real windows and HWND count). **Commit:** `cd96c64`.

### INST-001 · Primary-instance ownership and abandoned-mutex takeover
- **Priority / Status:** P0 · AUTOMATED TESTS PASSED · HW pending (HW-029)
- **Audit:** main tray one per machine (Global mutex taken before watchers start, shared by installed and development builds, elevated owner blocks unelevated launches); elevation hand-off without recursion; helper and overlay with their own mutexes; no restart loops.
- **Defect:** an abandoned mutex (owner crashed, another handle open) refused every later start.
- **Correction:** `Services/SingleInstanceGuard.cs`, used by `App.TryTakeSingleInstance`.
- **Tests:** `SingleInstanceGuardTests` (5, real child processes). **Commit:** `38958fd`.

