# What's new

This page catches the wiki up from the older v1.1.18-era guide to the latest stable release, **v1.2.2**. v1.1.37, v1.2.0-beta.1 and v1.2.1 installs update to it in-app.

Download: [v1.2.2 installer](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.2/MetaQuestTrayTool-Setup-1.2.2.exe)

Full history: [CHANGELOG.md](https://github.com/Eliminater74/MetaQuestTrayTool/blob/main/CHANGELOG.md)

## Latest stable release: v1.2.2

- Setup closes any running `adb.exe` before it installs or uninstalls, so installing by hand over an existing copy no longer stops with an access-denied error on `platform-tools\adb.exe`. Other tools' ADB servers are closed too and restart when next used.
- The v1.2.1 Exit fix is confirmed on hardware.

## v1.2.1

- **Air Link Stability (Workaround)** global preset (Global defaults → Global preset) for Air Link shaking or judder: H.264, sliced encoding On, encode width 2912, dynamic bitrate up to 150 Mbps, automatic bitrate, ASW off. It writes and verifies the Link registry and offers an OVRService restart when no VR session is running; then reconnect Air Link. It eliminated the shaking on the owner's Quest 3 system; it is a workaround, not a guaranteed fix. Choose another preset to go back.
- Quest Link codec and sliced encoding gain **H.264 (explicit, HEVC = 0)** and **On (NumSlices = 5)**.
- **Exit always completes.** A deadlock with the normal-user session helper could hold Exit forever; it is fixed, and every exit step has a time limit.
- Steam Link ↔ Air Link handling no longer stops OVRService or SteamVR unexpectedly, audio follows the streaming provider, and each session is announced once.
- One tray process and one main window.
- Performance page: headset CPU/GPU readings, network and USB connection checks, SteamVR frame timing through the overlay companion.
- Imported settings cannot run commands until you review them.
- Known issue: on Meta Horizon Link 210.0.0.99.541, `OculusDebugToolCLI` can fail with `0xC0000409` when SS / ASW / FOV are applied; Quest Link registry settings are not affected.

## Previous public beta: v1.2.0-beta.1

Community-test build.

- Custom notification windows replace the startup Windows balloon. Modern windows are on by default. The Windows balloon remains the logged fallback.
- Quick controls are on the tray menu. Exit uses the same shutdown path as the other Exit commands.
- When stop-on-exit is enabled, Exit closes the installed Meta Horizon Link client before stopping OVRService. GitHub issue #27 stays open until that is confirmed on a machine.
- Experimental GPU level 7 and 144/207 Hz stay off unless opted in. Hardware acceptance is still open. No page edits ALVR or posts Pyrowave.

## Previous stable installer: v1.1.37

v1.1.37 makes headset ADB on demand so the tray can sit in the notification area without touching the shared ADB server:

- No ADB at startup, and no background polling while no PCVR session is active.
- Air Link, wired Link, Steam Link / SteamVR, and Virtual Desktop are still detected without ADB. Automatic headset ADB starts only after that session is confirmed.
- When the session ends, this app stops its ADB commands. It does not run `adb kill-server`.
- Phones, TVs, emulators, and other ADB apps are not disconnected. The old default-on **VR headsets only** sweep is retired, even if a saved settings file still had it enabled.
- The Headset page shows an idle message until you click **Check ADB now** or use another headset action.
- **Pause ADB** suppresses automatic session ADB. **Resume** waits for a PCVR session.

## v1.1.36

v1.1.36 addresses issue #19 on the existing Link and tray settings:

- Encode resolution width includes **4128**. Values outside the preset list still apply.
- Video codec is **Default / Meta controlled**, **H.264**, or **H.265 / HEVC**. HEVC writes `HEVC=1`. H.264 removes that override. No `HEVC=0` value is written, because that DWORD was not observed.
- Sliced encoding is **Default / Meta controlled** or **Disabled** (`NumSlices=1`, observed Off in ODT). Enabled is not offered.
- Tray Tool can **open Meta Horizon Link when the tray starts**. Off by default. It uses the existing unelevated launch path.
- Tray Tool can **temporarily disable Windows HDR** while the app is running and restore only the displays it changed. Off by default. Displays that were already off stay off.
- Older `PreferHevc` and `DisableSlicedEncoding` settings still load.

## Previous release: v1.1.35

v1.1.35 is a diagnostics and safer-startup release for the open Meta Link freeze report (issue #12):

- A bounded **session flight recorder** logs Link fingerprint changes, ADB reconnects, and mutating Link/ODT/OVRService/profile/audio/power actions only (not every poll)
- Events go to `%AppData%\MetaQuestTrayTool\session-trace.log`, `[TRACE]` lines in `app.log`, and the Info support ZIP
- The recorder never writes Link, ODT, ADB, or OVRService state
- Startup Link auto-apply skips the registry write if the high-bitrate preflight read fails
- Source audit found no proven compositor freeze; ADB reconnect can still re-apply globals during a live Meta Link session

Physical Quest 3 reproduction is still required. This release does not claim the freeze is fixed.

v1.1.34 already completed high-bitrate startup protection on the Quest Link path. Startup auto-apply preserves both:

- fixed Link bitrate values above the old 500 Mbps preset ceiling
- Dynamic Bitrate Max (`DBRMax`) values above that old ceiling

If your saved tray baseline is still an old 500 Mbps value but Oculus Debug Tool already has a higher value such as 960 Mbps, startup no longer silently lowers it. If you explicitly saved a high value in the tray, that saved value remains the source of truth.

## Quest Link and streamer detection

Recent releases added and hardened:

- Quest Link bitrate presets through **960 Mbps**
- independent preservation for fixed bitrate and DBRMax during startup apply
- **Read live registry** on the Quest Link page without accidentally saving or applying the values it just read
- registry write verification with mismatch reporting
- custom Quest Link values that stay custom instead of snapping visually to a preset
- saved Quest Link presets that remain editable while Steam Link / SteamVR or Virtual Desktop is the active streamer
- better active Meta Link detection so live Link evidence wins over stale or idle `DeviceCache.json` entries
- clearer skipped-write logging when the current streamer owns its own bitrate path

Use [[Quest-Link]] for the controls and [[Quest-Link-vs-Steam-Link]] for the transport split.

## Screenshots, recording, and headset diagnostics

The app now has three screenshot paths:

- **Take screenshot**: tries Quest Link / Air Link mirror capture first, then falls back to ADB
- **Take Quest Link mirror screenshot**: uses Meta's `OculusMirror.exe`; no ADB required, but Link must be actively streaming
- **Take headset screenshot (ADB)**: uses the trusted Quest ADB path

Headset recording and diagnostic additions include:

- Start / Stop recording controls
- **Stop & download latest recording** into `%AppData%\MetaQuestTrayTool\captures\`
- stabilization checks before downloading a just-stopped recording
- capture bitrate presets up to 40 Mbps
- 10-second runtime performance samples from headset logcat
- performance logcat that starts at the headset's current timestamp instead of clearing history
- parsing for current VrRuntime / OVRPlugin metrics even when FPS text is absent

See [[Screenshots-and-Videos]] and [[Headset-ADB]].

## Headset ADB controls

Recent Headset page work added:

- trusted headset selection shared across USB and wireless ADB
- independent CPU and GPU levels
- model-aware refresh-rate options
- Dynamic FFR versus Fixed FFR controls
- guarded experimental rendering controls
- Reset live ADB overrides for documented defaults
- Pause ADB until resume, or for two hours. v1.1.37 retired the separate VR-headsets-only disconnect.

ADB props are runtime headset overrides. Most reset when the Quest reboots; leave apply-on-connect enabled if you want the tray to reapply them.

## HotKeys, voice, and announcements

Recent control updates added:

- reachable, scrollable HotKey editing
- default smart screenshot and ADB screenshot hotkeys
- bindable Quest Link mirror screenshot, Open Debug Tool, Open SteamVR Home, Recover PCVR, audio, OpenXR, overlay, GPU preset, and Exit actions
- matching custom voice phrases for those actions
- separate headset announcement toggles for HotKey results, voice command results, screenshot confirmations, manual action results, headset/ADB results, and experimental launch results
- selectable Windows TTS voice for headset announcements and voice confirmations
- expanded headset speech for profile apply/restore, transport, OpenXR runtime, audio routing, SteamVR start/exit, and PCVR recovery

Configure these before going into VR. An elevated tray cannot be clicked from SteamVR.

## SteamVR, OpenXR, audio, and startup

Recent Steam-first PCVR updates include:

- Start SteamVR from the tray, Status page, Service & Startup, hotkey, or voice without enabling PreventDashLaunch
- on-demand SteamVR Home launch
- PreventDashLaunch path that blocks Meta Dash through registry only, without killing Meta processes
- optional 10-second OVRService hold after SteamVR exits so Link can drop cleanly back toward Quest Home
- Steam Link assist that switches OpenXR to SteamVR while Steam Link / SteamVR is active
- separate 64-bit and 32-bit OpenXR registry diagnostics
- audio switching that avoids stealing desktop speakers just because Meta virtual audio exists
- manual-at-boot OVRService control so Meta does not pop at Windows sign-in

See [[Dash-to-SteamVR]], [[Service-and-Startup]], and [[Audio-and-Power]].

## Updates, diagnostics, and release safety

The app now has stronger maintenance and support tooling:

- private, revalidated in-app updater downloads
- release `Setup.exe` SHA-256 sidecar files
- installer size/hash checks before launching an update
- update cleanup that only stops this app's bundled ADB copy
- CodeQL and Dependabot coverage in hosted GitHub checks
- locked restore and release packaging checks
- coverage gate raised to 8%
- sanitized support ZIP export, including `session-trace.log`
- persistent read-only Meta runtime compatibility checks
- nonblocking Status/Info/tray probes
- shared runtime snapshots to avoid repeated expensive probes
- bounded service/startup/power command runners
- safer session-helper ownership, shutdown, and repair diagnostics
- durable settings/profile saves with `.bak` and `.bak2` recovery after power loss

Use [[Troubleshooting]] when something does not apply, and include the sanitized diagnostics when opening an issue.

## Still needs physical confirmation

Local tests and CI are green for the public release, but some behavior depends on Meta runtime, firmware, headset model, and the active stream. The current open physical checks are:

- issue #12 Meta Link freeze after minutes of play (use `session-trace.log` / support ZIP from v1.1.35+)
- whether this PC's GPU driver treats DisplayConfig advanced color as the Windows HDR toggle (v1.1.36)
- an explicit Meta registry DWORD that forces H.264, if one exists (v1.1.36 deletes `HEVC` instead)
- DBR enabled with DBRMax 960
- active-stream bitrate adoption after reconnect or OVRService restart
- headset recording finalization on current firmware
- performance sample fields emitted by current firmware/apps
- Mobile ASW and legacy HUD/capture behavior
- wireless ADB, screenshots, headset announcements, and reset-defaults flows on physical hardware

These are validation limits, not hidden extra setup steps.
