# 19 — Testing and hardware validation

Host-side tests use simulated stores, parsers, and offscreen WPF rendering. **None of them are physical headset acceptance.** The existing physical checklist is [../research/HARDWARE-ACCEPTANCE.md](../research/HARDWARE-ACCEPTANCE.md); items below add what this audit introduced or found.

## Automated coverage added on 2026-11-25

| Area | Test class | Cases |
| --- | --- | --- |
| Theme resources, Expander, ScrollBar, Headset section, label and check box wrapping | `ThemeResourceTests` | 14 |
| Updater installer trust | `UpdateInstallerTrustTests` | 18 |
| Restore clear, unsafe values, thermal status, latch, refresh release | `PropertyRestoreHardeningTests`, `ExperimentalRefreshReleaseTests` | 31 |
| Thermal disclosure text | `ThermalDisclosureTests` | 1 |
| Settings import review | `SettingsImportReviewTests` | 4 |
| Restore ownership for unset originals | `AbsentOriginalOwnershipTests` | 1 |

### Added in Phase 2 (2026-11-28)

| Area | Test class | Cases |
| --- | --- | --- |
| Second-review regressions (AUD-027…029) | `ReviewRegressionTests` | 11 |
| Standard CPU/GPU pin watch, stepped background watch, serialized applies | `PerformanceOverrideCoordinatorTests` | 43 |
| Import trust boundary, SetProp validation, process identity | `ImportTrustBoundaryTests` | 40 |
| Headset CPU/GPU telemetry, Quest/codename classification | `HeadsetHardwareTelemetryTests` | 33 |
| SteamVR frame timing and pipe protocol | `SteamVrFrameTimingTests` | 25 |
| USB Link diagnostics (incl. host reader smoke) | `UsbLinkDiagnosticsTests` | 21 |
| Network diagnostics (incl. host reader smoke) | `NetworkDiagnosticsTests` | 28 |
| Rift / Rift S recognition | `LegacyHeadsetTests` | 10 |
| Test data isolation | `TestIsolationTests` | 6 |
| Numeric release policy (v1.2.1 path) | `NumericReleasePolicyTests` | 16 |

Totals after the final review: 714 tests (481 at the Phase 2 baseline, +233). Release build line coverage 24.14 %, branch coverage 24.56 % (coverlet, `scripts/Test-Coverage.ps1`, floor 8 %). Baseline coverage was not re-measured at the start of Phase 2; the first audit reported 19.22 %.

## Physical validation requests for community testers

Each request needs: headset model, Horizon OS build (`getprop ro.build.version.incremental`), Meta Horizon Link version, PC GPU and driver, connection (USB 2/3, Air Link), the app's support ZIP, and the exact steps run. Report failures as well as passes.

| ID | Priority | What to verify | Hardware |
| --- | --- | --- | --- |
| HW-001 | P2 | Model strings and capability report for each headset variant | Quest 2, Pro, 3, 3S |
| HW-002 | P1 | Standard CPU/GPU levels 0–4 apply, read back, and clear after reboot | Any Quest |
| HW-003 | P1 | Restore of an originally unset `debug.oculus.gpuLevel`: after apply 7 → restore, `getprop` is empty and VrApi shows dynamic levels | Quest 3 |
| HW-004 | P1 | `dumpsys thermalservice` contains `Thermal Status: N`. Record N and battery temperature every minute during 20 min of GPU-heavy play at level 4 and at level 7 | Quest 3 |
| HW-005 | P1 | GPU level 7 full acceptance script (GPU-011) | 2× Quest 3, 2 builds |
| HW-006 | P2 | `adb shell cat /sys/class/kgsl/kgsl-3d0/devfreq/cur_freq` readable without root; value changes with load | Quest 2, 3, 3S |
| HW-007 | P3 | Pins of GPU 5/6 and CPU 5/6/8: readback, `cur_freq`, VrApi level | Quest 2, Pro, 3, 3S |
| HW-008 | P2 | Experimental 144/207 Hz: property, panel rate in `dumpsys display`, release when the option is turned off | Quest 3 |
| HW-009 | P2 | Advanced & Experimental Options and all pages readable at 100/125/150/200 % scaling in all themes (UI-005) | Windows PC |
| HW-010 | P3 | ALVR stopped-server edits and backup restore (PRV-002) | ALVR + Quest |
| HW-011 | P4 | Pyrowave SetValues against a live dashboard (PRV-003) | Pyrowave + Quest 3 |
| HW-012 | P2 | Negotiated USB speed detection (USB-001): Check USB connection with the headset on a USB 3 port with a USB 3 cable (expect SuperSpeed), the same port with a USB 2 cable (expect USB 2.0 and the "socket has a USB 3 side" hint), a USB 2-only port, and through a hub; confirm the trusted-headset association and that nothing is reset | Any Quest + PC |
| HW-013 | P2 | Rift / Rift S: run the eight tests R1–R8 in docs/wiki/Rift-and-Rift-S.md (notice on Headset and Quest Link pages, USB check, OVRService restart, ODT supersampling/ASW, game profile, OpenXR switch, audio switch, ADB message) and report USB IDs (LEG-001…LEG-004) | Rift CV1, Rift S |
| HW-014 | P1 | Overlay companion in SteamVR (OVL-001) | SteamVR + any headset |
| HW-015 | P2 | Updater from an installed build to the next published tag (REL-003) | Windows PC |
| HW-016 | P1 | Standard CPU/GPU pin thermal watch: pin GPU 4 / CPU 4, confirm the Headset page shows "Thermal watch active" with live battery and thermal status; force a trip (status ≥ 3 or 45 °C battery) or unplug USB ADB, and confirm both pins are restored, apply-on-connect does not re-pin, and an explicit apply does (GPU-006) | Any Quest |
| HW-017 | P2 | SteamVR frame timing through the overlay companion: with SteamVR and a game running, Toggle overlay pipe; the Performance page shows application FPS near the game's rate (not the display rate when reprojecting), GPU percentiles, and reprojected %; a 60 s benchmark appends a SteamVR section with a 1% low; quitting SteamVR stops the companion; with SteamVR closed the companion exits without starting it (TEL-008, BEN-002) | SteamVR + any PCVR headset |
| HW-018 | P2 | Network check (NET-001): on Air Link or Virtual Desktop, Check network connection with the PC on Ethernet and on Wi-Fi; confirm the PC interface toward the headset, the headset's band/channel/RSSI/link speed from `cmd wifi status`, the 2.4 GHz and different-subnet findings, and that no packets are sent (Wireshark or router counters); record whether Horizon OS answers ICMP for NET-002 | Any Quest + Wi-Fi router |

---

### TST-001 · Promote the page layout scan to a committed test
- **Priority / Status:** P2 · READY FOR IMPLEMENTATION · same as UI-006.

### TST-002 · Coverage floor
- **Priority / Status:** P3 · PLANNED
- **Description:** `scripts/Test-Coverage.ps1` enforces 8 %; measured coverage was ~16 % in the previous review. Raise the floor gradually, starting with `Services/Advanced`, with per-namespace targets rather than one number.

### TST-003 · Thermal guard timing tests without sleeps
- **Priority / Status:** P3 · COMPLETED
- **Description:** `PerformanceOverrideGuard` takes an optional clock and wait function used by the background watch and both retry loops. `PerformanceOverrideCoordinatorTests` steps the real background watch one sample at a time with a semaphore, so no test waits 20 s.
- **Commit:** Phase 2 Stage 2 (thermal protection commit).

### TST-004 · Settings import end-to-end without touching %AppData%
- **Priority / Status:** P3 · COMPLETED (isolation); end-to-end import test still optional
- **Description:** `AppPaths` honors `METAQUESTTRAYTOOL_DATA_DIR` when it names an absolute folder (unset = installed default, unchanged). The test assembly sets it to a per-process temp folder in a module initializer before any test runs, and `TestsNeverUseTheRealAppDataFolder` fails if a test run would resolve to the real folder. The app logs a warning at startup when the variable is in use. The single-instance mutex is not changed, so an isolated development build still refuses to start beside the installed tray (no shared ADB, runtime, or headset ownership); an in-app UI smoke run therefore needs the installed tray closed first.
- **Tests:** `TestIsolationTests`.

### TST-005 · WPF STA tests run in one non-parallel collection
- **Priority / Status:** P2 · COMPLETED
- **Description:** `WpfTestCollection` (`DisableParallelization = true`) holds every test class that creates WPF objects on its own STA thread. New WPF tests must join it, or the test host can deadlock intermittently.
- **Commit:** `1ec16f3`
