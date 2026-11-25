# 07 — Video encoding and image quality

The encoder belongs to the streaming provider (Meta Link, Virtual Desktop, Steam Link, ALVR). This app can only change what a provider exposes. A feature in the NVENC, AMF, or oneVPL SDK does not mean a provider lets anyone else control it.

## What is externally controllable today

| Area | Meta Link / Air Link | Virtual Desktop | Steam Link | ALVR | Notes |
| --- | --- | --- | --- | --- | --- |
| Codec choice | Registry override for HEVC (`HEVC=1`); H.264 by removing it | In VD's own UI | SteamVR UI | ALVR settings | AV1 for Link: **not documented** (research 2026-11-25). Quest 3 decodes AV1 for 2D media apps per Meta's media guidelines. AV1 in VD is community-reported. |
| Bitrate / dynamic bitrate | Registry (fixed bitrate, DBR, DBRMax, offset) | VD UI | SteamVR UI | ALVR settings (library editor exists) | |
| Encode resolution | Registry encode width | VD UI | SteamVR UI | ALVR settings | |
| Sliced encoding | `NumSlices=1` (Disabled) only | — | — | ALVR settings | No verified "enabled" value. |
| Sharpening | Registry | VD UI | — | ALVR | |
| 10-bit, chroma, rate control, keyframe interval, queue depth | Not exposed | Some in VD UI | No | Some in ALVR | Not controllable by this app. |
| Foveated encoding | Not exposed | VD UI | — | ALVR | |
| Pixel density / supersampling | ODT SS (per runtime) | VD UI | SteamVR render resolution | — | Stacked supersampling possible. |

## Research questions

- Does a current Meta Horizon Link build accept an AV1 override? No source found; do not add one without Meta documentation or a reproducible observation from Meta's own tools.
- Which PC GPUs can encode AV1? NVIDIA RTX 40 series and later, AMD RX 7000 and later, Intel Arc (vendor documentation). A capability check is cheap; a provider still has to use it.

---

### ENC-001 · Hardware encoder capability report
- **Priority / Status:** P3 · PLANNED
- **Description:** Report which codecs the PC GPU can encode (H.264, HEVC, AV1; 8/10-bit), from the adapter name and driver version plus a vendor query where available: NVML or NVENC capability for NVIDIA, AMF for AMD, oneVPL for Intel. Report only; no encoding.
- **Licensing:** Query APIs only; do not redistribute SDK binaries.
- **Acceptance:** Info page shows "AV1 encode: available / not available / unknown" with the source.

### ENC-002 · Stacked supersampling warning
- **Priority / Status:** P2 · PLANNED
- **Description:** Warn when ODT pixel density > 1.0 and SteamVR per-app or global render resolution > 100 % are both active for the same session, or when a game profile also raises in-game scaling.
- **Acceptance:** Advisory only, shows the effective multiplier with its sources.

### ENC-003 · Codec and bitrate A/B within one provider
- **Priority / Status:** P3 · PLANNED
- **Description:** Extend `SettingsComparison` to Meta Link codec and bitrate. That needs a measured quality or latency signal; today only PC GPU samples exist.
- **Dependencies:** TEL-005 (encoder utilization), PRV-005 (Link telemetry).

### ENC-004 · Image-quality capture for comparisons
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** Use the existing headset screenshot path to capture matched frames for A/B. Compression artifacts in a casting capture are not the same as the stream the user sees; label them accordingly.

### ENC-005 · Upscaling (FSR / NIS) and foveated rendering
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** These are per-game or per-runtime features (OpenXR toolkits, game settings, API layers). Record which games and runtimes expose them in profile notes (PRF-004); this app should not inject them.
