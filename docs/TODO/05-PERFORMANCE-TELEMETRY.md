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
| Headset thermal status | `dumpsys thermalservice` (watch and Performance page) | Implemented | — |
| Headset measured GPU clock, range, busy % | kgsl `devfreq/cur_freq`, `max_freq`, `min_freq`, `gpu_busy_percentage` / `gpubusy` | Implemented, readability HW-006 | — |
| Headset CPU cluster clocks | `cpufreq/policy*/scaling_cur_freq`, `cpuinfo_max_freq` | Implemented, readability HW-006 | — |
| Headset CPU utilization (total, per core) | `/proc/stat` delta between two samples | Implemented, readability HW-006 | — |
| SteamVR compositor frame timing (per frame) | OpenVR `IVRCompositor::GetFrameTimings` in the overlay companion, `frames v1` over the pipe | Implemented, HW-017 | — |
| Meta runtime app/compositor timing | — | Unavailable | Research (TEL-009) |
| Encode / network / decode latency | — | Unavailable | Provider-specific; usually not exposed (06) |
| Motion-to-photon | — | Not measurable here | Not planned (TEL-012) |

---

### TEL-001 · Provenance labels on every metric
- **Priority / Status:** P1 · IMPLEMENTED (reviewed)
- **Description:** `LivePerformanceMonitor.Label` prefixes notes with the evidence class; `TelemetryMetric.Unavailable` is used for missing values. Verified in the audit; keep as an invariant for every new source.
- **Tests:** `LivePerformanceMonitorTests`, `PcAndStreamingTelemetryTests`, `TelemetryExportTests`.

### TEL-002 · Monitor point evidence when no headset sample was taken
- **Priority / Status:** P3 · AUTOMATED TESTS PASSED
- **Description:** A tick labels its point `RuntimeEvidence` only when a headset sample was actually collected; PC-only ticks inside a session are `LiveSample`.
- **Tests:** `AMonitorTickWithoutAHeadsetSampleIsLabeledALiveSample`.

### TEL-003 · NVML instead of spawning nvidia-smi
- **Priority / Status:** P2 · PLANNED
- **Description:** Load `nvml.dll` (installed with the NVIDIA driver) in-process for utilization, clocks, temperature, power, VRAM, encoder/decoder utilization, PCIe link, and throttle reasons. That removes a process spawn per sample.
- **Compatibility:** NVIDIA only; absent DLL → unavailable. Keep `nvidia-smi` as fallback.
- **Security:** Load from the System32 path only, never from the app directory or the current directory.
- **Acceptance:** Same values as `nvidia-smi` within rounding on a test PC; no process spawned per sample.

### TEL-004 · Measured headset GPU clock and thermal status
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HARDWARE VALIDATION REQUIRED (HW-006)
- **Description:** `HeadsetHardwareTelemetry.Command` is one constant, bounded, read-only adb shell script (no user input; `/proc/stat` capped to 24 lines; thermal service reduced to its status line). It prints a marker before every item so a "Permission denied" or missing file is attributed to that value. `Parse` returns `HardwareMetric`s with state Measured / PropertyReadback / Derived / Unavailable and a source; implausible values (GPU outside 50–2000 MHz, CPU outside 50–5000 MHz, battery outside −20…90 °C) are unavailable, never 0.
- **Collection:** **Read headset CPU/GPU now** (explicit), and with each live headset sample (15 s, session gate, monitor running, page visible). One adb process per sample. Overlapping samples are refused by the page's in-flight flag.
- **Device identity:** utilization deltas are only computed against the previous sample of the same serial and firmware fingerprint, within 2 minutes; counter decreases (reboot) are unavailable.
- **Tests:** `HeadsetHardwareTelemetryTests` (33 cases: parsing, permission denied, missing, implausible, gpubusy fallback, utilization deltas, reset, stale, display separation, command shape, telemetry unavailable-not-zero).
- **Remaining:** HW-006 on Quest 2, Pro, 3, 3S: which files the shell user can read on current builds.

### TEL-005 · Vendor-neutral Windows GPU counters
- **Priority / Status:** P2 · PLANNED
- **Description:** Use the `GPU Engine` (`Utilization Percentage`, filtered by `engtype_3D`, `engtype_VideoEncode`, `engtype_VideoDecode`), `GPU Adapter Memory`, and `GPU Process Memory` performance counters. They work on AMD, Intel, and NVIDIA.
- **Acceptance:** Encoder utilization visible during a Link session on NVIDIA and AMD test PCs.

### TEL-006 · CPU per-core utilization and frequency
- **Priority / Status:** P3 · PLANNED (PC) · headset side implemented with TEL-004
- **Description:** PC side: `Processor Information` counters (`% Processor Utility`, `% of Maximum Frequency`, `Processor Frequency`) per logical processor, sampled only while monitoring is running. The headset side (cluster clocks, total and per-core utilization) shipped with TEL-004.

### TEL-007 · CPU temperature and package power
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** Windows has no standard API; `MSAcpi_ThermalZoneTemperature` is often absent or not the CPU. Vendor drivers need kernel components. Do not bundle a kernel driver. Show as unsupported unless a user-installed provider exposes it.

### TEL-008 · SteamVR compositor frame timing
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HARDWARE VALIDATION REQUIRED (HW-017)
- **Sources (verified 2026-11-25):** ValveSoftware/openvr tag v2.5.1 `headers/openvr.h` — `Compositor_FrameTiming` field comments, `VRCompositor_ReprojectionReason_Cpu/Gpu` 0x01/0x02, `ReprojectionAsync` 0x04 ("does not indicate if reprojection actually happened"), `ReprojectionMotion` 0x08, prediction/throttle masks, and `GetFrameTimings` ("ascending order (oldest to newest)", first entry's `m_nSize` set). The binding already in the repository (`ThirdParty/openvr_api.cs`, unmodified v2.5.1) has the same struct layout.
- **Companion (separate process, `MetaQuestTrayTool.Overlay`):** every 500 ms calls `GetFrameTimings` into a 128-entry array, `FrameTimingCollector` forwards each frame once (overlap dedupe), counts index gaps as frames not seen, and treats an index or clock going backwards as a reset (no stitching). `FrameTimingWire` sends `frames v1` lines: interval (time between WaitGetPoses), application GPU (pre + post submit), compositor GPU, and a code for scene reuse (reason bits or more than one present), motion smoothing, dropped and mispresented counts, plus the HMD display frequency. Lines are split to stay under the 1024-byte pipe limit.
- **Lifecycle:** the enabled companion attaches to an already running `vrserver` in `VRApplication_Background` mode and acknowledges `VREvent_Quit`. In Phase 1 the 500 ms compositor poll runs for active VR Performance, visible desktop timing, or a running desktop benchmark. It pauses when those consumers leave, keeps its dedupe watermark, and resets after an actual runtime restart.
- **Tray:** `OverlayCommands.Handle` accepts `frames v1` only after the token check and the existing character filter, parses it against a strict grammar (`SteamVrFrameBatch.TryParse`), and refuses anything else. `SteamVrFrameTimingStore` keeps at most 120 000 frames, drops repeated sequence numbers, accepts a companion restart (sequence 0), and goes stale after 3 s. `SteamVrFrameSummary` computes application FPS as frames over time, 1%/0.1% lows only with ≥ 100/1000 frames, nearest-rank percentiles, reprojected share, dropped, mispresented, missed, and resets.
- **UI:** Performance page "SteamVR frame timing" line, refreshed every second only while the pipe runs and the page is visible; summaries go to monitor history/CSV/JSON while monitoring.
- **Not available:** per-frame application CPU time (OpenVR gives none per frame; `GetCumulativeStats` sums were not used), Meta runtime titles (TEL-009).
- **Tests:** `SteamVrFrameTimingTests` (25 cases): dedupe, gaps, resets, invalid entries, flag codes, line length and round trip through the authenticated handler, 10 malformed lines, missing token/receiver, application FPS vs display rate under reprojection, low thresholds, store repeats/restart/bounds/staleness, telemetry provenance.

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
