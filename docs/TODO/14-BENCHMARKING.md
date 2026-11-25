# 14 — Benchmarking laboratory

Current (audited 2026-11-25): timed 30 s / 60 s / 5 min PC benchmarks with warm-up, cancel, history, CSV/JSON export (`BenchmarkSession`, `BenchmarkMath`). PC GPU A/B and ABBA (baseline, candidate, candidate, baseline) with restoration (`SettingsComparison`). Identical PC samples are refused. Periodic samples never produce 1% lows. Refresh, bitrate, and GPU-level comparisons are not offered from the page.

Every result must include: hardware, headset model and firmware, GPU driver, provider, configuration under test, warm-up, duration, sample count, mean/median/min/max where meaningful, percentiles and 1% lows **only from per-frame data**, dropped frames and reprojection when measured, temperature trend, and a limitations line.

---

### BEN-001 · Result metadata completeness
- **Priority / Status:** P2 · PLANNED
- **Description:** Add headset firmware build, GPU driver version, provider and connection type, and power plan to every saved result. Show a "not comparable" warning when two results differ in any of those.
- **Acceptance:** Exported JSON validates against a versioned schema (`schemaVersion`).

### BEN-002 · Per-frame benchmark source
- **Priority / Status:** P2 · PLANNED
- **Description:** Use SteamVR frame timings (TEL-008) for SteamVR titles; then p50/p95/p99 and 1% lows become valid. Meta runtime titles remain periodic until TEL-009.
- **Dependencies:** TEL-008.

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
