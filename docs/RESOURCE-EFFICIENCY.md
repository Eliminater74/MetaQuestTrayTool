# Resource efficiency and modular architecture

**Status:** authoritative architecture for every current and future feature. Written 2026-11-30 on `experimental`.
The module lifecycle foundation and the shared PC telemetry collector described here are implemented on `experimental`
with automated tests (RES-004, RES-005); everything marked *planned* is design only. Tracking:
[TODO/18-SECURITY-AND-RELIABILITY.md](TODO/18-SECURITY-AND-RELIABILITY.md#resource-use-tray-runs-all-day).

> **Large feature set, small resource footprint.** Meta Quest Tray Tool runs all day next to VR games. It may become
> one of the most capable PCVR management applications, but never one of the heaviest. Only essential services stay
> active; everything optional costs (close to) nothing until someone uses it, and gives back what it took when they stop.

Contents: [Engineering rules](#permanent-engineering-rules) · [Audit](#audit-of-the-current-tray-2026-11-30) ·
[Baseline](#measured-baseline) · [Targets](#proposed-targets-not-results) · [Measurement](#measurement-procedure) ·
[Core and modules](#lightweight-core-and-optional-modules) · [Module lifecycle](#module-lifecycle) ·
[Execution model](#execution-model-in-process-or-companion-process) · [Shared telemetry](#shared-telemetry) ·
[Resource profiles](#application-resource-profiles-planned) · [Cleanup rules](#cleanup-rules) ·
[PCVR safety](#pcvr-session-safety) · [Lite and Full](#lite-and-full-from-one-codebase) ·
[Regression tests](#resource-regression-tests) · [Remaining work](#remaining-migration-work)

## Permanent engineering rules

These apply to every change (also stated in `CLAUDE.md` and `CONTRIBUTING.md` on all three branches):

1. Do not introduce unnecessary always-running services.
2. Do not duplicate hardware or performance monitoring: use the shared collector.
3. Do not initialize unused optional features at startup.
4. Do not continuously render hidden VR interfaces.
5. Do not make continuous or unnecessary AI requests.
6. Do not introduce heavyweight dependencies without justification (state it in the commit).
7. Do not retain unbounded telemetry history or caches.
8. Do not create unnecessary permanent companion processes.
9. Release module-owned resources when a module becomes inactive.
10. Measure significant resource changes before declaring an optimization successful; say when a saving is only by
    construction.
11. Preserve the lightweight core architecture.
12. Keep optional features independent of administrator privileges wherever possible; optional modules never run in,
    or load code into, the elevated tray unless they need Administrator, and then only through the privileged bridge's
    allowlist ([PRIVILEGED-BRIDGE.md](PRIVILEGED-BRIDGE.md)).

Not allowed as "optimizations": forcing garbage collections, trimming the working set to make Task Manager look
smaller, removing working functionality, or suspending safety monitoring because a game is running.

## Audit of the current tray (2026-11-30)

Source audit of `experimental` at `7c7e778` plus this change. Classes: **1** essential, always active · **2** essential
only during a PCVR session · **3** optional, user-enabled · **4** on demand · **5** suitable for suspension · **6** suitable
for complete unloading or process exit.

### Always-running watchers (DispatcherTimers on the UI thread)

| Component | Cadence (idle → active) | Work per tick | Class | Notes |
| --- | --- | --- | --- | --- |
| `ProcessWatcherService` (game profiles) | 45 s → 5 s | full process snapshot | 1 when profiles exist | Stopped when automatic profiles are off. Candidate: one shared process snapshot (PFVR-002) |
| `LinkSessionWatchService` | 30 s → 12 s | Meta Link session probe | 1 | Session detection; never suspended |
| `SteamLinkAssistService` | 30 s → 12 s | Steam Link session probe | 1 | Session-safety automation |
| `DashToSteamVrService` | 30 s session timer; 5 s exit watch while active; 2 s one-shot | process checks | 3 | Only while PreventDashLaunch / SteamVR exit watch is in use |
| `PowerWatchService` | 30 s → 12 s + `SystemEvents.PowerModeChanged` | power plan / resume | 1 | Resume handling protects OVRService |
| `AudioSwitchWatcher` | 30 s → 5 s | audio endpoints | 3 | Timer stopped while audio auto-switch is off |
| `HeadsetWatchService` | 45 s → 12 s | ADB device list | 3 | Wireless retry every 45 s; timed pause supported |
| `UpdateWatchService` | 1 h | interval check, rare HTTPS call | 1 | Bounded, cheap |
| `MonitorSleepService` | event-driven | — | 3 | Windows layer created only when turned on |
| Status / Info pages | 12 s while visible | snapshots | 4 | Stop when hidden |
| Performance page | user-chosen 2–10 s while monitoring and visible | shared PC collector | 4 | Migrated to the shared collector (this change) |

All watchers use `IdleCadence` (Quiet 30 s, HeavyIdle 45 s, Watching 12 s, Active 5 s); none was found spinning faster
than its documented interval.

### Other always-present resources

| Component | Resource | Class | Notes |
| --- | --- | --- | --- |
| Tray icon, settings, logging | UI thread, `app.log` (rotates at ~5 MiB) | 1 | Bounded |
| Single-instance mutex + "show window" event | one wait | 1 | **Changed:** was a thread-pool thread waking twice a second forever; now a registered wait with no wake-ups |
| Privileged bridge (SEC-010, `experimental`) | 4 pipe instances, async waits (no blocked threads) | 3 (default on) | Serves reads; changes off by default |
| Session helper process (elevated tray only) | second process, ~16 MB private, 0 % CPU idle (measured) | 1 while elevated | Candidate class 6: start on first unelevated launch instead of at startup (needs a design for the first launch's latency) |
| Hot keys | `RegisterHotKey` | 3 | Cheap |
| Voice commands | System.Speech recognizer | 3 | Heavy when on; created only when enabled |
| Headset announcer | TTS | 3 | Only when enabled |
| Overlay companion | separate process, OpenVR | 4 / 6 | Explicitly enabled from Performance; releases the native session on SteamVR exit and waits for SteamVR to return |
| Main window (`MainShellWindow`) | full WPF tree of every page | 4 → retained | **Hidden, not closed**, after the first open (P0 fix WIN-001 depends on one window). Candidate: release the window after a long hidden period (RES-008) — needs a single-window design review first |

### Startup work (main tray, in order)

Settings load → installation-folder check (SEC-013, ~0.1 s measured on a 692-entry install) → hands-free hand-over →
ADB discovery → background CPU/GPU lease recovery (SEC-006) → OVRService status → Meta runtime compatibility (files and
registry only) → OpenXR preference sync → OVRService boot preference (may run `sc.exe`) → GPU description → **Oculus
Debug Tool CLI: headset list and ASW mode (two processes, up to 8 s each, on the UI thread, log only)** → optional
OVRService start, global baseline, power plan → tray icon → watchers → hot keys, voice, announcer → update watcher →
Steam Link assist → monitor sleep → session watcher → Dash watch → bridge → session helper (elevated) → start-up update
check → HDR policy → optional Meta Horizon Link.

Findings:

- **The ODT CLI probes delay the tray icon** when the Debug Tool is installed (two synchronous processes, log output
  only). Deferring them is RES-008; not changed here because the global baseline that follows may run ODT commands and
  two CLI instances must not overlap without a review.
- Both start-up hand-overs (UAC elevation, SEC-013 step-down) **used to run the whole exit sequence** (session-helper
  step ~4 s, Meta exit, power plan) although nothing had started; they now only release the single-instance lock.
- Every service object is constructed in `App`'s constructor. The watchers' constructors create their timers stopped
  and the bridge creates its endpoint only in `Start()`; the other constructors were not audited one by one. New
  optional services follow the module lifecycle instead of eager construction.

### Duplicate monitoring found

| Signal | Collected by | Status |
| --- | --- | --- |
| PC GPU via `nvidia-smi` | Performance page timer, benchmark (one probe per second each, could overlap) | **Shared collector** (this change): one probe at a time, benchmark reuses a sample ≤ 0.5 s old |
| Process lists | process watcher, Dash → SteamVR, Link probe, PCVR Ready, Meta probe, overlay close | Each disposes its `Process` objects. One shared snapshot is PFVR-002 / RES-008 |
| Link / session state | Link session watcher, Steam Link assist, PCVR Ready, status pages | `RuntimeSnapshotService` (3 s cache) for the UI; watchers still probe on their own |

## Measured baseline

Measured with [`scripts/Measure-TrayResources.ps1`](../scripts/Measure-TrayResources.ps1) (read-only) against the
owner's **installed v1.3.0-experimental.1** tray that was already running. Nothing was started, stopped or changed.

| | Value |
| --- | --- |
| Date | 2026-11-30, 16:12–16:19 local |
| PC | AMD Ryzen 7 5700X (8 cores / 16 threads), 96 GB RAM, NVIDIA GeForce RTX 4070 SUPER, Windows 11 build 26320 |
| State | Tray elevated (logon task), running since 10:36; OVRServer running; SteamVR not running; main-window state and PCVR session state not recorded (assumed desktop idle, not verified) |
| Method | 180 s, one sample every 5 s (35 samples); CPU = Δ process CPU time / Δ wall time / 16 logical processors |

| Process | Avg CPU (machine) | Peak CPU (machine) | Avg CPU (one core) | Private | Working set | Threads | Handles |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Tray (elevated) | **0.063 %** | 0.505 % | 1.0 % | 138.7 MB (flat) | 198.2 MB | 23–26 | 1,265 → 1,330 |
| Session helper | 0.000 % | 0.000 % | 0 % | 16.0 MB | 51.1 MB | 10–12 | 321 (flat) |

Additional readings of the tray's handle count: 1,230 (start of the session), 1,352 / 1,369 / 1,382 / 1,380 at 20 s
intervals (16:18–16:19). Private memory stayed at 138.7 MB throughout. **Observation, not a diagnosis:** the handle count
drifts upward while idle (~150 over ~35 minutes); every process-snapshot site disposes its `Process` objects, so the
cause is unknown. RES-006 investigates it with a handle-type breakdown and the 8-hour soak (RES-003).

Not measured (and not claimed): startup duration and time to tray icon, the main window open, an active PCVR session,
Bridge Control, the overlay companion, GPU and VRAM use, disk and network activity, repeated open/close cycles, shutdown,
and this change's build (it was not launched; the installed tray holds the single-instance lock). **No resource
improvement from this change has been measured**; the ones listed are by construction.

## Proposed targets (not results)

Starting goals; to be adjusted from measurements on at least two hardware tiers (PFVR-009). The measured idle CPU above
already meets the first one on this PC; memory does not.

| Target | Goal | Measured so far |
| --- | --- | --- |
| Idle CPU, desktop | < 0.5 % of total CPU (average) | 0.063 % (one 3-minute sample) |
| Background CPU during PCVR | < 1 % of total CPU (average) | not measured |
| Private memory, minimal mode | ~50–100 MB, subject to .NET/WPF overhead | 138.7 MB (normal mode, window possibly opened earlier) |
| GPU | ~0 while no graphics interface needs it | not measured |
| VR rendering | none while the VR module is inactive or hidden | no VR module exists |
| AI | no request while AI is disabled | no AI module exists |
| Companion processes | none persistent unless needed | session helper (elevated only) |
| Timers for disabled features | none | audio, process, Dash watchers stop when off |
| History and caches | bounded | logs, telemetry ring (120), monitor history (180) bounded |
| Handles / memory over 8 h | no continuing growth | handle drift observed (RES-006) |

A single Task Manager screenshot is not a benchmark: use the procedure below.

## Measurement procedure

1. Use the installed build or one development build from its own `publish\dev-*` folder (never two trays: the second
   one exits). Note the Windows build, CPU, GPU, RAM, headset, streaming provider and tray version.
2. Let the tray settle for 5 minutes after start. Do not move the mouse over the tray menu during idle runs.
3. Run, from a normal PowerShell (elevated only for I/O counters of an elevated tray):
   `.\scripts\Measure-TrayResources.ps1 -DurationSeconds 1800 -IntervalSeconds 5 -OutputCsv <file>`.
4. Scenarios (one run each; repeat runs that matter three times and report the median):

   | Scenario | How |
   | --- | --- |
   | Minimal idle | automatic profiles, audio switching, voice, announcer, hot keys, bridge off; window never opened |
   | Normal idle | your usual settings; window never opened |
   | Main window open / closed | open the window on Status, wait 5 min, close it, measure 30 min |
   | Active PCVR session | Link or Air Link session with a game running (start it yourself) |
   | Bridge Control open | Service & Startup → *Open Bridge Control (unelevated)* |
   | Overlay companion | Performance → Start PureFusion VR with SteamVR running; measure both selected and hidden headset tab states |
   | Observe Only | Troubleshooting → Observe Only on |
   | Shutdown | time from *Exit* to process end (app.log shows each step's time) |
   | Open/close cycles | open and close the main window 50 times; compare handles and private memory before and after |

5. Startup: `app.log` timestamps from "started" to the tray icon line, cold and warm.
6. GPU / VRAM: Task Manager's per-process GPU columns or PresentMon (PFVR-009); record that the method is approximate.
7. Report average and peak CPU, private memory at start and end, threads, handles, GDI/USER objects and child
   processes; never a single run, never a screenshot alone. Results go to the table above with their date and setup.

Automated runs never launch the owner's PCVR software or interrupt a session; hardware runs are HW-037.

## Lightweight core and optional modules

**Core** (always present, kept small): tray lifecycle and icon, configuration ownership, session detection, essential
safety policies (thermal guard, Observe Only, session restrictions, service cooldowns, update safeguards), module
management, required IPC (single instance, session helper, bridge), basic notifications, essential update checking.

**Optional or on-demand** (each a module, an on-demand service or a companion process): privileged backend operations
(bridge), VR interface rendering, SteamVR and native Meta integration, hardware analysis, detailed performance
monitoring, PCVR Doctor, headset resource optimization, game library, virtual desktop capture, AI provider adapters,
AI diagnostic analysis, local AI inference, voice interaction, future streaming engines.

Separate assemblies are a packaging decision, not an optimization: what counts is what is initialized, activated and
held. The lifecycle code below is WPF-free and lives in the tray for now (`Services/Modules`); it moves to its own
library (the PFVR-025 extraction path) when the first out-of-process module needs it, not before.

### PCVR Game Library

The Experimental library serves both front ends with cached inventory, one session manager, and the existing
process watcher. It does the initial inventory read in the background and defers forced rescans while a managed
game or recovery holds the configuration. The shared inventory requests no artwork. Dashboard pages request
bounded data through the existing companion and only while that view is active. No additional resident process,
GPU collector, or continuous capture is needed. Starting Steam uses the normal storefront client.

The journal is loaded once per tray instance for status reads. Disk writes are tied to applying the Windows plan,
recording a changed process identity, or clearing recovery. The temporary plan adds only bounded Windows power
queries around preparation and restoration, with no gameplay power polling. Active-game process observation
still costs a sample from the shared watcher. Measure CPU, memory, wake-ups, and in-game impact before treating
this implementation as evidence that the resource targets are met. See [PFVR-024](TODO/PUREFUSION-VR/TESTING-AND-HARDWARE-ACCEPTANCE.md)
and [HW-037](research/HARDWARE-ACCEPTANCE.md#hw-037--module-lifecycle-and-idle-resources-p2).

A December 5 host fixture loaded the desktop WPF library and laid out 200 synthetic entries without starting the
tray, Steam, or a headset session. First construction and layout took 235 ms. Including 120 re-layouts, the fixture
used 250 ms of process CPU and its working set moved from 49.2 to 76.8 MiB. These measurements describe the
isolated WPF fixture. The installed tray, SteamVR dashboard, and active PCVR resource targets still require HW-037
and PFVR-024 evidence.

### VR Desktop Phase 1

Windows Graphics Capture and D3D11 live in the existing unelevated companion. One visible grant owns a
two-frame WGC pool, reusable intermediate and presentation textures, and a graphics context. Captured pixels stay
on the GPU. The page caps acquisition and presentation, drops superseded frames and releases the session,
its textures and the floating overlay on teardown. The tray status timer reads memory only while its page is
visible. This path uses the existing dashboard process, pipe and telemetry service.

On 2026-12-05, 10,000 hidden-player ticks allocated zero bytes on their test thread and created no capture
resources. In an unelevated native generated-window fixture on Windows 11 build 26320, the Low preset
composited 11.5 FPS over 2.5 seconds. The test process used 16.2% of one logical CPU and grew by 5.09 MiB
of private bytes over that sample. The window animation, WPF and test runner were in the same process.
Nominal capture and presentation texture data was about 4 MiB. The fixture verified texture reuse and release.
These readings cover Windows capture plus Direct3D composition, with SteamVR and a headset absent.
Measure installed idle and loaded gameplay, actual GPU allocations, VR presentation and headset end-to-end
latency under PFVR-024/HW-037. [Method and presets](VR-DESKTOP.md#quality-and-measurement)

### VR workspaces

Up to four captures share one D3D11 device, context and shader pipeline in the existing companion. A memory
reservation admits each capture and resize before allocating textures. Presets enforce 128, 224 or 384 MiB
of estimated texture storage and 30, 50 or 90 aggregate FPS. A selected panel gets priority. Optional adaptive
mode reduces secondary resolution and refresh under estimated allocation or DXGI budget pressure. A hidden panel
releases its capture pool and textures. Closing the last capture releases the shared graphics device.
[Budget and scheduling](VR-WORKSPACES.md#graphics-and-budgets)

### Physical monitors

Monitor capture shares the same four panel slots, adapter, immediate context, renderer and Gaming, Balanced
and Productivity ceilings. Full-resolution frame pools and a bounded fallback copy count toward admission.
Shader-readable frames can use a smaller reusable intermediate. The estimate describes application texture
reservations. DXGI local process memory includes other allocations and can be higher. Full monitor topology
queries occur on demand and at a bounded cadence while a monitor is live. Closing the last capture releases
its GPU resources. The generated 4K and 720p texture fixture measured 85.5 MiB of budget reservations and
90.9 MiB of DXGI local process usage. [Monitor budgets and validation](VR-WORKSPACES.md#evidence-and-remaining-work)

## Module lifecycle

Implemented: `OnDemandModuleHost` and `IOnDemandModule` in
[`src/MetaQuestTrayTool/Services/Modules/OnDemandModule.cs`](../src/MetaQuestTrayTool/Services/Modules/OnDemandModule.cs).

```
            Acquire (first lease)                         Release (last lease)
Inactive ─────────────────────► Activating ─► Active ─────────────────────────► Deactivating ─► Inactive
   ▲   availability fails ─► Unavailable        │ Suspend(reason) ─► Suspended ─ Resume ─┘
   │   activation throws ─► Faulted (holds nothing; retried on the next request after 30 s)
   └── Enabled = false ─► Disabled (never activates, leases kept) · Dispose ─► Disposed
```

- **A module** implements `Activate(lifetime)` (acquire timers, processes, handles, subscriptions; quick) and
  `Deactivate()` (release all of it; idempotent, bounded). It never calls back into its host.
- **The host** owns exactly one instance, serializes transitions, activates on the first consumer lease, releases
  when the last lease is disposed, honours *Disabled* and *Suspended*, cancels the lifetime token on release, records
  activations, failures and the reason, and raises state changes outside its lock.
- **Failures** never loop: a failed activation releases what it took, is reported once and retried only on a new
  request after the delay.
- **The registry** (`App.Modules`) lists every module for the support bundle (`Module:` lines) and releases them at
  exit.
- **Not built** (on purpose): reflection-based plugin discovery, dynamic loading of third-party DLLs, a dependency
  injection container, an asynchronous state machine. Add them only when a real module needs them.
- **States not used yet:** a separate *Ready* (initialized but not active) — no module needs a costly one-time
  initialization separate from activation; add it with the first one that does.

## Execution model: in process or companion process

| Kind of module | Model | Why |
| --- | --- | --- |
| Small managed features (watchers, pages, collectors) | In-process module, lazy construction, explicit activation | Cheap; unloading is not needed when nothing is held |
| Managed features with large one-time state | In-process, released on deactivation; collectible `AssemblyLoadContext` only if measured worthwhile | WPF, native dependencies, static state and event subscriptions often keep an ALC alive; do not assume unloading works |
| VR rendering, virtual desktop capture, heavy diagnostics, local AI inference, media processing, streaming engines | **Companion process**, started on demand, exits when not needed | The OS reclaims everything at exit; crashes stay isolated; native libraries stay out of the tray |

Companion processes: started only when needed; one owner (the module that started them); approved, authenticated IPC
(the bridge for privileged requests, the verified overlay pipe pattern for telemetry, SEC-012); never more than one per
purpose (named mutex, as the overlay companion does); bounded shutdown (ask, wait, then end only the owned process,
never a tree by name); no restart loops. **They run unelevated**: an elevated tray starts them on the shell's token
(as it does for the overlay companion), and they reach Administrator-only operations only through the bridge. No module
is given administrative rights because it is convenient, and no third-party DLL is ever loaded into the elevated tray.

## Shared telemetry

Implemented: `SharedTelemetryHub`
([`Services/Modules/SharedTelemetryHub.cs`](../src/MetaQuestTrayTool/Services/Modules/SharedTelemetryHub.cs)), first
instance `App.Telemetry` (PC GPU through `nvidia-smi`).

- **One collector per source, many consumers.** Consumers subscribe with the interval they need; the collector runs at
  the shortest requested interval (clamped 1–60 s) and slows down again when the most demanding consumer leaves.
- **No consumers, no collection:** no timer, no thread, no process (the collector module is *Inactive*).
- **One sample at a time;** a tick that finds a sample running is skipped. One-off readers (`SampleNow(maxAge)`) reuse
  a recent result instead of probing again.
- **Bounded:** a 120-snapshot ring; consumers keep their own bounded views (the Performance page's 120-point chart, the
  monitor's 180 points).
- **Honest:** what cannot be measured stays *unavailable* (`TelemetryMetric.Unavailable`), never zero or estimated
  without saying so.
- **Consumers today:** Performance page (while monitoring and visible), benchmark. **Planned consumers:** VR menus,
  PCVR Doctor, automatic tuning, hardware analyzer, headset resource analyzer, AI analysis, performance history.
- **Planned sources** (each its own collector on the same hub type, only when someone consumes it): CPU utilization
  and temperatures, GPU temperature and VRAM beyond `nvidia-smi`, system memory, frame timing (the overlay companion's
  SteamVR timing, TEL-008), encode and streaming latency, network metrics, headset battery, temperature and memory (ADB,
  gated by the existing session policy), active runtime, provider and game, driver and firmware versions. Only
  measurements that can be collected and verified are exposed.
- **Adaptive collection** beyond the interval rule (for example "higher frequency only during a session") is a
  consumer decision: a consumer asks for a shorter interval while it needs it. No high-frequency engine was built.

## Application resource profiles (planned)

Designed, **not exposed**: there is no setting and no UI, because only one module uses the lifecycle so far and a
switch would have nothing meaningful to change (RES-007). These are about this application's own resources — not
headset, game, Air Link Stability or rendering presets.

| Profile | Behaviour |
| --- | --- |
| Minimal | Essential tray functions and safety only; optional modules inactive unless explicitly requested |
| Balanced (default) | Normal functionality; modules activate on demand and release when unused |
| PCVR Performance | During an active PCVR session, `Suspend` modules whose work is not needed (hidden VR panels, background analysis, idle collectors); keep session detection, safety, Observe Only, user-requested monitoring and active VR interfaces |
| Full Experience | Selected modules stay ready (no first-use latency); the UI states the extra resources |

Mechanism in place: `Enabled` (Minimal), lease-driven activation (Balanced), `Suspend` / `Resume` (PCVR Performance).
Expose the profiles when at least the VR menu and one analysis module use the lifecycle, with measurements (HW-037).

## Cleanup rules

When a module becomes inactive or disabled it must: cancel its background work (the lifetime token is cancelled for
it), stop owned timers, unsubscribe from events it subscribed to, dispose native handles, graphics resources and
capture sessions, close network connections it opened, stop the companion processes it owns (bounded), clear or bound
caches, drop retained references, and make sure nothing restarts by itself (only a new lease activates it again).
Repeated activation and deactivation must not grow resources (tested for the host with 200 cycles; measured on hardware
by HW-037). No forced garbage collection, no working-set trimming (a regression test forbids both).

## PCVR session safety

Resource management never weakens: PCVR connection detection, active-session restrictions, Observe Only, game-profile
ownership, the bridge's security and cooldowns, update safeguards, the monitor-sleep lifecycle, ADB work that a feature
actively needs, recovery logic, the thermal guard, or a VR interface the user opened. Important monitoring is not
suspended because a game runs. This work concerns the tray's own consumption only: it never ends SteamVR, Meta
services, headset processes or other applications (headset optimization is a separate, future feature:
[HEADSET-RESOURCE-OPTIMIZATION.md](TODO/PUREFUSION-VR/HEADSET-RESOURCE-OPTIMIZATION.md)).

## Lite and Full from one codebase

Both free and open source, one codebase, no artificial restrictions or monetization (edition matrix:
[PRODUCT-AND-ARCHITECTURE.md](TODO/PUREFUSION-VR/PRODUCT-AND-ARCHITECTURE.md#editions-one-codebase-two-install-presets)).
**Lite:** essential tray management, PCVR profiles, basic monitoring, connection and recovery, minimal optional-module
activation. **Full:** interactive VR menus, extended hardware analysis, virtual desktop, advanced diagnostics, game
library, optional BYOK AI, later modules. A Full user enables only what they use; an enabled but unused module costs
what an inactive module costs. Distribution options to decide later: one installer with a module choice page (preferred:
nothing duplicated), optional module downloads, or two presets of the same build. No separate public installers now.

## Resource regression tests

Deterministic (in CI): `ModuleLifecycleTests` (lazy start, first/last consumer, 200 cycles leave nothing, disable,
suspend/resume, failure and delayed retry, unavailable, dispose, 64 parallel consumers, registry; shared collector with
no subscribers, one collector for many consumers, adaptive and clamped intervals, single flight, reuse, bounded
history, failing sampler or consumer, one owner of the GPU probe), `ResourceRegressionTests` (no polling listener, no
forced GC or working-set trimming, no sub-second background timers outside a reviewed list, quiet start cadences, no AI
or VR renderer packages in the core). Future modules add: disabled module creates no timer, disabled AI makes no
network request (fake HTTP handler), companion processes never duplicate, shutdown within its bound.

Measured CPU and memory checks are **hardware acceptance** (HW-037), not CI: CI machines vary too much for absolute
thresholds. If a measured check is ever automated, it compares runs on the same machine with a documented tolerance.

## Remaining migration work

| Item | What | Status |
| --- | --- | --- |
| RES-001 | 30-minute idle runs with and without a session, current build | partly measured (3-minute sample of the installed build) |
| RES-003 | 8-hour soak with sessions; handles, GDI, timers, log size | PLANNED |
| RES-006 | Idle handle-count drift | PLANNED (observed) |
| RES-007 | Application resource profiles in the UI | PLANNED (mechanism exists) |
| RES-008 | Defer ODT startup probes; one shared process snapshot; release the hidden main window after a long idle period; start the session helper on first use | PLANNED |
| PFVR-002 | Session state as the single source of truth (removes duplicate session probes) | PLANNED |
| — | Move headset ADB telemetry, SteamVR frame timing and the status pages onto shared collectors | PLANNED |
