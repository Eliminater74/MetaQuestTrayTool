# Game settings and profiles

Global defaults apply when no personal profile is active: tool start (optional), headset connect (optional), and after a game exits.

![Game Settings](https://raw.githubusercontent.com/Eliminater74/MetaQuestTrayTool/main/docs/media/01-game-settings.png)

## OpenXR

On **Game Settings**:

- Preferred runtime: **Meta / Oculus** or **SteamVR**
- **Switch now** writes `HKLM\SOFTWARE\Khronos\OpenXR\1\ActiveRuntime` (needs Administrator)
- **Apply preferred OpenXR when the tool starts**

Per-profile OpenXR can override the global choice. **Steam Link assist** can force SteamVR OpenXR while Steam Link / SteamVR is the session, then restore your preferred runtime. See [[FAQ]].

## Debug Tool settings (ODT CLI)

Applied through `OculusDebugToolCLI.exe` (and optionally the GUI from tray / Service & Startup).

| Setting | Typical use |
| --- | --- |
| Super Sampling | Pixel density (often needs a **new VR session**) |
| ASW | Off / Auto / 45 / 30 / 18 FPS clock |
| Adaptive GPU | On/Off |
| FoV multiplier H/V | Narrower FOV for GPU headroom |
| Visual HUD | Performance / compositor / ASW overlays |
| Mip flags | Force / offset mip on layers |
| OVR server priority | CPU priority for OVRServer |

**Cycle Perf HUD** from the tray or HotKeys. Newer Meta runtimes sometimes **reject** `server:` ASW CLI — check **Log**.

In v1.1.29, horizontal and vertical FOV values remain independent through save/reload and in the profile/global editors. Setting both to 1.00 sends an explicit reset to the full multiplier. Custom numeric values are preserved instead of falling back to the first preset. HUD choices use the observed Meta command mapping; Version is retained as a legacy mode whose display is not exposed in the audited ODT UI.

Quest Link **Read live registry** fills its controls without applying or saving them. Apply verifies registry values and reports mismatches; this does not prove that a running headset stream has adopted the overrides. See the [control audit](https://github.com/Eliminater74/MetaQuestTrayTool/blob/main/docs/investigations/v1.1.29-control-audit.md) for evidence and limits.

While **Steam Link / Virtual Desktop** is the active streamer, Meta ODT + Link registry writes are **skipped** (those streamers own bitrate/SS). There is no way to send those without Quest Link / Air Link. ADB, OpenXR, power, and audio still apply. Full comparison: [[Quest-Link-vs-Steam-Link]].

Want Steam games with SS / ASW / Link bitrate? Use Link + [[Dash-to-SteamVR]] — do not start the Steam Link app.

## Profiles

### Experimental PCVR Game Library

In the profile editor, set **Game session power plan**. Then open **Game Settings → Steam & Meta library**, choose a game
and the existing profile, and save the association with **Never apply**, **Ask before applying**, or
**Apply automatically**. A new association defaults to **Never apply**. The SteamVR dashboard can select an
existing profile and asks for launch confirmation.

The library applies only the selected Windows power plan. It requires the unelevated tray, Windows Power Options
automatic switching turned off, and the dashboard companion active for Steam launch. Enable the companion from
**Performance → Start PureFusion VR**. The library saves the original Windows plan before launch and checks
the active plan before restoring it. It keeps a different plan you selected during the game. An externally started
game may appear in the library with no session profile changes.

The library's session profile changes only the Windows power plan. Everything else in a personal profile (SS, ASW,
FOV, Link, OpenXR, headset and priority overrides) applies through **Auto-apply profiles** when the game's process
starts, also for games launched from the library. The two never change the same setting, so neither restores the
other's changes.

### Legacy process profiles

1. Select **Profiles → New** to create a custom profile.
2. Set the **process name** (e.g. `BeatSaber.exe`) and overrides (SS, ASW, Link, OpenXR, custom CLI/ADB).
3. For a custom executable you configured, use **Launch** from the desktop Profiles window. For Steam or Meta
   profiles, **Launch** opens the Steam & Meta library.
4. With **Auto-apply profiles** on, when the profile's process starts, the profile applies, whether the game is a
   Steam, Meta or custom title and however it was started. The tray can notify on apply and optionally announce it
   in the headset.
5. When it exits, **global defaults restore**.

The launcher will not replace an already-active game profile. Close the active game first so its settings are restored before starting another profiled game.

A profile can also apply Quest 3 GPU level 7 when that Headset page option is already enabled, the profile names the provider that is already streaming, and the trusted headset matches. It restores that GPU property when the game exits. It does not launch or switch ALVR, Pyrowave, Steam Link, or Virtual Desktop. Experimental refresh and named streaming presets on the profile are stored only and are not applied.

**Ignore list** (Tray / Game Settings) stops Discord, browsers, `vrserver`, etc. from stealing the profile.

**Save last-good** (tray) writes the current SS/ASW/HUD into the *active* personal profile mid-session.

Built-in presets exist for several PCVR titles (MSFS 2024, Beat Saber, HL:Alyx, DCS, iRacing, …).

### Experimental MSFS 2024 VR launch

Edit your custom MSFS 2024 profile and enable **Experimental MSFS 2024 VR launch**. This is opt-in and off by default.
It runs from the desktop profile launch path. When enabled, a launch:

1. Prepares the configured PCVR path (Meta Horizon Link, or SteamVR over Meta Link when Dash → SteamVR is configured).
2. Starts MSFS normally with the profile's launch arguments. If the arguments are blank, the tool uses `-FastLaunch`.
3. Waits for the `FlightSimulator2024` window, focuses it, and—if enabled—sends the configured toggle after the delay (default `Ctrl+Tab` after 45 seconds).

This automation waits for the configured delay and can send the toggle while a menu is loading. Confirm the first
run manually and adjust the delay or disable automatic toggle if needed. The tool records the simulator processes
that existed before launch and only sends input to a newly appeared `FlightSimulator2024` window that still belongs
to that process. For Steam titles, configure Steam's own Launch Options.

Profiles file: `%AppData%\MetaQuestTrayTool\profiles.json`. Export/import everything from **Advanced**.

## Close overlays on Link connect

Optional list of process names (no `.exe`) such as RTSS, Afterburner, NZXT CAM. Closed when a PCVR session connects. Voice **close overlays** can force the same list even if auto-close is off. The tool first asks each process to close; after 1.5 seconds it may terminate that process itself, but does not kill its child process tree.

Never kills SteamVR, Oculus, Discord, or Explorer.

## Custom CLI / ADB lines

![Custom commands](https://raw.githubusercontent.com/Eliminater74/MetaQuestTrayTool/main/docs/media/02-game-settings-custom-commands.png)

Extra OculusDebugToolCLI lines and `adb shell` lines on global defaults and on each profile.
Custom ADB lines run only on a classified VR headset, and—when **Only run ADB commands on the trusted headset** is enabled—only after that headset has been explicitly trusted.

## Related

- [[Quest-Link]]
- [[HotKeys-Voice-and-Announcements]]
