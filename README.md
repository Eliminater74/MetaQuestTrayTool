# Meta Quest Tray Tool

<!-- release-channel-banner: experimental -->
> **You are on the `experimental` branch — the Experimental channel.** This branch holds active development and early
> implementations that may be incomplete, unstable or changed before release. It is **not** the recommended download:
> install the [latest Stable release](https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest) from the
> default branch [`main`](https://github.com/Eliminater74/MetaQuestTrayTool/tree/main). Experimental downloads, known
> issues, pending validation and how to send useful diagnostics: [docs/channels/EXPERIMENTAL.md](docs/channels/EXPERIMENTAL.md).
<!-- /release-channel-banner -->

[![Latest release](https://img.shields.io/github/v/release/Eliminater74/MetaQuestTrayTool?label=Latest)](https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/Eliminater74/MetaQuestTrayTool/total?label=Downloads)](https://github.com/Eliminater74/MetaQuestTrayTool/releases)
[![Stars](https://img.shields.io/github/stars/Eliminater74/MetaQuestTrayTool?label=Stars)](https://github.com/Eliminater74/MetaQuestTrayTool/stargazers)

### Download

[![Download v1.2.2](https://img.shields.io/badge/Download-v1.2.2_Stable-2ea44f?style=for-the-badge)](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.2/MetaQuestTrayTool-Setup-1.2.2.exe)

**v1.2.2** is the latest stable release. [Installer](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.2/MetaQuestTrayTool-Setup-1.2.2.exe) · [SHA-256](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.2/MetaQuestTrayTool-Setup-1.2.2.exe.sha256.txt) · [Release page](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.2.2)

**Updating:** v1.1.37, v1.2.0-beta.1 and v1.2.1 all offer v1.2.2 under **Check for updates**, and settings and profiles are kept. v1.2.2 makes Setup close any running `adb.exe` so installing by hand over an existing copy works; v1.2.1 added the optional **Air Link Stability (Workaround)** preset, fixed an Exit hang, and calmed Steam Link ↔ Air Link handling. See [CHANGELOG.md](CHANGELOG.md). Experimental GPU level 7, 144/207 Hz and the SteamVR overlay companion stay off unless you opt in and are not hardware-accepted. No page edits ALVR or posts Pyrowave.

Windows tray utility for Meta Quest / Oculus Link and SteamVR OpenXR, by **Eliminater74**. This is a **new C# project**, not a continuation of the unfinished conversion of [Oculus Tray Tool](https://techtipsvr.com/oculus-tray-tool/).

**User guide:** [Wiki](https://github.com/Eliminater74/MetaQuestTrayTool/wiki) — start with [Quest Link vs Steam Link](https://github.com/Eliminater74/MetaQuestTrayTool/wiki/Quest-Link-vs-Steam-Link) if you are unsure which app to launch on the headset.

### Preview

**Demo video (Aug 2026, v1.1.18):** [Watch walkthrough (MP4)](docs/media/demo.mp4) · **[Screenshot gallery](docs/media/README.md)** · **[Wiki gallery](https://github.com/Eliminater74/MetaQuestTrayTool/wiki/Screenshots-and-Videos)

<p align="center">
  <a href="docs/media/demo.mp4">
    <img src="docs/media/00-status.png" alt="Status dashboard — PCVR Ready, SteamVR, OpenXR, session chips" width="720"/>
  </a>
</p>

<details>
<summary>More screenshots (shell pages + dialogs)</summary>

| Page | Preview |
| --- | --- |
| Status | ![Status](docs/media/00-status.png) |
| Game Settings | ![Game Settings](docs/media/01-game-settings.png) |
| Game Settings (custom CLI / ADB) | ![Game Settings custom commands](docs/media/02-game-settings-custom-commands.png) |
| Tray Tool | ![Tray Tool](docs/media/03-tray-tool.png) |
| Power Options | ![Power Options](docs/media/04-power-options.png) |
| Service & Startup | ![Service and Startup](docs/media/05-service-startup.png) |
| Log Window | ![Log Window](docs/media/06-log-window.png) |
| Advanced | ![Advanced](docs/media/07-advanced.png) |
| Quest Link | ![Quest Link](docs/media/08-quest-link.png) |
| Headset (capture / trust) | ![Headset capture](docs/media/09-headset-capture.png) |
| Headset (performance) | ![Headset performance](docs/media/10-headset-performance.png) |
| Info | ![Info](docs/media/11-info.png) |
| About | ![About](docs/media/12-about.png) |
| VR Tools | ![VR Tools](docs/media/16-vr-tools.png) |
| Steam & Meta library | ![Steam and Meta library](docs/media/13-steam-meta-library.png) |
| Profiles | ![Profiles](docs/media/14-profiles.png) |
| Audio switching | ![Audio switching](docs/media/15-audio-switching.png) |

All stills captured **25 Aug 2026** on **v1.1.18** (Pure Black theme). Full list: [docs/media/README.md](docs/media/README.md).

</details>

---

## Download

**v1.2.2** is the latest stable release; [releases/latest](https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest) opens it.

| Release | What it is | Installer |
| --- | --- | --- |
| [v1.2.2](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.2.2) | Latest stable release. | [MetaQuestTrayTool-Setup-1.2.2.exe](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.2/MetaQuestTrayTool-Setup-1.2.2.exe) · [SHA-256](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.2/MetaQuestTrayTool-Setup-1.2.2.exe.sha256.txt) |
| [v1.2.1](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.2.1) | Previous stable release. | [MetaQuestTrayTool-Setup-1.2.1.exe](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.1/MetaQuestTrayTool-Setup-1.2.1.exe) |
| [v1.2.0-beta.1](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.2.0-beta.1) | Previous public beta. | [MetaQuestTrayTool-Setup-1.2.0-beta.1.exe](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.0-beta.1/MetaQuestTrayTool-Setup-1.2.0-beta.1.exe) |
| [v1.1.37](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.37) | Previous stable installer. | [MetaQuestTrayTool-Setup-1.1.37.exe](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.1.37/MetaQuestTrayTool-Setup-1.1.37.exe) |

**Updating from v1.1.37, v1.2.0-beta.1 or v1.2.1:** their updaters accept the `v1.2.2` tag and its `MetaQuestTrayTool-Setup-1.2.2.exe` asset, so **Check for updates** offers it in-app. Settings, profiles and backups are kept. An older version is never offered over a newer one.

### Release channels

| Channel | Branch | Latest download | For |
| --- | --- | --- | --- |
| **Stable** (recommended) | [`main`](https://github.com/Eliminater74/MetaQuestTrayTool/tree/main) | [v1.2.2](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.2/MetaQuestTrayTool-Setup-1.2.2.exe) · always the newest: [releases/latest](https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest) | Everyone ([Stable channel](docs/channels/STABLE.md)) |
| **Beta** | [`beta`](https://github.com/Eliminater74/MetaQuestTrayTool/tree/beta) | Not yet available — no Beta release has been published | Community testers ([Beta channel](docs/channels/BETA.md)) |
| **Experimental** | [`experimental`](https://github.com/Eliminater74/MetaQuestTrayTool/tree/experimental) | [v1.3.0-experimental.1](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.3.0-experimental.1) (prerelease, 2026-11-29) · [installer](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.3.0-experimental.1/MetaQuestTrayTool-Setup-1.3.0-experimental.1.exe) · [SHA-256](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.3.0-experimental.1/MetaQuestTrayTool-Setup-1.3.0-experimental.1.exe.sha256.txt) — read its Known issues first | Developers and early testers ([Experimental channel](docs/channels/EXPERIMENTAL.md)) |

Beta and Experimental builds are published as GitHub **prereleases** and are never the Latest release, so the
"Latest" badge, `releases/latest` and every installed copy's updater keep pointing Stable users at Stable releases.
The Stable release that includes this work adds **Tray Tool → Update channel** to opt into Beta or Experimental;
Stable stays the default. Policy: [docs/RELEASE-CHANNELS.md](docs/RELEASE-CHANNELS.md).

**Downgrading:** builds before 1.2.1 cannot read settings that use the new **H.264 (explicit)** or sliced encoding **On** choices (for example the Air Link Stability preset). Choose another preset first.

**Past releases:** [all versions on GitHub](https://github.com/Eliminater74/MetaQuestTrayTool/releases) · **What's new:** [CHANGELOG.md](CHANGELOG.md)

The installer is **self-contained** (includes .NET 8 — no separate runtime install). Settings are stored in `%AppData%\MetaQuestTrayTool\` and are kept if you uninstall.

The **Downloads** badge uses GitHub’s public asset `download_count`. It only counts clicks on the release **`.exe` asset** (not “Source code” zips). Downloads by the repo owner often stay at **0**; other users’ downloads usually show up after a short delay (shields.io also caches).

---

## How to use

### 1. Install and first launch

1. Download and run the [v1.2.2 installer](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.2/MetaQuestTrayTool-Setup-1.2.2.exe), the latest stable release. Existing v1.1.37, v1.2.0-beta.1 and v1.2.1 installs can also update in-app. Setup closes any running `adb.exe` (including other tools' ADB servers) so it can replace the bundled one.
2. Launch **Meta Quest Tray Tool** from the Start Menu (or let it start with Windows if you enabled that during setup).
3. The app lives in the **notification area** (system tray). If you do not see the headset icon, click the **^** overflow chevron near the clock.
4. On first run, approve **Administrator mode** when prompted if you want OpenXR switching, OVRService control, and profile apply to work in-headset without UAC. You can also use **Restart as Administrator** from the tray menu later.

### 2. Open settings

- **Left-click** the tray headset icon, or
- **Right-click** the icon → **Open Settings**

The sidebar shell opens on **Status** by default, then: **Game Settings**, **Tray Tool**, **Power Options**, **Service & Startup**, **Log Window**, **Advanced**, **Quest Link**, **Headset**, **VR Tools**, and **Info**. **Profiles**, HotKeys, Voice, Audio, and Global defaults open as separate windows from those pages or the tray.

### 3. Set your global defaults

1. Open **Profiles** (or **Advanced → Global defaults**) and configure your everyday Link / OpenXR / audio / power preferences.
2. On **Quest Link**, set bitrate, encode width, sharpening, video codec, and related Link options.
3. On **Game Settings** (tray menu or shell), adjust super sampling, ASW, FOV, and other PCVR tweaks.
4. Changes save automatically to `%AppData%\MetaQuestTrayTool\`.

Global defaults stay applied until a game with a personal profile launches.

**Monitors off while you play (optional):** **Power Options → PCVR Display Management** turns your physical monitors off after a confirmed Meta Air Link, wired Meta Link or Steam Link session starts, like Windows Mixed Reality. Moving the mouse or pressing a key wakes them, and the tray leaves them on. Off by default; not yet confirmed on hardware. Details: [docs/investigations/2026-11-29-monitor-sleep-during-pcvr.md](docs/investigations/2026-11-29-monitor-sleep-during-pcvr.md).

**Air Link shaking or judder?** Global defaults has an optional **Air Link Stability (Workaround)** preset. It is the combined encoding configuration that stopped the shaking on a tested Quest 3 Air Link system (H.264, sliced encoding On, encode width 2912, dynamic bitrate up to 150 Mbps, automatic bitrate, ASW off). Apply preset saves it, writes and verifies the Link registry, and offers an OVRService restart when no VR session is running; then reconnect Air Link. It is a workaround, not a guaranteed fix; to go back, choose another preset. Details: [docs/investigations/2026-11-29-air-link-stability-workaround.md](docs/investigations/2026-11-29-air-link-stability-workaround.md).

### 4. Per-game profiles (optional)

1. Open **Profiles** → **New profile** (or pick a built-in preset such as MSFS 2024 or Beat Saber).
2. Set the **executable name** (for MSFS 2020 use `FlightSimulator`; for MSFS 2024 use `FlightSimulator2024`) and any overrides (Link, OpenXR runtime, game settings).
3. Optionally **Launch** from the library / profile (`steam://run/{appId}`), or use the **ignore list** so noisy helper processes do not steal the profile.
4. When that game starts, the profile auto-applies and you get a tray notification.
5. When the game exits, **global defaults are restored** automatically. Mid-session you can **save last-good** SS/ASW/HUD into the active profile.

Export/import profiles and full settings from **Advanced**.

### 5. Quest Link / headset tweaks

- **Quest Link** registry settings usually need a Link reconnect or **OVRService** restart — use **Service & Startup** or the tray menu.
- **Headset** (ADB) tweaks (CPU/GPU, refresh rate, texture size, etc.) apply when a trusted Quest connects. Enable **Developer Mode** on the headset and approve USB debugging once, **or** use **Wireless ADB** (Enable tcpip once, or Wireless debugging **Pair** + Connect). These settings do not survive a headset reboot; the tray re-applies them on connect.
- Take a Quest screenshot from the tray **Screenshots** menu, Headset / Quest Link pages, hotkeys, or voice. **Take screenshot** prefers Quest Link / Air Link mirror capture when Meta Link is actively streaming, then falls back to ADB. **Take Quest Link mirror screenshot** uses Meta's Oculus Mirror with no ADB required. **Take headset screenshot (ADB)** needs a trusted USB or wireless ADB headset. PNGs save under `%AppData%\MetaQuestTrayTool\screenshots\`.
- Only **real VR headsets** are trusted. Phones, tablets, and Android emulators are ignored.
- **Status** / **Info** show PCVR Ready, battery / Wi‑Fi (via ADB), and session type (Air Link vs wired, Steam Link / SteamVR, Virtual Desktop).

### 6. Tray menu quick actions

**Right-click** the tray icon for:

- Open Settings, Meta Horizon Link, Oculus Debug Tool
- Start SteamVR over Link, Open SteamVR Home, Recover PCVR, Cycle Perf HUD, Save last-good
- Game Settings (SS, ASW, FOV, …), Profiles, Quest Link, Screenshots, OpenXR, Audio, Power, Headset (ADB), HotKeys / Voice
- Start / stop / restart **OVRService**, Check for updates, VR Tools, Donate, Exit

### 7. HotKeys and voice (optional)

On **Tray Tool**:

- **HotKeys** — Enable → Configure. Defaults **Ctrl+Numpad 0–9** (ASW, SS cycle, apply global, restart OVRService, Perf HUD, open Meta Link, Dash → SteamVR), plus **Ctrl+Shift+Num 0** for Start SteamVR, **Ctrl+Shift+Num 8** for smart screenshot, and **Ctrl+Shift+Num 9** for ADB headset screenshot. Assign **Quest Link mirror screenshot**, **Open Debug Tool**, or **Open SteamVR Home** if you want them. **Required for mid-session control in SteamVR** — an elevated tray cannot be clicked from SteamVR.
- **Voice commands** — Enable → Configure. Default **push-to-talk Ctrl+Shift+V**, then say e.g. “A S W off”, “dash to steam v r”, “open steam v r home”, “take screenshot”, “take link screenshot”, or “take headset screenshot”. Optional mic preference, min confidence, and custom phrases. Same actions as hotkeys when you cannot reach the tray.
- **Headset announcements** — Enable **Speak status in headset** to hear game name, profile armed/applied/restored, transport, OpenXR runtime, audio routing, recovery, SteamVR, HotKey/voice command results, screenshot confirmations, and concise manual action results. Full diagnostics stay in Log; configure the announcement categories and test the Quest audio path on the **Tray Tool** page.
- **Experimental MSFS 2024 VR launch** — Enable it inside the MSFS 2024 personal profile to prepare Meta Link/SteamVR, use `-FastLaunch`, and optionally send `Ctrl+Tab` after a configurable delay. It is off by default and best-effort; it cannot click verification dialogs or know when a flight is ready.

Full shortcut and phrase list: [docs/VOICE-AND-HOTKEYS.md](docs/VOICE-AND-HOTKEYS.md).

### 8. Tips

- **Themes:** Pure Black (default), Dark, or Light — change on the **Tray Tool** page.
- **Updates:** Tray Tool → Check for updates on start (on by default), **Also check while running** (default weekly: daily / 3 days / week / 2 weeks / month / off), or **Check now** / tray menu **Check for updates…**. Confirms, downloads the latest Setup.exe from GitHub, exits the app, then installs over the current location (ADB is stopped first so bundled platform-tools can be replaced). In development builds: **Update channel** Stable (Recommended, default) / Beta / Experimental, never a downgrade, no install during a PCVR session, settings backed up first ([docs/UPDATE-SYSTEM.md](docs/UPDATE-SYSTEM.md)).
- **Start minimized** and **minimize-on-close** keep the app in the tray instead of the taskbar.
- **Service & Startup** highlights **Start** or **Stop** based on whether `OVRService` is running; optional **Manual-at-boot** (no OVRService at Windows sign-in) with documented limits
- Newer Meta runtimes may reject some `server:` ASW commands; check **Log** if something does not apply.
- Pixel density changes often need a **new VR session** to take effect.
- Meta’s old **Oculus Home** is gone — use **Dash → SteamVR** and optional **SteamVR Home** instead.

---

## Requirements

- Windows 10 / 11 (64-bit)
- [Meta Quest PC app](https://www.meta.com/quest/setup/) and/or [SteamVR](https://store.steampowered.com/app/250820/SteamVR/) for the features you use
- For **Headset (ADB)**: Quest **Developer Mode** + USB debugging approval, **or** Wireless ADB (same Wi‑Fi; Enable tcpip once, Wireless debugging **Pair** + Connect, or SideQuest running on the headset which can open port **5555**). ADB is bundled — no Android Studio required

### Steam Link vs Quest Link — which one do I need?

These are **two different PCVR pipes**. This tray can push far more over **Quest Link** than over the **Steam Link app**. Plain-English guide: [wiki — Quest Link vs Steam Link](https://github.com/Eliminater74/MetaQuestTrayTool/wiki/Quest-Link-vs-Steam-Link).

| You start on the Quest… | What carries the picture | What this tray can change from the PC |
| --- | --- | --- |
| **Quest Link** or **Air Link** (Meta) | Meta Horizon Link + `OVRService` | **Full tweaks:** Game Settings SS / ASW / FOV, Quest Link bitrate / encode / sharpening, OpenXR, audio, power. Optional **PreventDashLaunch** so SteamVR games run *over Link* instead of Dash. Headset CPU/GPU still needs **ADB**. |
| **Steam Link** (Steam app) | Steam only — **no Meta PC app required** | **Not** SS / ASW / FOV / Link bitrate (skipped on purpose — Steam owns the stream). OpenXR assist, audio, power, HotKeys still work. **Headset tweaks = ADB only.** Quality = Steam Link in the headset + SteamVR Video. |

**Want SteamVR games *and* the full tray (OTT-style)?** Do **not** use the Steam Link app. Use **Quest Link / Air Link** + **PreventDashLaunch** on Service & Startup (Dash is blocked via registry — this tool does not kill Meta processes). That is the intended Steam-first path.

**Steam Link app only (no Meta)?** You can uninstall Meta Horizon Link. Skip Quest Link, OVRService, and PreventDashLaunch. Use **Headset** (ADB) if you still want CPU / GPU / FFR on the Quest.

**This tray tool targets Quest Link + SteamVR OpenXR.** Steam Link / Virtual Desktop sessions still get OpenXR assist, audio, power, and ADB; Game Settings / Quest Link pages will show they are skipped.

**Meta Horizon Link at startup:** Meta usually opens because **`OVRService`** is a Windows service set to **Automatic** at install (not listed in Settings → Startup apps). **Service & Startup** can set **Manual** so the runtime does not start at boot — with clear notes on what that does and does not do. You must **Start** OVRService, open Meta Horizon Link, or enable **Start Oculus service when tool starts** before Quest Link PCVR. Meta updates may reset Automatic; the tray can re-apply Manual on launch. This does **not** block Meta when you deliberately start Link. Steam Link–only with no Quest Link: uninstall Meta PC software.

---

## What works now

### v1.2.2 stable release

**[v1.2.2](https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest)** is the latest stable release. See **[CHANGELOG.md](CHANGELOG.md)** for every release. Headset ADB stays idle until a confirmed PCVR session or an explicit headset action. The tray does not poll ADB in the background, does not disconnect phones, TVs, or emulators, and does not kill the shared ADB server when a Link session ends. **Check ADB now** on the Headset page is the one-time probe. Quest Link encode width includes 4128. Video codec is Default, H.264 (remove HEVC override), H.264 (explicit, `HEVC=0`) or H.265/HEVC (`HEVC=1`); sliced encoding is Default, Disabled (`NumSlices=1`) or On (`NumSlices=5`). The explicit H.264 and On values are what Oculus Debug Tool wrote on Meta Horizon Link 210.0.0.99.541. Global defaults offers the optional **Air Link Stability (Workaround)** preset. Tray Tool can open Meta Horizon Link once at startup, and can turn Windows HDR off while the tray is running and restore only the displays it changed; both are off by default. Experimental GPU level 7 and 144/207 Hz stay off unless you opt in, and they are not hardware-accepted. No page edits ALVR or posts Pyrowave.

### Shell & tray

- Notification-area host with themed menu (**Pure Black** / Dark / Light)
- OTT-style sidebar: **Status** (default), Game Settings, Tray Tool, Power Options, Service & Startup, Log Window, Advanced, Quest Link, Headset, **VR Tools**, Info — plus Donate / About
- Hover tooltips; close-to-tray; start minimized; hide from Alt+Tab; single-instance
- **Hands-free Administrator mode** (on by default): one Windows approval, then elevated at logon so OpenXR / OVRService / profiles never need UAC in-headset. **SteamVR cannot click that elevated tray** (Air Link → SteamVR included) — use HotKeys, voice, and automation mid-session
- **Administrator only from a protected install (on this branch, unreleased):** the tray runs elevated only when installed for all users (Program Files, the Setup default). Installed "for me only", copied to a user folder, or run from a build folder, it runs without Administrator rights and says why — any program could otherwise change its files and gain Administrator ([docs/INSTALLATION-SECURITY.md](docs/INSTALLATION-SECURITY.md))
- Settings in `%AppData%\MetaQuestTrayTool\settings.json` (profiles in `profiles.json`) — durable flush + `.bak`/`.bak2` so a power cut does not wipe your options
- **Unelevated control (Experimental, unreleased, on this branch):** Service & Startup → *Unelevated control* lets the tray's own unelevated programs read its status through a secured local pipe — the foundation for VR menus that SteamVR can click. First client: **Bridge Control** (*Open Bridge Control (unelevated)*). Read-only by default; *Allow changes* adds only the OpenXR runtime, OVRService start / stop / restart and startup type, and PreventDashLaunch — each confirmed where it can disturb anything and read back — refused during PCVR sessions, game profiles and Observe Only. Every OpenXR switch, from any part of the tray, now checks the runtime before registering it machine-wide. The tray's own windows still run elevated. Not hardware-tested yet ([docs/PRIVILEGED-BRIDGE.md](docs/PRIVILEGED-BRIDGE.md))

### Status & SteamVR awareness

- Live **Status** chips: PCVR Ready, SteamVR install/running/Stable|Beta, OpenXR, OVRService, elevation, session type, ADB, battery/Wi‑Fi, active profile, HotKeys/Voice, Dash→SteamVR armed, GPU, audio
- **SteamVR install detect** (path, file version, Stable vs Beta) with Install SteamVR action
- **PCVR Ready** checklist on Info (Steam-biased) with fix actions; sanitized support ZIP export includes `session-trace.log` for freeze timelines (v1.1.35)
- **Recover PCVR** after a Link / Steam / VD drop (tray + Info)
- Session probe: Meta Air Link vs wired (`DeviceCache` `isUsingAirLink`), Steam Link / SteamVR, Virtual Desktop

### Game settings & profiles

- ODT via `OculusDebugToolCLI`: Super Sampling, ASW (Auto / Off / 45 / 30 / 18), FOV H/V, Adaptive GPU, mip flags, FOV stencil, Visual HUD, OVR priority — plus tray **Cycle Perf HUD**
- **Open Oculus Debug Tool GUI** (`OculusDebugTool.exe`) from shell / tray / hotkey / voice
- Personal profiles: auto-apply on process start → restore global on exit; Steam/Meta library picker + cover art; **Launch** (`steam://run`); ignore list; **save last-good**; Link + OpenXR overrides; custom CLI / ADB lines; built-in global + game presets (MSFS 2024, Beat Saber, etc.)
- Optional **close overlays on Link connect** (Afterburner / RTSS / CAM / iCUE-style list)

### Quest Link / Dash → SteamVR

- Link registry (`RemoteHeadset`): bitrate presets through 960 Mbps, startup protection for fixed bitrate and DBRMax values above the old 500 Mbps ceiling, encode width through 4128, video codec (Default / H.264 / HEVC), sliced encoding (Default / Disabled), sharpening, distortion, DBR / max / offset, Mobile ASW — presets on Quest Link page — see [docs/ODT-REGISTRY.md](docs/ODT-REGISTRY.md)
- **PreventDashLaunch → SteamVR over Link**: registry blocks Dash (no Meta process killing); auto-start SteamVR on Meta Link connect; optional restart OVRService when SteamVR exits (tray / Ctrl+Num 0 / voice “dash to steam v r”)
- **SteamVR Home** (`steamtours.exe`) on demand — Service & Startup / tray / hotkey / voice (Meta’s old Oculus Home is gone)
- **Open Meta Horizon Link** from tray / hotkey / voice, with an optional Tray Tool setting to open it once at startup
- Optional Tray Tool setting to turn Windows HDR off while the tray is running and restore only the displays it changed

### OpenXR / audio / power

- Switch ActiveRuntime Meta vs SteamVR (global + per-profile); apply preferred on start; 64-bit and 32-bit OpenXR registry views are reported separately when they differ
- **Steam Link assist**: force SteamVR OpenXR while Steam Link / SteamVR is active, restore preferred when it ends
- Under Steam Link / VD, live Meta Link registry + ODT writes are gated (there is no PC command path like Quest Link); you can still edit and save Quest Link presets for the next Meta Link / Air Link session. ADB / OpenXR / power / audio still apply — [full comparison](https://github.com/Eliminater74/MetaQuestTrayTool/wiki/Quest-Link-vs-Steam-Link)
- Audio auto-switch when Link audio is active (does not steal speakers just because Meta virtual audio is installed); separate **communications** playback/recording pickers
- Power plan auto-switch, USB selective suspend off, restart `OVRService` after sleep

### Headset (ADB)

- Bundled Google platform-tools; independent CPU/GPU levels 0–4, texture size, model-aware refresh, Dynamic/Fixed FFR, chroma, capture settings, recording start/stop/download, 10-second runtime logcat performance samples, guarded experimental rendering, live documented-default reset, paste text / proximity / guardian helpers
- Auto-apply on connect (props reset on Quest reboot)
- **Wireless ADB**: host, connect port, **Pair** (pairing port + code), Connect / Disconnect for that saved endpoint only, Enable tcpip over USB, auto-reconnect during a PCVR session (saved IP only — no LAN scan, no idle polling) — SideQuest on the headset can also open an ADB port (often 5555)
- Other ADB devices stay connected. Quest commands run only on the classified, trusted headset. The old “VR headsets only” disconnect is retired, including for settings files that had it on
- **Pause ADB** (tray → Headset (ADB)): suppress automatic session ADB until you resume, or for 2 hours. Resume waits for a PCVR session and does not poll while idle. Manual actions such as **Check ADB now** still run when you request them
- **Take screenshot** (tray **Screenshots**, Headset / Quest Link / Tray Tool pages, **Ctrl+Shift+Num 8**, or voice “take screenshot”): prefers Quest Link mirror capture while Meta Link is actively streaming, then falls back to trusted-headset ADB. **Ctrl+Shift+Num 9** or voice “take headset screenshot” forces ADB. PNGs save to `%AppData%\MetaQuestTrayTool\screenshots\` and the app says **“Screenshot taken.”** in the Quest when headset announcements can reach the audio path
- **Stop & download latest recording** stops headset capture, finds the newest MP4/MOV in known Quest recording folders, pulls it into `%AppData%\MetaQuestTrayTool\captures\`, and verifies the file is non-empty before reporting success
- Trusted VR headset serial only — phones / tablets / emulators ignored
- Battery / charge / Wi‑Fi status via ADB dumpsys

### HotKeys, voice, updates, tools

- HotKeys: default **Ctrl+Numpad 0–9**, **Ctrl+Shift+Num 0** for Start SteamVR, **Ctrl+Shift+Num 8** for smart screenshot, and **Ctrl+Shift+Num 9** for ADB screenshot; configure UI; assign Link mirror screenshot / Debug Tool / SteamVR Home / recover / OpenXR / overlays / GPU preset / Exit app
- Voice: Windows speech, PTT (**Ctrl+Shift+V**) or always-on, mic picker, min confidence, custom phrases, spoken confirm — recover PCVR, desktop/VR audio, OpenXR meta/steam, close overlays, GPU preset, smart / Link mirror / ADB screenshots — [docs/VOICE-AND-HOTKEYS.md](docs/VOICE-AND-HOTKEYS.md)
- **Headset announcements** (Tray Tool): TTS in the Quest on connect, the wait before SteamVR, SteamVR closed + 10s Meta service stop (spoken *before* OVR drops), profile apply/restore, game/profile launch, manual action, HotKey, voice, screenshot, audio/headset/recovery results, and experimental MSFS outcomes — when desktop toasts are not visible in-headset
- **Experimental MSFS 2024 VR launch** (opt-in per profile): prepares Meta Link or SteamVR over Link, starts with `-FastLaunch` when no custom arguments are set, then optionally focuses the launched simulator window and sends a configured VR toggle. Best-effort only; it does not click verification dialogs or detect when a flight is ready.
- In-app updates from GitHub `v*` (on start, schedule, or Check now) — shows **what's new** before you install; ADB stopped before Setup; Setup itself shows the changelog page. Release installers publish a SHA-256 checksum sidecar; source checkout revalidates and locks installer bytes immediately before launch
- **VR Tools** page + tray: curated third-party links (Play more games, Overlays, Performance, Wireless PCVR, Quest & sideloading, Tracking, Essentials)
- Backup export/import from Advanced; Donate (PayPal); **quiet tray idle** — adaptive watcher cadence (~30–45s when unused, faster only in PCVR / armed features); timers stop when features are off; Status/Info pause when the shell is hidden to the tray; shared Link probe caches

### Out of scope / not planned

- **Permanent AirLink** (Meta-side)
- Full Dash Manager–style dash customizer / permanently replacing `OculusDash.exe`
- Reviving **Oculus Home / Homeless** (use Dash → SteamVR + optional SteamVR Home)
- Authenticode code-signed Setup.exe (SmartScreen may warn until budget allows)
- macOS / Linux; hotkey profiles per game (global only today)

### Runtime caveats

- Newer Meta runtimes may reject `server:` ASW CLI — check **Log**
- Pixel density / SS often needs a **new VR session**
- Link registry changes usually need a **Link reconnect** or `OVRService` restart
- ADB `debug.oculus.*` props **reset on Quest reboot** — leave apply-on-connect on
- Wireless ADB is **not** Air Link — separate Developer Mode / pair flow
- PreventDashLaunch blocks Dash via registry only — this tool does **not** kill Meta processes or replace `OculusDash.exe` on disk

See [ROADMAP.md](ROADMAP.md) and [TODO.md](TODO.md) for history and remaining housekeeping.

---

## Project docs

| File | Use when you need to… |
| --- | --- |
| [docs/README.md](docs/README.md) | Index of all documentation |
| [docs/ODT-REGISTRY.md](docs/ODT-REGISTRY.md) | ODT registry observations, verification limits, and CLI reference |
| [docs/VOICE-AND-HOTKEYS.md](docs/VOICE-AND-HOTKEYS.md) | Hotkey shortcuts and voice phrase reference |
| [docs/media/README.md](docs/media/README.md) | Screenshots and demo video |
| [docs/SECURITY.md](docs/SECURITY.md) | Update verification and local-data safety notes |
| [docs/PRIVILEGED-BRIDGE.md](docs/PRIVILEGED-BRIDGE.md) | Privileged IPC bridge and Bridge Control (Experimental): architecture, allowlist, OpenXR trust policy, overlay endpoint, threat model, client API, migration inventory, reviews |
| [docs/INSTALLATION-SECURITY.md](docs/INSTALLATION-SECURITY.md) | Why Administrator needs the all-users install (Experimental), per-user installs, moving to all users |
| [docs/RESOURCE-EFFICIENCY.md](docs/RESOURCE-EFFICIENCY.md) | How the tray stays light: rules, measured baseline, module lifecycle, shared telemetry |
| [docs/RELEASE-CHANNELS.md](docs/RELEASE-CHANNELS.md) | Stable / Beta / Experimental channels, version and tag rules, GitHub Latest |
| [docs/channels/](docs/channels/) | Per-channel pages: [Stable](docs/channels/STABLE.md), [Beta](docs/channels/BETA.md), [Experimental](docs/channels/EXPERIMENTAL.md) |
| [docs/BRANCHING-STRATEGY.md](docs/BRANCHING-STRATEGY.md) | `experimental` → `beta` → `main`, promotion and hotfix procedure |
| [docs/UPDATE-SYSTEM.md](docs/UPDATE-SYSTEM.md) | In-app updater: eligibility, verification, install safeguards |
| [docs/RELEASE-CHECKLIST.md](docs/RELEASE-CHECKLIST.md) | Release procedure (owner-authorized publishing only) |
| [CONTRIBUTING.md](CONTRIBUTING.md) | Where to start work, build and test |
| [ROADMAP.md](ROADMAP.md) | See the planned phases and why they exist |
| [TODO.md](TODO.md) | Check what is done vs next, checkbox style |
| [REDDIT.md](REDDIT.md) | Copy-paste Reddit announcement (title + body) |
| [installer/README.md](installer/README.md) | Build the Windows Setup.exe locally |

---

## Build from source (developers)

**Requirements:** [Visual Studio Community](https://visualstudio.microsoft.com/vs/community/) with the **.NET desktop development** workload, or .NET 8 SDK.

**Visual Studio:** open `MetaQuestTrayTool.sln`, choose `Debug` or `Release`, press F5.

**Command line:**

```powershell
dotnet restore .\MetaQuestTrayTool.sln -r win-x64 --locked-mode
dotnet build .\MetaQuestTrayTool.sln -c Release --no-restore
dotnet test .\MetaQuestTrayTool.sln -c Release --no-restore --no-build
dotnet run --project .\src\MetaQuestTrayTool\MetaQuestTrayTool.csproj
```

Starting or stopping `OVRService` during development may require running as Administrator.

### Build Setup.exe locally

```powershell
winget install --id JRSoftware.InnoSetup -e   # once
.\scripts\build-installer.ps1
```

Output: `dist\development\MetaQuestTrayTool-Setup-<version>-dev.exe` plus its `.sha256.txt`. Local builds are development builds (`+dev` product version, "development build" in Setup and the app); only the Release workflow builds the official installers, one shared script for every channel: `-Channel Stable|Beta|Experimental -OfficialRelease` into `dist\stable\`, `dist\beta\` or `dist\experimental\`. Details: [installer/README.md](installer/README.md).

### GitHub Actions

- Every push and pull request on `main`, `beta` and `experimental` runs **CI** (locked restore, build, tests, coverage gate, vulnerable-package check, version and README banner checks, and publish smoke test). Branch pushes never publish releases.
- **CodeQL** runs on pushes and pull requests for the same three branches, by manual dispatch, and weekly on `main`. **Dependabot** watches NuGet packages and GitHub Actions.
- Pushing a release tag runs **Release**: `vX.Y.Z` (Stable, from `main`, becomes Latest), `vX.Y.Z-beta.N` (Beta, from `beta`) or `vX.Y.Z-experimental.N` (Experimental, from `experimental`), both prereleases that never become Latest. It checks that the tag's commit is on the channel's branch, builds the official Setup.exe with pinned Inno Setup, uploads it with its checksum as a draft, verifies both on GitHub and then publishes the [GitHub Release](https://github.com/Eliminater74/MetaQuestTrayTool/releases). Releases are the owner's decision; follow [docs/RELEASE-CHECKLIST.md](docs/RELEASE-CHECKLIST.md).

New work starts on `experimental`; see [CONTRIBUTING.md](CONTRIBUTING.md) and [docs/BRANCHING-STRATEGY.md](docs/BRANCHING-STRATEGY.md).

---

## Inspired by

- [Oculus Tray Tool](https://www.guru3d.com/download/oculus-traytool-download/) by ApollyonVR
- [Oculus_Tray_Manager](https://github.com/DevOculus-Meta-Quest/Oculus_Tray_Manager) (earlier C# conversion of OTT)
- [MetaQuestTrayManager](https://github.com/DevOculus-Meta-Quest/MetaQuestTrayManager) (earlier WPF rewrite)
- [Oculus VR Dash Manager](https://github.com/DevOculus-Meta-Quest/Oculus-VR-Dash-Manager)

This repo is a clean start. The old conversion work stays in those repositories.
