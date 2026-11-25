# Headset (ADB)

SideQuest-style props via **bundled Google platform-tools**. Not the same as Air Link.

Current builds include trusted USB/wireless headset selection, independent CPU/GPU levels, headset-aware refresh choices, Dynamic FFR, recording start/stop/download, 10-second runtime logcat performance samples, guarded experimental rendering controls, and reset of documented live ADB defaults. v1.1.33 starts performance logcat at the headset's current timestamp without clearing history and waits for a newly stopped recording to stabilize before downloading. Physical headset validation remains open. Device/app-default options stop applying their override; they do not necessarily reset a property already active on the headset. Use **Reset live ADB overrides** where documented defaults exist, and reboot the headset for temporary overrides that do not have a proven safe clear. The legacy capture-eye option is experimental and does not promise a specific stereo layout across firmware versions.

![Headset performance](https://raw.githubusercontent.com/Eliminater74/MetaQuestTrayTool/main/docs/media/10-headset-performance.png)

![Headset capture / trust](https://raw.githubusercontent.com/Eliminater74/MetaQuestTrayTool/main/docs/media/09-headset-capture.png)

## Trust and Developer Mode

1. Enable **Developer Mode** on the Quest (Meta developer account).
2. USB: plug in, allow debugging, set **Always allow**.
3. Or **Wireless debugging**: Pair (pairing port + code), then Connect (IP:connect port).
4. **Enable tcpip** over USB once if you prefer `adb connect` without pairing every time.
5. **SideQuest on the headset** can also open an ADB port while it is running — use the headset LAN IP and that port (often **5555**) with **Connect**. No USB pair step required for that session.
6. Optional **auto-reconnect** to the saved wireless endpoint while a PCVR session is active (that host:port only — the tray does **not** scan the LAN, and it does **not** retry while the tray is idle).
7. Other phones, TVs, emulators, and ADB apps stay connected. v1.1.37 retired automatic non-headset disconnect, including the old default-on **VR headsets only** setting. Quest tweaks still never run on non-headsets.
8. **Pause ADB** (tray → Headset (ADB)): suppress automatic session ADB until you resume, or for 2 hours. Resume allows the next PCVR session to use ADB and does not start polling while idle. The tray stays running. Pausing ADB is also the A/B test for issue #12: USB/wireless ADB serial changes can re-apply global Link/ODT settings during a live Meta Link session.
9. Opening the Headset page does not query ADB. Use **Check ADB now** for a one-time identity read.

Only **real VR headsets** are trusted. Phones, tablets, and emulators never receive headset commands.

Standard refresh still comes from the model table when ADB is absent. Live getprop, display, and battery dumps can override the model and report the current refresh and battery temperature when those dumps are supplied. Quest 3S is classified separately from Quest 3. See `HeadsetCapabilityDiscovery`.

Discovery does not call ADB by itself. Property changes made through `AdbPropertyTransactionService` snapshot the previous value, require a matching headset serial, and refuse a different firmware fingerprint. An originally empty property cannot be deleted with `setprop`; the result says a reboot is required. The recovery file is `%AppData%\MetaQuestTrayTool\headset-property-recovery.json`.

## What you can set

Independent CPU and GPU levels 0–4, texture size, model-aware refresh rate, Dynamic or Fixed FFR, chroma, capture size/FPS/bitrate, headset recording start/stop/download, 10-second runtime logcat performance samples, Quest Pro local dimming, subsampled foveation, live documented-default reset, paste-text / proximity / guardian helpers. The **Advanced & Experimental Options** section (collapsed by default, under Quality & performance) holds Quest Pro local dimming, subsampled foveation, and the experimental controls below. An opt-in **Quest 3 experimental GPU level 7** checkbox writes `debug.oculus.gpuLevel=7` through a snapshot. It is refused on Quest 3S and other models, when battery temperature is missing, and at or above 45 °C battery temperature. That gate is not a GPU junction limit. Readback is not a clock measurement. While level 7 remains applied, the tray samples battery temperature and restores the GPU property if the reading is missing, stale, or at the gate. That watch does not run while the override is off. The 45 °C gate is not a universal hardware limit. An opt-in **experimental refresh** control can request 144 or 207 Hz on Quest 3 only, also through a snapshot, and only when the standard refresh box is device default. A display dump is read afterward. If it shows a different rate, the property is restored. 240 Hz and `debug.oculus.forceDisplayScaling` are not written. A property readback is not an effective panel rate or a Quest Link frame rate. Hardware verification is pending.

High Top FFR is labelled legacy/VrApi because OpenXR treats it as High. Capture FPS is labelled legacy/firmware-dependent until physical headset validation proves current firmware honors `debug.oculus.capture.fps`.


## Headset recordings and performance samples

**Stop & download latest recording** snapshots known Quest recording folders before Stop, disables the recording property, then waits for a new or changed MP4/MOV whose size and timestamp stabilize before pulling it into `%AppData%\MetaQuestTrayTool\captures\`. The download is checked for a non-empty local file before reporting success.

If the headset does not finalize a recording before the timeout, the app reports that instead of downloading a stale or still-growing file. Stop the recording inside the headset, wait a moment, and retry.

**Capture 10-second performance sample** starts at the headset's current log timestamp and reads filtered VrApi / VrRuntime / OVRPlugin output for FPS, CPU/GPU levels, utilization, FFR/foveation, and SpaceWarp fields. It reports only fields that the active app/firmware actually emits. This is runtime log evidence, not proof from `setprop` read-back; physical Quest validation is still required before treating it as a release guarantee.

Normal CPU/GPU controls stay at App default and Levels 0–4. A level other than App default pins `debug.oculus.cpuLevel` / `debug.oculus.gpuLevel`. Meta documents those properties for development and profiling, documents an empty value as the way to clear a pin, and documents that a pin overrides the one-level reduction Horizon OS applies under severe thermal throttling. Use App default unless you are measuring something specific. Higher conditional Meta levels are left for a later experimental flow because current Meta guidance ties them to headset model, dynamic resolution, tracking modes, thermal state, and runtime restrictions.

## Headset ADB screenshots

The ADB screenshot path saves the current headset view as a PNG:

- Tray → **Screenshots → Take headset screenshot (ADB)**
- Tray → **Headset (ADB) → Take headset screenshot (ADB)**
- Headset page → **Take headset screenshot (ADB)**
- **Ctrl+Shift+Num 9**
- Voice: “take headset screenshot”, “quest screenshot”, or “ADB screenshot”

Files save under `%AppData%\MetaQuestTrayTool\screenshots\`. The command uses the same real-VR/trusted-headset guard as other ADB actions, validates the PNG before reporting success, and queues **“Screenshot taken.”** through headset announcements when the Quest audio route is available.

The **Take screenshot (Quest Link preferred)** action on the tray Screenshots menu and Headset page first tries Quest Link / Air Link mirror capture when Meta Link is actively streaming, then falls back to this ADB path.

**Apply when headset connects** re-pushes props (Quest **resets `debug.oculus.*` on reboot**).

Battery, charge, and Wi‑Fi are read with `dumpsys` only after **Check ADB now** or while a PCVR session has headset ADB active. Status and Info stay idle otherwise.

## Wireless ADB vs Air Link

| | Wireless ADB | Air Link |
| --- | --- | --- |
| Purpose | Debug / props | PCVR video stream |
| Needs | Developer Mode + pair/connect, tcpip, **or SideQuest on-headset ADB** | Meta Horizon Link |
| Same Wi‑Fi | Yes | Yes |

You can use Air Link **without** ADB. ADB is only for headset tweaks (CPU/GPU, FFR, refresh, …).

**Steam Link app:** there is **no** Meta Debug Tool / Link-registry path. ADB is the **only** way this tray can tweak the Quest itself. SS / ASW / bitrate still belong in Steam’s UI. See [[Quest-Link-vs-Steam-Link]].

### SideQuest on the headset

If the **SideQuest app is running on the Quest**, it often exposes a wireless ADB listener. Enter the headset’s Wi‑Fi IP and the port SideQuest opened (commonly `5555`) on the Headset page, click **Connect**, then enable **Auto-reconnect** if you want the tray to use that endpoint during a PCVR session. This is separate from the SideQuest **PC** app. The tray shares the normal ADB server and does not kill it when a session ends.

## Related

- [[Quest-Link]]
- [[Troubleshooting]]
