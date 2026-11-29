# Meta Quest Tray Tool wiki

Windows tray app for **Quest Link / Air Link + SteamVR OpenXR**. Free, modern OTT-inspired settings — a **new C# app**, not a decompile of ApollyonVR’s Oculus Tray Tool.

**Latest stable release:** [v1.2.2](https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest). v1.1.37, v1.2.0-beta.1 and v1.2.1 installs update to it in-app. v1.2.1 added the optional **Air Link Stability (Workaround)** preset and fixed an Exit hang; v1.2.2 lets Setup replace a running `adb.exe`. Experimental GPU level 7 and 144/207 Hz stay off unless opted in and are not hardware-accepted. ALVR and Pyrowave have no production editor.

**Previous releases:** [v1.2.1](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.2.1) (stable) · [v1.2.0-beta.1](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.2.0-beta.1) (public beta) · [v1.1.37](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.37) (stable)

v1.1.37 keeps headset ADB off until a confirmed PCVR session or an explicit action such as **Check ADB now**. It does not disconnect other ADB devices and does not kill the shared ADB server when Link ends. v1.1.36 Quest Link encode width 4128, codec, sliced encoding, startup Meta Horizon Link, and temporary Windows HDR remain.

[[What-s-New|What's new since the old wiki]] · [Download v1.2.2](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.2/MetaQuestTrayTool-Setup-1.2.2.exe) · [GitHub repo](https://github.com/Eliminater74/MetaQuestTrayTool) · [Donate](https://www.paypal.com/donate/?business=X76ZW4RHA6T9C&no_recurring=0&item_name=Eliminater74+builds+Meta+Quest+Tray+Tool+%E2%80%94+free+Quest+Link+%26+SteamVR+tray+settings.+Your+gift+keeps+it+going.&currency_code=USD)

---

## Watch

| Video | What it shows |
| --- | --- |
| [Walkthrough (25 Aug 2026, v1.1.18)](https://github.com/Eliminater74/MetaQuestTrayTool/raw/main/docs/media/demo.mp4) | Full shell walkthrough — Status, pages, profiles, VR Tools |
| [Earlier walkthrough (13 Aug 2026)](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.1.2/walkthrough-2026-08-13.mp4) | Previous recording (pre–Status / VR Tools stills) |

**Screenshot gallery:** [[Screenshots-and-Videos]] · [docs/media](https://github.com/Eliminater74/MetaQuestTrayTool/blob/main/docs/media/README.md)

<p align="center">
  <a href="https://github.com/Eliminater74/MetaQuestTrayTool/raw/main/docs/media/demo.mp4">
    <img src="https://raw.githubusercontent.com/Eliminater74/MetaQuestTrayTool/main/docs/media/00-status.png" alt="Status dashboard" width="720"/>
  </a>
</p>

---

## Start here

1. **Pick your pipe** — [[Quest-Link-vs-Steam-Link]] (Quest Link vs the Steam Link app — they are not the same)
2. [[Getting-Started|Install and first launch]]
3. Skim [[What-s-New|What's new]] if you last used the app around v1.1.18 or earlier
4. Set [[Game-Settings-and-Profiles|global defaults + per-game profiles]]
5. Tune [[Quest-Link]] bitrate / encode, then [[Dash-to-SteamVR]] if you want SteamVR games **over Link** (full tweaks). Skip this if you only use the Steam Link app.
6. Configure [[HotKeys-Voice-and-Announcements]] **before** you put the headset on

**SteamVR cannot click an elevated tray menu.** Mid-session control is HotKeys, voice, and automation — not the tray icon.

---

## What the app does

| Area | Highlights |
| --- | --- |
| Status | Live PCVR Ready chips, session type (Air / wired / Steam Link / VD), SteamVR install, GPU, battery/Wi-Fi, support diagnostics |
| Game settings | Super Sampling, ASW, FOV, HUD via Oculus Debug Tool CLI + GUI, observed mapping fixes |
| Profiles | Auto-apply on game launch, restore globals on exit, library Launch |
| Quest Link | Bitrate presets through 960 Mbps, encode width, HEVC, sharpening, DBR/DBRMax preservation, Mobile ASW, editable saved presets, mirror screenshots |
| Dash → SteamVR | PreventDashLaunch registry (no Meta process killing); auto SteamVR on real Link stream |
| OVRService | Start / stop / restart; **Manual-at-boot** so Meta does not pop at Windows sign-in |
| OpenXR | Switch Meta vs SteamVR (global + per-profile); Steam Link assist |
| Audio / power | Switch to headset on PCVR start, restore desktop on exit; power plan; USB suspend |
| Headset ADB | On demand after a PCVR session or Check ADB now; CPU/GPU/refresh/FFR; recording/download; performance samples; Wireless Pair; Pause ADB; ADB screenshots |
| Voice / HotKeys | Ctrl+Numpad, push-to-talk, bindable Exit, headset spoken status, smart / Link / ADB screenshot commands |
| Updates / support | Private checked installer download, SHA-256 sidecars, sanitized support ZIP, durable settings backups |

---

## Requirements

- Windows 10 / 11 (64-bit)
- [Meta Quest PC app](https://www.meta.com/quest/setup/) for Quest Link / Air Link features
- [SteamVR](https://store.steampowered.com/app/250820/SteamVR/) for Steam PCVR
- Headset ADB: Quest **Developer Mode** (USB or Wireless debugging). ADB is bundled.

Installer is **self-contained** (.NET 8 included). Settings live in `%AppData%\MetaQuestTrayTool\` and survive uninstall.

---

## Wiki map

- [[Getting-Started]]
- [[What-s-New|What's New]]
- [[Quest-Link-vs-Steam-Link]]
- [[Shell-and-Tray]]
- [[Game-Settings-and-Profiles]]
- [[Quest-Link]]
- [[Dash-to-SteamVR]]
- [[Service-and-Startup]]
- [[Headset-ADB]]
- [[Audio-and-Power]]
- [[HotKeys-Voice-and-Announcements]]
- [[Troubleshooting]]
- [[FAQ]]
- [[Screenshots-and-Videos]]
