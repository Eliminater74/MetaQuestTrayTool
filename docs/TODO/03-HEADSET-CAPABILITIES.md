# 03 — Headset capabilities

Research date 2026-11-25. Sources: [../research/HEADSET-PERFORMANCE-LEVELS.md](../research/HEADSET-PERFORMANCE-LEVELS.md), [../research/CAPABILITY-MATRIX.md](../research/CAPABILITY-MATRIX.md), and the code in `Services/HeadsetCapabilities` / `Services/Advanced/HeadsetFamily*.cs`. No headset was connected during this audit.

## Legend

| Mark | Meaning |
| --- | --- |
| **S** | Supported by this app and by the platform (documented or long-standing behavior) |
| **C** | Conditionally supported (needs a provider, mode, cable, or prerequisite) |
| **E** | Experimental in this app (opt-in, snapshot, guarded) |
| **U** | Unsupported (by the platform or deliberately refused by this app) |
| **?** | Unknown |
| **HW** | Requires physical hardware verification before any claim |

## Hardware capability matrix

| Capability | Rift (CV1) | Rift S | Quest 1 | Quest 2 | Quest Pro | Quest 3 | Quest 3S |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Connection | PC (HDMI + USB) | PC (DP + USB) | Android, USB/Wi-Fi | Android, USB/Wi-Fi | Android, USB/Wi-Fi | Android, USB/Wi-Fi | Android, USB/Wi-Fi |
| Android / ADB | U (none) | U (none) | S | S | S | S | S |
| Meta Link (USB) | n/a (native PC headset) | n/a | ? (legacy) | S | S | S | S |
| Air Link | n/a | n/a | U | S | S | S | S |
| Steam Link app / Virtual Desktop / ALVR | n/a | n/a | ? | C | C | C | C |
| ODT SS / ASW / FOV via this app | C · HW | C · HW | C | S | S | S | S |
| OVRService start/stop/restart | S · HW | S · HW | S | S | S | S | S |
| OpenXR runtime switch | S · HW | S · HW | S | S | S | S | S |
| Quest Link encode settings (bitrate, width, codec) | U | U | ? | S | S | S | S |
| CPU/GPU pins 0–4 (this app) | U | U | S | S | S | S | S |
| Meta-documented CPU levels | n/a | n/a | 0–4 (deprecated docs) | 0–6, 8 | 0–6, 8 | 0–6, 8 | 0–6, 8 |
| Meta-documented GPU levels | n/a | n/a | 0–4 (deprecated docs) | 0–5 | 0–5 | 0–6 | 0–6 |
| CPU/GPU 5, 6, 8 pinned via ADB | U | U | U | ? · HW | ? · HW | ? · HW | ? · HW |
| GPU level 7 (this app) | U | U | U | U | U | E · HW | U (refused) |
| Charging boost (GPU 640 MHz / CPU 2.21 GHz ceiling) | n/a | n/a | U | U | U | S (USB/AC, incl. Link cable) | S |
| Standard refresh (Hz) | 90 (fixed) | 80 (fixed) | 60, 72 | 60, 72, 80, 90, 120 | 72, 90 | 72, 80, 90, 120 | 72, 80, 90, 120 |
| Experimental 144 / 207 Hz property | U | U | U | U | U | E · HW | U (refused) |
| 240 Hz scaled panel | U | U | U | U | U | U (not written) | U |
| Texture size override | U | U | S | S | S | S | S |
| Fixed / dynamic foveation property | U | U | S | S | S | S | S |
| Local dimming property | U | U | U | U | E · HW | U | U |
| Eye-tracked foveated rendering | U | U | U | U | C (app/runtime feature) | U | U |
| ADB recording / screenshot | U | U | S | S | S | S | S |
| Battery temperature (dumpsys) | U | U | S | S | S | S | S |
| `dumpsys thermalservice` status | U | U | ? | ? · HW | ? · HW | ? · HW | ? · HW |
| Measured GPU clock (`kgsl cur_freq`) | U | U | ? | ? · HW | ? · HW | ? · HW | ? · HW |
| Audio device switching (Windows) | S | S | S | S | S | S | S |

Notes
- Rift and Rift S are PC-connected headsets. Nothing Quest-specific (ADB, Link encode, headset levels) may be sent to them. Today this holds because those features need an ADB device, which a Rift does not expose. The UI still shows the Quest pages; see LEG-001.
- "Meta-documented levels" are levels apps can **request** in specific modes. They are not a statement that an ADB pin to that level is accepted.
- Quest 3 and Quest 3S share Meta's level tables. This app still refuses level 7 and 144/207 Hz on 3S because no evidence exists for those on 3S.
- Meta VR Glasses appear in Meta's level docs; they are not PCVR headsets and are out of scope.

---

### CAP-001 · Surface the capability report in the UI
- **Priority / Status:** P2 · PLANNED
- **Description:** `HeadsetCapabilityDiscovery.Discover` already builds a report (model, family, Horizon OS build, fingerprint, standard rates, observed display modes, GPU property, battery temperature, capability states). Show it on the Headset page after **Check ADB now**, and drive control availability from it (UI-009).
- **Motivation:** Capability-driven UI instead of fixed option lists.
- **Implementation:** Read-only panel; reuse `HeadsetCapabilityCache`; no new ADB polling.
- **Dependencies:** none. **Security:** report contains the serial and build fingerprint; redact in support bundles (already done for serials).
- **Acceptance:** Each capability shows a state (Verified / Documented model / Experimental / Unsupported / Unknown / Temporarily unavailable) and its source.
- **Tests:** Existing `HeadsetCapabilityDiscoveryTests` + view-model tests.
- **Files:** `Services/Advanced/HeadsetCapabilityDiscovery.cs`, `Views/Pages/HeadsetPage.xaml(.cs)`

### CAP-002 · Firmware-aware capability gating
- **Priority / Status:** P3 · RESEARCH REQUIRED
- **Description:** Record the Horizon OS build (`ro.build.version.incremental` / display id) with every experimental apply and hardware result, so a capability can be marked verified for a build range rather than a model.
- **Dependencies:** HW-001 results from testers.
- **Acceptance:** A capability verified on build N shows "verified on N, not verified on M" when M differs.

### CAP-003 · Unknown and future models default to safe
- **Priority / Status:** P2 · IMPLEMENTED (keep covered)
- **Description:** Unknown model → device-default refresh only, GPU level 7 `Unknown` (not applied), experimental refresh refused. Quest 3S is classified before Quest 3 so "Quest 3" substrings cannot grant Quest 3-only experiments.
- **Tests:** `HeadsetCapabilityDiscoveryTests`, `ExperimentalGpuPolicyTests`.
- **Acceptance:** A new model string (e.g. a future headset) gets no experimental write until a family is added with evidence.

### CAP-004 · Model-string fixtures for every shipping variant
- **Priority / Status:** P3 · PLANNED
- **Description:** Add classifier fixtures for exact `ro.product.model` strings observed on each headset, including Quest 3S variants (e.g. special editions) and Quest Pro, collected from tester support bundles.
- **Hardware:** One `getprop ro.product.model` per variant (HW-001).

### CAP-005 · Charging-boost awareness
- **Priority / Status:** P3 · PLANNED
- **Description:** On Quest 3/3S the OS raises the GPU ceiling to 640 MHz (the level-6 clock) on USB/AC power, including a Link cable. Show this in the Headset page and Performance page so users understand that a wired session may already reach level-6 clocks without any pin. Optionally expose `debug.crcs.disable_charging_boost` as a diagnostic toggle for A/B testing (documented by Meta; clear with an empty value).
- **Dependencies:** TEL-004 for measured clocks.
- **Safety:** The toggle only lowers a ceiling; still snapshot and restore it.
