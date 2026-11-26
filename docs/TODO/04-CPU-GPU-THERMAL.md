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
| Session thermal watch, stale/missing → restore | `PerformanceOverrideGuard`, `PerformanceThermalPolicy` (renamed from `ExperimentalGpuThermalGuard` / `…Policy` in Phase 2) | Yes | 20 s interval, 45 s max age, 1500-sample budget. Now covers standard pins too (GPU-006). |
| Severe thermal status → restore | same | **No → fixed** | Word match never matched AOSP's integer status (AUD-007). |
| Block automatic reapply after trip | latch file + `_blocked` | **Partly → fixed** | "Apply when headset connects" bypassed it (AUD-027). Level 7 stays blocked after any watch end; standard pins only after a safety trip, a conflict, or a failed restore. Explicit Headset apply clears it. |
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
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · HARDWARE VALIDATION REQUIRED (HW-016)
- **Description:** Every CPU/GPU pin this app writes (standard 0–4 and experimental GPU 7) is snapshotted, read back, and owned by one thermal watch per headset. The watch samples battery temperature and the numeric Android thermal status every 20 s only while a pin is owned and restores the owned pins at status ≥ 3, at the 45 °C battery gate, on a missing, stale (> 45 s), implausible (outside −20…90 °C), or unreadable sample, on its 1500-sample budget, on cancellation, and on application exit.
- **Implementation (Phase 2, 2026-11-25):**
  - `PerformanceOverrideCoordinator` (new, `Services/Advanced/PerformanceOverrideCoordinator.cs`) is the single entry point. Headset page, tray "Apply to headset now", apply-on-connect, and game-profile level 7 all go through it.
  - Before any pin is written it reads one combined sample (`dumpsys battery; echo marker; dumpsys thermalservice`, one adb process) and applies the watch's own rules; a reading that would make the watch restore refuses the pin and removes pins already owned. A missing firmware fingerprint also refuses it.
  - Allowed values: 0–4 for CPU and GPU, and GPU 7 only when `ExperimentalGpuPolicy` allows it. 5, 6, 8, and CPU 7 are refused in code (GPU-007).
  - `ReplaceOwnedSet` (Headset page, apply on connect): an owned pin no longer requested is restored. Game profiles merge instead, so a Headset-page CPU pin stays owned and watched while a profile's level 7 comes and goes.
  - Origin-aware reapply: automatic applies skip pins while the block is set (AUD-027).
  - Block semantics: standard pins are blocked only after a safety trip, a conflict, or a failed restore; a clean exit restores them and allows the next automatic apply. Level 7 keeps the stricter rule (blocked after any watch end).
  - `PerformanceOverrideStatus` exposes what is pinned, the last sample, and the block/pending state without running adb. The Headset page shows it under the CPU/GPU boxes, refreshed every 5 s only while the page is visible.
  - Startup recovery (`RecoverPendingLease`, `RecoverSnapshotWithoutWatch`) now covers any tracked pin and runs off the UI thread (SEC-006).
  - The guard's tray notification is an explicit callback for trips, conflicts, and failed restores; it no longer toasts on every watch start.
- **Compatibility:** Users who pin levels 0–4 for long sessions will see the pin removed under severe throttling, at 45 °C battery, or when the headset stops answering, and on tray exit. The tooltips say so. Latch and snapshot file names are unchanged; latches from v1.2.0-beta.1 are read as level 7 latches.
- **Acceptance (host):** met by tests below. **Acceptance (hardware):** HW-016.
- **Tests:** `PerformanceOverrideCoordinatorTests` (42 cases incl. stepped background watch), `ReviewRegressionTests`, existing `PerformanceOverrideGuardTests`, `PropertyRestoreHardeningTests`. Mutation check: removing the automatic block, the pre-apply check, or safety-trip recording fails 12 tests.
- **Files:** `Services/Advanced/PerformanceOverrideCoordinator.cs`, `Services/Advanced/PerformanceOverrideGuard.cs`, `Services/HeadsetSettingsService.cs`, `Services/HeadsetWatchService.cs`, `App.xaml.cs`, `Views/Pages/HeadsetPage.xaml(.cs)`
- **Remaining:** behavior on a headset (HW-016); thermal-status line format on current Horizon OS builds (HW-004).

### GPU-007 · Documented levels above 4 (GPU 5/6, CPU 5/6/8)
- **Priority / Status:** P3 · RESEARCH REQUIRED · DEFERRED pending HW-007
- **Phase 2 finding (S1 re-read 2026-11-25):** Meta ties every level above 4 to an app-side mode the tray cannot enable for another app: Quest 3/3S CPU 5 needs CPU/GPU trading −1, CPU 6 needs CPU Boost, GPU 5/6 need trading +1 and/or dynamic resolution; Quest 2/Pro CPU 5/6/8 depend on dual-core mode or CPU Boost and GPU 5 on dynamic resolution. A pin "sets a level, not a frequency". There is no evidence that an ADB pin to 5, 6, or 8 is accepted, clamped, or safe outside those modes. There is no CPU level 7 on any table, so it has no legitimate support.
- **Decision:** not exposed. `PerformancePins.IsAllowedValue` refuses 5, 6, 8, and CPU 7 in code, so a hand-edited or imported setting cannot write them either. The GPU-006 watch and the measured clock (TEL-004) — two prerequisites — now exist.
- **Acceptance before any exposure:** for each model and Horizon OS build, at least two independent tester reports (HW-007) showing: the pin reads back; `cur_freq` changes accordingly (and is not explained by the charging boost — test on battery and on USB, with `debug.crcs.disable_charging_boost` cleared afterwards); VrApi/OVR Metrics level; Android thermal status and battery temperature every minute for 20 minutes; clean restore with an empty readback. Then: per-model table from the capability report, separate opt-in from 0–4, identical snapshot/restore/watch, requested level next to measured clock.
- **Do not:** expose a level only because it appears in a table; invent intermediate levels; offer CPU level 7.

### GPU-008 · "Reset live ADB overrides" uses documented clears and the snapshot
- **Priority / Status:** P2 · IMPLEMENTED · HARDWARE VALIDATION REQUIRED (HW-003)
- **Description:** Reset now (1) stops the watch and restores everything the snapshot tracks for this headset through `Restore`, so no stale entry remains, (2) clears `cpuLevel`/`gpuLevel` with `ClearProp` when they are non-empty and reports the readback, (3) writes the remaining documented defaults. The message still tells the user to reboot if a level does not read back empty, because HW-003 is outstanding.
- **Tests:** covered indirectly (`Restore`, `ClearProp` command shape); Reset itself needs a live adb and is not unit-tested.
- **Files:** `Services/HeadsetSettingsService.cs` (`ResetDocumentedOverrides`)

### GPU-009 · Bounded restoration retry
- **Priority / Status:** P3 · AUTOMATED TESTS PASSED
- **Description:** Restoration retries back off 20 s → 40 s → 80 s → 160 s → every 5 min (`PerformanceThermalPolicy.RetryDelay`). An unreachable headset now costs about a dozen adb launches an hour instead of 180. The latch and the pending warning are kept; a reconnect followed by an explicit apply or the next retry restores.
- **Tests:** `RetriesWhileUnreachableBackOffToFiveMinutes` (drives the real background loop with an injected wait).

### GPU-010 · Requested vs measured performance display
- **Priority / Status:** P2 · IMPLEMENTED · HARDWARE VALIDATION REQUIRED (HW-006)
- **Description:** The Performance page shows, per sample: requested CPU/GPU level (settings), property readback (getprop), measured GPU clock (`cur_freq`) and range, GPU busy, measured CPU cluster clocks, CPU utilization, battery, thermal status, and the thermal watch state. The runtime-reported level stays in the VrApi sample. A documented level table is never shown as a clock.
- **Tests:** `TheDisplayKeepsRequestedReadbackAndMeasuredApart`.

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
