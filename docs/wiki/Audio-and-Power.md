# Audio and power

## Audio switcher

**Tray Tool → Use Audio Switcher → Configure**

Policy:

1. At Windows / tray start — **do not** steal speakers (Oculus Virtual Audio can be installed even when the headset is off).
2. When a **PCVR session starts** — switch to configured VR playback/recording (optional communications devices).
3. When the session **ends** — restore desktop / fallback devices.

Capture current desktop devices as fallback. Trigger is Link-audio-as-Windows-default or OVRService, depending on the picker.

Voice: **switch to VR audio** / **restore desktop audio**.

## Power

**Power Options:**

- Auto-switch to a VR power plan when OVRService / Link is up (or on tool start/exit)
- Restore a fallback plan when it stops
- Optionally disable USB selective suspend while VR is running
- **Restart OVRService after sleep** (also on Service & Startup)

Sleep/wake: DeviceCache and audio often blip. The tray quiets false “Link session ended” toasts for ~20 seconds after resume and only treats a **live** stream as a drop. If you were actually in Link *and* restart-on-wake is on, OVRService restart **will** end that session by design.

## PCVR Display Management (automatic monitor sleep)

**Power Options → PCVR Display Management** (off by default). When a selected PCVR connection is **confirmed**, the tray asks Windows to put your physical monitors into their normal power-saving state after a delay, like Windows Mixed Reality does. The PC, headset, audio and streaming keep running. Moving the mouse or pressing a key wakes the monitors the usual way, and the tray then leaves them on.

| Setting | Default | What it does |
| --- | --- | --- |
| Automatically turn off physical monitors during PCVR | Off | Master switch |
| Display sleep delay | 30 seconds | Immediately, 15 s, 30 s, 1, 2, 5 or 10 minutes after the session is confirmed. If you are still using the mouse or keyboard when it ends, the tray waits for 10 s without input |
| Connection types | Meta Air Link, Meta Link (USB), Steam Link | Only connections the tray can confirm. A Meta Link of unknown type counts only when both Meta options are on |
| Return monitors to sleep after inactivity | On, 2 minutes | After you woke them: 1, 2, 5 or 10 minutes without keyboard or mouse input. Off: they stay on for the rest of the session |
| Automatically wake monitors when PCVR disconnects | On | If the tray turned them off, ask Windows to wake them when the session ends or the tray exits |
| Keep computer awake during active PCVR | On | A Windows "system required" power request while the session is confirmed (never "display required"); released when it ends |

What counts as a session: a streaming Meta Link / Air Link, or Steam Link with Steam Streaming as the Windows audio device. A USB cable, ADB, SteamVR, Meta Horizon Link, OVRService or Virtual Desktop's Streamer running on their own do **not** count. Virtual Desktop and ALVR are not offered yet because the tray cannot confirm their streams.

Limits: Windows turns **all** monitors off together. USB display adapters, docks and virtual displays may react differently. Programs that keep the display on (video players, some games) can wake the monitors again; the tray reports that and stops for that session. Viewing the desktop from inside the headset while the monitors are off is not verified on every setup (HW-032). Troubleshooting Mode — Observe Only stops the tray from turning monitors off.

## Related

- [[HotKeys-Voice-and-Announcements]]
- [[Troubleshooting]]
