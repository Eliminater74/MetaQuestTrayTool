# 11 — PureFusion AutoTune (working name)

An opt-in optimizer that measures, compares, and recommends a profile from settings this app can already apply and restore. Deterministic scoring and transparent reasons; no cloud service, account, or external AI. It never runs unrestricted experimental overclocking.

## Workflow

1. Detect capabilities (headset model and build, provider, GPU, encoder, connection type).
2. Snapshot the original configuration (every value AutoTune may touch).
3. Baseline benchmark under a fixed scene and duration.
4. Identify likely bottlenecks from at least two correlated signals.
5. Try only supported, reversible candidate changes, one dimension at a time.
6. Measure each candidate with ABBA ordering and a warm-up.
7. Reject unstable candidates (variance, dropped frames, reconnects).
8. Reject thermally unsuitable candidates (thermal status ≥ 2, rising battery temperature trend).
9. Compare frame timing and latency where genuinely measured.
10. Recommend a profile with the evidence for each choice.
11. Save it only on user confirmation.
12. Restore the original configuration on request, on cancel, on failure, and after a crash.

## Modes

Maximum visual quality · Maximum sustainable performance · Minimum latency · Balanced · Maximum stability · Battery efficiency. Each mode is a scoring weight set over measured metrics, published in the UI.

## Milestones

### AT-001 · Search space definition
- **Priority / Status:** P3 · PLANNED
- **Description:** A typed list of tunable settings with provider, model, valid values, restart requirement, restore method, and risk class. Only settings with tested restore paths qualify: ODT SS/ASW, Link bitrate/encode width/codec, headset texture size and refresh, power plan. Experimental settings (GPU level 7, 144/207 Hz) are excluded from automatic search.
- **Dependencies:** PRV-006, GPU-006.

### AT-002 · Snapshot and restore of the full search space
- **Priority / Status:** P2 · PLANNED (prerequisite)
- **Description:** One transaction that captures and restores every AT-001 setting across registry, ODT, ADB, and Windows. Builds on `AdbPropertyTransactionService` and WIN-001.
- **Acceptance:** Crash injection at every step leaves either the original or a recorded pending restore.

### AT-003 · Measurement harness
- **Priority / Status:** P3 · PLANNED
- **Description:** Uses `BenchmarkSession` and `SettingsComparison` (ABBA, warm-up, identical-sample refusal). Needs per-frame data (TEL-008) for frame-time scoring; until then, scores are limited to GPU utilization and headset-reported FPS and labeled so.
- **Dependencies:** BEN-001, BEN-002, TEL-008.

### AT-004 · Scoring and explanation
- **Priority / Status:** P3 · PLANNED
- **Description:** Deterministic scores per mode; each recommendation shows the metrics, deltas, confidence (sample count, variance), and rejected candidates with reasons.

### AT-005 · Safety rails
- **Priority / Status:** P2 · PLANNED (prerequisite)
- **Description:** Hard stop on thermal status ≥ 2 or battery ≥ 42 °C during tuning. Maximum total tuning time. Cancel at any point restores. No experimental properties. No provider restart without explicit consent.

### AT-006 · Per-game AutoTune profiles
- **Priority / Status:** P4 · PLANNED
- **Description:** Save results as game profiles with benchmark metadata (PRF-002) and allow re-validation after driver or firmware changes.
