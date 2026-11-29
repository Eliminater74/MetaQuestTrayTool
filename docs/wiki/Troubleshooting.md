# Troubleshooting

## Check the log first

**Log Window** (or `%AppData%\MetaQuestTrayTool\`). Look for profile apply, Link writes, voice recognition, Dash → SteamVR, “system resumed”, and `[TRACE]` session-flight-recorder lines.

![Log](https://raw.githubusercontent.com/Eliminater74/MetaQuestTrayTool/main/docs/media/06-log-window.png)

## SteamVR starts when I am not in Link

Fixed in v1.1.2+: auto-start needs a **live** Meta Link stream (not Wi‑Fi DeviceCache / EnumHmd). Confirm PreventDashLaunch is what you want. Log will show `Meta Link streaming suspected (1/2)` while confirming.

## “Link session ended” / Recover PCVR toast when the PC wakes

DeviceCache and Oculus virtual audio often blip on resume. **v1.1.3** ignores connect/disconnect edges for ~20 seconds after wake and only toasts a real stream drop.

**Restart OVRService after sleep** (on by default) *will* kill an actual Link session — turn that off on Power / Service & Startup if you sleep mid-PCVR.

## Cannot click the tray in SteamVR

Expected when the tray is **elevated**. Use [[HotKeys-Voice-and-Announcements]].

## Exit leaves a hidden helper or the next launch is silent

v1.1.24 fixed the main exit/helper shutdown path. v1.1.25 adds **Advanced → Repair stuck helper** and **Copy diagnostics**. Use Repair if Task Manager shows a leftover **Meta Quest Tray Tool** background process after Exit; it asks the helper to quit first, then terminates only a validated same-exe helper if it is still stuck.

If the problem returns, use **Copy diagnostics** or **Info → Copy system info** and check the `App internals` lines for main PID, helper pipe PID, recorded helper state, same-exe child helpers, and settings/profile paths.

## OpenXR / OVRService / PreventDashLaunch does nothing

Run **as Administrator**. Use Restart as Administrator or the logon elevation task.

## ASW / SS does not stick

- New Meta runtimes may reject `server:` ASW — Log will say so
- Pixel density often needs a **new VR session**
- Under Steam Link / VD, ODT is skipped on purpose (no Meta command channel). Use Quest Link / Air Link for SS / ASW, or ADB only for headset CPU/GPU — see [[Quest-Link-vs-Steam-Link]]

## Link bitrate did not change

Reconnect Link or **Restart OVRService**. Confirm you are on Meta Link, not Steam Link/VD. v1.1.34+ preserves existing ODT fixed bitrate and DBRMax values above the old 500 Mbps preset ceiling during startup auto-apply; v1.1.35 skips that write entirely if the preflight read fails. Older builds can overwrite those values if their saved Quest Link baseline is still capped.

**Important limit:** registry read-back proves the value was written or preserved. It does not prove the active headset stream adopted the new bitrate. For that, reconnect Link or restart OVRService, then validate in a real session.

## Link freezes after minutes of play

Issue #12: last frame stays on the headset and Oculus services have to be closed. Source audit found **no proven compositor freeze** and no periodic Link rewrite on a stable session. ADB reconnect can still re-apply globals (Link + ODT) during a live stream.

Use **v1.1.35+**. After a freeze, copy:

- `%AppData%\MetaQuestTrayTool\session-trace.log`
- `%AppData%\MetaQuestTrayTool\app.log`

or **Info → Export support ZIP**. Look for `MUTATION` lines (`ApplyGlobalBaseline`, `link-registry WRITE`, `odt Apply`, `headset-adb reconnect`) immediately before the hang. Quiet traces with no mutations mean the tray was observing, not rewriting.

To test whether ADB reconnect is involved, **Pause ADB** before entering Link and compare.

## Headset ADB not connecting

Developer Mode + USB debugging **or** Wireless Pair. Same Wi‑Fi for wireless. Phones/emulators never get Quest tweaks. Props reset on Quest reboot — leave apply-on-connect on.

v1.1.37 no longer disconnects other ADB devices. If a phone or TV still disappears, update to that release. **Pause ADB** (until resume / 2 hours) suppresses automatic headset ADB during a PCVR session without quitting the tray. Resume does not poll while you are out of VR.

**SideQuest on the headset:** if SideQuest is running in VR, it may open an ADB port (often 5555). Use that LAN IP:port with **Connect** on the Headset page — see [[Headset-ADB]].

## Quest screenshot fails

**Quest Link mirror screenshot** needs an active Meta Quest Link / Air Link stream and Meta's `OculusMirror.exe` under the Meta install folder. If it says Link is not streaming, connect Quest Link / Air Link first and try **Quest Link → Take Quest Link mirror screenshot** again.

**Headset screenshot (ADB)** needs a trusted, ready Quest over ADB. Check Headset status for unauthorized/disconnected/ignored devices, then try **Headset (ADB) → Take headset screenshot (ADB)** again. PNG files save to `%AppData%\MetaQuestTrayTool\screenshots\`; corrupt output is deleted instead of reported as success.

## Recording download fails or finds the wrong file

Use **Stop & download latest recording** after starting a recording from the Headset page or from the Quest UI. The tray waits for a new or changed recording to stabilize before downloading. If the headset has not finalized the file yet, wait a moment and retry; the app should not report success for a stale, empty, or still-growing file.

## Performance sample is missing fields

The 10-second sample only reports fields emitted by the active app, headset firmware, and runtime logs during that window. Run it while a VR app is active. Missing FPS, utilization, or SpaceWarp lines usually means the firmware/app did not log them in that sample, not that the command failed.

## Meta will not start after Manual-at-boot

Start **OVRService** in the tray, then Open Meta Horizon Link. Or enable **Start Oculus service when tool starts**. See [[Service-and-Startup]].

## Audio stays on the headset after PCVR

Enable the audio switcher and set fallback devices. Session-end restore keys off a **live** stream ending, not “headset still Windows default”.

## Voice not recognized

PTT (Ctrl+Shift+V), matching Windows speech language, raise min confidence, check Log. Spell **A S W** / **steam v r**.

## Recover PCVR

Info page or tray: restarts OVRService, re-applies Link + globals + audio. Voice: **recover PCVR**.

## SmartScreen / unsigned installer

Setup.exe is not Authenticode-signed yet. Windows may warn; that is a known limit until signing budget exists.

Beta and Experimental builds are GitHub prereleases (tags `vX.Y.Z-beta.N`, `vX.Y.Z-experimental.N`); the "latest" release is always the newest Stable one. A file named `…-dev.exe` is a local development build, not an official release. The release page also publishes `MetaQuestTrayTool-Setup-<version>.exe.sha256.txt`. The in-app updater uses the GitHub asset metadata and checksum before launching the installer.

## Shaky or unstable picture, even with the tray closed

Some settings the tray writes stay in effect after it closes. They do not prove a cause — Wi-Fi interference, encoder or GPU load, SteamVR Motion Smoothing and Steam Link's own settings are common causes too — but check them first:

- **Meta Link / Air Link encoder overrides** (registry, every Meta Link session, not Steam Link): a fixed high bitrate with dynamic bitrate off, a high encode width or forced Mobile ASW can show as stutter, judder or wobble. Set them back to Default on the Quest Link page.
- **Headset debug properties** the tray applied (refresh rate, CPU/GPU levels, foveation, texture size) last until the headset reboots and affect every streaming app. **Headset → Reset live ADB overrides**, or reboot the headset.
- Oculus Debug Tool settings (supersampling, ASW, FOV) end when OVRService restarts.

**Advanced → Create support bundle** now includes `persistent-overrides.txt`, which lists exactly what is stored on this PC and what the tray still owns on the headset.

## Monitors do not turn off (or turn back on) during PCVR

Automatic monitor sleep (**Power Options → PCVR Display Management**) is off by default. When on, the log and **Power Options** status say what it is doing (`Monitor sleep: …` lines):

- **"waiting for a confirmed PCVR session"** — the connection has not been confirmed as streaming (for example Meta DeviceCache shows auto-connect only, or SteamVR runs without Steam Link evidence), or its type is not selected. The monitors stay on by design.
- **"desktop is in use"** — keyboard or mouse input happened as the delay ended; it waits for 10 s without input. Input injected by other programs (a VR desktop overlay moving the mouse) counts as input too.
- **"did not report the displays off"** or **"turned back on without desktop input"** — another program or the display driver keeps the displays on (video players and some games do). The tray stops for that session instead of fighting it.
- Windows turns all monitors off together; per-monitor control is not possible. USB display adapters and docks may behave differently.

Moving the mouse or pressing a key always wakes them. If they stay dark after PCVR ends, do the same; the log says whether Windows confirmed the wake. Support bundles include `display-management.txt`.

## Is the tray causing a connection problem?

Turn on **Troubleshooting Mode — Observe Only** from the tray menu, then connect as usual. The tray keeps logging but stops restarting OVRService, starting or stopping SteamVR, switching audio or OpenXR, applying profiles or headset settings, closing overlays, and turning the monitors off; the log says what it would have done. Thermal protection for CPU/GPU levels already set keeps running. The mode ends when the tray restarts.

