# Automatic monitor sleep during PCVR ("PCVR Display Management")

Date: 2026-11-29. Tracking: WIN-009 (implementation), HW-032 (hardware acceptance). Not released; built on v1.2.2 (`1f24c53`).

## Why

Windows Mixed Reality turns the physical monitors off while the headset is in use, and normal keyboard or mouse input wakes them. Most PCVR software leaves the monitors lit for the whole session. This optional feature asks Windows to put the monitors into their normal power-saving state during a **confirmed** PCVR session, without interrupting rendering, streaming, audio, desktop operation or the PC itself.

## Audit findings that shaped the design

- **One session source.** `LinkSessionWatchService` already turns probes into session effects (`Connect`, `Confirmed`, `Handoff`, `Ended`, `QuietEnd`, `Unconfirmed`) on the UI thread and notifies audio, headset ADB and the announcer. The feature is one more listener there: no second detector, no polling loop.
- **What "confirmed" means today.** Meta Link counts only with the probe's *streaming* signal (`MetaLinkStreaming`); Meta DeviceCache auto-connect, USB presence and ADB alone do not. Steam Link counts only when SteamVR runs **and** Steam Streaming is the Windows default playback device; SteamVR alone is `SteamVrUnconfirmed`. These rules come from the session-reliability work (d06e144, 1990f10).
- **Virtual Desktop is not offered.** The probe classifies a Virtual Desktop "session" whenever `VirtualDesktop.Streamer`, `.Server` or `.Service` runs. The Streamer is usually resident, so this is not proof of a stream. **ALVR is not offered** because there is no live ALVR session detection (only the library-level editor). The UI says so instead of advertising them.
- **Lifecycle hooks.** Suspend and resume come from the existing `PowerWatchService` (`SystemEvents.PowerModeChanged`), which now also forwards *Suspend*. There was no lock/unlock handling and no display-power or execution-state code anywhere in the app.
- **Observe Only** is `AutomationPolicy.Allows(action, description)`; a new `AutomaticAction.DisplayPowerManagement` covers turning monitors off and acquiring the keep-awake request. Restoring what the tray changed (waking displays it turned off, releasing its request) is never suspended, as for every other action.
- **Exit** already runs under the per-step `ShutdownWatchdog`; the feature gets its own bounded step.

## Windows APIs selected

| Need | API | Why |
| --- | --- | --- |
| Monitors off | `PostMessage(own hidden window, WM_SYSCOMMAND, SC_MONITORPOWER, 2)` → `DefWindowProc` | Documented power-off of the display. Posted to the tray's own window, not broadcast and not sent, so it cannot block on other programs. |
| Observed display state | `RegisterPowerSettingNotification(GUID_CONSOLE_DISPLAY_STATE)` | Windows reports off / on / dimmed for the console display. This is the only basis for "displays off" or "displays on" in logs and UI. |
| Wake | one non-continuous `SetThreadExecutionState(ES_DISPLAY_REQUIRED)` + `SC_MONITORPOWER` (-1) | Documented ways to turn the display on. No keyboard or mouse input is injected. Verified against the display-state report; if Windows does not confirm within 5 s, the log says so and asks for a key press. |
| Desktop input | `GetLastInputInfo` | System idle time; no hooks, no keystrokes, no coordinates. |
| Keep the PC awake | `PowerCreateRequest` + `PowerSetRequest(PowerRequestSystemRequired)` | A handle owned by the tray, visible in `powercfg /requests` as "Meta Quest Tray Tool: PCVR session active". Never display-required. Released with `PowerClearRequest` + `CloseHandle`; Windows drops it if the process ends, so a crash leaves nothing behind. |
| Lock / unlock | `WTSRegisterSessionNotification` (this session) | Cancels pending sleep while locked; unlocking counts as desktop use. |

The hidden window is a WPF `HwndSource` (`WS_POPUP`, tool window, never shown), created on the UI thread **only when the feature is first turned on**. None of the calls need administrator rights, change power plans or display timeouts, touch adapters, topology, refresh rates or resolutions, lock the workstation, or persist after exit. The tray's elevation is not used and not required.

**Not chosen:** a black full-screen window (not power saving), `HWND_BROADCAST` (blocks on every window; reserve as a fallback if hardware testing shows the targeted post is ignored), `SendInput` / hooks for wake or idle detection, changing the Windows display timeout, `ES_CONTINUOUS` thread state (thread-affine and easy to leak).

## Behaviour

State model (`MonitorSleepCoordinator`, single-threaded, fake-clock testable): Disabled → WaitingForSession → DelayPending → SleepRequested → DisplaysOff → DesktopActive → (SleepRequested …), plus SessionNotSelected, KeptOnByAnotherApp, Suspended, ObserveOnly and Failed. The host (`MonitorSleepService`) arms one dispatcher timer for the coordinator's next deadline only.

1. **Confirmed session of a selected transport** → keep-awake request (if enabled) and the delay starts. A disconnect, deselected transport, lock or suspend cancels it; a provider handoff re-evaluates it; duplicate events are ignored.
2. **Delay ends** → if desktop input happened in the last 10 s (and the delay is not "Immediately"), wait until 10 s without input. Then post the power-off.
3. **Windows reports off** within 5 s → DisplaysOff. No report → "did not report the displays off", no retry this session. Already off → recognised without waiting.
4. **Displays come back on:**
   - with desktop input after the power-off → DesktopActive. Nothing is re-requested immediately; with *return to sleep* on, the next request waits for the configured inactivity time (re-checked against the idle time, so more input pushes it out); with it off, the monitors stay on for the session.
   - without desktop input → another program or the driver wants them on: KeptOnByAnotherApp, logged as a warning, no more requests this session.
5. **Session ends** → pending work cancelled, keep-awake released, and, if the tray's power-off is still in effect and *wake when PCVR disconnects* is on, a wake request that is verified like the power-off.
6. **Tray exit** (watchdog step "restore display management", 10 s) → the same cleanup as a session end. A tray restart during a session starts a fresh delay from the watcher's first confirmed observation.

Guards: at most 50 power-off requests per session; every native failure moves to Failed (no retry); Observe Only leaves monitors on and logs "would"; unknown idle time never triggers a return to sleep.

## Settings

`AppSettings.DisplaySleep` (`DisplaySleepSettings`), plain `int` / `bool` so an older build ignores the section rather than failing to load it:

| Setting | Default | Choices |
| --- | --- | --- |
| `Enabled` | `false` (new and existing users) | — |
| `DelaySeconds` | 30 | 0, 15, 30, 60, 120, 300, 600 |
| `ReturnToSleepAfterInactivity` / `InactivitySeconds` | `true` / 120 | 60, 120, 300, 600 |
| `WakeWhenSessionEnds` | `true` | — |
| `KeepComputerAwake` | `true` | — |
| `MetaAirLink`, `MetaWiredLink`, `SteamLink` | `true` | A Meta Link of unknown transport counts only when both Meta options are on |

Values outside the choices snap to the nearest one on load and import (the import review lists the correction). UI: **Power Options → PCVR Display Management** with tooltips, accessible names, live status, and the transport and hardware limitations in the page text.

## Decisions outside the brief (disclosed)

- **"Allow normal mouse and keyboard wake-up" is not a switch.** Windows always wakes the display on input and the tray never undoes it; a switch that could disable it would create the wake/sleep fight the brief forbids. The page states the behaviour instead.
- **Inactivity interval** (1, 2, 5, 10 minutes, default 2) was added because *return to sleep after inactivity* needs a duration.
- **10-second desktop-use guard** when a non-zero delay ends, so a user still at the desk is not interrupted.
- **Keep-awake applies only while the feature is on**, so existing users see no new power request.
- **Provider handoff while asleep keeps the monitors off**; a handoff to a deselected transport wakes displays the tray turned off.

## Known limitations

- `SC_MONITORPOWER` affects the console display as a whole: **all monitors together**, no per-monitor control. Behaviour of USB display adapters (the owner's j5create), docks, OLED panels, HDMI-CEC TVs and virtual display drivers is not verified; some may drop out of the topology while asleep. The tray never reconfigures displays.
- **Desktop viewing from inside the headset** (SteamVR desktop, Meta Link desktop, Virtual Desktop) while the monitors are off is not verified. Desktop duplication may pause for powered-down outputs on some drivers.
- `GetLastInputInfo` counts **any** input to the session, including input injected by other programs (VR desktop overlays, Steam Input desktop configurations). Such input can wake the monitors and postpones return to sleep. Physical input cannot be told apart, so the tray errs towards leaving the monitors on.
- Programs that periodically request the display (video players, some games) can turn the monitors back on; the tray reports it and stops for that session rather than fighting.
- Whether the targeted `SC_MONITORPOWER` post is honoured on every driver is unverified; the display-state report makes a refusal visible.
- Session detection limits carry over: if the tray does not see a streaming Meta Link (it logged only "auto-connect / not streaming" during the owner's 2026-11-29 Air Link test), the monitors stay on.

## Validation

- `MonitorSleepCoordinatorTests` (fake platform and clock): disabled default, each delay, immediate mode, delay change, feature off, transport eligibility (incl. unknown Meta transport), ADB/USB-only, SteamVR-only, DeviceCache auto-connect and Virtual Desktop rejection, cancellation, duplicates, handoffs (selected, deselected, while asleep), desktop-input wake without re-sleep, return to sleep with pushed-out deadline, return-to-sleep off, wake without input, desktop-use guard, unknown idle time, request cap, verification and unverifiable mode, already-off displays, dimmed reports, session-end wake and its verification, exit cleanup, restart, suspend/resume, lock/unlock, native failures, keep-awake ownership, Observe Only (including restoration while it is on).
- `DisplaySleepSettingsTests`: defaults, v1.2.2 migration, round trip, primitive-only settings (downgrade safety), snapping and import correction, labels, support summary, and source checks that the session watcher, power watcher and exit path call the service and that the Windows layer uses no blocking, hooking, injecting, continuous or display-required calls.
- `PowerOptionsLayoutTests` (WPF, real page XAML): section, controls, tooltips, accessible names, offered transports, layout at 480 px and 900 px.
- Full suite and builds: see the WIN-009 entry and the commit message. **No real monitor was turned off during development; nothing here is hardware-verified.** HW-032 lists the hardware checks.
