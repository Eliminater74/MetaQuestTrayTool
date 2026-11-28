# 16 — Legacy headset support (Rift, Rift S)

Community feedback includes Rift S users, including 3D content creators. Rift and Rift S are **PC-connected** headsets: no Android, no ADB, no headset CPU/GPU levels, no Link encoder. Many PC-side features should still apply.

## Compatibility audit (code reading, 2026-11-25; not run on a Rift)

| Feature | Expected on Rift / Rift S | Evidence | Status |
| --- | --- | --- | --- |
| OVRService start/stop/restart, boot mode | Applies (same Meta runtime) | Service name is the same | Requires hardware verification |
| ODT SS / ASW / FOV via `OculusDebugToolCLI` | Applies to the runtime, not Link | CLI targets the runtime | Requires hardware verification |
| OpenXR runtime switch, per-profile runtime | Applies | Registry-based | Likely works |
| Game profiles (process watch, ODT overrides, power plan, audio) | Applies | Headset-agnostic code | Likely works |
| Audio device switching | Applies; "Rift" is already a name hint in `AudioDeviceService` | Code | Likely works |
| Power plan, USB selective suspend | Applies | Code | Works |
| Hotkeys, voice, benchmarks (PC side), Performance page PC metrics | Applies | Code | Works |
| Quest Link page (encode bitrate, width, codec, sharpening) | Does not apply | Rift has no Link encoder | Should be hidden or labeled |
| Headset page (ADB, levels, refresh, capture) | Does not apply | No ADB device | Should be hidden or labeled |
| Headset TTS announcements via ADB | Does not apply | ADB | Should be disabled for Rift |
| Smart screenshot via `OculusMirror.exe` | May apply (mirror is runtime-side) | Not verified | Requires hardware verification |
| Link session detection | Does not apply; a Rift session is not a Link session | Probe expects Link signals | Needs a Rift session state |

Safety: no Quest-specific command can reach a Rift because every headset write requires a classified Android ADB device. Keep that invariant.

---

### LEG-001 · Detect a connected Rift / Rift S
- **Priority / Status:** P2 · IMPLEMENTED · HARDWARE VALIDATION REQUIRED (HW-013)
- **Implementation (Phase 2):** `LegacyHeadsetDetector` classifies Meta USB devices from `UsbTopologyReader` (local SetupAPI list, no ADB, no network): DK1 `2833:0001`, DK2 `0021`/`2021`, CV1 `0031` (+ `1031`/`2031`/`3031` variants) from the public usb.ids list; Rift S `0051` from community sources (linux-hardware.org device page, OpenHMD/Monado drivers; researched 2026-11-28). Sensors, audio, and hubs are ignored. The ODT CLI headset enumeration path was not used.
- **Tests:** `LegacyHeadsetTests`.
- **Remaining:** a Rift S owner's USB IDs and support ZIP (HW-013), then mark the Rift S PID verified.

### LEG-002 · Hide or label Quest-only pages for Rift users
- **Priority / Status:** P2 · IMPLEMENTED (label, nothing hidden) · HARDWARE VALIDATION REQUIRED (HW-013)
- **Description:** When a Rift is plugged in, the Headset and Quest Link pages show a notice listing what does not apply (ADB settings, CPU/GPU levels, refresh, capture, Link encode) and what still does (runtime, Debug Tool, profiles, OpenXR, audio, power, hotkeys, SteamVR). Detection runs off the UI thread when the page becomes visible. With no headset connected nothing changes, so configuration stays possible. The USB check names a Rift as a PC-connected headset and does not report a missing Link session for it. Quest-only actions already require a classified Android ADB device, so nothing Quest-specific can reach a Rift (unchanged invariant).
- **Not done:** a manual "I use a Rift" setting and disabling Quest announcements for Rift users.

### LEG-003 · Rift session state
- **Priority / Status:** P3 · PLANNED
- **Description:** A session concept for Rift (runtime active + HMD present) so profiles, power plan, and benchmarks trigger for Rift users the way Link sessions do today.

### LEG-004 · Rift-specific documentation
- **Priority / Status:** P3 · IMPLEMENTED (documentation) · HARDWARE VALIDATION REQUIRED (HW-013)
- **Description:** [../wiki/Rift-and-Rift-S.md](../wiki/Rift-and-Rift-S.md) lists detection evidence, what applies, what does not, and eight community acceptance tests (preconditions, procedure, expected result, failure indicators, recovery).
