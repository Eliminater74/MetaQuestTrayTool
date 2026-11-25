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
- **Priority / Status:** P2 · RESEARCH REQUIRED
- **Description:** Identify a PC-connected Rift by USB VID/PID (Meta/Oculus VID `2833` with Rift CV1 and Rift S product IDs) and by `OculusDebugToolCLI` headset enumeration. Expose `HeadsetFamily.Rift` and `RiftS`.
- **Hardware:** Rift S and Rift CV1 owners (HW-013). Collect PIDs and CLI output from support bundles.
- **Acceptance:** Status page shows "Rift S (PC-connected)"; no ADB is attempted for it.

### LEG-002 · Hide or label Quest-only pages for Rift users
- **Priority / Status:** P2 · PLANNED
- **Description:** When the only detected headset is a Rift, or the user picks "I use a Rift / Rift S" in settings, collapse the Quest Link and Headset pages behind a "Quest only" notice and disable Quest announcements.
- **Dependencies:** LEG-001 or a manual setting.

### LEG-003 · Rift session state
- **Priority / Status:** P3 · PLANNED
- **Description:** A session concept for Rift (runtime active + HMD present) so profiles, power plan, and benchmarks trigger for Rift users the way Link sessions do today.

### LEG-004 · Rift-specific documentation
- **Priority / Status:** P3 · PLANNED
- **Description:** Wiki page listing what works on Rift / Rift S, what is Quest-only, and the hardware verification state per feature.
