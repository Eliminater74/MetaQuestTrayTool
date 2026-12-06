# Physical hardware acceptance

Nothing in this file has been run on a headset by the implementation agent. Host-side tests do not check these boxes.

## Pending

- Quest 3, Quest 3S, Quest 2, Quest Pro, Quest 1 over USB ADB and wireless ADB.
- Confirm automatic ADB still waits for a PCVR session and does not disconnect unrelated Android devices.
- Confirm the shared ADB server is not killed when a session ends.
- Quest Link, Air Link, Steam Link, Virtual Desktop, stock ALVR, and Quest3-Pyrowave coexistence. Confirm SteamVR-over-Link is not labeled as the Steam Link app.
- Standard GPU levels 0–4 still apply and read back.
- Experimental GPU level 7 on a Quest 3 only: property readback, VrApi GPU level, actual GPU clock, battery temperature, and restore of the previous property. Confirm Quest 3S refuses it. Confirm the session watch restores the GPU property when battery temperature rises to the application gate during play, when the watch is cancelled, and when the tray exits. Confirm a crash leaves a lease that the next start restores. Confirm the watch does not poll while no override is active, and that a GPU level set outside this app is not overwritten by a profile exit.
- Added by the 2026-11-25 audit (see [../TODO/19-TESTING-AND-HARDWARE-VALIDATION.md](../TODO/19-TESTING-AND-HARDWARE-VALIDATION.md)):
  - On a Quest 3 with no prior pin, apply level 7 and then restore. `getprop debug.oculus.gpuLevel` must print an empty line, and VrApi must show dynamic GPU levels again. Restore now writes an empty value (Meta's documented clear) instead of reporting "reboot required".
  - `dumpsys thermalservice` must contain `Thermal Status: N`. Record N during 20 minutes of load; the watch restores at N ≥ 3.
  - Turning **Experimental refresh** off and applying must restore the previous `debug.oculus.refreshRate`.
  - Check whether `/sys/class/kgsl/kgsl-3d0/devfreq/cur_freq` is readable over `adb shell` without root.
- Added by the Phase 2 review (GPU-006 / HW-016): standard CPU/GPU pins 0–4 now have the same thermal watch as level 7. Pin CPU 4 and GPU 4 from the Headset page and confirm the status line under the boxes shows the pins and a battery/thermal sample within 20 s. Confirm the pins are removed (previous value restored, or cleared when it was unset) when Android thermal status reaches 3, when battery temperature reaches 45 °C, when USB ADB is unplugged (on reconnect), and when the tray exits. Confirm "Apply when headset connects" does not re-pin after a thermal removal, and that **Apply to headset now** does. Confirm that while no pin is set, no `dumpsys` runs (ADB log).
- Meta documents that a pinned level overrides the one-level reduction the OS applies under severe thermal throttling. Confirm what still throttles a pinned level.
- Confirm firmware thermal limits still throttle. The 45 °C battery gate is a tray refusal on the battery reading, not GPU junction temperature, not a firmware limit, and not an established universal hardware safety limit. A missing battery reading must refuse GPU level 7.
- Standard refresh rates.
- Experimental 144 Hz and 207 Hz: requested property, property readback, effective panel rate, and restore. The host parser does not replace a headset check. Confirm the streaming app's delivered FPS separately.
- Confirm 240 Hz and `debug.oculus.forceDisplayScaling` are not written.
- Benchmark numbers against a known session. 1% lows must come from frame times, not one-second FPS samples.
- SteamVR dashboard companion (PureFusion VR Phase 1). Confirm the four dashboard pages, per-controller hover and press/release, slider drag, discrete scroll, native close/reopen, and focus release with a live game. Test single-laser fallback and record whether SteamVR routes a second laser. Verify that an elevated tray still starts an unelevated companion, and that a companion crash releases the dashboard subscription and permits a manual restart.
- ALVR preferred FPS, an existing ConstantMbps value, and an existing resolution leaf while the server is stopped, plus backup restore. A running ALVR server must not be edited. There is no override. Confirm the edit does not apply until the next ALVR start, because this tray does not restart SteamVR.
- Pyrowave SetValues for bitrate, chroma, wavelet, and resolution against a live dashboard at 127.0.0.1:8082. Confirm RestartSteamvr is not sent. Wired mode, automatic bitrate, and refresh writes are still unavailable.
- Disconnect, reconnect, and reboot recovery. Properties that cannot be cleared without reboot must say so.
- A game profile that names the already-active provider applies opted-in GPU level 7 only when the property is not already 7, and restores only the value that profile applied. A profile must not launch ALVR, Pyrowave, or SteamVR, and must not change the panel rate.
- SEC-013 protected installation and elevation (HW-036) and module lifecycle / idle resources (HW-037): see their sections below.
- An upgrade with `MetaQuestTrayTool.Overlay.exe` already running. The installer filter names that process. This audit did not run Setup over an existing installation, including a path that contains spaces.

## Phase 2 acceptance scripts (2026-11-28)

None of these has been run by the implementation agent. Each report needs: headset model, `getprop ro.build.version.incremental`, Meta Horizon Link / SteamVR versions, PC GPU and driver, connection, the app's support ZIP, and pass/fail per step. Recovery for every headset step: **Reset live ADB overrides**, or reboot the headset (debug properties do not survive a reboot).

| ID | Hardware | Preconditions | Procedure | Expected | Failure indicators |
| --- | --- | --- | --- | --- | --- |
| HW-016a Ordinary pin monitoring | Any Quest, USB ADB | Trusted headset; CPU and GPU "App default"; no `headset-property-recovery.json` | Set CPU 4 and GPU 4, **Apply to headset now**; watch the status under the boxes for 60 s | Readback 4/4 in the result; status "CPU level 4, GPU level 4 is pinned… last sample N s ago: battery X °C, Android thermal status N"; `adb shell getprop debug.oculus.cpuLevel` = 4 | No status, no sample after 40 s, or a pin written without a snapshot file |
| HW-016b Thermal event | Same | HW-016a running; a heavy standalone or Link title | Play until Android thermal status reaches 3 or battery reaches 45 °C (`adb shell dumpsys thermalservice | grep "Thermal Status"` every minute) | Within ~20 s: both pins restored (empty or the previous value), tray notification "Thermal protection…", status "…removed… blocked until you apply" | Pins remain after the trip; no notification; status still "pinned" |
| HW-016c No automatic re-pin | Same | After HW-016b, "Apply when headset connects" on | Replug USB to trigger apply-on-connect | Log: "CPU/GPU levels were not written automatically"; `getprop` empty | Pins written again automatically |
| HW-016d Explicit re-pin and exit | Same | After HW-016c | **Apply to headset now**, then exit the tray | Pins return; on exit they are restored; next start applies them automatically again (standard pins only) | Pins left after exit; or blocked after a clean exit |
| HW-003 Empty restoration | Quest 3 | `debug.oculus.gpuLevel` unset | Pin GPU 4 (or level 7), set App default, apply | `getprop debug.oculus.gpuLevel` prints an empty line; VrApi/OVR Metrics show dynamic levels | Value stays set; result says "reboot required" |
| HW-004 Numeric thermal severity | Quest 3 (and 2/3S if available) | — | `adb shell dumpsys thermalservice` idle and under load | A line `Thermal Status: N` with N 0–6; record N per minute for 20 min | Line absent (the watch then relies on battery only — report it) |
| HW-006 GPU/CPU clock telemetry | Quest 2, Pro, 3, 3S | Trusted headset | Performance → **Read headset CPU/GPU now** idle, then in a game, then on USB power vs battery | GPU clock changes with load; CPU clusters listed; utilization appears on the second read; unreadable files say "permission denied" (never 0) | A 0 MHz value; numbers that never change; a crash |
| HW-007 Levels above 4 | Quest 2, Pro, 3, 3S | Developer shell access | Not offered by the app. Manually `setprop debug.oculus.gpuLevel 5/6` and `cpuLevel 5/6/8`, read `cur_freq` and VrApi level, then clear with `''` | Record readback, clock, VrApi level, thermal status for 20 min (GPU-007 evidence) | — (data collection only) |
| HW-016e Reconnect and reboot | Any Quest | HW-016a running | Unplug USB 2 min, replug; then reboot the headset while pinned | While unplugged: status shows restoration pending, retries back off; after replug the pins are restored; after reboot the app reports the override did not survive | Retries every 20 s indefinitely; pending never clears |
| HW-017 SteamVR frame timing | SteamVR + any PCVR headset | SteamVR running with a game | Performance → **Start PureFusion VR**; then a 60 s PC benchmark | "SteamVR frame timing" shows application FPS near the game's rate (lower than display Hz when reprojecting), GPU p50/p95, reprojected %; benchmark report has a SteamVR section with a 1% low | FPS equals display Hz while reprojecting; no frames; tray loads `openvr_api.dll` (check with Process Explorer) |
| HW-017b Companion lifecycle | SteamVR | SteamVR closed | **Start PureFusion VR**, start SteamVR separately, select the tab, then quit and restart SteamVR | SteamVR starts only on explicit request. Quit releases handles and stops timing. Restart registers a fresh tab without a new companion. | SteamVR launches by itself, stays running, or shows a stale panel |
| HW-014 Overlay | SteamVR + headset | As in OVL-001 | Select PureFusion VR, exercise each page and controller, close and reopen, then minimize desktop Performance | OVL-001 behavior passes; hidden/disabled measurements remain within PFVR-009 budget; game input is undisturbed when the overlay loses focus | See OVL-001 |
| HW-012 USB classification | Any Quest + PC | — | **Check USB connection** on a USB 3 port + USB 3 cable, same port + USB 2 cable, a USB 2-only port, through a hub | SuperSpeed; USB 2.0 with "socket has a USB 3 side"; USB 2.0 without that hint; external hub count | Wrong speed; a speed shown for the wrong device |
| HW-018 Wireless | Quest + router | Air Link or Virtual Desktop | **Check network connection** with PC on Ethernet, then on Wi-Fi; headset on 5 GHz then 2.4 GHz | PC interface and speed; headset band/channel/RSSI/link speed; 2.4 GHz and subnet findings; no traffic in Wireshark | Headset values shown without ADB; PC Wi-Fi values labeled as headset |
| HW-013 Rift / Rift S | Rift CV1, Rift S | — | Tests R1–R8 in [../wiki/Rift-and-Rift-S.md](../wiki/Rift-and-Rift-S.md) | As listed there | As listed there |
| HW-009 DPI | Windows PC, 150–200 % capable monitor | Installed tray closed; optionally `METAQUESTTRAYTOOL_DATA_DIR` set | Every page at 100/125/150/175/200 % and at the minimum window size in Pure Black, Dark, Light; Headset → Advanced & Experimental Options | No clipped text, readable expander header and chevron, wrapping check boxes, themed scroll bars | Clipping, unreadable header, light scroll bars |

## Phase 3 acceptance scripts (2026-11-28)

PCVR session reliability after the November 26 incident. None has been run by the implementation agent. Attach the
support ZIP and `session-trace.log` (both redact serials now) and the tray version.

| ID | Hardware | Preconditions | Procedure | Expected | Failure indicators |
| --- | --- | --- | --- | --- | --- |
| HW-019 SteamVR over Meta Link exit | Quest, Link or Air Link, SteamVR | PreventDashLaunch on, "Restart OVRService when SteamVR exits" on | Connect Link (SteamVR auto-starts), play, quit SteamVR from its menu while Link streams | One "SteamVR exit watch armed (run #1 …)", one "SteamVR exit recovery #1", OVRService stopped about 10 s and started, headset back in Quest Home | More than one recovery; "Stopped … SteamVR process(es)" while Link streams |
| HW-019b Deliberate relaunch | Same | Right after HW-019, Air Link reconnects | Start SteamVR again from Steam or the tray during the live stream | "treating it as a new SteamVR run"; SteamVR keeps running | SteamVR stopped; another recovery |
| HW-020 Exit during recovery | Same | HW-019 recovery in its hold | Exit the tray from the tray menu within 10 s of the recovery line | Log: "recovery was running at exit … (CancelledDuringHoldRestored)"; `sc query OVRService` RUNNING | Service STOPPED after exit |
| HW-020b Busy refusal | Same | A recovery running | Oculus Service → Restart from the tray | "restart skipped: another OVRService operation … is still running" | Overlapping stop/start |
| HW-021 Provider handoffs | Quest, Steam Link, Air Link | PreventDashLaunch preference as the tester uses it | Steam Link session → end → Air Link session; then Air Link → Steam Link; plug a USB charging cable during Steam Link | No OVRService stop, no SteamVR stop by the tray; one "Connected" announcement per session; charging cable produces no new connection | "SteamVR exit recovery" after Steam Link; duplicate announcements |
| HW-022 Provider audio | Quest, Steam Link, Air Link (VD optional) | Auto-switch on, no VR device saved; note the Windows defaults | Run each provider; after each, check Windows Sound settings; once, change the default by hand during a session | Steam Link → Steam Streaming endpoints; Air Link → Oculus audio; desktop devices back afterwards; a hand-changed role is left as set | Steam Streaming stored or restored as the desktop device; Oculus audio during Steam Link |
| HW-023 Shutdown | Any PC | Tray running | Exit the tray; read the end of `app.log` | "Shutdown finished in N s"; later lines only with "[session helper pid …]" | Untagged watcher lines after the exit line |
| HW-024 Observe Only | Quest, any provider | Optionally a CPU/GPU pin applied first | Tray → Troubleshooting Mode — Observe Only, then run a session | "Observe-only: would …" lines and no changes; thermal samples continue for the pin | Any automatic change; thermal watch stops |

## Phase 4 community PCVR matrix (2026-11-28)

Use your normal PCVR routine with the development build; no special setup beyond what is listed. After the session,
**Advanced → Create support bundle** (it includes `recent-log.txt`, `session-trace.txt` and
`persistent-overrides.txt`, all with serials replaced by tokens) and note which scenarios you ran. Nothing here has
been run by the implementation agent. Recovery for any failure: exit the tray, then reconnect normally; if
OVRService is stopped, start it from the tray (Oculus Service → Start) or Windows Services.

| Scenario | IDs | Preconditions / configuration | Action | Expected | Log events to look for | Failure |
| --- | --- | --- | --- | --- | --- | --- |
| Steam Link cold start | HW-025 | Tray running, SteamVR closed | Start Steam Link in the headset | Connects normally; SteamVR not stopped or started twice | `link-session started` with provider Steam Link (or `unconfirmed`, then `confirmed`); `steamvr-launch` lines only if the tray launched it | "Stopped … SteamVR process(es)"; SteamVR restarting |
| Steam Link reconnect | HW-025 | After a Steam Link session | Disconnect, reconnect Steam Link | Reconnects; one announcement per session | `Ended`, new `started` | Duplicate announcements; OVRService stop |
| SteamVR normal exit | HW-019 | Any provider | Quit SteamVR | No repeated stops; OVRService restarted only on Meta Link with PreventDash | `RecoveryNotNeeded` or one `SteamVR exit recovery #1` | More than one recovery; stops while streaming |
| SteamVR deliberate relaunch | HW-019 | Right after quitting SteamVR | Start SteamVR again (Steam, headset or tray) | It starts and stays | `AlreadyStarting` / `treating it as a new run` | SteamVR stopped |
| Steam Link → Air Link | HW-021 | Steam Link session, SteamVR running | End Steam Link, connect Air Link | Air Link stays connected | `Not arming … already running before the Meta Link stream began`; no `BeginOvrRecovery` | Air Link drops ~10–30 s after connecting |
| Air Link → Steam Link | HW-021 | Air Link session | End Air Link, start Steam Link | Steam Link connects; no Meta action | `PCVR provider changed` or `Ended` + `started`; no `ovrservice` mutation | OVRService stopped; SteamVR stopped |
| SteamVR over Air Link | HW-026 | PreventDash on or SteamVR started by you | Air Link, then SteamVR | Provider Meta Air Link, runtime SteamVR | `runtime-changed … Meta → SteamVr` | `provider-changed` to Steam |
| SteamVR over wired Link | HW-026 | Link cable | Wired Link, then SteamVR | Provider Meta wired Link | as above with transport Usb | Transport Wireless; provider Steam |
| Steam Link audio | HW-022 | No VR device saved (or one you chose) | Steam Link session | Steam Streaming devices (or your device) | `VR audio for Steam Link` | Oculus Virtual Audio during Steam Link |
| Meta Link audio | HW-022 | As above | Air Link / wired Link session | Oculus audio (or your device) | `VR audio for Meta Link` | Steam Streaming during Meta Link |
| PCVR disconnect | HW-022 | After either session | End the session | Desktop devices return; a device you changed during the session is left | `RestoreFallback` with roles restored or skipped and why | Steam Streaming restored as desktop |
| Tray exit | HW-023 | During or after a session | Exit the tray | Clean exit; no later watcher lines except tagged helper lines | `shutdown requested`, `cleanup in progress`, `Shutdown cleanup completed` | Untagged watcher lines after the exit line; OVRService stopped |
| Passive troubleshooting | HW-024 | Tray menu → Troubleshooting Mode — Observe Only | Run a session | No automatic changes; "Observe-only: would …" lines | `ObserveOnly.On`, `Suppressed` | Any automatic change |
| SteamVR without a headset | HW-027 | Quest on a charging cable, no PCVR | Start SteamVR on the PC | Nothing automatic happens | `no headset stream is confirmed` | ADB apply, overlay close, announcement |
| Start SteamVR notification | HW-028 | Tray running | Dash → SteamVR or Start SteamVR from the tray | "Started SteamVR as the normal user"; "Warning:" only if the fallback was used | `launch detail` line only with a warning | Error toast while SteamVR started; two SteamVR starts |

## HW-029 — single tray and single main window (P0)

Exit the installed tray first (it owns the machine-wide single-instance mutex). Start the build, then while its window
is still opening: launch the exe three more times, double-click the tray icon, click it a few times. Close the window
(it hides to the tray) and open it again from the tray twice. Then run the read-only check from the repository:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Get-TrayWindowCount.ps1
```

Expected: `Main tray processes: 1`, `Session helpers: 0` or `1`, `Main windows in tray process …: 1`
(`MetaQuestTrayTool.Overlay` appears only if you enabled the overlay pipe). Failure: more than one tray process, more
than one helper, or more than one main window, visible or hidden. The installed v1.2.0-beta.1 tray showed ten.

## HW-030 — Air Link Stability (Workaround) preset (P1)

Background and expected registry values: [investigations/2026-11-29-air-link-stability-workaround.md](../investigations/2026-11-29-air-link-stability-workaround.md).
Record the headset, Horizon OS build, Meta Horizon Link version, GPU and driver, and the router / Wi-Fi band. Run the
tray elevated (as it normally starts) and ODT under the same Windows account. Snapshot command:

```powershell
.\scripts\Get-LinkRegistrySnapshot.ps1 | ConvertTo-Json -Depth 6
```

| Step | Action | Expected | Failure |
| --- | --- | --- | --- |
| 1 | Headset disconnected, ODT closed. Global defaults → Air Link Stability (Workaround) → Apply preset → Yes | Status says the Link settings were verified; the restart question appears | "could not be verified", or no question while idle and elevated |
| 2 | Snapshot | `HEVC=0`, `NumSlices=5`, `EncodeWidth=2912`, `EncodeResolutionWidth=2912`, `DBR=1`, `DBRMax=150`, `DistortionCurve=0`, `LinkSharpeningEnabled=2`; `BitrateMbps`, `DBROffsetMbps`, `MobileASWMode` absent | Any other value, or `BitrateMbps=200` |
| 3 | Open ODT, read the values, close it without changes | Video Codec H.264, Sliced Encoding On, Encode Width 2912, Dynamic Bitrate Enabled, Max 150, Encode Bitrate 0, Offset 0, Distortion Low, Sharpening Normal. Write down exactly what ODT shows for codec and sliced encoding | ODT shows Default or another value for `HEVC=0` / `NumSlices=5` |
| 4 | Answer Yes to the restart | Log: OVRService restarted; "Registry read-back still matches"; runtime settings applied again | "no longer matches" (OVRService rewrote values: record which) |
| 5 | Reconnect Air Link and play the title that shook before | Report whether shaking / judder is gone. A pass or fail on one system is a data point, not a guarantee | — |
| 6 | With Air Link connected, Global defaults → Restart OVRService… | Refused: "A VR session is active (Meta Air Link) … was not restarted"; the stream is not interrupted | OVRService restarts or the headset disconnects |
| 7 | Exit and restart the tray; then reboot Windows; snapshot each time | Same values as step 2; the log's startup Link apply shows the workaround values | `BitrateMbps=200` or deleted `HEVC` / `NumSlices` |
| 8 | During a Steam Link session, apply the preset again | "Saved … for the next Meta Link / Air Link session"; snapshot unchanged | Registry written during Steam Link |
| 9 | Start a game with a personal profile that overrides bitrate, then exit it | While it runs the profile bitrate is in the registry; after exit the workaround values return | Workaround written over the running profile, or Balanced restored at exit |
| 10 | Info → PCVR Ready → Fix all | GPU presets item is OK ("Air Link Stability (Workaround) is selected"); Link values unchanged | GPU preset replaces the workaround |
| 11 | Start the tray without elevation; apply the preset | Registry write still verifies; the restart is refused with the Administrator message | Write reported as success without matching read-back |
| 12 | Choose Balanced and apply, then restart the tray | Balanced values return (`BitrateMbps=200`, sharpening 2, the rest absent): the way back works | Workaround values remain |

### HW-030 results

**2026-11-29, owner's system:** Meta Quest 3, NVIDIA GeForce RTX 4070 SUPER, NVIDIA driver 621.40, Meta Horizon Link 210.0.0.99.541, Windows 11 Insider Beta build 26320.10022, Air Link. Development build (pre-1.2.1) from `bin`, tray elevated.

| Step | Result | Evidence |
| --- | --- | --- |
| 1 | **Pass.** Applied with no session active; read-back verified | Tray log 11:14:33: `global-preset ApplyLink … status=Verified`, codec H.264 (explicit HEVC=0), sliced on (NumSlices=5) |
| 2 | **Pass.** Registry matched the expected values | Snapshot after the tray had been force-closed: `HEVC=0`, `NumSlices=5`, `EncodeWidth=2912`, `EncodeResolutionWidth=2912`, `DBR=1`, `DBRMax=150`, `DistortionCurve=0`, `LinkSharpeningEnabled=2`; `BitrateMbps`, `DBROffsetMbps`, `MobileASWMode` absent |
| 3 | Not run | — |
| 4 | **Pass (Link settings).** Restart ran; read-back still matched | Log 11:14:41–11:14:54. The re-applied SS / ASW / FOV failed: `OculusDebugToolCLI` exited with `0xC0000409` on every apply that day, also with v1.2.0-beta.1 (a Meta CLI failure, see the 1.2.1 known issues) |
| 5 | **Pass, owner-reported.** Air Link ran without the earlier shaking while the tray was running | Owner report. The tray log for that run shows Meta DeviceCache auto-connect / not-streaming states after the preset, not a detected Air Link stream, so the stream result rests on the report |
| 6–12 | Not run | — |

The exit at the end of that run hung (EXIT-004); the registry values were unaffected. Still needed: steps 3 and 6–12, and the same run on at least one other Air Link system.

## HW-031 — Exit with the session helper running (P0)

1. Exit any running tray. Start the build the normal way (it elevates and starts the normal-user session helper).
2. Wait 20 seconds. `app.log` contains `Started session helper in … s (normal user, …)` or `Session helper already running`. Before the fix this line never appeared.
3. Exit from the tray menu. Expected within a few seconds: `Shutdown cleanup completed in N s; the tray process exits now.` and no `did not finish within` line. Task Manager shows no `MetaQuestTrayTool.exe` (tray or helper).
4. Start again, then **Start SteamVR** from the tray once. Expected: one SteamVR start, the notification says it started as the normal user, and Task Manager shows `vrserver.exe` not elevated (HW-028).

Failure: Exit takes longer than 15 s, a `did not finish within` line names a step (report it), a process remains, or SteamVR starts twice.

**Result, 2026-11-29, owner's PC, installed v1.2.1: pass (steps 1–3).** 12:20:20 `Started session helper in 2.2s (normal user, started via Explorer token (unelevated))`; 12:22:18 Exit → `[session helper pid …] Session helper exiting: the tray asked the helper to quit` → `Shutdown cleanup completed in 0.1s`; the tray restarted normally and started the helper again. No `did not finish within` line. Step 4 (SteamVR through the helper) is tracked under HW-028.

## HW-032 — automatic monitor sleep during PCVR (P2)

Feature: **Power Options → PCVR Display Management** (WIN-009; design and limits in
[investigations/2026-11-29-monitor-sleep-during-pcvr.md](../investigations/2026-11-29-monitor-sleep-during-pcvr.md)).
Record the monitors (model, connection: HDMI, DisplayPort, USB adapter or dock, OLED or not), GPU and driver, and
which steps were run. Useful evidence: the `Monitor sleep:` log lines, the Power Options status line, `display-management.txt`
in a support bundle, and `powercfg /requests` (elevated prompt) for the keep-awake request.

| Step | Action | Expected | Failure |
| --- | --- | --- | --- |
| 1 | Turn the feature on, delay 15 seconds | Status: waiting for a confirmed PCVR session | Monitors change before any session |
| 2 | Connect Meta Air Link | Log: confirmed session, sleep scheduled; `powercfg /requests` lists "Meta Quest Tray Tool: PCVR session active" under SYSTEM | Sleep scheduled for ADB, USB or SteamVR alone |
| 3 | Wait for the delay with no desktop input | All physical monitors enter their normal power saving; log: "Windows reports the displays off" | Black screen but monitors still powered, or "did not report the displays off" |
| 4 | Play in the headset for a few minutes | Rendering, audio and tracking normal | Stutter, audio drop, stream loss |
| 5 | Move the physical mouse or press a key | Monitors wake normally; log: desktop input woke the displays | No wake |
| 6 | Keep using the desktop for 30 s | Monitors stay on | Monitors turn off while in use (loop) |
| 7 | Leave the desktop idle for the return-to-sleep time | Monitors sleep again; with return to sleep off, they stay on | Never sleeps again, or sleeps early |
| 8 | Disconnect Air Link | Keep-awake request gone from `powercfg /requests`; if the monitors were asleep, they wake ("reports the displays on") | Request left behind; monitors stay dark with no log explanation |
| 9 | Use the desktop normally | Normal Windows display behavior | Anything changed (timeout, resolution, refresh rate, topology) |
| 10 | Repeat 2–9 with Steam Link | Same | SteamVR alone (no Steam Link stream) triggers sleep |
| 11 | Repeat 2–9 with wired Meta Link where available | Same | — |
| 12 | Multiple monitors | All sleep and wake together (no per-monitor control is claimed) | One stays lit, a monitor drops from the layout and does not return |
| 13 | View the desktop from inside the headset while the monitors sleep (SteamVR desktop, Meta Link desktop) | Record whether the view updates, freezes or wakes the monitors | — (record the behavior) |
| 14 | USB display adapter / dock and virtual displays (j5create, Meta virtual monitor, VD virtual display) | Record behavior per device | Device disappears and is not restored |
| 15 | Exit the tray while the monitors sleep | Exit completes; log: keep-awake released, display wake requested (and whether Windows confirmed it) | Exit hangs; monitors stay dark with no log line |
| 16 | Sleep and resume Windows during a session | No monitor request during suspend; after resume it is treated as desktop use (no immediate sleep) | Monitors turned off right after resume |
| 17 | Turn the feature off and repeat a session | No `Monitor sleep:` actions, no power request, normal display behavior | Any display or power change |

Nothing in HW-032 has been run yet.

## HW-033 — update channels and the channel-aware updater (P2)

Feature: **Tray Tool → Update channel** (REL-006) and the channel-aware Release workflow (REL-009); rules in
[UPDATE-SYSTEM.md](../UPDATE-SYSTEM.md) and [RELEASE-CHANNELS.md](../RELEASE-CHANNELS.md). Most steps need real
published releases, so they are run by the community and the owner **after** the first authorized Beta or
Experimental prerelease exists; nothing here requires installing several prereleases at once. Useful evidence: the
`Update check:` and `Update:` log lines, `updates.txt` in a support bundle, the Tray Tool status line, and
`https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest`.

| Step | Action | Expected | Failure |
| --- | --- | --- | --- |
| 1 | Install a build with the selector over v1.2.2 (or start one with v1.2.2's settings.json) | Tray Tool shows **Stable (Recommended)** selected, "Installed version: v… · <its channel>" and "Selected update channel: Stable"; settings, profiles and global configuration unchanged | Any other channel preselected; settings or profiles lost |
| 2 | Restart the tray | Stable still selected | Selection lost |
| 3 | Choose **Beta**, answer **No**, then choose Beta again and answer **Yes** | No: stays Stable. Yes: Beta selected, persists after restart, nothing downloads or installs | Channel changes without Yes; anything installs |
| 4 | Check now with Beta selected | Offers the newest Beta or Stable release newer than the installed build, labelled "(Beta)" or "(Stable)"; never an Experimental build | Experimental offered; an older or equal build offered |
| 5 | Choose **Experimental** (confirm), Check now | Offers the newest release of any channel that is newer than the installed build | Nothing offered while a newer eligible release exists |
| 6 | Accept an offered update | Download, SHA-256 check (log: matches the release checksum), settings backup in `%AppData%\MetaQuestTrayTool\update-backups`, Setup runs, the tray restarts on the new version, settings, profiles and global presets kept | Checksum or install failure; settings or profiles lost; two trays running |
| 7 | With an Experimental or Beta build installed, choose **Stable** | Notice: channel changed, installed version stays, no automatic downgrade, offer to open the Stable release page; Check now offers nothing older | Older Stable offered as an upgrade; anything installed |
| 8 | Start an update download on Beta and switch to Stable before it finishes | The download is discarded ("not eligible for the Stable channel"), nothing installs | The prerelease installs |
| 9 | During a confirmed PCVR session (Air Link or Steam Link), Check now with an update available | "A PCVR session is active … not installed"; a scheduled check shows one notification and no dialog; the session continues undisturbed; OVRService and SteamVR untouched | Setup starts; the tray closes; the stream drops |
| 10 | About and a support bundle | About shows version, build channel and selected channel; `updates.txt` and `summary.txt` show installed build, its channel and the selected channel; no tokens | Channel missing or wrong |
| 11 | Disconnect the network, Check now | "Could not check for updates … This does not mean you are up to date." | "You are on the latest version" |
| 12 | After a prerelease is published | `releases/latest` still points to the newest Stable release; the prerelease page says it is a prerelease; a v1.2.2 install's own Check for updates does not offer it | Latest changed to the prerelease; v1.2.2 offers it |
| 13 | Release workflow on that prerelease tag | Run log: channel, branch and ancestry check passed, draft created and both assets verified, `prerelease true`, `make_latest false`, "GitHub Latest did not change", "Visible to the updater's release list with both assets" | Any check skipped, Latest changed, or the release was public before its assets were verified |
| 14 | On a Stable install, run the published Beta or Experimental Setup by hand | Setup's title shows the channel, "What's new" starts with the prerelease notice; after Setup the tray asks once "Switch the update channel to Beta?" (default No); No keeps Stable and is not asked again for that version; settings and profiles kept | Channel changes without Yes; asked at every start; two installed copies |
| 15 | Compare the downloaded installer with its release | `Get-FileHash` equals the `.sha256.txt` and GitHub's digest; the installer's version resource and the installed `MetaQuestTrayTool.exe` product version are exactly the release version (no `+dev`) | Mismatch |

**Partial result, 2026-11-29 (release side only, from GitHub; nothing installed):** with
[v1.3.0-experimental.1](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.3.0-experimental.1) published, step 12 passed (Latest stays v1.2.2, the release is a prerelease, the v1.2.2
updater's rule sees nothing newer), step 13 passed (run 46343135785: ancestry, draft created and both assets verified,
`prerelease true`, `make_latest false`, Latest unchanged, visible in the public list) after the first run failed in its
pre-check (REL-014), and step 15's checksum and version part passed for the downloaded installer (the installed
`MetaQuestTrayTool.exe` part needs an install). The channel decisions of steps 4, 5 and 7 were also simulated with the
new updater code against the live API and behaved as specified, but that is not an in-app test. Steps 1–11 and 14 —
everything that runs the app — have not been run. Steps 1–3, 7, 10 and 11 can be run with a development build; the
first real Experimental-to-Experimental update needs v1.3.0-experimental.2. Development installers for all three channels were built and
inspected locally on 2026-11-29 (REL-012); none was installed.

## HW-034 — privileged bridge and unelevated control (P2)

Feature: the privileged IPC bridge (SEC-010) and its unelevated **Bridge Control** window; design, threat model and
the exact allowlist in [PRIVILEGED-BRIDGE.md](../PRIVILEGED-BRIDGE.md). Use a development build or a later
Experimental build with the default per-machine install. Steps 1–5, 9–13, 16 and 24 need no headset; 6–8 and 19–22
change real settings and are run only when the owner chooses to, with no VR session and no game running; 14, 15, 17
and 23 need a headset and a PCVR session. Useful evidence: Task
Manager → Details with the **Elevated** and **UAC virtualization**/integrity columns (or Process Explorer's
*Integrity* column), the `Privileged bridge` lines in `app.log`, the *Privileged bridge* section of `summary.txt` in a
support bundle, and Bridge Control's *Requests* box.

| Step | Action | Expected | Failure |
| --- | --- | --- | --- |
| 1 | Start the tray normally (hands-free elevation), open Service & Startup → **Open Bridge Control (unelevated)** | Bridge Control's *This window* says "not elevated", Medium integrity; Task Manager shows `MetaQuestTrayTool.exe --bridge-client` with Elevated = No | The window is elevated or High integrity |
| 2 | Look at the tray process | The tray (no `--bridge-client`) is Elevated = Yes / High; `app.log` has "Privileged bridge ready … elevated" | Tray not elevated, or no bridge line |
| 3 | In Bridge Control | "Connected — elevated backend verified (endpoint owned by Administrators)"; backend shows the tray's version, PID, High integrity | Untrusted, Refused or Unavailable while the tray runs |
| 4 | Read the operation list | All read operations available; `ApplyApprovedSetting`, `RestartRuntimeService`, `StartRuntimeService` and `StopRuntimeService` show "changes turned off" (default) with a reason; the change buttons are disabled and their tooltips say why | Changes available without opting in; missing reasons |
| 5 | Press **Refresh** and **Run rejection self-test** | Status, OVRService and OpenXR lines match the desktop pages; self-test "8 of 8 refusals as expected"; nothing changed (`app.log` has no change line) | A probe not refused; any setting or service changed |
| 6 | *(owner's choice, no VR session, no game)* Tick **Allow changes**, press **OpenXR → SteamVR…** (or Meta) and confirm | `Success (verified by the tray)`, `read back: SteamVR`; `app.log`: "OpenXR switched through the privileged bridge"; the tray menu and Status page show the new runtime | "Success" without a read-back; desktop shows the old runtime |
| 7 | Check the change | `HKLM\SOFTWARE\Khronos\OpenXR\1\ActiveRuntime` (regedit) names the selected runtime's JSON; switch back the same way and confirm the read-back again | Registry differs from the reported read-back |
| 8 | User-context check | With the same Windows account: Quest Link page still shows the same stored Link values as Bridge Control's *Stored Link values (HKCU)*. If a second Windows account exists, sign in to it with the tray elevated by the **first** account's credentials and open Bridge Control there: it must be **Refused** ("different Windows user"), never show the other account's values | Values of another account shown; a client of another account accepted |
| 9 | Exit the tray from its menu while Bridge Control is open | Bridge Control turns to "Backend unavailable" within one poll and keeps responding (buttons, Close); it does not restart the tray and shows no UAC prompt | Window freezes; a tray or UAC prompt appears |
| 10 | Start the tray with `--no-elevate` (or decline the UAC prompt) and open Bridge Control from a normal shell: `MetaQuestTrayTool.exe --bridge-client` | "Connected, but the tray is not elevated"; changes "needs an elevated tray"; pressing OpenXR → … says "not sent"; no UAC prompt at any point | A UAC prompt; a change attempted |
| 11 | Start `MetaQuestTrayTool.exe --bridge-client` a second time | Only one Bridge Control window; a second tray instance is not started | Two windows, or a second tray |
| 12 | With Bridge Control open, end the tray process in Task Manager, then start the tray again | Disconnected/Unavailable, then Connected again within about 60 s without pressing anything (or immediately with Refresh) | Never reconnects; repeated errors faster than every 5 s in `app.log` |
| 13 | Exit the tray normally | `app.log`: "Privileged bridge stopped." before the restore steps, "Shutdown cleanup completed"; no `MetaQuestTrayTool` process left except a still-open Bridge Control | Exit hangs on the bridge; a hidden process remains |
| 14 | Put the headset on, start SteamVR (Air Link → SteamVR or Steam Link), open the SteamVR desktop view and use the laser on Bridge Control: click **Refresh** and scroll | Clicks and scrolling work (unelevated window); compare with the elevated tray's main window, which SteamVR cannot drive | Bridge Control cannot be clicked either (then UIPI is not the only cause) |
| 15 | Repeat step 14 in **Meta Dash** (Quest Link desktop view), separately | Record whether Bridge Control and the elevated main window can be clicked in Meta Dash | — (record the result; Meta Dash is not assumed to behave like SteamVR) |
| 16 | Turn on **Observe Only** (tray menu) with changes allowed, try OpenXR → … in Bridge Control | `BlockedObserveOnly`, nothing changed | Any change |
| 17 | During a live PCVR session (Air Link or Steam Link) with changes allowed | **Restart OVRService…** and **Stop OVRService…** → `BlockedActivePcvr` (the buttons are disabled with that reason); OpenXR → the runtime that is not rendering → `BlockedActivePcvr`; the session continues undisturbed | OVRService stops or restarts; the stream drops |
| 18 | Install the next Experimental (or a newer development) build over this one with Bridge Control closed, then open it again | The tray restarts with the bridge ("Privileged bridge ready"); Service & Startup keeps the *Unelevated control* choices; Bridge Control connects and verifies the elevated backend | Bridge missing after the update; choices reset; changes turned on by the update |
| 19 | *(owner's choice)* **Stop OVRService…**, confirm; then press **Stop OVRService…** or **Restart OVRService…** again at once | First: `Success`, status before Running, after Stopped (`services.msc` agrees). Second: refused with the remaining cooldown (shared 60 s), nothing done | Stopped without confirmation; a second stop or restart inside 60 s |
| 20 | **Start OVRService**; press it again | `Success`, after Running; the second press: success, "already running", nothing done | Start reported without the service running |
| 21 | **Startup: Manual…** then **Startup: Automatic…** (confirm each) | `services.msc` shows OVRService Manual, then Automatic; Service & Startup's boot option matches after reopening the page and after a tray restart | Startup type and the desktop option disagree |
| 22 | If you use Air Link → SteamVR: **PreventDashLaunch: On…** then **Off…** | `HKLM\SOFTWARE\WOW6432Node\Oculus VR, LLC\Oculus\Config` `PreventDashLaunch` = 1, then removed; the Service & Startup checkbox matches; CoreChannel unchanged unless *also set NO_UPDATES* is ticked on the desktop | Value or checkbox differs; CoreChannel changed although not chosen |
| 23 | With the performance overlay enabled and SteamVR running, look at the overlay companion | The overlay shows live tray telemetry (before SEC-012 the tray never answered the overlay pipe); `app.log` has no repeated overlay pipe errors | Overlay empty; repeated pipe errors (record for OVL-001) |
| 24 | Create a support bundle | `summary.txt` has *OpenXR runtime check (SEC-011)* with each runtime's verdict (on the owner's PC: Meta trusted, SteamVR trusted with a warning) and the *Privileged bridge* section shows protocol 2 | Missing lines; a refusal for a runtime that switches on the desktop |

Also record: Windows build, whether the account is an administrator with UAC on (default) or a standard user, and
the tray build. Nothing in HW-034 has been run yet; automated tests (328 across `PrivilegedBridge*`,
`OpenXrRuntimeTrustTests` and `OverlayEndpointTests`) cover the protocol, policy, the real-pipe behaviour and the
reduced-token client processes described in PRIVILEGED-BRIDGE.md, with every privileged operation mocked.

## HW-035 — privileged bridge Windows boundaries (P2)

Feature: the cases the automated mixed-integrity harness cannot create without other accounts, sessions or machines
(SEC-010 to SEC-012). Nothing here changes a setting. Record the Windows build and which accounts were used. Not run
yet.

| Step | Action | Expected | Failure |
| --- | --- | --- | --- |
| 1 | From an **elevated** terminal in a source checkout, run `dotnet test tests\MetaQuestTrayTool.Tests --filter FullyQualifiedName~PrivilegedBridgeMixedIntegrityTests` | All pass, none skipped except the SMB test when the Server service is off: a real Medium client process drives a mocked High backend; a `GENERIC_WRITE` open is refused by Windows (privileged operations are mocked; nothing changes) | Any failure |
| 2 | Second Windows account, **fast user switching** (account A's tray running elevated): in account B run `"C:\Program Files\Meta Quest Tray Tool\MetaQuestTrayTool.exe" --bridge-client` | B's Bridge Control finds no backend of its own and cannot use A's (access denied / refused, "different Windows user" or "another session"); A's `app.log` shows at most a refused client, no request | B sees A's status or values |
| 3 | Same as step 2 through **Remote Desktop** into account B while A stays signed in at the console | As step 2 | As step 2 |
| 4 | From a **second PC** on the network, with the first PC's account credentials, in PowerShell: `$p=[System.IO.Pipes.NamedPipeClientStream]::new('<first PC>','MetaQuestTrayTool.PrivilegedBridge.v1'); $p.Connect(3000)` | Refused (access denied) or times out; the tray's support bundle shows no accepted connection from it | Connected |
| 5 | Steam installed in a **custom folder** (not `Program Files (x86)\Steam`): (a) let SteamVR register itself (SteamVR → Settings → OpenXR → *Set SteamVR as OpenXR Runtime*), then switch to Meta and back with the tray menu; (b) remove the AvailableRuntimes entry *only if you are comfortable doing so* and switch to SteamVR again | (a) Switch works, the result and support bundle say "trusted" or "trusted with a warning"; (b) refused with the reason and the remedy, ActiveRuntime unchanged | (a) refused; (b) registered |
| 6 | With Bridge Control open: sleep and resume the PC, then lock and unlock | Bridge Control reconnects by itself within a minute; no UAC prompt, no tray restart | Stays disconnected; errors faster than every 5 s |
| 7 | Open the support bundle after steps 2–4 | *Privileged bridge* lists refused clients by reason without account names | Account names or SIDs in the bundle |


## HW-036 — protected installation and elevation (SEC-013) (P2)

Feature: the tray runs elevated only from a folder only administrators can change
([INSTALLATION-SECURITY.md](../INSTALLATION-SECURITY.md)). Use a development or later Experimental build. Steps 1–3
need no second install; 4–9 use a per-user install and are run only when the owner chooses to (they change the startup
registration of that test install, never of the Program Files one unless stated). No headset needed. Not run yet.

| Step | Action | Expected | Failure |
| --- | --- | --- | --- |
| 1 | With the normal all-users install, start the tray | Elevated as before; `app.log`: "Installation folder is protected … N files and folders checked in … ms" (record the time); hands-free start unchanged | Refused, or the check takes more than ~1 s |
| 2 | Service & Startup: read the status line; create a support bundle | No SEC-013 warning; `summary.txt` has *Installation folder (SEC-013): … protected* | A warning for Program Files |
| 3 | Copy the development build to a user folder (for example `Downloads\mqtt-test`), close the installed tray, start the copy | Runs **unelevated**, no UAC prompt; `app.log` explains; one tray notification "Administrator features are off" if hands-free elevation is on; Service & Startup shows the explanation; *Restart as Administrator* shows an information box | A UAC prompt; the copy runs elevated |
| 4 | Right-click the copy → *Run as administrator* | Starts, logs "handed over to an unelevated copy", exits; the copy keeps running unelevated (Task Manager → Elevated = No); a task named `MetaQuestTrayTool` that starts the **Program Files** tray is left unchanged (`schtasks /Query /TN MetaQuestTrayTool /XML`) | Runs elevated; the Program Files task removed |
| 5 | Same copy, started with `--dev-allow-unprotected-elevation` | Development build: may elevate for this run, logs that it is a development override; no logon task is created for it. (An official release would ignore the switch) | A task is registered; an official build honours the switch |
| 6 | Install the build with Setup → *Install for me only* | Setup shows "Installing for this account only" before installing; the tray then runs unelevated as in step 3 | No page; elevated tray |
| 7 | In that per-user install, with an elevated logon task that starts it (created by an older build, or by `schtasks` manually), sign out and in | At logon the tray starts elevated once, removes **that** task, keeps Start with Windows as the Startup entry (`HKCU\…\Run`), and continues unelevated; next logon starts unelevated without UAC | Task kept; loop of restarts; no tray after logon |
| 8 | Update the per-user install with the next build (Setup or in-app) | Stays per-user and unelevated; settings, profiles and update channel kept | Second installation appears; settings lost |
| 9 | Uninstall the per-user install, install for all users | Settings, profiles, Air Link Stability preset, update channel, ADB settings kept; hands-free elevation works again (tick *Start with Windows* again if it was on) | Settings lost; elevation still refused |
| 10 | Tray Tool → *Exit*, then start the tray again normally from the Start menu | One tray; the UAC hand-over copy exits quickly (no ~4 s session-helper step in `app.log`), the elevated tray starts | Two trays; hand-over takes several seconds; OVRService stopped by the hand-over |

Record: Windows build, whether the account is an administrator with UAC on, and the build.

## HW-037 — module lifecycle and idle resources (P2)

Feature: optional modules hold nothing until used; one shared PC telemetry collector; measured idle cost
([RESOURCE-EFFICIENCY.md](../RESOURCE-EFFICIENCY.md#measurement-procedure)). Use the measurement procedure there and
`scripts\Measure-TrayResources.ps1`. Steps 1–5 need no headset; 6 needs a PCVR session the owner starts. Not run yet.

| Step | Action | Expected | Failure |
| --- | --- | --- | --- |
| 1 | Normal idle, window never opened, 30 min | Average CPU < 0.5 % of the machine; private memory and handles stable (record both, compare with the 2026-11-30 baseline) | Growth over the run; CPU above target |
| 2 | Open Performance → *Start* monitoring; watch `app.log` | "PC telemetry activated (requested by Performance page)"; one `nvidia-smi` at a time (Task Manager Details) at the chosen interval | Two probes at once; probes faster than the interval |
| 3 | *Pause* monitoring, or switch to another page | "PC telemetry released its resources"; no more `nvidia-smi` processes | Probes continue |
| 4 | Run a 30-second benchmark while monitoring at 2 s | Benchmark completes; never two `nvidia-smi` at once | Overlapping probes; benchmark fails |
| 5 | Start and stop monitoring 50 times, then idle 5 min | Handles and private memory return to within noise of step 1 | Continuing growth |
| 6 | Active PCVR session, 30 min, window closed | Record CPU and memory; session undisturbed | Session impact; CPU above 1 % average |
| 7 | Support bundle | `Module: PC telemetry: Inactive, no consumers, activated N time(s).` | Module missing; Active with no consumer |
| 8 | Exit | Shutdown completes as before; no `nvidia-smi` left | Leftover process; slower exit |

## DOC-010 / REC-001 — Update Recovery Center

The [consolidated installed-system checklist](RECOVERY-INSTALLED-ACCEPTANCE.md) pins the two installer fingerprints, the mixed-integrity and teardown checks, the exact elevated bridge command, and the outstanding portions of SEC-015, HW-036 and HW-037.

The standard-token isolated host fixture uses the packaged companion and tray launcher module. The Debug rehearsal separately exercises failed update, fresh-consent restoration and successful verification in isolated app data. An interrupted journal can be reopened in the fixture. That models recovery after a restart and leaves an actual Windows reboot and interrupted installer to the disposable-machine check.

| Pending gate | Procedure on disposable Windows |
| --- | --- |
| Installed launch and idle | Install the development build. Verify no companion at normal tray startup. Open from the main window and verify one medium-integrity companion. Repeat from a protected all-users elevated tray. |
| Installer upgrade, interruption and uninstall | Verify matching tray and companion versions across a supported upgrade. Interrupt Setup in the disposable environment, reboot and verify Setup recovery, retained journals and safe launch behavior. Uninstall and verify neither executable nor process remains. |
| PCVR and elevated bridge | Run the three elevated bridge scenarios. Confirm the diagnostic companion leaves active PCVR uninterrupted. Exercise service and PCVR interlocks for any future approved vendor procedure. |
| Approved live REC-001 | Use a disposable affected Windows/PTC installation and an approved signed procedure. Verify vendor update, runtime, Casting and safe restoration. Confirm a newer signed installation remains intact after a failed or interrupted attempt. |

Phase 5 observed no Recovery companion in 20 passive process samples over 60 seconds beside the earlier `b0a5d7b` installation. The current candidate was absent from that desktop. Installed-candidate HW-037 and active-PCVR measurements remain open. [Recovery compatibility and limitations](../UPDATE-RECOVERY-CENTER.md)

## PureFusion VR library and game session acceptance

**Pending.** Phase 2 implementation and host fixtures are local Experimental evidence. Use an isolated test
account and test games after the owner authorizes installed and headset testing. Record the build, storefront and
runtime versions, headset and connection, tray and Steam token state, game status and session timing.

| Area | Check |
| --- | --- |
| Inventory | With both clients installed, compare desktop and headset rows against the Steam and Meta inventories. Exercise search, favorites, recently played, installation state and history. Confirm source store files stay intact. |
| Steam dispatch | Launch a supported SteamVR title from each surface. Check runtime/install capability, duplicate refusal, pre-dispatch cancellation and session completion. Repeat with the tray elevated and Steam running normally. Check that an elevated or unverifiable Steam client is refused. Verify the store owns any entitlement prompt. |
| Runtime and storefront boundaries | Try a supported SteamVR OpenXR title with the expected runtime and scene evidence, then with runtime or scene checks unsatisfied. Confirm unavailable Meta launch has a clear reason. Launch from Meta Horizon Link separately to evaluate read-only detection during an already confirmed Meta stream. |
| Recovery | From the unelevated tray, use a test power plan and check Never, Ask and Automatic. Confirm a profiled Steam launch requires live scene observation, then exercise a launcher-to-game handoff. Verify the original plan after normal exit and launch failure. Change to a different plan during play and verify it is preserved. Interrupt and restart the tray with the game active, confirm recovery waits, then exit the game and verify the original plan or preserved user selection. Interrupt scene observation with SteamVR running and confirm uncertain ownership keeps recovery pending. Check an overlapping game case. |
| Controllers and focus | Use single and supported secondary lasers for selection, profile choice and launch confirmation. Close and reopen the runtime dashboard during a game, switch tabs, disconnect a controller and restart SteamVR. Record whether input returns to the game with no stuck dashboard action. These extend the open HW-014 and HW-017 cases. |
| Resources | Use the PFVR-009/HW-037 method to compare idle tray, visible and hidden dashboard, and active gameplay. Record CPU, memory, wake-ups and frame time. Verify no extra resident companion or GPU collector and that library requests stop when the panel is hidden. |

The [PFVR-024 roadmap](../TODO/PUREFUSION-VR/TESTING-AND-HARDWARE-ACCEPTANCE.md) tracks broader provider coverage
and desktop interaction. [Session architecture and limitations](../PCVR-GAME-LIBRARY.md)

## PureFusion VR Desktop acceptance

**Physical and installed-system execution deferred.** Native evidence uses one generated WPF window and
a hardware D3D11 device on an unelevated Windows desktop. Complete these checks on an authorized test system
after the owner resumes physical acceptance. The OVL-001/HW-014, TEL-008/HW-017 and HW-037 requirements still apply.

| Area | Check |
| --- | --- |
| Authorization and privacy | Use a generated test window with nonsensitive content. Check eligible and protected fixtures, the Windows capture indicator, explicit select and start, and no surprise capture at startup or on reopening Desktop. Check that a secure input desktop and Windows credential surfaces stay excluded. |
| Presentation | Verify the docked image and floating placement, visibility, scaling and colors in a headset. Use landscape and portrait fixtures with mixed DPI, resize while viewing and compare pixels at the letterbox boundaries. Exercise multiple graphics adapters and display configuration changes. |
| Controllers | Check lasers, hover, scale, stop, back and focus handoff with the controllers disconnecting mid-action. No app input should be generated. |
| Teardown | Stop from each surface. Hide the floating panel, switch pages, close the dashboard, minimize and close the source, exit the tray, and restart SteamVR. Check for immediate stale-image removal and no automatic reauthorization. |
| Resource cost | Compare hidden, docked and floating at Low, Balanced and High during an authorized test game. Record acquisition/presentation FPS, GPU time, VRAM, CPU, private bytes and game frame-time percentiles. Repeat stop/start to check for resource growth. |

Monitor and multiple-window checks remain scoped to later Desktop phases. [VR Desktop](../VR-DESKTOP.md)

## PureFusion VR workspace acceptance

**Physical and installed-system execution deferred.** Use generated windows after the owner resumes this
acceptance. Record the installed build, SteamVR version, provider and headset, graphics adapter and capture preset.

| Area | Check |
| --- | --- |
| Workspace | Add one through four test windows, plus a refused fifth. Change a single panel's quality and placement. Save and restore or switch layouts and verify capture requires fresh authorization. |
| Presentation | Inspect independent floating panels and letterboxing at different widths and heights, orientations and distances. Verify headset-relative and standing-anchor behavior and capture teardown on hide, close, disconnect and restart. |
| Input | Authorize one foreground panel, then switch, hide, move or close it during a press and keyboard edit. Check that the previous action cannot run in a different window or field. Test protected windows, a focus change and controller disconnect. |
| Gaming resources | Compare one through four live panels against all hidden in each Resource preset. Measure acquisition and headset presentation FPS, CPU, VRAM, wakeups and game frame-time percentiles. Check secondary reduction and teardown after repeated add/remove. |

The existing Recovery Center, live REC-001, SEC-015, HW-036, HW-037, dashboard, game-launch and power-plan
deferrals stay on their existing rows. [Workspaces](../VR-WORKSPACES.md)

## PureFusion VR monitor acceptance

**Physical, installed, and disposable full-monitor execution deferred.** Use displays dedicated to generated
non-sensitive content for capture measurements. Keep the existing Recovery Center, live REC-001, SEC-015,
HW-036, HW-037, dashboard, game-launch and power-plan deferrals open.

| Area | Check |
| --- | --- |
| Consent | Verify explicit confirmation on each surface, Cancel, expiry, capture indicator, Stop Viewing, and fresh authorization after load or reconnect. Exercise secure desktop, Windows capture exclusions and protected content with approved fixtures. |
| Topology | Compare identities, refresh, orientation, scale and negative desktop coordinates on mixed-DPI landscape, portrait and ultrawide monitors. Disconnect/reconnect, mirror, change mode and move displays with capture active. Verify the old grant ends. |
| Presentation and control | Verify independent floating placement and correct aspect and hover mapping for mixed application/monitor panels. Confirm monitor interaction is unavailable and app authorization remains scoped. |
| Resources | Record acquisition, headset presentation, latency, CPU, estimated textures, DXGI process memory and GPU/frame-time impact for single, multiple and mixed sources. Check high-resolution admission, downscaling and repeated hide/show/teardown. |

[Monitor architecture and safeguards](../VR-WORKSPACES.md#monitor-identity-and-consent)

## Unsupported or not claimed

- Wavelet encode/decode, parallel USB video, and Pyrowave fresh-FPS inside Quest Link.
- Optical motion-to-photon latency.
- Sustained thermal safety of GPU level 7 or experimental refresh. Pyrowave's published screens were short and said sustained thermals were not measured.
