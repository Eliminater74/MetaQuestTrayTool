# Dash → SteamVR (PreventDashLaunch)

Play **SteamVR games over Quest Link / Air Link** without Meta Dash owning the session. This is the path for **full tray tweaks + SteamVR**. If you instead open the **Steam Link** app, Game Settings SS/ASW and Quest Link bitrate **will not apply** — see [[Quest-Link-vs-Steam-Link]].

This follows the [OculusKiller](https://github.com/DevOculus-Meta-Quest/OculusKiller) **registry** approach. The tray does **not** kill `OculusClient`, `OculusDash`, or replace `OculusDash.exe` on disk.

## How to enable

**Service & Startup** (or Quest Link / tray):

1. Turn on **PreventDashLaunch**.
2. Apply (elevated). Registry:

   `HKLM\SOFTWARE\WOW6432Node\Oculus VR, LLC\Oculus\Config\PreventDashLaunch` = `1`

3. Optional: **Also switch OpenXR to SteamVR** when starting SteamVR over Link.
4. Optional: **Restart OVRService when SteamVR exits** so Link can drop and Quest Home can return.
5. Optional: **CoreChannel** `LIVE` / `PublicTest` / `NO_UPDATES`.

Connect with **Meta Link / Air Link**. After a confirmed live stream (not Wi‑Fi auto-connect), the tray auto-starts SteamVR within a few seconds.

When **Restart OVRService when SteamVR exits** is enabled, the tray restarts OVRService only in the case it exists for: PreventDashLaunch is actually set, SteamVR was started **during the current Meta Link / Air Link stream**, and you quit SteamVR while that stream is still running (with Dash blocked the headset would otherwise sit in a black screen). The headset speaks **“SteamVR closed. Stopping Meta service for 10 seconds.”**, the tray stops OVRService, keeps it down at least 10 seconds so Link disconnects (Quest Home), then starts it again; if you exit the tray during that hold it still starts the service again. It never does this for Steam Link, for SteamVR without a Meta stream, for a SteamVR left over from an earlier Steam Link session, or when Steam Link owns the audio. At most two such restarts run in 10 minutes. After a restart the tray never stops a SteamVR you or Steam start again. SteamVR is started as the normal user through the session helper; if the helper does not answer, the Explorer-token start is used and the notification says **Warning**, not error. A SteamVR that is still starting is never stopped or started a second time.

On Link connect, the headset speaks **“Please wait. Starting SteamVR.”** during the short settle before SteamVR launches.

Manual: tray / **Ctrl+Shift+Num 0** / voice **start steam v r**. PreventDash: **Ctrl+Num 0** / **dash to steam v r**.

## What “live stream” means

Auto SteamVR starts only when Link is actually streaming, for example:

- Air Link with headset audio routed + operable DeviceCache
- Wired Link with USB + connected cache
- Remote desktop (`rdConnectionState`) connected

EnumHmd-only or sticky DeviceCache **will not** launch SteamVR (that used to fire while the headset was merely on Wi‑Fi).

## SteamVR Home

Meta’s old Oculus Home / Homeless is gone. **Open SteamVR Home** (`steamtours`) is on-demand: Service & Startup, tray, hotkey, or voice **steam v r home**. SteamVR should be running first.

## Related

- [[Quest-Link-vs-Steam-Link]]
- [[Service-and-Startup]]
- [[Quest-Link]]
- [[HotKeys-Voice-and-Announcements]]
