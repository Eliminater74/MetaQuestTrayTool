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
