# PureFusion VR — PureFusion Link, AutoTune and PCVR Doctor

Planning only (2026-11-28). Back to [README](README.md) · [MASTER-ROADMAP](MASTER-ROADMAP.md). The detailed items
already live in [11-AUTOTUNE.md](../11-AUTOTUNE.md) (AT-xxx), [12-PCVR-DOCTOR.md](../12-PCVR-DOCTOR.md) (DOC-xxx) and
[17-PUREFUSION-LINK-RESEARCH.md](../17-PUREFUSION-LINK-RESEARCH.md) (PFL-xxx). The `PFVR-` items below only place
them in the PureFusion architecture; they do not duplicate them.

### PFVR-015 · AutoTune integration (Milestone 10)
- **Priority / Status:** P3 · PLANNED.
- **Motivation:** measurement-based recommendations instead of guesswork.
- **Scope (from AT-001…AT-006):** hardware capability discovery, baseline benchmark, CPU / GPU / encoder / network /
  decoder bottleneck detection, thermal analysis, resolution / refresh / bitrate recommendations, safe profile
  optimization, A/B and ABBA comparisons, reversible per-game profiles, sustainable-performance analysis.
- **Architecture:** runs in the tray process as deterministic analysis over recorded benchmark data; the dashboard
  only displays results and asks for consent. No external AI service. No unrestricted automatic experimental
  overclocking: CPU/GPU levels stay within the Phase 2 thermal policy, and levels above the standard range stay
  behind HW-007 evidence.
- **Dependencies:** BEN-001/BEN-002, TEL-003…TEL-010, PFVR-009, PFVR-002 (provider-aware: Steam Link bitrate is
  recommended, not written). **Security:** applies only through the existing owned, restorable mutation paths.
- **Acceptance:** AT-xxx acceptance criteria; every recommendation shows the measurement behind it.
- **Hardware:** AT-xxx and HW-003/HW-007 rows.

### PFVR-016 · PCVR Doctor integration (Milestone 10, read-only parts earlier)
- **Priority / Status:** P2 · PLANNED.
- **Scope (from DOC-001…DOC-009):** runtime, connection, audio, controller, USB, wireless, OpenXR, driver, encoder,
  thermal and performance diagnostics; safe recovery; privacy-conscious support exports.
- **Requirements added by the November 26 incident:**
  - A finding must say whether a problem came from the runtime or from the tool's own automation. Inputs: the
    session trace (generation, provider, runtime, transitions), the SteamVR exit coordinator's decisions and
    circuit state, OVRService recovery outcomes and durations, audio ownership, and observe-only "would have" lines.
  - Doctor never runs a repair the user did not choose; repairs state what they change, which provider they
    affect, whether they stop services or processes and whether they interrupt the session.
  - Support exports use the per-run identifier tokens (no raw serials).
- **Dependencies:** PFVR-002, DIAG-001, LOG-001/LOG-002. **Performance:** checks run on demand.
- **Acceptance:** DOC-xxx criteria plus a replay of the November 26 trace producing "caused by automatic SteamVR exit
  handling" findings.

### PFVR-018 · PureFusion Link streaming engine (Milestone 12)
- **Priority / Status:** P4 · RESEARCH (no implementation in Phase 3).
- **Potential capabilities:** USB and wireless streaming; hardware encode / decode (H.264, HEVC, AV1); adaptive
  bitrate; low-latency transport with packet recovery; foveated encoding; frame pacing; tracking prediction; audio
  sync; Android headset client; host and headset telemetry; later integration with an independent runtime.
- **Research inputs (2026-11-28):** ALVR (MIT, active; streams through a SteamVR driver, so it does not remove
  SteamVR); Quest3-Pyrowave (MIT, active 2026-10); Monado (BSL-1.0 core); OpenXR / OpenVR; Android MediaCodec;
  NVIDIA Video Codec SDK (proprietary SDK licence — not re-verified this session); AMD AMF (MIT-style licence with a
  codec patent notice); Intel libvpl, formerly oneVPL (MIT).
- **Structure options to decide later:** keep using external providers; reuse appropriately licensed components;
  optional monorepo modules; separate native libraries; separate server and client applications. Current lean:
  separate server and client applications, no code shared with the tray beyond telemetry contracts.
- **Rules:** no claim of runtime independence without a supported architecture; licensing and attribution reviewed
  per component (PFVR-021).
- **Acceptance / hardware:** PFL-xxx.
