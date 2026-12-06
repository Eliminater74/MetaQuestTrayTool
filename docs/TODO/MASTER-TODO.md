# Master TODO and roadmap

Generated from the category files on 2026-11-25 and resynchronized after the Phase 2, Phase 3 and Phase 4 passes on 2026-11-28; edit the category file, then update this table. Statuses and priorities are defined in [README.md](README.md).

## Summary

| Measure | Count |
| --- | --- |
| Items tracked (category items + hardware validation requests) | 230 (147 at the first audit; Phase 2 added 6; Phase 3 added 25; Phase 4 added 13; the P0 window / instance investigation added 3: WIN-001, INST-001, HW-029; the Air Link Stability preset added 2: ENC-006, HW-030; the v1.2.1 exit-hang fix added 3: EXIT-004, EXIT-005, HW-031; the Setup ADB fix added REL-008; automatic monitor sleep added 2: WIN-009, HW-032; the three-tier release channels added 4: REL-009, REL-010, REL-011, HW-033; the three-channel packaging pipeline added 2: REL-012, REL-013; the first Experimental release added REL-014; the privileged bridge added 4: SEC-010, SEC-011, SEC-012, HW-034; its second phase added 2: SEC-013, HW-035; installation security and the modular foundation added 9: SEC-014, SEC-015, RES-004…RES-008, HW-036, HW-037; Update Recovery Center added DOC-010 and REC-001; the 2026-12-06 UI regression correction added UI-011 and UI-012; the 2026-12-06 profile regression correction added PRF-007; the 2026-12-06 tooltip fix added UI-013) |
| Completed | 9 (GPU-005, TST-003, TST-004, TST-005, EXIT-004, HW-031, REL-011, REL-013, REL-014) |
| Open (anything not COMPLETED) | 221 |
| Open by priority | P0: 5 · P1: 49 · P2: 80 · P3: 62 · P4: 25 (REL-006 moved from P4 to P2 when it was implemented) |
| Implemented with host tests, awaiting hardware or in-app confirmation | 52 (statuses ending "· HW pending") plus 22 `AUTOMATED TESTS PASSED` without a hardware dependency (UI-011, UI-012 and UI-013 still need the owner's look at the installed build, PRF-007 a real game with a personal profile), plus SEC-015 (automated tests passed, real-PC check still open), and PERSIST-001 (evidence needed) |
| Needs physical hardware validation | 38 tracked as `HARDWARE VALIDATION REQUIRED` (HW-001…HW-030, HW-032…HW-037, GPU-011, OVL-001); HW-030 is partially verified on the owner's Quest 3 |
| P0 items | WIN-001 and INST-001 (duplicate main windows, abandoned single-instance mutex): fixed with automated tests; HW-029 confirms them in the running app. EXIT-004 (Exit hang) was confirmed fixed in the installed v1.2.1 (HW-031). UI-012 (the Steam & Meta library regression, 2026-12-06) is corrected with automated tests; the owner's visual check is pending. PRF-007 (Steam and Meta personal profiles no longer applied automatically, 2026-12-06) is corrected with automated tests; the owner's check with a real game is pending. No other critical defect open. |
| Latest public release | **v1.2.2** stable (2026-11-29; v1.2.1 the same day), numeric with no suffix, GitHub Latest; REL-002 items 1–5 done, the in-app update end-to-end (REL-003 / HW-015) still to run. First Experimental prerelease: [v1.3.0-experimental.1](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.3.0-experimental.1) (2026-11-29). |
| Release channels | Since 2026-11-29: Stable = `main` (default), Beta = `beta`, Experimental = `experimental` ([RELEASE-CHANNELS.md](../RELEASE-CHANNELS.md), [BRANCHING-STRATEGY.md](../BRANCHING-STRATEGY.md)). Unreleased work, including WIN-009, REL-006/010/012, the privileged bridge SEC-010 and SEC-011 / SEC-012, SEC-013 and the module lifecycle (RES-004 / RES-005), is on `experimental` only. As of 2026-12-04, GitHub `main` (`e9a47c1`) has the SEC-015 hotfix and GitHub `experimental` (`5ba7e18`) already had the SEC-013 path checks; GitHub `beta` (`191126b`) did not, and the local carry was not pushed. Neither published installer contains the hotfix: v1.2.2 is `1f24c53` and v1.3.0-experimental.1 is `4414219`. The real-PC check has not been run. The coverage gate (TST-002) is on all three branches since 2026-11-30. The channel-aware release workflows (REL-009) are on all three branches (REL-011). |

Audit findings and fixes: [01-AUDIT-FINDINGS.md](01-AUDIT-FINDINGS.md).

## Ordered roadmap

Stages run roughly in order. A stage can start when its listed dependencies are met; later stages do not block earlier ones.

| # | Stage | Key items | Depends on | Why this position |
| --- | --- | --- | --- | --- |
| 0 | PCVR session reliability (Phase 3) | LIFE-, SVC-, SES-, AUDIO-, EXIT-, LOG-, DIAG- items implemented; HW-019…HW-024 | Testers | The November 26 incident: the tray must not destabilize a PCVR session before anything else ships. |
| 1 | Existing defect corrections | AUD-001…038 (done), REL-002 decided (v1.2.1), REL-003, GPU-008, GPU-009, SEC-003, SEC-006, TEL-002 | — | Correctness and safety before features. REL-002 decides how beta.1 users get the next build. |
| 2 | UI and theme | UI-011, UI-012, UI-013 (owner visual check), PRF-007 (owner check with a real game), UI-004…UI-010, TST-001 | — | Small, low-risk, visible to every user. |
| 3 | Hardware validation of shipped experiments | HW-002…HW-005, HW-008, HW-009, OVL-001/HW-014 | Testers | GPU level 7, 144/207 Hz, and the overlay must not stay "experimental, unverified" indefinitely. |
| 4 | Capability discovery | CAP-001, CAP-004, CAP-005, UI-009, LEG-001 | Stage 3 data for verified states | The UI and every later optimization need an honest per-device capability model. |
| 5 | CPU/GPU controls and thermal | GPU-006 and GPU-010 implemented (Phase 2, HW-016 pending), then GPU-007 | GPU-001/HW-003, TEL-004, HW-006, HW-007 | Pins override the OS thermal step; all are watched now. Levels above 4 wait for HW-007 evidence. |
| 6 | Advanced telemetry | TEL-004, TEL-008 implemented (Phase 2); TEL-003, TEL-005, TEL-006 (PC), TEL-010 next | OVL-001 / HW-017 for TEL-008 | Measurements are prerequisites for benchmarking, Doctor, and AutoTune. |
| 7 | Provider improvements | PRV-006, PRV-001, PRV-004, PRV-002, PRV-005 | Stage 6 for telemetry items | Make the provider matrix accurate and extensible before automation uses it. |
| 8 | Wireless diagnostics | NET-001 implemented (Phase 2); NET-002, NET-004, then NET-003/NET-005 | HW-018 | High user value for Air Link and VD; read-only first, active tests only on request. |
| 9 | USB diagnostics | USB-001 implemented, USB-002 partial (Phase 2); USB-003, USB-004, USB-005 next | HW-012 | USB 2 vs 3 is the most common wired Link problem. |
| 10 | Windows diagnostics | WIN-001, WIN-002, WIN-005, WIN-004 | — | WIN-001's change ledger is reused by AutoTune. |
| 11 | Benchmarking expansion | BEN-001, BEN-002, BEN-003, BEN-004, BEN-006 | TEL-008, TEL-004 | Per-frame data and complete metadata make comparisons meaningful. |
| 12 | AutoTune | AT-002, AT-005, AT-001, AT-003, AT-004, AT-006 | Stages 5–11, WIN-001 | Needs safe restore, real measurements, and a defined search space. |
| 13 | PCVR Doctor | DOC-001, DOC-002, DOC-004, DOC-008, then DOC-003/005/007/006/009 | Stages 6–10 feed checks | Turns diagnostics into guided fixes. |
| 13a | Meta Horizon Link update recovery | DOC-010, REC-001 | Dashboard and synthetic recovery verified in fixtures. December 4 signed original authenticated. | Owner deferred [installed diagnostics acceptance](../research/RECOVERY-INSTALLED-ACCEPTANCE.md). Its release gate and independent approval and qualification for live procedures remain open. |
| 14 | Interactive PureFusion VR dashboard | PFVR-006 Phase 1, PFVR-007 initial input, OVL-002, OVL-003 | Existing companion and telemetry services | Active on `experimental`. OVL-001 and HW-014/HW-017 carry the physical acceptance requirements. |
| 15 | OpenXR expansion | OXR-002, OXR-001, OXR-003, OXR-004 (research) | — | Layer conflicts are a common failure; extensions need a helper process. |
| 16 | Community profiles | PRF-001, PRF-006, PRF-003, PRF-002, PRF-004, PRF-005 | SEC-002 (done), BEN-001 | Untrusted input rules must be in place first. |
| 17 | Legacy headsets | LEG-001, LEG-002, LEG-004 implemented (Phase 2); LEG-003 next | HW-013 | Rift / Rift S users get an honest page set. |
| 18 | Custom streaming engine research | PFL-001 | — | Research only; no implementation planned. |

## All items

| ID | Title | Priority | Status | File |
| --- | --- | --- | --- | --- |
| UI-001 | Advanced & Experimental Options readable and discoverable | P1 | AUTOMATED TESTS PASSED | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| UI-002 | Themed scroll bars | P2 | AUTOMATED TESTS PASSED | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| UI-003 | Controls clipped at default or minimum window width | P2 | AUTOMATED TESTS PASSED | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| UI-004 | Remaining system-styled controls | P3 | PLANNED | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| UI-005 | In-app verification at DPI scaling and resize | P2 | PLANNED | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| UI-006 | Committed layout-overflow regression test for all pages | P2 | READY FOR IMPLEMENTATION | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| UI-007 | Live theme switch coverage | P3 | PLANNED | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| UI-008 | Disabled-state readability | P3 | PLANNED | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| UI-009 | Capability-driven Headset page | P2 | PLANNED | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| UI-010 | Accessibility pass | P3 | PLANNED | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| UI-011 | Sidebar entries consistent and never partially visible | P1 | AUTOMATED TESTS PASSED · owner visual check pending | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| UI-012 | Original Steam & Meta library (Show Games) restored on the shared inventory | P0 | AUTOMATED TESTS PASSED · owner visual check pending | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| UI-013 | Long tooltips wrap instead of being cut off | P1 | AUTOMATED TESTS PASSED · owner visual check pending | [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) |
| CAP-001 | Surface the capability report in the UI | P2 | IMPLEMENTED · HW pending | [03-HEADSET-CAPABILITIES.md](03-HEADSET-CAPABILITIES.md) |
| CAP-002 | Firmware-aware capability gating | P3 | RESEARCH REQUIRED | [03-HEADSET-CAPABILITIES.md](03-HEADSET-CAPABILITIES.md) |
| CAP-003 | Unknown and future models default to safe | P2 | AUTOMATED TESTS PASSED | [03-HEADSET-CAPABILITIES.md](03-HEADSET-CAPABILITIES.md) |
| CAP-004 | Model-string fixtures for every shipping variant | P3 | AUTOMATED TESTS PASSED · HW pending | [03-HEADSET-CAPABILITIES.md](03-HEADSET-CAPABILITIES.md) |
| CAP-005 | Charging-boost awareness | P3 | IMPLEMENTED | [03-HEADSET-CAPABILITIES.md](03-HEADSET-CAPABILITIES.md) |
| GPU-001 | Clear an originally unset property on restore and rollback | P1 | AUTOMATED TESTS PASSED · HW pending | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| GPU-002 | Evaluate Android's numeric thermal status | P1 | AUTOMATED TESTS PASSED · HW pending | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| GPU-003 | Unreadable thermal latch fails closed | P2 | AUTOMATED TESTS PASSED | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| GPU-004 | Experimental refresh restoration and fingerprint gate | P2 | AUTOMATED TESTS PASSED · HW pending | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| GPU-005 | Accurate thermal disclosure for pins | P1 | COMPLETED | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| GPU-006 | Thermal watch for any pinned level | P1 | AUTOMATED TESTS PASSED · HW pending | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| GPU-007 | Documented levels above 4 (GPU 5/6, CPU 5/6/8) | P3 | RESEARCH REQUIRED (deferred, refused in code) | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| GPU-008 | "Reset live ADB overrides" uses documented clears and the snapshot | P2 | IMPLEMENTED · HW pending | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| GPU-009 | Bounded restoration retry | P3 | AUTOMATED TESTS PASSED | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| GPU-010 | Requested vs measured performance display | P2 | IMPLEMENTED · HW pending | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| GPU-011 | Level 7 hardware acceptance | P1 | HARDWARE VALIDATION REQUIRED | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| GPU-012 | Quest 3S level 7 | P4 | DEFERRED | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| GPU-013 | App-only performance features | P4 | DEFERRED | [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) |
| TEL-001 | Provenance labels on every metric | P1 | IMPLEMENTED | [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) |
| TEL-002 | Monitor point evidence when no headset sample was taken | P3 | AUTOMATED TESTS PASSED | [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) |
| TEL-003 | NVML instead of spawning nvidia-smi | P2 | PLANNED | [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) |
| TEL-004 | Measured headset GPU clock and thermal status | P2 | AUTOMATED TESTS PASSED · HW pending | [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) |
| TEL-005 | Vendor-neutral Windows GPU counters | P2 | PLANNED | [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) |
| TEL-006 | CPU per-core utilization and frequency | P3 | PLANNED (PC); headset side done | [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) |
| TEL-007 | CPU temperature and package power | P4 | RESEARCH REQUIRED | [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) |
| TEL-008 | SteamVR compositor frame timing | P2 | AUTOMATED TESTS PASSED · HW pending | [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) |
| TEL-009 | Meta runtime timing | P3 | RESEARCH REQUIRED | [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) |
| TEL-010 | Continuous bounded VrApi parsing during a session | P3 | PLANNED | [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) |
| TEL-011 | Frame-time statistics guardrail | P1 | IMPLEMENTED | [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) |
| TEL-012 | Motion-to-photon latency | P4 | DEFERRED | [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) |
| PRV-001 | Provider interface and capability descriptors | P3 | PLANNED | [06-STREAMING-PROVIDERS.md](06-STREAMING-PROVIDERS.md) |
| PRV-002 | ALVR editor in the UI | P3 | PLANNED | [06-STREAMING-PROVIDERS.md](06-STREAMING-PROVIDERS.md) |
| PRV-003 | Pyrowave dashboard control in the UI | P4 | RESEARCH REQUIRED | [06-STREAMING-PROVIDERS.md](06-STREAMING-PROVIDERS.md) |
| PRV-004 | Use `ProviderClassifier` or remove the duplicate | P3 | PLANNED | [06-STREAMING-PROVIDERS.md](06-STREAMING-PROVIDERS.md) |
| PRV-005 | Meta Link encode telemetry | P3 | RESEARCH REQUIRED | [06-STREAMING-PROVIDERS.md](06-STREAMING-PROVIDERS.md) |
| PRV-006 | Meta Link setting reference | P2 | PLANNED | [06-STREAMING-PROVIDERS.md](06-STREAMING-PROVIDERS.md) |
| PRV-007 | Virtual Desktop and Steam Link read-only status | P4 | RESEARCH REQUIRED | [06-STREAMING-PROVIDERS.md](06-STREAMING-PROVIDERS.md) |
| PRV-008 | Streaming provider, rendering runtime and transport as separate dimensions | P2 | AUTOMATED TESTS PASSED · HW pending | [06-STREAMING-PROVIDERS.md](06-STREAMING-PROVIDERS.md) |
| ENC-001 | Hardware encoder capability report | P3 | PLANNED | [07-VIDEO-AND-ENCODING.md](07-VIDEO-AND-ENCODING.md) |
| ENC-002 | Stacked supersampling warning | P2 | PLANNED | [07-VIDEO-AND-ENCODING.md](07-VIDEO-AND-ENCODING.md) |
| ENC-003 | Codec and bitrate A/B within one provider | P3 | PLANNED | [07-VIDEO-AND-ENCODING.md](07-VIDEO-AND-ENCODING.md) |
| ENC-004 | Image-quality capture for comparisons | P4 | RESEARCH REQUIRED | [07-VIDEO-AND-ENCODING.md](07-VIDEO-AND-ENCODING.md) |
| ENC-005 | Upscaling (FSR / NIS) and foveated rendering | P4 | RESEARCH REQUIRED | [07-VIDEO-AND-ENCODING.md](07-VIDEO-AND-ENCODING.md) |
| ENC-006 | Air Link Stability (Workaround) global preset | P1 | AUTOMATED TESTS PASSED · HW pending | [07-VIDEO-AND-ENCODING.md](07-VIDEO-AND-ENCODING.md) |
| NET-001 | Read-only wireless snapshot | P2 | AUTOMATED TESTS PASSED · HW pending | [08-WIRELESS-NETWORK.md](08-WIRELESS-NETWORK.md) |
| NET-002 | Latency and jitter probe | P3 | PLANNED | [08-WIRELESS-NETWORK.md](08-WIRELESS-NETWORK.md) |
| NET-003 | Throughput and bufferbloat test | P4 | RESEARCH REQUIRED | [08-WIRELESS-NETWORK.md](08-WIRELESS-NETWORK.md) |
| NET-004 | Adapter power management diagnostics | P3 | PLANNED | [08-WIRELESS-NETWORK.md](08-WIRELESS-NETWORK.md) |
| NET-005 | Recommendations engine | P4 | PLANNED | [08-WIRELESS-NETWORK.md](08-WIRELESS-NETWORK.md) |
| USB-001 | Negotiated USB speed for the headset | P2 | AUTOMATED TESTS PASSED · HW pending | [09-USB-DIAGNOSTICS.md](09-USB-DIAGNOSTICS.md) |
| USB-002 | Controller and topology | P3 | IMPLEMENTED (partial) | [09-USB-DIAGNOSTICS.md](09-USB-DIAGNOSTICS.md) |
| USB-003 | Disconnect history | P3 | PLANNED | [09-USB-DIAGNOSTICS.md](09-USB-DIAGNOSTICS.md) |
| USB-004 | Charging versus drain over Link | P3 | PLANNED | [09-USB-DIAGNOSTICS.md](09-USB-DIAGNOSTICS.md) |
| USB-005 | Selective suspend diagnostics | P3 | PLANNED | [09-USB-DIAGNOSTICS.md](09-USB-DIAGNOSTICS.md) |
| USB-006 | Throughput / cable stability test | P4 | RESEARCH REQUIRED | [09-USB-DIAGNOSTICS.md](09-USB-DIAGNOSTICS.md) |
| WIN-001 | Session change ledger | P2 | PLANNED | [10-WINDOWS-OPTIMIZATION.md](10-WINDOWS-OPTIMIZATION.md) |
| WIN-002 | Read-only diagnostics panel | P2 | PLANNED | [10-WINDOWS-OPTIMIZATION.md](10-WINDOWS-OPTIMIZATION.md) |
| WIN-003 | Game process priority (opt-in, per profile) | P3 | PLANNED | [10-WINDOWS-OPTIMIZATION.md](10-WINDOWS-OPTIMIZATION.md) |
| WIN-004 | Background interference report | P3 | PLANNED | [10-WINDOWS-OPTIMIZATION.md](10-WINDOWS-OPTIMIZATION.md) |
| WIN-005 | GPU driver resets and crashes | P3 | PLANNED | [10-WINDOWS-OPTIMIZATION.md](10-WINDOWS-OPTIMIZATION.md) |
| WIN-006 | DPC latency and storage stalls | P4 | RESEARCH REQUIRED | [10-WINDOWS-OPTIMIZATION.md](10-WINDOWS-OPTIMIZATION.md) |
| WIN-007 | Resizable BAR, PCIe link, NVIDIA Reflex / AMD Anti-Lag | P4 | RESEARCH REQUIRED | [10-WINDOWS-OPTIMIZATION.md](10-WINDOWS-OPTIMIZATION.md) |
| WIN-008 | Windows Update activity during sessions | P4 | PLANNED | [10-WINDOWS-OPTIMIZATION.md](10-WINDOWS-OPTIMIZATION.md) |
| WIN-009 | Automatic monitor sleep during PCVR (PCVR Display Management) | P2 | AUTOMATED TESTS PASSED · HW pending | [10-WINDOWS-OPTIMIZATION.md](10-WINDOWS-OPTIMIZATION.md) |
| AT-001 | Search space definition | P3 | PLANNED | [11-AUTOTUNE.md](11-AUTOTUNE.md) |
| AT-002 | Snapshot and restore of the full search space | P2 | PLANNED | [11-AUTOTUNE.md](11-AUTOTUNE.md) |
| AT-003 | Measurement harness | P3 | PLANNED | [11-AUTOTUNE.md](11-AUTOTUNE.md) |
| AT-004 | Scoring and explanation | P3 | PLANNED | [11-AUTOTUNE.md](11-AUTOTUNE.md) |
| AT-005 | Safety rails | P2 | PLANNED | [11-AUTOTUNE.md](11-AUTOTUNE.md) |
| AT-006 | Per-game AutoTune profiles | P4 | PLANNED | [11-AUTOTUNE.md](11-AUTOTUNE.md) |
| DOC-001 | Findings model and scan runner | P2 | PLANNED | [12-PCVR-DOCTOR.md](12-PCVR-DOCTOR.md) |
| DOC-002 | Runtime and service checks | P2 | PLANNED | [12-PCVR-DOCTOR.md](12-PCVR-DOCTOR.md) |
| DOC-003 | Connection checks | P3 | PLANNED | [12-PCVR-DOCTOR.md](12-PCVR-DOCTOR.md) |
| DOC-004 | Configuration integrity | P2 | PLANNED | [12-PCVR-DOCTOR.md](12-PCVR-DOCTOR.md) |
| DOC-005 | Conflicting utilities | P3 | PLANNED | [12-PCVR-DOCTOR.md](12-PCVR-DOCTOR.md) |
| DOC-006 | Performance regressions | P4 | PLANNED | [12-PCVR-DOCTOR.md](12-PCVR-DOCTOR.md) |
| DOC-007 | Repair actions | P3 | PLANNED | [12-PCVR-DOCTOR.md](12-PCVR-DOCTOR.md) |
| DOC-008 | Exportable support report | P2 | PLANNED | [12-PCVR-DOCTOR.md](12-PCVR-DOCTOR.md) |
| DOC-009 | Diagnostic history | P4 | PLANNED | [12-PCVR-DOCTOR.md](12-PCVR-DOCTOR.md) |
| DOC-010 | Isolated Meta Horizon Link Update Recovery Center | P2 | standard packaged-file fixture passed · installed desktop, upgrade, uninstall, elevation and active PCVR acceptance deferred by owner | [12-PCVR-DOCTOR.md](12-PCVR-DOCTOR.md) |
| REC-001 | Meta Daybreak hot-swap failure | P2 | supplied signature covered · December 4 pre-change original authenticated · live repair blocked by procedure approval and live acceptance | [12-PCVR-DOCTOR.md](12-PCVR-DOCTOR.md) |
| OXR-001 | Installed runtime inventory | P3 | PLANNED | [13-OPENXR-AND-STEAMVR.md](13-OPENXR-AND-STEAMVR.md) |
| OXR-002 | API layer inventory and conflict detection | P2 | PLANNED | [13-OPENXR-AND-STEAMVR.md](13-OPENXR-AND-STEAMVR.md) |
| OXR-003 | Extension discovery | P4 | RESEARCH REQUIRED | [13-OPENXR-AND-STEAMVR.md](13-OPENXR-AND-STEAMVR.md) |
| OXR-004 | Optional OpenXR API layer (separate project) | P4 | RESEARCH REQUIRED | [13-OPENXR-AND-STEAMVR.md](13-OPENXR-AND-STEAMVR.md) |
| OXR-005 | Automatic OpenXR switch only for the runtime rendering a live session | P1 | AUTOMATED TESTS PASSED · HW pending | [13-OPENXR-AND-STEAMVR.md](13-OPENXR-AND-STEAMVR.md) |
| OVL-001 | Overlay companion physical acceptance | P1 | HARDWARE VALIDATION REQUIRED | [13-OPENXR-AND-STEAMVR.md](13-OPENXR-AND-STEAMVR.md) |
| OVL-002 | Recovery after SteamVR restart | P3 | AUTOMATED TESTS PASSED · HW pending (OVL-001 / HW-014) | [13-OPENXR-AND-STEAMVR.md](13-OPENXR-AND-STEAMVR.md) |
| OVL-003 | Overlay content roadmap | P4 | PLANNED | [13-OPENXR-AND-STEAMVR.md](13-OPENXR-AND-STEAMVR.md) |
| BEN-001 | Result metadata completeness | P2 | PLANNED | [14-BENCHMARKING.md](14-BENCHMARKING.md) |
| BEN-002 | Per-frame benchmark source | P2 | IMPLEMENTED (SteamVR) · HW pending | [14-BENCHMARKING.md](14-BENCHMARKING.md) |
| BEN-003 | Headset-side benchmark samples | P3 | PLANNED | [14-BENCHMARKING.md](14-BENCHMARKING.md) |
| BEN-004 | Benchmark history per profile | P3 | PLANNED | [14-BENCHMARKING.md](14-BENCHMARKING.md) |
| BEN-005 | Network and USB benchmark types | P4 | PLANNED | [14-BENCHMARKING.md](14-BENCHMARKING.md) |
| BEN-006 | Report exports | P3 | PLANNED | [14-BENCHMARKING.md](14-BENCHMARKING.md) |
| BEN-007 | Provider-level comparisons (bitrate, codec, refresh) | P4 | RESEARCH REQUIRED | [14-BENCHMARKING.md](14-BENCHMARKING.md) |
| PRF-007 | Steam and Meta personal profiles apply automatically again | P0 | AUTOMATED TESTS PASSED · owner check with a real game pending | [15-GAME-AND-COMMUNITY-PROFILES.md](15-GAME-AND-COMMUNITY-PROFILES.md) |
| PRF-001 | Profile export/import format with schema version | P2 | PLANNED | [15-GAME-AND-COMMUNITY-PROFILES.md](15-GAME-AND-COMMUNITY-PROFILES.md) |
| PRF-002 | Benchmark metadata on profiles | P3 | PLANNED | [15-GAME-AND-COMMUNITY-PROFILES.md](15-GAME-AND-COMMUNITY-PROFILES.md) |
| PRF-003 | Settings backup review UI | P3 | IN PROGRESS | [15-GAME-AND-COMMUNITY-PROFILES.md](15-GAME-AND-COMMUNITY-PROFILES.md) |
| PRF-004 | Game identification | P3 | PLANNED | [15-GAME-AND-COMMUNITY-PROFILES.md](15-GAME-AND-COMMUNITY-PROFILES.md) |
| PRF-005 | Community profile repository (optional) | P4 | RESEARCH REQUIRED | [15-GAME-AND-COMMUNITY-PROFILES.md](15-GAME-AND-COMMUNITY-PROFILES.md) |
| PRF-006 | Profile rollback | P3 | PLANNED | [15-GAME-AND-COMMUNITY-PROFILES.md](15-GAME-AND-COMMUNITY-PROFILES.md) |
| LEG-001 | Detect a connected Rift / Rift S | P2 | IMPLEMENTED · HW pending | [16-LEGACY-HEADSET-SUPPORT.md](16-LEGACY-HEADSET-SUPPORT.md) |
| LEG-002 | Hide or label Quest-only pages for Rift users | P2 | IMPLEMENTED (label) · HW pending | [16-LEGACY-HEADSET-SUPPORT.md](16-LEGACY-HEADSET-SUPPORT.md) |
| LEG-003 | Rift session state | P3 | PLANNED | [16-LEGACY-HEADSET-SUPPORT.md](16-LEGACY-HEADSET-SUPPORT.md) |
| LEG-004 | Rift-specific documentation | P3 | IMPLEMENTED · HW pending | [16-LEGACY-HEADSET-SUPPORT.md](16-LEGACY-HEADSET-SUPPORT.md) |
| PFL-001 | Architecture options paper | P4 | RESEARCH REQUIRED | [17-PUREFUSION-LINK-RESEARCH.md](17-PUREFUSION-LINK-RESEARCH.md) |
| SEC-001 | Validate restore values before they reach the headset shell | P2 | AUTOMATED TESTS PASSED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-002 | Untrusted settings import | P2 | AUTOMATED TESTS PASSED (extended by SEC-008) | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-003 | Validate names and values in `AdbService.SetProp` | P3 | AUTOMATED TESTS PASSED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-008 | Imported command lines and kill lists are inert until approved | P1 | AUTOMATED TESTS PASSED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-009 | Name-matched process termination requires identity | P2 | AUTOMATED TESTS PASSED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-010 | Privileged IPC bridge for unelevated clients (Bridge Control; PureFusion VR foundation; protocol 2) | P2 | AUTOMATED TESTS PASSED · HW pending (HW-034, HW-035) | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-011 | One trust policy for every OpenXR runtime registration (desktop, automation, bridge) | P2 | AUTOMATED TESTS PASSED · HW pending (HW-035) | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-012 | Overlay companion verifies the tray before sending its token; overlay pipe answers again | P3 | AUTOMATED TESTS PASSED · HW pending (OVL-001 / HW-014) | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-013 | Never run elevated from a user-writable installation; full System32 paths and DLL search hardening | P2 | AUTOMATED TESTS PASSED · HW pending (HW-036) | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-014 | Elevated tray falls back to ADB from user folders | P3 | PLANNED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-015 | Carry the SEC-013 program-path hardening to Stable and Beta | P2 | AUTOMATED TESTS PASSED · local carry ancestry confirmed 2026-12-05 · three elevated bridge cases ready for an elevated run · GitHub main e9a47c1 has the hotfix · published installers predate the fixes · PC acceptance open | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-004 | Redact custom command lines in logs and support bundles | P3 | PLANNED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-005 | Authenticode signing of releases | P3 | BLOCKED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-006 | Keep ADB off the UI thread at startup | P3 | IMPLEMENTED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| SEC-007 | Dependency and supply-chain checks | P2 | IMPLEMENTED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| RES-001 | Measure idle CPU and memory | P2 | IN PROGRESS (`experimental`; installed build measured, full runs pending) | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| RES-002 | Process spawn budget | P3 | PLANNED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| RES-003 | Long-session stability | P3 | PLANNED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| RES-004 | On-demand module lifecycle | P2 | AUTOMATED TESTS PASSED · HW pending (HW-037) | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| RES-005 | One shared collector per telemetry source (PC GPU first) | P2 | AUTOMATED TESTS PASSED · HW pending (HW-037) | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| RES-006 | Idle handle-count drift | P3 | PLANNED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| RES-007 | Application resource profiles (Minimal / Balanced / PCVR Performance / Full Experience) | P3 | PLANNED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| RES-008 | Defer and share remaining startup and polling work | P3 | PLANNED | [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) |
| TST-001 | Promote the page layout scan to a committed test | P2 | READY FOR IMPLEMENTATION | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| TST-002 | Coverage floor (required assemblies gate on all branches since 2026-11-30; floor still 8 %) | P3 | PLANNED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| TST-003 | Thermal guard timing tests without sleeps | P3 | COMPLETED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| TST-004 | Settings import end-to-end without touching %AppData% | P3 | COMPLETED (isolation) | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| TST-005 | WPF STA tests run in one non-parallel collection | P2 | COMPLETED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| REL-001 | Updater accepts the beta installer name | P1 | AUTOMATED TESTS PASSED | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-002 | Released beta.1 updater cannot reach the next 1.2.0 build | P1 | IMPLEMENTED in v1.2.1 · end-to-end update pending (REL-003) | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-003 | Updater end-to-end test before release | P1 | PLANNED | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-004 | Version and changelog consistency check in CI | P3 | IMPLEMENTED (partial, REL-009) | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-005 | Release notes discipline | P2 | PLANNED | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-006 | Update channel setting (Stable / Beta / Experimental) | P2 | AUTOMATED TESTS PASSED · HW pending (HW-033) | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-007 | Installer integrity versus authenticity | P2 | DOCUMENTED | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-008 | Setup handles its locked ADB files during install and uninstall | P1 | Graceful verified tray shutdown and permanent regression coverage added · installed validation pending · prior global close shipped in v1.2.2 | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-009 | Channel-aware Release workflow, CI and CodeQL on all three branches | P1 | AUTOMATED TESTS PASSED · first live run passed (v1.3.0-experimental.1) | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-010 | Development builds cannot pass for official releases | P2 | AUTOMATED TESTS PASSED · private candidate uses separate name and build metadata | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-011 | Channel-aware workflows on `beta` and `main` before their first release | P1 | COMPLETED (PR #33, 2026-11-29) | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-012 | One build, package and publish pipeline for all three channels | P1 | AUTOMATED TESTS PASSED · first live run passed (v1.3.0-experimental.1) | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-013 | Promote the three-channel pipeline and the README banners to `beta` and `main` | P1 | COMPLETED (PR #34 and documentation promotion, 2026-11-29) | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| REL-014 | Carry the release-workflow draft-check fix (`c19072e`) to `beta` and `main` | P1 | COMPLETED (PR #35, 2026-11-30) | [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) |
| LIFE-001 | Arm SteamVR exit handling only for SteamVR over a live Meta stream | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| LIFE-002 | Bounded post-recovery latch, no battle with Steam | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| LIFE-003 | Own stops are not exits; no arming during a recovery; recovery circuit | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| SVC-001 | One OVRService mutation at a time | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| SVC-002 | Recovery ownership: never start what it did not stop; restore on cancel | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| SES-001 | Metadata changes are not new connections | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| SES-002 | Provider handoffs and announcement dedupe by generation | P2 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| AUDIO-001 | Provider-aware VR endpoints | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| AUDIO-002 | Never store a streaming endpoint as the desktop fallback | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| AUDIO-003 | Restore only owned roles | P2 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| AUDIO-004 | Re-target on provider handoff, keep the fallback | P2 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| AUDIO-005 | Show provider and audio state in the Audio settings | P3 | PLANNED | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| EXIT-001 | Drain a running recovery and stop watchers before restoring | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| EXIT-002 | Logging never blocks a worker on the UI thread (AUD-038) | P2 | AUTOMATED TESTS PASSED | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| EXIT-003 | Tag the session helper's and a second instance's log lines | P3 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| EXIT-004 | Tray ↔ session-helper pipe deadlock (Exit hang) | P0 | COMPLETED (shipped in v1.2.1; HW-031 passed) | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| EXIT-005 | Shutdown watchdog | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| LOG-001 | Redact identifiers wherever they appear | P1 | AUTOMATED TESTS PASSED | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| LOG-002 | Register the trusted serial early; redact older trace files | P2 | AUTOMATED TESTS PASSED (trusted serial) · PLANNED (old files) | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| DIAG-001 | Troubleshooting Mode — Observe Only | P2 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| LIFE-004 | The post-recovery latch never stops SteamVR | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| LIFE-005 | Never stop a SteamVR that is still starting | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| LIFE-006 | Only SteamVR started during the current Meta stream is "SteamVR over Meta Link" | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| SVC-003 | Automatic restarts never start a stopped OVRService | P2 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| SES-003 | SteamVR alone is not a PCVR session | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| HELPER-001 | Session-helper launch reliability, no duplicate start | P1 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| NOTE-001 | Start notifications: severity and wording | P2 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| PERSIST-001 | Report overrides that stay in effect with the tray closed | P2 | AUTOMATED TESTS PASSED (report) · EVIDENCE NEEDED | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| WIN-001 | One main window per tray | P0 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| INST-001 | Primary-instance ownership and abandoned-mutex takeover | P0 | AUTOMATED TESTS PASSED · HW pending | [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) |
| HW-001 | Model strings and capability report for each headset variant | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-002 | Standard CPU/GPU levels 0–4 apply, read back, and clear after reboot | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-003 | Restore of an originally unset `debug.oculus.gpuLevel`: after apply 7 → restore, `getprop` is empty and VrApi shows dynamic levels | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-004 | `dumpsys thermalservice` contains `Thermal Status: N`. Record N and battery temperature every minute during 20 min of GPU-heavy play at level 4 and at level 7 | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-005 | GPU level 7 full acceptance script (GPU-011) | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-006 | `adb shell cat /sys/class/kgsl/kgsl-3d0/devfreq/cur_freq` readable without root; value changes with load | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-007 | Pins of GPU 5/6 and CPU 5/6/8: readback, `cur_freq`, VrApi level | P3 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-008 | Experimental 144/207 Hz: property, panel rate in `dumpsys display`, release when the option is turned off | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-009 | Advanced & Experimental Options and all pages readable at 100/125/150/200 % scaling in all themes (UI-005) | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-010 | ALVR stopped-server edits and backup restore (PRV-002) | P3 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-011 | Pyrowave SetValues against a live dashboard (PRV-003) | P4 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-012 | Negotiated USB speed detection on USB 2 and USB 3 ports (USB-001) | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-013 | Rift / Rift S identification data: USB PIDs, ODT CLI headset enumeration, which pages work (LEG-001) | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-014 | PureFusion VR dashboard and controller routing in SteamVR (OVL-001/OVL-002, PFVR-006/007) | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-015 | Updater from an installed build to the next published tag (REL-003) | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-016 | Standard CPU/GPU pin thermal watch on a headset (GPU-006) | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-017 | SteamVR frame timing via the overlay companion (TEL-008, BEN-002) | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-018 | Read-only network check on Air Link / Virtual Desktop (NET-001) | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-019 | SteamVR over Meta Link / Air Link exit and deliberate relaunch (LIFE-001…003) | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-020 | Tray exit during a SteamVR exit recovery; busy refusal (SVC-001, SVC-002, EXIT-001) | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-021 | Steam Link ↔ Air Link handoffs, charging cable during Steam Link (SES-001, SES-002) | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-022 | Provider-aware audio and desktop restore, non-English Windows (AUDIO-001…004) | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-023 | Shutdown timing and process-tagged log lines (EXIT-001, EXIT-003) | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-024 | Observe Only during sessions; thermal watch continues (DIAG-001) | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-025 | Steam Link cold start and reconnect (LIFE-005, SES-003) | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-026 | SteamVR over Meta Air Link and wired Link keeps the Meta provider (LIFE-006, PRV-008) | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-027 | SteamVR on Windows without a headset stream does nothing automatic (SES-003) | P1 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-028 | Dash → SteamVR / Start SteamVR notifications and single start (HELPER-001, NOTE-001) | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-029 | Single tray process and single main window in the running app (WIN-001, INST-001) | P0 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-030 | Air Link Stability (Workaround) preset: registry, ODT display, restart guard, persistence, Air Link result (ENC-006) | P1 | PARTIALLY VERIFIED (owner's Quest 3, 2026-11-29) · rest HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-032 | Automatic monitor sleep during PCVR: sleep, wake, no loop, multi-monitor / USB adapter / virtual displays, desktop view in headset (WIN-009) | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-033 | Update channels: default and persistence, prerelease opt-in, eligible offers per channel, in-app update keeps settings, no downgrade, channel change during download, no install during PCVR, GitHub Latest stays Stable (REL-006, REL-009) | P2 | HARDWARE VALIDATION REQUIRED (release-side steps 12, 13, 15 checked on GitHub 2026-11-29; in-app steps not run) | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-034 | Privileged bridge: unelevated Bridge Control, elevated backend verified, capability and status reads, owner-chosen OpenXR change with read-back, other-account refusal, lifecycle, SteamVR desktop and Meta Dash interaction, Observe Only and session refusals, update (SEC-010) | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-036 | Protected installation and elevation: all-users stays elevated, user-folder and per-user installs run unelevated with an explanation, elevated start hands over, development switch, Setup page, logon task replaced, updates and move to all users keep settings (SEC-013) | P2 | HARDWARE VALIDATION REQUIRED · execution deferred by owner | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-037 | Module lifecycle and idle resources: idle CPU and memory against targets, shared collector starts and stops with consumers, no overlapping probes, repeated cycles leave no growth, active-session measurement (RES-001, RES-004, RES-005) | P2 | HARDWARE VALIDATION REQUIRED · execution deferred by owner | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-035 | Privileged bridge Windows boundaries: mixed-integrity tests elevated on the owner's PC, another account (fast user switching, Remote Desktop), a second PC, custom Steam folder trust, sleep / lock reconnect (SEC-010 to SEC-012) | P2 | HARDWARE VALIDATION REQUIRED | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |
| HW-031 | Exit completes with the session helper running; helper started at an elevated start (EXIT-004, EXIT-005) | P0 | COMPLETED (owner's PC, installed v1.2.1, 2026-11-29) | [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) |

## PureFusion VR planning (PFVR-)

Long-term architecture and research for PureFusion VR live in [PUREFUSION-VR/](PUREFUSION-VR/README.md):
34 items (PFVR-001…PFVR-034) across milestones 0–13 in [PUREFUSION-VR/MASTER-ROADMAP.md](PUREFUSION-VR/MASTER-ROADMAP.md), including the optional BYOK AI integration (PFVR-026…PFVR-032, [AI-INTEGRATION.md](PUREFUSION-VR/AI-INTEGRATION.md)) and the headset resource analyzer and optimization mode (PFVR-033, PFVR-034, [HEADSET-RESOURCE-OPTIMIZATION.md](PUREFUSION-VR/HEADSET-RESOURCE-OPTIMIZATION.md)). Resource rules for every module: [../RESOURCE-EFFICIENCY.md](../RESOURCE-EFFICIENCY.md).
The PFVR items are tracked separately from the summary above. The dashboard and SteamVR laser portions of
PFVR-006 and PFVR-007 are implemented locally with physical acceptance open. PFVR-004 now has a shared installed
inventory and both library surfaces. PFVR-005 has conditional Steam launch, session monitoring and an opt-in
reversible Windows power plan. Meta launching, broader settings, and physical acceptance remain on these items.
PFVR-013 implements native Windows capture, foreground-only application control, and mixed workspaces with up
to four independent application or physical monitor panels on local Experimental. Phase 4 includes separate
monitor consent and topology invalidation. Disposable-display capture, physical headset presentation, and
game-side resource acceptance remain open under PFVR-024 and OVL-001.
Private qualification reproduced two native application-window fixture failures on both the candidate and the
earlier `432330f` test assembly. The generated 4K texture fixture passed. See [PFVR-024](PUREFUSION-VR/TESTING-AND-HARDWARE-ACCEPTANCE.md#pfvr-024--testing-and-hardware-acceptance).
See [PCVR Game Library and game sessions](../PCVR-GAME-LIBRARY.md).

## Recommended next stage

0. HW-029 (one tray, one main window) first, then community hardware runs for HW-019…HW-028 with the development build (PCVR session reliability after the November 26 incident; matrix in docs/research/HARDWARE-ACCEPTANCE.md) — the tray must be confirmed not to disturb Link, Air Link and Steam Link sessions before v1.2.1.
1. Community hardware runs for HW-030 (Air Link Stability workaround preset, on the reporting system first), HW-016 (standard pin watch), HW-003/HW-004 (empty clear, thermal status line), HW-006 (sysfs readability), HW-012, HW-017, HW-018, HW-013 — these turn most "HW pending" items into COMPLETED or into concrete fixes.
2. v1.2.2 is published; run REL-003 / HW-015 (install v1.2.0-beta.1 or v1.2.1, update in-app to v1.2.2) and REL-008's manual install over a running ADB server, and record the results.
2a. `v1.3.0-experimental.1`, the first Experimental release, is published (prerelease; Latest stays v1.2.2). REL-014 (the release-workflow fix on `beta` and `main`) was completed on 2026-11-30. Next: HW-033 with real installs; `v1.3.0-experimental.2` will be the first Experimental-to-Experimental update test.
2b. 2026-11-30: SEC-013 (installation security), the module lifecycle and shared telemetry foundation (RES-004, RES-005) and the resource-efficiency architecture are on `experimental` with automated tests. SEC-015 source is on GitHub `main` (PR #38, `e9a47c1`) and the SEC-013 path checks are already on GitHub `experimental` (`5ba7e18`). The 2026-12-04 beta and experimental carry commits were local and not pushed. No published installer contains the hotfix, and the real-PC check has not been run.
2c. 2026-12-05: PureFusion VR dashboard Phase 1 proceeded locally on `experimental` after the owner deferred Recovery Center installed-system acceptance, HW-036 and HW-037. Those items remain release gates where applicable. Track physical dashboard and controller acceptance separately under OVL-001 / HW-014 and TEL-008 / HW-017. Versioning, promotion and release require owner authorization.
2d. 2026-12-05: The shared PCVR library and the Steam launch and restoration slice advanced PFVR-004 and PFVR-005 on local `experimental`. Use the PFVR-024 checklist for installed Steam and headset evidence. The PFVR-013 foundation is in place.
2e. 2026-12-05: PFVR-013 Desktop Phase 1 added a native capture backend, tray authorization and visible-only dashboard presentation. Keep the existing deferrals in place. The next implementation slice is separately authorized focus and cancel/release behavior for controller-driven application input. [VR Desktop](../VR-DESKTOP.md)
2f. 2026-12-06: Desktop Phase 2 completed the foreground controller authorization path. Phase 3 added bounded application workspaces and display topology groundwork. The next implementation slice is monitor capture with separate display consent and topology invalidation. Existing physical and installed-system deferrals remain open. [Workspaces](../VR-WORKSPACES.md)
2g. 2026-12-06: Desktop Phase 4 adds separately authorized physical monitor capture, mixed panels and saved monitor preferences. Preserve the established deferred acceptance requirements. Begin hardware-aware optimization next, using shared telemetry and measured workload changes. [Workspaces](../VR-WORKSPACES.md)
2h. 2026-12-06: Regression correction before further features. The original Steam & Meta library window is restored on the shared inventory (UI-012), including Launch for desktop-only Steam games through the verified Steam client, and sidebar entries share one style and never show partly (UI-011). Steam and Meta personal profiles apply automatically again (PRF-007); game-session profiles own only the Windows power plan, so the two never change or restore the same setting. Screenshots are offscreen WPF renders of the shipped XAML; the owner's look at the installed private candidate is still required. Hardware-aware optimization, the Performance Advisor and the .NET 10 migration were not started. All earlier deferrals stay open.
3. Then TEL-003/TEL-005 (PC GPU counters without process spawns), NET-002 (user-started latency/jitter probe), USB-003 (disconnect history), LEG-003 (Rift session state), UI-009 (capability-driven Headset page).

