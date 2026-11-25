# 05 — Performance telemetry

Current architecture (audited 2026-11-25): `Views/Pages/PerformancePage.xaml.cs` drives `LivePerformanceMonitor` (session-scoped, max 180 points, headset sample at most every 15 s and only while a PCVR session is active), `PcTelemetry` (optional `nvidia-smi` samples), `HeadsetPerformanceSample` (10-second VrApi/VrRuntime/OVRPlugin logcat parse), `BottleneckAnalyzer` (advisory text), and CSV/JSON export (`TelemetryExport`). Monitoring stops when the page closes (`55dcb50`).

Rules:
- Unavailable is never a zero. Every value carries provenance: live sample, cached, pasted log, requested setting, property readback, runtime evidence, estimated, unavailable.
- Percentiles and 1% lows come only from per-frame data, never from one-second FPS samples.
- Do not add unrelated stage timings and call the sum motion-to-photon latency.
- Correlate at least two signals before naming a bottleneck.

## Metric source matrix

| Metric | Current source | Status | Better source (TODO) |
| --- | --- | --- | --- |
| PC GPU utilization / temp / power / clocks / VRAM | `nvidia-smi` process per sample (NVIDIA only) | Implemented, NVIDIA only | NVML in-process (TEL-003); Windows GPU counters for any vendor (TEL-005) |
| PC video encoder utilization | — | Unavailable | NVML `EncoderUtilization`; Windows `GPU Engine` counters `engtype_VideoEncode` (TEL-003/005) |
| PC CPU total / per-core / frequency | — | Unavailable | `Processor Information` counters (TEL-006) |
| PC CPU temperature / power | — | Unavailable | No standard Windows API (TEL-007) |
| System memory, dedicated/shared GPU memory | — | Unavailable | `GPU Adapter Memory` / `GPU Process Memory` counters (TEL-005) |
| PCIe link generation / width | — | Unavailable | NVML `CurrPcieLinkGeneration/Width` (TEL-003) |
| Windows power plan | `PowerPlanService` | Implemented (Power page) | Add to session record |
| Headset FPS, CPU/GPU level, utilization, FFR, SpaceWarp | VrApi logcat (10 s sample, or periodic during session) | Implemented when emitted | TEL-010 |
| Headset battery level / temperature / charging | `dumpsys battery` | Implemented | — |
| Headset thermal status | `dumpsys thermalservice` (thermal watch only) | Implemented for the watch | Show on Performance page (TEL-004) |
| Headset measured GPU clock | — | Unavailable | `/sys/class/kgsl/kgsl-3d0/devfreq/cur_freq` (TEL-004) |
| SteamVR compositor frame timing | — | Unavailable | OpenVR `IVRCompositor::GetFrameTimings` in the overlay companion (TEL-008) |
| Meta runtime app/compositor timing | — | Unavailable | Research (TEL-009) |
| Encode / network / decode latency | — | Unavailable | Provider-specific; usually not exposed (06) |
| Motion-to-photon | — | Not measurable here | Not planned (TEL-012) |

---

### TEL-001 · Provenance labels on every metric
- **Priority / Status:** P1 · IMPLEMENTED (reviewed)
- **Description:** `LivePerformanceMonitor.Label` prefixes notes with the evidence class; `TelemetryMetric.Unavailable` is used for missing values. Verified in the audit; keep as an invariant for every new source.
- **Tests:** `LivePerformanceMonitorTests`, `PcAndStreamingTelemetryTests`, `TelemetryExportTests`.

### TEL-002 · Monitor point evidence when no headset sample was taken
- **Priority / Status:** P3 · READY FOR IMPLEMENTATION
- **Description:** `LivePerformanceMonitor.Tick` labels the whole point `RuntimeEvidence` whenever `sessionActive` is true, even when the 15 s headset interval suppressed the sample and only PC metrics were collected.
- **Implementation:** Set the point's evidence from what was actually collected (PC-only → `LiveSample`).
- **Acceptance:** A tick during a session within 15 s of the previous headset sample produces a `LiveSample` point.
- **Files:** `Services/Advanced/LivePerformanceMonitor.cs`

### TEL-003 · NVML instead of spawning nvidia-smi
- **Priority / Status:** P2 · PLANNED
- **Description:** Load `nvml.dll` (installed with the NVIDIA driver) in-process for utilization, clocks, temperature, power, VRAM, encoder/decoder utilization, PCIe link, and throttle reasons. That removes a process spawn per sample.
- **Compatibility:** NVIDIA only; absent DLL → unavailable. Keep `nvidia-smi` as fallback.
- **Security:** Load from the System32 path only, never from the app directory or the current directory.
- **Acceptance:** Same values as `nvidia-smi` within rounding on a test PC; no process spawned per sample.

### TEL-004 · Measured headset GPU clock and thermal status
- **Priority / Status:** P2 · READY FOR IMPLEMENTATION (readability needs HW-006)
- **Description:** Read `/sys/class/kgsl/kgsl-3d0/devfreq/cur_freq` (Meta-documented path) and the numeric `Thermal Status` with each headset sample. Label clock as "measured" and keep requested level separate.
- **Safety:** Read-only; respects the existing session gate and 15 s interval.
- **Acceptance:** Permission denied or a missing file → "unavailable (not readable on this build)", never 0.

### TEL-005 · Vendor-neutral Windows GPU counters
- **Priority / Status:** P2 · PLANNED
- **Description:** Use the `GPU Engine` (`Utilization Percentage`, filtered by `engtype_3D`, `engtype_VideoEncode`, `engtype_VideoDecode`), `GPU Adapter Memory`, and `GPU Process Memory` performance counters. They work on AMD, Intel, and NVIDIA.
- **Acceptance:** Encoder utilization visible during a Link session on NVIDIA and AMD test PCs.

### TEL-006 · CPU per-core utilization and frequency
- **Priority / Status:** P3 · PLANNED
- **Description:** `Processor Information` counters (`% Processor Utility`, `% of Maximum Frequency`, `Processor Frequency`) per logical processor, sampled only while monitoring is running.

### TEL-007 · CPU temperature and package power
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** Windows has no standard API; `MSAcpi_ThermalZoneTemperature` is often absent or not the CPU. Vendor drivers need kernel components. Do not bundle a kernel driver. Show as unsupported unless a user-installed provider exposes it.

### TEL-008 · SteamVR compositor frame timing
- **Priority / Status:** P2 · PLANNED
- **Description:** The overlay companion already holds an OpenVR session in a separate process. Add `GetFrameTimings` (app CPU/GPU time, compositor time, reprojection flags, dropped frames) to its pipe snapshot. This is genuine per-frame data, so percentiles and 1% lows become possible.
- **Dependencies:** OVL-001 physical acceptance of the companion.
- **Security:** Data only; keep the token-authenticated pipe and the 1024-byte line limit (send aggregates, not raw arrays).

### TEL-009 · Meta runtime timing
- **Priority / Status:** P3 · RESEARCH REQUIRED
- **Description:** Evaluate sources that do not create a VR session in the tray: the Oculus Debug Tool performance HUD, `OculusDebugToolCLI` output, and Meta logs. LibOVR `ovr_GetPerfStats` needs an `ovrSession`, so the tray would register as a VR app. Do not do that in the tray process.

### TEL-010 · Continuous bounded VrApi parsing during a session
- **Priority / Status:** P3 · PLANNED
- **Description:** Replace periodic 10 s logcat runs with one bounded `logcat -T` reader per session (filtered tags, ring buffer, cancelled at session end).
- **Acceptance:** One adb process for the session instead of one per sample; stops on session end or page close.

### TEL-011 · Frame-time statistics guardrail
- **Priority / Status:** P1 (rule) · IMPLEMENTED
- **Description:** Benchmarks refuse to report 1% lows from periodic samples (`BenchmarkMath`). Keep that rule for TEL-008 data too: compute percentiles only from per-frame arrays.

### TEL-012 · Motion-to-photon latency
- **Priority / Status:** P4 · DEFERRED
- **Description:** Needs optical measurement hardware. Do not estimate it by adding encode, network, and decode times.
