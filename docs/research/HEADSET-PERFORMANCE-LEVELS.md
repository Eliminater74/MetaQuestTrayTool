# Headset CPU / GPU performance levels — research record

Research date: **2026-11-25**. Researcher: Claude (independent engineering audit). No physical headset was used for this record.

This file records what is documented, what is source-confirmed, and what is still unknown about Quest CPU and GPU levels. It supersedes earlier statements in this repository that pinned levels leave firmware thermal management unchanged.

## Evidence classes used here

| Class | Meaning |
| --- | --- |
| **Official** | Stated on a developers.meta.com page on the research date. |
| **Source-confirmed** | Read in a public repository's source at the stated commit. |
| **Community** | Reported by users or third-party projects without Meta confirmation. |
| **Hypothesis** | Plausible, not demonstrated. |
| **Unknown** | No usable evidence found. |

## Sources

| # | Source | Retrieved | Notes |
| --- | --- | --- | --- |
| S1 | [Meta: CPU and GPU levels (Unreal)](https://developers.meta.com/horizon/documentation/unreal/os-cpu-gpu-levels/) | 2026-11-25 | Page says last updated **2026-11-12**. Per-device clock tables, ADB pin and clear, thermal note, charging-boost property, GPU `cur_freq` path. |
| S2 | [Meta: CPU and GPU levels (essentials)](https://developers.meta.com/vr/essentials/cpu-gpu-levels/) | 2026-11-25 | `PowerSavings` / `SustainedLow` / `SustainedHigh` / `Boost` ranges per device family. No ADB properties. |
| S3 | [Meta: Boost CPU and GPU levels](https://developers.meta.com/vr/essentials/boost-cpu-gpu-levels/) | 2026-11-25 | Boost percentages, CPU boost hint, dual-core mode, CPU/GPU trading, GPU level 5 prerequisites, charging boost. |
| S4 | [Meta: Mobile power overview (deprecated VrApi)](https://developers.meta.com/horizon/documentation/native/android/mobile-power-overview/) | 2026-11-25 | Marked deprecated (2022-09-29). Levels 0–4, invalid combinations fall back to dynamic clocks, `debug.oculus.adaclocks.force`. Historical only. |
| S5 | [Quest3-Pyrowave `tools/quest3/gpu_level.py`](https://github.com/JMS1717/Quest3-Pyrowave/blob/1b529ef54b4f7b34a44c28ad9a54c6c4ac6887a7/tools/quest3/gpu_level.py) | 2026-11-25 | `main` was still `1b529ef` (2026-10-09). Allows 0–7, restores an empty original with `setprop … ''`, no thermal checks. MIT. |
| S6 | [AOSP `ThermalManagerService.java`](https://github.com/aosp-mirror/platform_frameworks_base/blob/main/services/core/java/com/android/server/power/ThermalManagerService.java) | 2026-11-25 | `dump` prints `"Thermal Status: " + mStatus` as an integer. |

## Official per-device level tables (S1)

Levels are abstract; each device maps them to its own clocks.

**Quest 2 and Quest Pro** (same table)

| CPU level | Clock | GPU level | Clock |
| --- | --- | --- | --- |
| 0 | 0.71 GHz | 0 | 305 MHz |
| 1 | 0.94 GHz | 1 | 400 MHz |
| 2 | 1.17 GHz | 2 | 442 MHz |
| 3 | 1.38 GHz | 3 | 490 MHz |
| 4 | 1.48 GHz | 4 | 525 MHz |
| 5 | 1.86 GHz | 5 | 587 MHz |
| 6 | 2.15 GHz | — | — |
| 8 | 2.42 GHz | — | — |

**Quest 3 and Quest 3S** (same table)

| CPU level | Clock | GPU level | Clock |
| --- | --- | --- | --- |
| 0 | 0.69 GHz | 0 | 285 MHz |
| 1 | 1.09 GHz | 1 | 350 MHz |
| 2 | 1.38 GHz | 2 | 456 MHz |
| 3 | 1.65 GHz | 3 | 492 MHz |
| 4 | 1.92 GHz | 4 | 545 MHz |
| 5 | 2.05 GHz | 5 | 599 MHz |
| 6 | 2.21 GHz | 6 | 640 MHz |
| 8 | 2.36 GHz | — | — |

There is **no CPU level 7** and **no GPU level 7** in Meta's tables. CPU level 8 is documented for all four headsets; S2 places it in the `Boost` range. Quest 1 is covered only by the deprecated VrApi page (levels 0–4, S4).

## What the levels mean in practice

| Topic | Finding | Class |
| --- | --- | --- |
| App requests | Apps ask for a `ProcessorPerformanceLevel` (`PowerSavings`, `SustainedLow`, `SustainedHigh`, `Boost`), not a clock. Default is `SustainedHigh`. | Official (S1, S2) |
| Ranges per request | Quest 3/3S `SustainedHigh` CPU 4–4, GPU 3–5; `Boost` CPU 4–6, GPU 3–5. Quest 2/Pro `SustainedHigh` CPU 4–6 (dual-core), `Boost` CPU 4–8, GPU 3–5. | Official (S2) |
| GPU level 5 | Quest 2/Pro: needs dynamic resolution. Quest 3/3S: needs GPU 4 available plus CPU/GPU trading `+1`, or dynamic resolution. | Official (S1, S3) |
| Dynamic clocks | The OS keeps levels at the lowest value that holds frame rate and may raise clocks above an app's level. | Official (S2, S4) |
| Charging boost (Quest 3/3S) | On USB/AC power the GPU ceiling rises to 640 MHz and CPU to 2.21 GHz. A Link cable counts; Air Link does not. The reported level does not change. | Official (S3, S1) |
| Disable charging boost | `debug.crcs.disable_charging_boost=1`; takes effect within 2 s; clear with `""` or reboot. | Official (S1) |
| **ADB pin** | `adb shell setprop debug.oculus.gpuLevel N` / `cpuLevel N` pins a level "to profile at a fixed clock". Development and profiling only; not for shipped apps. Resets on restart. | Official (S1) |
| **ADB clear** | "To remove the pin, set the value to an empty string": `setprop debug.oculus.gpuLevel ""`. | Official (S1) |
| **Thermal effect of a pin** | A pin "also overrides the one-level reduction that the OS applies under severe thermal throttling." S1 says it is unverified whether kernel or hardware protection outside that service can still lower a pinned clock. | Official (S1) |
| Measured GPU clock | `adb shell cat /sys/class/kgsl/kgsl-3d0/devfreq/cur_freq` (Hz). Readability without root is not stated. | Official path (S1); readability **Unknown** |
| Which levels an ADB pin accepts | S1's examples pin 2 and 4. Whether a pin of 5, 6, or 8 is accepted, clamped, or ignored, and whether it needs the S3 prerequisites, is not documented. | **Unknown** |
| GPU level 7 on Quest 3 | Pyrowave's script allows 7 and its docstring says 7 pins the Adreno 740 at 690 MHz; their short screens showed 4–9 more fresh FPS in GPU-bound decode cases. | Source-confirmed / Community (S5) |
| Quest 3S vs Quest 3 | Meta lists identical tables. This app still refuses level 7 on Quest 3S because no 3S evidence exists for 7. | Official tables; level 7 on 3S **Unknown** |
| Invalid combinations | Historical VrApi behavior: an invalid CPU/GPU pair is not acknowledged and clocks go dynamic. Current Horizon OS behavior for ADB pins is not documented. | Official historical (S4) |
| Android thermal status | `dumpsys thermalservice` prints an integer overall status: 0 none … 3 severe … 6 shutdown. | Source-confirmed (S6) |

## Consequences for this application

1. **Requested ≠ measured.** A successful `setprop` readback proves the property value, not the clock. The only documented measured-clock source is `cur_freq` (S1). Since Phase 2 the Performance page reads it (TEL-004), labeled measured, and shows unavailable with the reason when the shell user cannot read it.
2. **Pins are not thermally neutral.** Because a pin overrides the OS's severe-throttling step (S1), the app's normal 0–4 pins and the opt-in level 7 both affect thermal behavior. The level 7 watch restores at Android thermal status ≥ 3 since commit `a317f2a`; since Phase 2 the 0–4 pins share that watch (GPU-006).
3. **Clearing is documented.** Meta documents the empty-string clear. The restoration fix in `a317f2a` uses `setprop <name> ''`, sent as one shell argument because adb joins arguments into one device command line. Hardware confirmation that the quoting reaches the device as an empty value is still required (TODO HW-003).
4. **Levels 5, 6, and 8 are documented but not exposed.** Meta documents them as app-requestable in specific modes with prerequisites; it does not document that an ADB pin to those levels is accepted or safe outside those modes. They stay in the roadmap (TODO GPU-007) behind model detection, opt-in, snapshot, thermal watch, and measured-clock readback.
5. **Level 7 stays experimental, Quest 3 only.** It is not in Meta's tables. Its only evidence is Pyrowave's script and short screens.
6. **The 45 °C gate measures battery temperature.** It is not a GPU junction or skin temperature, not a Meta threshold, and not a statement that lower readings are safe.

## Headsets outside the Quest Android family

Rift and Rift S render on the PC GPU and have no Android OS, no ADB, and no headset CPU/GPU levels. Nothing in this file applies to them. See [../TODO/16-LEGACY-HEADSET-SUPPORT.md](../TODO/16-LEGACY-HEADSET-SUPPORT.md).

## Open questions (need a physical headset)

- Does `adb shell "setprop debug.oculus.gpuLevel ''"` as sent by this app read back empty, and does the runtime then behave as unpinned? (HW-003)
- Is `/sys/class/kgsl/kgsl-3d0/devfreq/cur_freq` readable over `adb shell` without root on current Horizon OS? (HW-006)
- Do pins of GPU 5/6 and CPU 5/6/8 read back, and does `cur_freq` follow them on Quest 3, 3S, 2, and Pro? (HW-007)
- What does `dumpsys thermalservice` report on a Quest 3 under sustained level 7 load, and when does it reach status 3? (HW-004)

## Phase 2 re-verification (2026-11-25)

S1 was fetched again on 2026-11-25 and still says "last updated 2026-11-12". Confirmed statements used by Phase 2 code:

| Statement (S1) | Used by |
| --- | --- |
| A pin "sets a level, not a frequency", overrides the clock-limit table including the passthrough cap, and overrides the one-level reduction under severe throttling | GPU-006: every pin is watched |
| A pin does **not** override the Quest 3/3S charging boost; on USB/AC the GPU ceiling rises to 640 MHz and the CPU ceiling to 2.21 GHz while the reported level is unchanged | CAP-005: Performance page explains the boost and shows the measured clock |
| `cat /sys/class/kgsl/kgsl-3d0/devfreq/cur_freq` reads the current GPU frequency in Hz | TEL-004 |
| Quest 3/3S CPU 5 needs CPU/GPU trading −1, CPU 6 needs CPU Boost, GPU 5/6 need trading +1 and/or dynamic resolution; Quest 2/Pro CPU 5/6/8 depend on dual-core mode or CPU Boost, GPU 5 on dynamic resolution | GPU-007: not offered as ADB pins |
| Quest 3/3S tables list CPU 0–6 and 8; there is no CPU level 7 | GPU-007: CPU 7 refused in code |
| Thermal throttling turns off the charging boost and CPU Boost hint on Quest 3/3S | Display text only |

The page itself carries an editorial note that it is still checking whether kernel or hardware thermal protection outside CRCS can lower a pinned clock. This project does not claim either way; HW-004 and HW-016 record what testers observe.

Not taken from community sources: no frequency table, sysfs path, or level limit in Phase 2 code comes from a forum post. Quest3-Pyrowave (S5) remains the only source for GPU level 7.

