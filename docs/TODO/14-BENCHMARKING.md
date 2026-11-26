# 14 — Benchmarking laboratory

Current (audited 2026-11-25): timed 30 s / 60 s / 5 min PC benchmarks with warm-up, cancel, history, CSV/JSON export (`BenchmarkSession`, `BenchmarkMath`). PC GPU A/B and ABBA (baseline, candidate, candidate, baseline) with restoration (`SettingsComparison`). Identical PC samples are refused. Periodic samples never produce 1% lows. Refresh, bitrate, and GPU-level comparisons are not offered from the page.

Every result must include: hardware, headset model and firmware, GPU driver, provider, configuration under test, warm-up, duration, sample count, mean/median/min/max where meaningful, percentiles and 1% lows **only from per-frame data**, dropped frames and reprojection when measured, temperature trend, and a limitations line.

---

### BEN-001 · Result metadata completeness
- **Priority / Status:** P2 · PLANNED
- **Description:** Add headset firmware build, GPU driver version, provider and connection type, and power plan to every saved result. Show a "not comparable" warning when two results differ in any of those.
- **Acceptance:** Exported JSON validates against a versioned schema (`schemaVersion`).

### BEN-002 · Per-frame benchmark source
- **Priority / Status:** P2 · IMPLEMENTED (SteamVR titles) · HARDWARE VALIDATION REQUIRED (HW-017)
- **Description:** A timed benchmark now appends a SteamVR per-frame summary for its measured window (after the 5 s warm-up) when the overlay companion delivered frames: application FPS, 1% and 0.1% lows from per-frame intervals, application/compositor GPU percentiles, reprojected share, dropped frames, frames not received, and compositor restarts. PC-sample statistics stay as before and are never used for lows. Meta runtime titles remain periodic until TEL-009. A/B and ABBA still compare only the PC GPU probe.
- **Also fixed:** `BenchmarkMath.FromFrameTimesMilliseconds` averaged instantaneous FPS (mean of 1000/t), which overstates FPS for uneven frames (10 ms + 30 ms reported 66.7 instead of 50). It now reports frames over time and inverse median/longest/shortest frame time (AUD-033).
- **Remaining:** per-frame data in the stored benchmark history file and exports (BEN-006); frame-level A/B within one provider (ENC-003).

### BEN-003 · Headset-side benchmark samples
- **Priority / Status:** P3 · PLANNED
- **Description:** Include VrApi FPS, level, measured GPU clock (TEL-004), battery temperature trend, and thermal status for the benchmark window.

### BEN-004 · Benchmark history per profile
- **Priority / Status:** P3 · PLANNED
- **Description:** Store results by game profile with a bounded history and a comparison view. Feeds DOC-006 and AT-006.

### BEN-005 · Network and USB benchmark types
- **Priority / Status:** P4 · PLANNED
- **Description:** NET-002/NET-003 and USB-006 results stored in the same format and labeled as transport measurements, not rendering measurements.

### BEN-006 · Report exports
- **Priority / Status:** P3 · PLANNED
- **Description:** Human-readable Markdown or HTML report next to CSV/JSON, including the limitations section verbatim.

### BEN-007 · Provider-level comparisons (bitrate, codec, refresh)
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** These need a quality or latency metric that the provider exposes, plus a reconnect or SteamVR restart policy. Keep refused until PRV-005 or equivalent exists.
