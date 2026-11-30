# Service and Startup

Control **OVRService** (Oculus VR Runtime Service) — the Windows service behind Meta Horizon Link.

![Service and Startup](https://raw.githubusercontent.com/Eliminater74/MetaQuestTrayTool/main/docs/media/05-service-startup.png)

Needs the tray **elevated** for service config and PreventDashLaunch.

## Start / stop / restart

| Button | Effect |
| --- | --- |
| Start | Start `OVRService` |
| Stop | Stop the runtime — active Link drops |
| Restart | Useful after PreventDashLaunch, CoreChannel, or Link registry |
| Open Meta Horizon Link | Focus `Client.exe` |
| Open Debug Tool | `OculusDebugTool.exe` |
| Start SteamVR over Link | Same as [[Dash-to-SteamVR]] |

## OVRService at Windows boot (Manual-at-boot)

Meta Horizon Link usually opens at sign-in because **OVRService is Automatic** — it is **not** listed under Settings → Apps → Startup.

**Uncheck** “Start OVRService automatically at Windows boot”:

- Sets startup type to **Manual**
- Horizon Link stays closed until something starts the runtime
- Tray **re-applies Manual** if a Meta update resets Automatic

**Does not:** uninstall Meta, block Link forever, or stop Client.exe when you deliberately start Link.

**Before Quest Link PCVR** with boot start off: **Start** OVRService, **Open Meta Horizon Link**, or enable **Start Oculus service when tool starts**.

Steam Link–only (no Quest Link): uninstall Meta PC software instead.

If Meta will not open after Manual: the service is probably stopped. Start OVRService in the tray first, then open Horizon Link. **Recover PCVR** on Info/tray if needed.

## Other checkboxes

| Option | Meaning |
| --- | --- |
| Start Oculus service when tool starts | Tray starts OVRService at logon (good pair with Manual-at-boot) |
| Stop OVRService and close Meta Horizon Link when this app exits | Closes the installed Link client, then stops OVRService. Leave off to keep both running. Does not stop SteamVR or ADB. |
| Restart Oculus service when computer wakes | Recovers Link after sleep; can drop an active session on wake |

## Elevation

**Run with Administrator rights at logon** uses a scheduled task with highest privileges (a Windows service cannot show a tray icon). One UAC, then silent elevated starts.

The elevated tray starts a **session helper** at your normal user token (`--session-helper`) so programs it launches (SteamVR, Steam games, Horizon Link, Debug Tool, browsers) do not run as Administrator. If **Steam is already elevated**, SteamVR / steam:// skip the helper so they match that Steam instance. A Windows Service cannot do this (Session 0).

SteamVR cannot click that tray — use HotKeys / voice. (Experimental builds also have **Bridge Control**, below.)

## Unelevated control (Experimental)

On the Experimental branch, **Unelevated control** lets the tray's own unelevated programs ask it for status through a secured local pipe (the privileged bridge). Windows blocks unelevated input to elevated windows, which is why SteamVR cannot click the tray; an unelevated window can be clicked. It is the groundwork for VR menus.

- **Serve status to unelevated clients** (on): status, what is allowed and why, OVRService and OpenXR state, stored Link values. Read-only.
- **Allow changes from unelevated clients** (off): adds the OpenXR runtime (Meta / SteamVR, read back from the registry), OVRService start, a confirmed stop or restart (together at most one a minute), the OVRService startup type (Automatic / Manual) and PreventDashLaunch (On / Off), each confirmed and read back. Stop and restart are refused during a VR session or a game profile; everything is refused in Observe Only and when the tray is not elevated. Bridge Control greys out what is not available and says why. A settings backup never turns this on.
- **Open Bridge Control (unelevated)** opens the demonstration window as your normal user (through the session helper). It never starts the tray and never asks for elevation. *Run rejection self-test* shows the tray refusing invalid requests.

Only programs running as you, in your Windows session, from the tray's folder are accepted. The tray's own windows still run elevated. Not hardware-tested yet.

**OpenXR runtime check:** every OpenXR switch (menu, hot keys, voice, profiles, automation, Bridge Control) now checks the runtime before registering it machine-wide. A SteamVR that SteamVR's own installer registered keeps working (the result notes that Steam's folder is writable by standard users); a runtime found only through user-writable settings, or behind a junction, is refused with the reason — let SteamVR register itself (SteamVR → Settings → OpenXR → *Set SteamVR as OpenXR Runtime*) and try again. Details: [PRIVILEGED-BRIDGE.md](https://github.com/Eliminater74/MetaQuestTrayTool/blob/experimental/docs/PRIVILEGED-BRIDGE.md).

## Related

- [[Getting-Started]]
- [[Dash-to-SteamVR]]
- [[Troubleshooting]]
