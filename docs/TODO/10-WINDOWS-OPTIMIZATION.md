# 10 — Windows performance diagnostics

Existing: power-plan auto-switch with restore (`PowerPlanService`, `PowerWatchService`), USB selective suspend, temporary Windows HDR off with restore of only the displays changed (`WindowsHdrService`), GPU detection (`GpuDetectionService`).

Every optimization must be evidence-based, measurable, reversible, hardware-appropriate, documented, and optional when disruptive. No generic "game booster" behavior. Do not disable Windows services, security, antivirus, or updates. Avoid registry folklore.

---

### WIN-001 · Session change ledger
- **Priority / Status:** P2 · PLANNED
- **Description:** One ledger records every temporary Windows change the app makes for a session (power plan, HDR, future items) with the original value. Restore everything on session end, app exit, and next start after a crash. Today, power and HDR each have their own restore logic.
- **Acceptance:** Kill the process mid-session; next start restores all recorded changes and logs each one.

### WIN-002 · Read-only diagnostics panel
- **Priority / Status:** P2 · PLANNED
- **Description:** Show without changing anything:
  - hardware-accelerated GPU scheduling (`HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\HwSchMode`);
  - Game Mode (`HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled`);
  - per-app GPU preference;
  - GPU driver version and date;
  - display count, refresh rates, and HDR state;
  - active power plan;
  - available memory and commit charge.
- **Acceptance:** Each value shows its registry path or API; unknown values say "unknown".

### WIN-003 · Game process priority (opt-in, per profile)
- **Priority / Status:** P3 · PLANNED
- **Description:** Optional "Above normal" priority for a profile's game process while it runs; never "Realtime". Restore on exit.
- **Acceptance:** Measured with BEN-001 A/B before being recommended anywhere.

### WIN-004 · Background interference report
- **Priority / Status:** P3 · PLANNED
- **Description:** During a session, list processes above a CPU or GPU threshold (GPU via `GPU Engine` counters per PID). Report only; the existing overlay-close feature stays the user's explicit choice.

### WIN-005 · GPU driver resets and crashes
- **Priority / Status:** P3 · PLANNED
- **Description:** Read Windows event logs for display driver timeouts (Event ID 4101, source `Display`) and WHEA errors during session windows. Show them in PCVR Doctor findings.

### WIN-006 · DPC latency and storage stalls
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** Needs ETW kernel tracing (admin) or an external tool. Evaluate an opt-in elevated capture with a clear time limit, or link to LatencyMon instead.

### WIN-007 · Resizable BAR, PCIe link, NVIDIA Reflex / AMD Anti-Lag
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** PCIe link generation and width via NVML (TEL-003). Resizable BAR and Reflex/Anti-Lag are per-driver or per-game features with no stable public query for most of them; report "unknown" rather than guess.

### WIN-008 · Windows Update activity during sessions
- **Priority / Status:** P4 · PLANNED
- **Description:** Detect active Windows Update downloads or installs (service state, delivery optimization activity) and warn. Never pause or disable updates.

### WIN-009 · Automatic monitor sleep during PCVR ("PCVR Display Management")
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HW pending (HW-032). Not released.
- **Description:** Optional, off by default (Power Options → PCVR Display Management). After a confirmed Meta Air Link, wired Meta Link or Steam Link session and a configurable delay, the tray posts `SC_MONITORPOWER` (off) to its own hidden window and confirms the result through `GUID_CONSOLE_DISPLAY_STATE` reports. Desktop input that wakes the monitors is respected (optional return to sleep after 1–10 minutes without input); displays that come back on without input stop the feature for that session. An optional system-required power request (never display-required) keeps the PC awake during the session. Wake on session end or tray exit, verified the same way. Virtual Desktop and ALVR are not offered: no confirmed-stream signal. Observe Only suppresses it. Design, APIs and limits: [investigations/2026-11-29-monitor-sleep-during-pcvr.md](../investigations/2026-11-29-monitor-sleep-during-pcvr.md).
- **Acceptance:** HW-032 on at least two monitor setups (including a USB display adapter) with Air Link and Steam Link: monitors sleep and wake normally, no wake/sleep loop, headset rendering, audio, tracking and desktop viewing unaffected, keep-awake request released (`powercfg /requests`).
