# Oculus Rift and Rift S

The Rift (CV1) and Rift S are **PC-connected** headsets: they render on the PC and connect by HDMI or DisplayPort plus USB. They have no Android system, so nothing in this app that talks to a headset over ADB applies to them. Most PC-side features use the same Meta runtime and should apply, but **none of this has been confirmed on a Rift or Rift S by this project yet**. Reports from Rift owners are welcome (see the tests below).

## How the app recognizes a Rift

The Headset and Quest Link pages list the Meta USB devices Windows reports (no ADB, no network). Product IDs used:

| Headset | USB ID | Evidence |
| --- | --- | --- |
| Rift CV1 | `2833:0031` (also `1031`, `2031`, `3031`) | Public usb.ids list, Wikidata |
| Rift S | `2833:0051` | Community-reported (linux-hardware.org, OpenHMD/Monado drivers); needs a tester's confirmation |
| Rift DK2 / DK1 | `2833:0021`, `2833:2021` / `2833:0001` | Public usb.ids list |

Sensors, audio, and hub functions (for example CV1 sensor `2833:0211`) are ignored. When a Rift is detected, those pages show a notice; nothing is hidden.

## What applies

| Feature | Rift / Rift S | Status |
| --- | --- | --- |
| Meta runtime (OVRService) start, stop, restart, boot mode | Expected to apply | Not hardware-confirmed |
| Oculus Debug Tool: supersampling (pixel density), ASW, FOV | Expected to apply (runtime-side) | Not hardware-confirmed |
| Game profiles (process watch, ODT values, power plan, audio, OpenXR runtime) | Expected to apply | Not hardware-confirmed |
| OpenXR runtime switching | Expected to apply | Not hardware-confirmed |
| Audio device switching ("Rift" name hint already present) | Expected to apply | Not hardware-confirmed |
| Windows power plan, USB selective suspend view | Applies (PC only) | — |
| Global hotkeys, voice commands | Applies (PC only) | — |
| Performance page PC metrics, PC benchmarks | Applies (PC only) | — |
| SteamVR integration, SteamVR frame timing (overlay companion) | Expected to apply | Not hardware-confirmed |
| Check USB connection | Shows the Rift and its negotiated USB speed; no Link session is expected | Not hardware-confirmed |

## What does not apply

Headset ADB settings, CPU/GPU levels and the thermal watch, refresh-rate properties, capture and recording, headset screenshots over ADB, headset announcements over ADB, the headset CPU/GPU reading, headset Wi-Fi in the network check, and the Quest Link encode settings (bitrate, encode width, codec, sharpening). A Rift session is not a Link session; Rift-specific session detection (LEG-003) is not implemented yet, so profiles that wait for a Link session may not trigger for Rift users.

## Community acceptance tests (HW-013)

Each report should include: headset (Rift CV1 or Rift S), Windows version, GPU and driver, Meta Horizon Link / Oculus app version, this app's version, and the support ZIP (Advanced page).

| # | Preconditions | Procedure | Expected | Failure indicators | Recovery |
| --- | --- | --- | --- | --- | --- |
| R1 | Rift connected, Oculus/Meta app running | Open Headset page, then Quest Link page | Notice: "Rift S detected (PC-connected headset)…" (or "Rift…") on both pages | No notice, or a Quest named instead; record the USB IDs from **Check USB connection** | — |
| R2 | Same | Performance → **Check USB connection** | Rift listed with negotiated USB speed; no "no active Link session" line | Wrong name, speed unavailable, error | — |
| R3 | Headset idle in Home | Service & Startup: restart OVRService | Runtime restarts; headset returns to Home | Runtime does not return; error dialog | Restart the Oculus/Meta app |
| R4 | A game you can launch | Set Oculus Debug Tool supersampling 1.3 and ASW off from Game Settings, start the game | Values visible in the Debug Tool GUI while the game runs; sharper image | Values not applied; error in the log | Set supersampling back to 0 (default) |
| R5 | Game profile for that game | Enable auto-apply profiles, start the game | Profile applies (log line), restores on exit | No apply; or applies only after Link-specific events (LEG-003) | Disable auto-apply |
| R6 | SteamVR installed | Switch OpenXR runtime to SteamVR and back | Runtime switch reported and effective | Wrong runtime active | Switch back to Oculus in the Meta app |
| R7 | Rift audio device present | Enable audio auto-switch | Default output moves to the Rift headphones when the session starts | No switch | Pick the device in Windows Sound settings |
| R8 | — | Click **Check ADB now** on the Headset page | Clear message that no ADB headset is connected; no error dialogs | Confusing ADB errors | — |

Record passes as well as failures. Results go into `docs/research/` with the date, build numbers, and tester.
