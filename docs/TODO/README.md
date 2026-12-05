# Development TODO system

This folder is the authoritative entry point for planning work on Meta Quest Tray Tool. Point any contributor or coding agent here first, then at the category file for the area being changed.

Created during the independent engineering audit on **2026-11-25** (starting commit `6cdc3ee`) and updated by the Phase 2 engineering pass (2026-11-25 → 2026-11-28, starting commit `50642db`) and the Phase 3 reliability pass (2026-11-28, starting commit `d3d6f22`). Root [`../../TODO.md`](../../TODO.md) remains the per-release checklist and shipped history; [`../../ROADMAP.md`](../../ROADMAP.md) remains the user-facing product summary. Research evidence lives in [`../research/`](../research/).

## Start here

| File | Use it for |
| --- | --- |
| [MASTER-TODO.md](MASTER-TODO.md) | Ordered roadmap, dependencies, and every item with priority and status |
| [01-AUDIT-FINDINGS.md](01-AUDIT-FINDINGS.md) | Baseline build/test state and every audit finding with root cause and commit |
| [../research/HEADSET-PERFORMANCE-LEVELS.md](../research/HEADSET-PERFORMANCE-LEVELS.md) | Sourced CPU/GPU level and thermal research |
| [../research/HARDWARE-ACCEPTANCE.md](../research/HARDWARE-ACCEPTANCE.md) | Physical acceptance checklist (none of it run by agents) |
| [../BRANCHING-STRATEGY.md](../BRANCHING-STRATEGY.md) · [../RELEASE-CHANNELS.md](../RELEASE-CHANNELS.md) · [../RELEASE-CHECKLIST.md](../RELEASE-CHECKLIST.md) | Which branch to work on (`experimental`), how work is promoted (`beta`, `main`), version / tag formats, and the release procedure |

## Category files

| File | Prefix | Scope |
| --- | --- | --- |
| [02-UI-AND-THEMES.md](02-UI-AND-THEMES.md) | UI | Shell, pages, theme resources, DPI, accessibility |
| [03-HEADSET-CAPABILITIES.md](03-HEADSET-CAPABILITIES.md) | CAP | Hardware capability matrix and capability-driven UI |
| [04-CPU-GPU-THERMAL.md](04-CPU-GPU-THERMAL.md) | GPU | CPU/GPU pins, GPU level 7, thermal watch, restoration |
| [05-PERFORMANCE-TELEMETRY.md](05-PERFORMANCE-TELEMETRY.md) | TEL | PC and headset metrics, provenance, frame timing |
| [06-STREAMING-PROVIDERS.md](06-STREAMING-PROVIDERS.md) | PRV | Provider integration matrix (Link, Air Link, VD, SteamVR, Steam Link, OpenXR, ALVR, Pyrowave) |
| [07-VIDEO-AND-ENCODING.md](07-VIDEO-AND-ENCODING.md) | ENC | Codecs, bitrate, encoder capability, supersampling |
| [08-WIRELESS-NETWORK.md](08-WIRELESS-NETWORK.md) | NET | Wireless analyzer |
| [09-USB-DIAGNOSTICS.md](09-USB-DIAGNOSTICS.md) | USB | USB Link diagnostics |
| [10-WINDOWS-OPTIMIZATION.md](10-WINDOWS-OPTIMIZATION.md) | WIN | Windows diagnostics and reversible session changes |
| [11-AUTOTUNE.md](11-AUTOTUNE.md) | AT | PureFusion AutoTune (working name) |
| [12-PCVR-DOCTOR.md](12-PCVR-DOCTOR.md) | DOC, REC | Diagnosis, guided repair, and Meta Link update recovery |
| [13-OPENXR-AND-STEAMVR.md](13-OPENXR-AND-STEAMVR.md) | OXR, OVL | OpenXR runtimes and layers, SteamVR overlay companion |
| [14-BENCHMARKING.md](14-BENCHMARKING.md) | BEN | Benchmark laboratory |
| [15-GAME-AND-COMMUNITY-PROFILES.md](15-GAME-AND-COMMUNITY-PROFILES.md) | PRF | Game profiles and community profiles |
| [16-LEGACY-HEADSET-SUPPORT.md](16-LEGACY-HEADSET-SUPPORT.md) | LEG | Rift and Rift S |
| [17-PUREFUSION-LINK-RESEARCH.md](17-PUREFUSION-LINK-RESEARCH.md) | PFL | Long-term streaming engine research (no implementation) |
| [18-SECURITY-AND-RELIABILITY.md](18-SECURITY-AND-RELIABILITY.md) | SEC, RES | Security boundaries, recovery, idle resource use |
| [19-TESTING-AND-HARDWARE-VALIDATION.md](19-TESTING-AND-HARDWARE-VALIDATION.md) | TST, HW | Automated test plans and tester hardware requests |
| [20-RELEASE-READINESS.md](20-RELEASE-READINESS.md) | REL | Updater, versioning, release process |
| [21-PCVR-SESSION-RELIABILITY.md](21-PCVR-SESSION-RELIABILITY.md) | LIFE, SVC, SES, AUDIO, EXIT, LOG, DIAG | SteamVR lifecycle, OVRService recovery, session transitions, provider-aware audio, shutdown, diagnostic privacy, observe-only mode |
| [PUREFUSION-VR/README.md](PUREFUSION-VR/README.md) | PFVR | PureFusion VR architecture, Phase 1 dashboard and long-term research |

## Statuses

| Status | Meaning |
| --- | --- |
| RESEARCH REQUIRED | Not enough evidence to design or implement safely |
| PLANNED | Understood and wanted; design not final |
| READY FOR IMPLEMENTATION | Requirements and acceptance criteria are complete |
| IN PROGRESS | Someone is working on it (name the branch) |
| IMPLEMENTED | Code exists; tests may be partial |
| AUTOMATED TESTS PASSED | Code exists and host-side tests cover it; physical or in-app confirmation may remain |
| HARDWARE VALIDATION REQUIRED | Needs a physical headset or PC test that agents cannot run |
| BLOCKED | Waiting on a decision, budget, or another item (say which) |
| DEFERRED | Intentionally postponed |
| COMPLETED | Done and verified to its acceptance criteria. **Never** mark an item COMPLETED while physical acceptance is still required. |

## Priorities

| Priority | Meaning |
| --- | --- |
| P0 | Critical security, data corruption, or severe safety defect |
| P1 | Major correctness, reliability, or regression defect |
| P2 | Important functionality or usability improvement |
| P3 | Future enhancement |
| P4 | Experimental or long-term research |

Assign priority from evidence, not enthusiasm.

## Item template

```markdown
### PREFIX-NNN · Title
- **Priority / Status:** P2 · PLANNED
- **Category:** …
- **Description:** what will change
- **Motivation:** why, with evidence
- **Implementation:** requirements and approach
- **Dependencies:** other IDs
- **Compatibility:** models, runtimes, providers affected
- **Security / safety:** boundaries, restore paths, opt-in
- **Hardware:** physical validation needed (or "none")
- **Acceptance:** observable criteria
- **Tests:** automated tests to add or extend
- **References:** sources with retrieval dates
- **Files:** relevant source files
- **Commit:** SHA when completed (keep completed items as history)
```

Fields that do not apply may be omitted from short items; acceptance criteria and status may not.

## Working rules

1. Update the category file in the same commit as the code change; regenerate the MASTER-TODO table.
2. Record evidence class for every hardware claim: official documentation, source-confirmed, community-reported, hypothesis, or unknown.
3. A successful `setprop` readback is not a clock or frame-rate measurement. Unavailable telemetry is never a zero.
4. Experimental headset features stay opt-in, snapshot before write, restore on exit, and refuse on unknown models.
5. Do not publish releases, move tags, or bump the version from a TODO item; release decisions belong to the developer (see REL items).
6. New work lands on `experimental` (or a `feature/*` / `fix/*` branch from it), never directly on `beta` or `main`; promotions need the developer's authorization ([BRANCHING-STRATEGY.md](../BRANCHING-STRATEGY.md)). Say which branch an IN PROGRESS item is on.
