# 17 — PureFusion Link (long-term research only)

**Status: RESEARCH REQUIRED · P4.** No streaming engine is being written. This file records what a future decision would need.

## Reference projects

| Project | License | Relevance | Notes |
| --- | --- | --- | --- |
| [ALVR](https://github.com/alvr-org/ALVR) | MIT | Mature open-source PCVR streamer: SteamVR driver, Android client, adaptive bitrate, foveated encoding, multiple codecs | Large Rust codebase; active upstream. |
| [Quest3-Pyrowave](https://github.com/JMS1717/Quest3-Pyrowave) | MIT (changes); dependencies keep their licenses | ALVR fork with a Vulkan wavelet codec decoded on the Adreno GPU; USB via adb-forwarded TCP; experimental 144–240 Hz paths | Preview status; `main` at `1b529ef` on 2026-10-09; sustained gameplay and latency not established by its authors. |

## Topics to research before any architecture decision

Hardware encode (NVENC/AMF/oneVPL) and decode (MediaCodec, Vulkan), transport over UDP/TCP/USB, packet recovery and FEC, frame buffering and pacing, adaptive bitrate, foveated encoding, tracking prediction, audio sync, SteamVR driver integration, OpenXR runtime integration on the headset, and the security of a local network service. Also licensing obligations (MIT attribution, third-party notices, codec patent exposure), redistribution of an Android APK, maintenance load, and the physical validation matrix.

## Integration options to evaluate (no decision)

1. **External provider integration (current direction):** detect and configure ALVR/Pyrowave through their own files and APIs (PRV-002, PRV-003). Lowest maintenance.
2. **Optional component:** ship a separately versioned, optional download that wraps an upstream ALVR build with this app's profiles. Requires license notices and update channel.
3. **Shared protocol library / monorepo:** only if a maintained fork becomes necessary.
4. **Separate application:** keeps the tray small and its security boundary simple.

## Exit criteria for leaving research

- A written comparison of options 1–4 with maintenance estimate.
- Legal review of codec and license obligations.
- At least one maintainer with Android and SteamVR driver experience.
- A hardware lab plan covering at least Quest 2, Quest 3, and Quest 3S on NVIDIA and AMD encoders.

### PFL-001 · Architecture options paper
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Acceptance:** Document under `docs/research/` that covers the topics above with sources and dates.
