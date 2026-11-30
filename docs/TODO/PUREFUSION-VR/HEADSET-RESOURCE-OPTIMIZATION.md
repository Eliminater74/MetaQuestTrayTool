# PureFusion VR — Headset Resource Analyzer and PCVR Resource Optimization Mode

Planning only (2026-11-30). **Nothing here is implemented.** Back to [README](README.md) ·
[MASTER-ROADMAP](MASTER-ROADMAP.md). Existing headset work it builds on: [../03-HEADSET-CAPABILITIES.md](../03-HEADSET-CAPABILITIES.md),
ADB session policy and thermal guard ([../../SECURITY.md](../../SECURITY.md)).

This is about the **headset's** resources during PCVR. The tray's own consumption is a different topic
([../../RESOURCE-EFFICIENCY.md](../../RESOURCE-EFFICIENCY.md)).

## PFVR-033 · Headset Resource Analyzer (read-only)
- **Priority / Status:** P3 · PLANNED.
- **First, read-only inventory:** model, firmware build, memory and storage, running packages and processes, CPU and
  memory use per process, thermal and battery state, active streaming client — through the existing authorized ADB
  connection, with the existing session gate (no ADB polling while idle, bounded commands, trusted headset only).
- **Compare** standalone (Home) and active PCVR (Link, Air Link, Steam Link, Virtual Desktop, ALVR) to show which
  processes actually consume CPU and memory during PCVR.
- **Model- and firmware-specific capability detection** (Quest 2, 3, 3S, Pro); commands that a firmware does not
  support are reported as unavailable, not guessed.
- **No root, no additional APK, no permanent change.** Output is a report the user can export (redacted like the
  support bundle).
- **Acceptance:** read-only on hardware (no package state changes, verified by comparing package lists before and
  after); results reproducible across two runs; HW item to be added when implemented.

## PFVR-034 · PCVR Resource Optimization Mode
- **Priority / Status:** P4 · RESEARCH (after PFVR-033 data).
- **Only validated, approved non-essential applications** may be stopped during a PCVR session: a per-model, per-
  firmware allowlist built from PFVR-033 measurements and reviewed by the developer, never a pattern or a guess.
- **Always preserved:** tracking, the compositor and VR runtime services, the streaming client and its transport,
  guardian and safety, thermal management, audio, networking and Wi-Fi, input, system UI the user may need.
- **Temporary only:** stop (not disable, not uninstall) for the session; restore the supported state when the PCVR
  session ends, when the tray exits and after a crash (a recovery journal, like the GPU-level lease).
- **Measured:** before/after CPU and memory on the headset and the streaming metrics, with the method; no claimed gain
  without data.
- **Never:** indiscriminate system-package disabling, permanent debloating, `pm disable` / `pm uninstall` of system
  packages, root, extra APKs, or anything that survives a reboot.
- Respects Observe Only, the thermal guard and the session policy; off by default; per-session confirmation.

## Out of scope for MetaQuestTrayTool

Headset rooting, Fastboot, bootloader unlocking and bootloader security research are **not** part of
MetaQuestTrayTool: not in its source code, roadmap or features.
