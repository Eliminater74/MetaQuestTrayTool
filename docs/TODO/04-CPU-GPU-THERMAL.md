# 04 — CPU / GPU levels and thermal safety

Research record: [../research/HEADSET-PERFORMANCE-LEVELS.md](../research/HEADSET-PERFORMANCE-LEVELS.md). Key facts: Meta documents `debug.oculus.cpuLevel` / `gpuLevel` as development pins, cleared with an empty string, and says a pin **overrides the OS's one-level reduction under severe thermal throttling**. Meta's tables list Quest 3/3S GPU 0–6 and CPU 0–6, 8; no level 7.

Rules for this area:
- Never disable or bypass firmware thermal protection; never add an undocumented thermal bypass.
- A property readback is not a clock measurement. Requested level, property readback, runtime-reported level, and measured clock are four different things.
- The 45 °C value is an application gate on **battery** temperature only.

## Audit of the GPU level 7 implementation (2026-11-25)

| Claimed safeguard | Where | Verified in code | Notes |
| --- | --- | --- | --- |
| Quest 3 only, Quest 3S refused | `ExperimentalGpuPolicy.Evaluate`, `HeadsetCapabilityDiscovery.GpuLevel7State` | Yes | 3S classified before 3. |
| Explicit opt-in, off by default | `HeadsetSettings.ExperimentalGpuMaximumEnabled` | Yes | Import now forces it off (`18a2ec0`). |
| Battery gate 45 °C; missing reading refuses | `ExperimentalGpuPolicy` | Yes | Battery, not junction. |
| Firmware fingerprint required | `HeadsetSettingsService.Apply` | Yes | Now also for experimental refresh (`a317f2a`). |
| Transactional snapshot with readback | `AdbPropertyTransactionService.ApplyCore` | Yes | Unsafe originals are now refused (`a317f2a`). |
| Restore original value | `Restore(onlyNames)` | **Partly → fixed** | Could not clear an unset original (AUD-005). |
| Session thermal watch, stale/missing → restore | `ExperimentalGpuThermalGuard`, `ExperimentalGpuThermalPolicy` | Yes | 20 s interval, 45 s max age, 1500-sample budget. |
| Severe thermal status → restore | same | **No → fixed** | Word match never matched AOSP's integer status (AUD-007). |
| Block automatic reapply after trip | latch file + `_blocked` | Yes | Also after normal watch end; explicit Headset apply clears it. |
| Crash/shutdown recovery | `RecoverPendingLease`, `RecoverSnapshot`, `RestoreOwnedAndStop` | Yes | Unreadable latch now fails closed instead of throwing (AUD-008). |
| Device identity / unrelated devices | serial-bound snapshot, trusted-headset gate | Yes | Snapshot for another serial refuses apply. |
| Reboot detection | boot id in snapshot | Yes | Absent after reboot → treated as cleared. |
| External change left alone | `Conflict` status | Yes | Now also for unset originals. |
| Profile applies only if it set level 7 | `PcvrProfileLifecycle` | Yes | Tests in `PcvrProfileLifecycleTests`. |
| "Firmware thermal management unchanged" | UI/docs text | **Inaccurate → fixed** | Meta: a pin overrides the severe-throttling step (AUD-010). |

---

### GPU-001 · Clear an originally unset property on restore and rollback
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HARDWARE VALIDATION REQUIRED
- **Description:** When the snapshot says the original was absent and the current value is still the applied value, write `setprop <name> ''` and accept only an empty readback. Different current value → `Conflict`, left in place.
- **Motivation:** AUD-005. Level 7 stayed active after a thermal trip in the common case.
- **Compatibility:** Meta documents the empty-string clear (S1). adb joins shell arguments, so the clear is sent as one quoted command.
- **Safety:** Only properties this app applied; `ClearProp` accepts only `debug.*` names with letters, digits, dots, and underscores.
- **Hardware:** Quest 3 (HW-003).
- **Acceptance:** On a Quest 3 with no prior pin, apply level 7, trigger a restore, then `getprop debug.oculus.gpuLevel` prints an empty line, and VrApi/OVR Metrics show dynamic GPU levels again.
- **Tests:** `PropertyRestoreHardeningTests`.
- **Files:** `Services/Advanced/AdbPropertyTransactionService.cs`, `Services/AdbService.cs`, `Services/HeadsetSettingsService.cs`
- **Commit:** `a317f2a`

### GPU-002 · Evaluate Android's numeric thermal status
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HARDWARE VALIDATION REQUIRED
- **Description:** Parse `Thermal Status: N` from `dumpsys thermalservice`; restore at N ≥ 3 (severe).
- **Hardware:** Confirm Horizon OS prints this line and when it reaches 3 under load (HW-004).
- **Commit:** `a317f2a`

### GPU-003 · Unreadable thermal latch fails closed
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · **Commit:** `a317f2a`

### GPU-004 · Experimental refresh restoration and fingerprint gate
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HARDWARE VALIDATION REQUIRED
- **Description:** Turning experimental refresh off restores the tracked `debug.oculus.refreshRate` on the next apply. A panel mismatch rolls back only that property. The write requires the firmware fingerprint.
- **Commit:** `a317f2a`

### GPU-005 · Accurate thermal disclosure for pins
- **Priority / Status:** P1 · COMPLETED
- **Description:** Disclaimer, refusal text, level 7 tooltip, CPU/GPU combo tooltips, and wiki state Meta's documented pin override.
- **Tests:** `ThermalDisclosureTests`. **Commit:** `4ea614f`

### GPU-006 · Thermal watch for any pinned level
- **Priority / Status:** P2 · PLANNED
- **Description:** The normal CPU/GPU dropdown pins 0–4 with plain `SetProp` and no watch, although a pin overrides the OS severe-throttling step. Run the existing watch (battery + numeric thermal status) whenever this app has written a non-default CPU or GPU pin during a session. On a trip, clear the pin (documented empty value) and notify.
- **Implementation:** Generalize `ExperimentalGpuThermalGuard` to own a set of properties. Route standard pins through `AdbPropertyTransactionService` so they are snapshotted and restorable. Keep one watch per headset. Keep "App default" writing nothing.
- **Dependencies:** GPU-001 hardware confirmation of the clear.
- **Compatibility:** Users who pin level 4 for long sessions will see the pin removed under severe throttling. That is the intended behavior and must be stated in the UI.
- **Acceptance:** Pinned 0–4 is restored at thermal status ≥ 3, on missing or stale readings, on session end, and on app exit. The watch never runs when nothing is pinned.
- **Tests:** Port the `ExperimentalGpuThermalGuardTests` matrix to standard pins.
- **Files:** `Services/HeadsetSettingsService.cs`, `Services/Advanced/ExperimentalGpuThermalGuard.cs`

### GPU-007 · Documented levels above 4 (GPU 5/6, CPU 5/6/8)
- **Priority / Status:** P3 · RESEARCH REQUIRED
- **Description:** Meta documents these levels for app requests in `SustainedHigh` / `Boost` with prerequisites (dynamic resolution, CPU/GPU trading, dual-core). It does not document that an ADB pin to them is accepted, clamped, or safe outside those modes.
- **Requirements before implementation:** HW-007 readback and measured-clock (`cur_freq`) results per model and build; GPU-006 thermal watch in place; a per-model table driven by the capability report (Quest 2/Pro GPU max 5, Quest 3/3S GPU max 6, CPU 7 never offered); explicit opt-in separate from 0–4; snapshot, restore, cancellation, reboot handling, and logging identical to level 7; requested level shown next to measured clock.
- **Acceptance:** Each exposed level has at least two independent tester reports per model showing readback, measured clock change, and thermal behavior over 20 minutes.
- **Do not:** expose a level only because it appears in a table; invent intermediate levels; offer CPU level 7.

### GPU-008 · "Reset live ADB overrides" uses documented clears and the snapshot
- **Priority / Status:** P2 · READY FOR IMPLEMENTATION
- **Description:** Reset writes `debug.oculus.refreshRate=72` directly and says CPU/GPU pins need a reboot. Meta now documents the empty-value clear for `cpuLevel`/`gpuLevel`. Reset should (1) release properties tracked in the recovery snapshot through `Restore`, so no stale entry remains, then (2) clear `cpuLevel`/`gpuLevel` with `ClearProp`, and (3) write the remaining documented defaults.
- **Dependencies:** none for the code. The UI text can drop "reboot to clear CPU/GPU" only after HW-003.
- **Safety:** Stop the thermal watch before clearing a level 7 it owns, so the watch records the restore instead of a conflict.
- **Acceptance:** After Reset, the snapshot file is gone or contains only properties Reset did not touch; `getprop` for both pins is empty.
- **Files:** `Services/HeadsetSettingsService.cs` (`ResetDocumentedOverrides`)

### GPU-009 · Bounded restoration retry
- **Priority / Status:** P3 · PLANNED
- **Description:** While a restoration is pending, the guard retries every 20 s for the life of the process, including when no PCVR session or headset is present. This is ADB traffic while idle, which v1.1.37 set out to avoid.
- **Implementation:** Retry while the headset is listed; otherwise wait for the next session start or **Check ADB now**. Keep the latch and the pending warning.
- **Acceptance:** No ADB process is spawned by the guard while `adb devices` lists no trusted headset.

### GPU-010 · Requested vs measured performance display
- **Priority / Status:** P2 · PLANNED
- **Description:** Show requested level, property readback, runtime-reported level (VrApi logcat), and measured GPU clock (`cur_freq`) side by side wherever a level is applied. `ExperimentalGpuPolicy.DescribeObservation` already formats this; it lacks the measured clock.
- **Dependencies:** TEL-004.

### GPU-011 · Level 7 hardware acceptance
- **Priority / Status:** P1 (to leave experimental) · HARDWARE VALIDATION REQUIRED
- **Description:** Run the HARDWARE-ACCEPTANCE level 7 script on at least two Quest 3 units and two Horizon OS builds. Cover readback, measured clock, VrApi level, battery and thermal status over 20 minutes, thermal-trip restore, cancel, exit, crash recovery, and reboot.
- **Acceptance:** Results recorded in `docs/research/` with build numbers. Until then, level 7 stays "Experimental · hardware verification pending".

### GPU-012 · Quest 3S level 7
- **Priority / Status:** P4 · DEFERRED
- **Description:** Meta's tables are identical for 3 and 3S, but there is no level 7 evidence on 3S. Keep refused until a tester provides GPU-011 data on a 3S.

### GPU-013 · App-only performance features
- **Priority / Status:** P4 · DEFERRED (record)
- **Description:** Dual-core mode, CPU/GPU level trading (`com.oculus.trade_cpu_for_gpu_amount`), and the CPU boost hint are app manifest or API features. A PC tray tool cannot enable them for another app. Do not attempt them through ADB properties.
