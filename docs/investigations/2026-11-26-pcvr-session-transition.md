# Incident: PCVR session transition, 2026-11-26 (Steam Link → Meta Air Link)

Sanitized report (Phase 3, 2026-11-28). The headset serial that appeared in the original log is not reproduced; the
log itself is not committed. Status: **code corrected and covered by deterministic replay tests; not yet accepted on
hardware** (HW-019…HW-024).

## Summary

During one evening session the developer used Steam Link, then Meta Air Link with SteamVR. The tray stopped
OVRService three times, stopped SteamVR processes 38 times (counted per process, including respawns) and switched
audio to the wrong endpoints. The Air Link session was ended by the tray's own recovery, and the developer could not
establish a working PCVR connection. Every defect that produced this sequence is present unchanged in the released
v1.1.37 and v1.2.0-beta.1 builds and in `main` before Phase 3 (checked against the tags).

## Timeline (local time, from the developer's log)

| Time | Event |
| --- | --- |
| 18:08:41 / 18:08:42 | OVRService stopped and started (1 s apart — not the SteamVR-exit path, which holds 10 s; source not in the log) |
| 18:12:25 | SteamVR exit watch armed |
| 18:12:31 | Steam Link / SteamVR session detected; Steam Streaming devices saved as the desktop fallback; audio switched to Oculus Virtual Audio |
| 18:12:34 | Steam Link connection announced |
| 18:16:31 | Session fingerprint changed while live; transport field changed wireless → wired; another connection logged |
| 18:16:34 | Duplicate connection announcement |
| 18:16:55 / 18:16:58 | SteamVR drop suspected; audio restored to Steam Streaming devices |
| 18:17:05 | SteamVR exit recovery requested |
| 18:17:25 | Steam Link session ended |
| 18:17:26 / 18:17:36 | OVRService stopped / started |
| 18:17:55 | Active Meta Air Link session detected |
| 18:18:04 | Audio switched to Oculus devices |
| 18:18:42 | SteamVR exit watch armed again |
| 18:18:43 – 18:19:08 | 5 + 7 + 5 + 8 + 5 + 1 SteamVR processes stopped ("Steam respawned SteamVR after you exited — holding off until Quest Home") |
| 18:19:18 | SteamVR exit recovery requested; audio restored to Steam Streaming devices |
| 18:19:29 | OVRService stopped; SteamVR exit watch armed while the recovery was running |
| 18:19:31 | The active Air Link session went idle |
| 18:19:39 | OVRService started |
| 18:19:40 – 18:19:51 | 2 + 1 + 4 SteamVR processes stopped |
| 18:20:07 | Another SteamVR exit recovery; Meta Air Link session ended |
| 18:20:16 / 18:20:27 | OVRService stopped / started |
| 18:20:27 | "Meta Quest Tray Tool exiting without owned-session cleanup (code 0)" |
| 18:20:43 | Recovery completion message |
| 18:20:44 / 18:20:49 | "Meta Link idle suspected after SteamVR exit" |

Recoveries took 20–31 s from request to start although the hold is 10 s: the service's own stop and start waits.

## Services involved

`DashToSteamVrService` (PreventDash auto-launch, SteamVR exit watch, post-exit latch), `OculusRuntimeService`
(`RestartForLinkDrop`), `LinkSessionWatchService`, `LinkConnectionProbeService`, `AudioSwitchWatcher` /
`AudioDeviceService`, `HeadsetAnnouncerService`, `SessionRecoverService`, `SessionFlightRecorder`, `LogService`,
`SessionHelperHost`, `App.OnExit`.

## Root causes established from source (confirmed)

| # | Defect | Evidence in source | Item |
| --- | --- | --- | --- |
| 1 | The exit watch armed for **any** SteamVR process while PreventDashLaunch was preferred, so a Steam Link session armed it (18:12:25) and its end triggered an OVRService drop with no Meta stream to drop (18:17:05) | `SyncSteamVrExitWatch`, called at the start of every Meta Link poll | LIFE-001 |
| 2 | The post-recovery latch cleared only after three consecutive polls without a Meta stream. Air Link reconnected right after OVRService came back, so the latch never cleared, and it stopped SteamVR on every 6 s poll while Air Link streamed (18:18:43 …) | `PollAuto`: the respawn stop ran before the Meta check, with no expiry or bound | LIFE-002 |
| 3 | The re-armed exit watch treated the tray's own stops as a SteamVR exit and started another OVRService drop, which ended the working Air Link session (18:19:18 → 18:19:31); it also re-armed during that recovery (18:19:29), producing a third drop (18:20:07) | `PollSteamVrExit` counted "gone" polls after its own stops; arming had no recovery check | LIFE-003 |
| 4 | Any fingerprint change during a live session ran the full connect path: the Steam Link fingerprint included Meta DeviceCache fields, so a DeviceCache change logged and announced a second connection (18:16:31/34) | `BuildFingerprint` + `Poll` in `LinkSessionWatchService` | SES-001 |
| 5 | The desktop fallback was captured after Steam Link had already switched Windows to its Steam Streaming endpoints, which the filter did not exclude | `CaptureCurrentAsFallback` excluded only Meta/Oculus-like names | AUDIO-002 |
| 6 | VR audio targets ignored the provider: with no device saved, the tray picked Oculus Virtual Audio during Steam Link | `ApplyVrDevices` auto-pick | AUDIO-001 |
| 7 | Cancelling a recovery during the 10 s hold (tray exit) left OVRService stopped; nothing waited for the recovery at exit | `RestartForLinkDrop` threw after the stop; `Dispose` only cancelled | SVC-002, EXIT-001 |
| 8 | The headset serial was written inside fingerprints and banners; only labeled values were redacted; `session-trace.log` was written unredacted | `LogService.RedactSensitiveData`, `SessionFlightRecorder.AppendFile` | LOG-001 |

## Hypotheses (not confirmed)

- **18:20:27 exit line.** That message is printed only by the session helper or by a second tray instance; the
  18:20:44/49 lines come from DispatcherTimer polls that need the main tray's dispatcher, so the main tray kept
  running (confirmed). Which of the two processes exited is not in the log; the helper is more likely. Lines are now
  tagged with the process (EXIT-003).
- **Air Link reconnect timing.** The replay assumes Air Link resumed about 4 s after OVRService came back (18:17:40);
  the Link session watcher's 30 s idle cadence reported it at 18:17:55. This is the only modeling assumption and it
  is consistent with the latch never seeing three idle polls.
- **Who restarted SteamVR at 18:18:42.** The developer (or a game, or Steam) starting SteamVR over Air Link; the
  tray cannot tell. The new rules treat SteamVR started during a live Meta stream as a deliberate run.
- **18:16:31 transport change.** Most likely a USB charging cable or a DeviceCache refresh changing Meta's
  `isUsingAirLink` while Steam Link streamed; harmless once metadata is not treated as a connection.
- **18:08:41/42.** A 1 s stop/start does not match the recovery path; possibly a manual restart, Recover PCVR, a
  resume restart or another tool. The session trace's caller field would tell; not in the extracted lines.

## Installed release vs development tree

The same code was in v1.1.37, v1.2.0-beta.1 and `main` at `d3d6f22` for causes 1–8 (checked by reading the tags).
Phase 2 changes (process identity filter on SteamVR stops, thermal guard) did not change this behavior.

## Corrections (local commits, not pushed)

| Commit | Change |
| --- | --- |
| `72752ac` | `SteamVrExitCoordinator`: arming only for SteamVR over a live Meta stream; recovery only when SteamVR exits while Meta still streams; one recovery at a time; at most 2 automatic recoveries per 10 min; bounded latch (90 s, deliberate relaunch respected, at most 2 respawn stops, then circuit open); Steam Link evidence leaves SteamVR alone |
| `a8e28d3` | OVRService single-flight gate; `OvrLinkDropSequence` with ownership rules and restoration on cancel; durations logged |
| `9baaf1a` | `PcvrSessionState` / `PcvrSessionTracker`: provider, runtime and transport separated; metadata changes are not connections; provider handoffs confirmed over two polls; announcements once per session generation |
| `1eb35b8` | Provider-aware audio; streaming endpoints never stored as fallback; owned-role restore; re-target on handoff |
| `ae72772` | Exit drains a running recovery (bounded) and stops watchers first; logging never blocks a worker on the UI thread; helper / second-instance lines tagged |
| `1d63e7a` | Identifier registry: serials replaced by per-run tokens everywhere in logs, trace and exports |
| `243bfde` | Troubleshooting Mode — Observe Only |
| `12a7f2c` | Trusted serial registered before the first log line |

## Regression tests

- `November26IncidentReplayTests` — a transcription of the released rules replayed on the logged sequence reproduces
  the three recoveries (18:17:05, ~18:19:17, ~18:20:05), the five stop bursts during Air Link, the arm during
  recovery #2 and the late latch clear; the new coordinator on the same input recovers once, never stops SteamVR
  while Meta streams and opens the circuit after two stops; without the old interference it keeps the Air Link
  session and recovers once at the real exit; Steam Link ↔ Air Link switches never intervene.
- `SteamVrExitCoordinatorTests` (33), `OvrLinkDropSequenceTests` (9), `ServiceMutationGateTests` (3),
  `PcvrSessionModelTests` (27, including the 18:16:31 fingerprint change), `ProviderAudioPlannerTests` (32,
  including the audio sequence), `ShutdownCoordinationTests` (4), `DiagnosticPrivacyTests` (13),
  `ObserveOnlyModeTests` (4). Fake clocks, no sleeps, isolated data directory, no hardware.

## Remaining hardware acceptance

HW-019 (SteamVR over Meta Link / Air Link exit and relaunch), HW-020 (exit during a recovery), HW-021 (Steam Link ↔
Air Link handoffs), HW-022 (provider-aware audio and desktop restore), HW-023 (shutdown timing and process tags),
HW-024 (observe-only). Scripts: [docs/research/HARDWARE-ACCEPTANCE.md](../research/HARDWARE-ACCEPTANCE.md).

## Phase 4 follow-up (2026-11-28)

An independent review of the Phase 3 corrections found that the same outcome could still be reached:

- **Steam Link → Air Link with Steam Link's SteamVR still closing** armed the exit watch over the new Air Link stream; the old SteamVR's exit then dropped the new session. Fixed: only a SteamVR started during the current Meta stream arms (LIFE-006); `SameSequenceWithoutTheAgeCheck_WouldHaveDroppedTheNewSession` reproduces the drop without the fix.
- **SteamVR appearing after a recovery** was still stopped up to twice (a deliberate relaunch or Steam Link). Fixed: never stopped (LIFE-004).
- **A starting SteamVR** could be killed by any start request as a "zombie". Fixed: `SteamVrLaunchPolicy` (LIFE-005).
- **SteamVR alone** counted as a PCVR session (ADB, overlays, announcements, toasts). Fixed: unconfirmed until a provider is evident (SES-003).
- Also: automatic OpenXR switch during live sessions (OXR-005), resume restart of a stopped OVRService (SVC-003), the session-helper connect timeout and duplicate-start risk (HELPER-001), start notification severity (NOTE-001), and a persistent-override report for "shaky visuals with the tray closed" (PERSIST-001, evidence needed; not attributed to the tray).

Commits: `316525f`, `778f49b`, `10e8809`, `356b4ad`, `d06e144`, `2ca0c18`. Remaining hardware acceptance adds HW-025…HW-028.

