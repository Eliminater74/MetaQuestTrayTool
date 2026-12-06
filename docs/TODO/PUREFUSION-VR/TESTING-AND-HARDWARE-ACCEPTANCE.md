# PureFusion VR — testing and hardware acceptance

Planning began 2026-11-28. Back to [README](README.md) · [MASTER-ROADMAP](MASTER-ROADMAP.md). The current product's
checklist is [19-TESTING-AND-HARDWARE-VALIDATION.md](../19-TESTING-AND-HARDWARE-VALIDATION.md) and
[docs/research/HARDWARE-ACCEPTANCE.md](../../research/HARDWARE-ACCEPTANCE.md).

### PFVR-024 · Testing and hardware acceptance
- **Priority / Status:** P2 · PLANNED.
- **Automated (every milestone):**
  - Pure decision logic (session model, coordinators, planners, budgets) tested with fake clocks and replayed
    traces, no sleeps, isolated data directories, no real settings — the Phase 3 pattern
    (`November26IncidentReplayTests`).
  - Companion protocols tested with isolated Windows named pipes; malformed and unauthenticated messages rejected.
  - Library parsers tested on recorded manifest fixtures (no real store folders).
  - Resource tests: idle loops, timers and captures are stopped when hidden (asserted through injected schedulers).
- **Measurement (PFVR-009):** PresentMon and SteamVR frame timing captures, per-process CPU / memory counters,
  DXGI VRAM budget, ABBA ordering, two hardware tiers; results stored with method and versions.
- **Phase 1 host fixture (2026-12-05):** 10,000 hidden renderer checks allocated 0 bytes on the test thread and
  submitted 0 textures. 10,001 unchanged visible draws generated one 1,474,560-byte RGBA main buffer and one
  submission. Closing released the buffer reference. Synthetic focus/visibility, runtime reconnect, shared telemetry
  demand and pipe authorization passed. In-game frame-time and GPU/VRAM impact remain physical checks.
- **Phase 1 regression (2026-12-05):** Debug and Release built with zero warnings. Each suite passed 1,859 tests
  with 3 elevation-dependent skips. Release line coverage was 38.98% overall and 67.87% for Recovery.
- **Phase 2 fixtures:** provider launch and manifest validation, policy and authorization, managed and external
  session transitions, power recovery and compare-before-restore, typed dashboard actions, and shared ownership.
  Installed behavior remains pending on the [library and session checklist](../../research/HARDWARE-ACCEPTANCE.md#purefusion-vr-library-and-game-session-acceptance).
- **VR Desktop Phase 1:** Synthetic tests cover consent, protected target policy, pipe metadata, visibility,
  teardown, cadence and pointer input boundaries. The opt-in Windows fixture checks real WGC frames and
  Direct3D composition using generated content. Installed SteamVR rendering, focus and game impact await
  the [Desktop acceptance checklist](../../research/HARDWARE-ACCEPTANCE.md#purefusion-vr-desktop-acceptance).
- **Desktop Phase 3:** Track native concurrent-capture behavior separately from installed headset placement,
  input focus transfer, GPU budgets and active gameplay. [Workspace checklist](../../research/HARDWARE-ACCEPTANCE.md#purefusion-vr-workspace-acceptance)
- **Desktop Phase 4:** Metadata-only monitor enumeration and synthetic GPU tests complement the native
  generated application fixtures. Disposable full-monitor performance and headset testing remain pending.
  [Monitor checklist](../../research/HARDWARE-ACCEPTANCE.md#purefusion-vr-monitor-acceptance)
- **Private candidate (2026-12-06):** The generated 4K plus application texture fixture passed. The opt-in
  application-window color and concurrent capture fixtures failed in the qualification session with the same
  observations on the earlier `432330f` test assembly. The cause is unresolved. Application-window presentation,
  live frame acquisition, and physical monitor and headset acceptance remain open.
- **Physical acceptance (community testers, never fabricated, nothing overheated on purpose):**

| Area | Rows |
| --- | --- |
| Providers | Meta wired Link, Meta Air Link, Steam Link, SteamVR over Link / Air Link, Virtual Desktop (SteamVR and VDXR modes) |
| Transitions | Steam Link → Air Link, Air Link → Steam Link, SteamVR exit and deliberate relaunch, tray exit during a session |
| Dashboard | Opens from SteamVR dashboard; hidden cost; no game input leak; accessibility options |
| Dual controller | Both pointers hover and click independently; haptics per hand; single-pointer mode; MultiCursor behavior on SteamVR |
| Library / launch | Meta-only title, Steam-only title, OpenXR title on each runtime; entitlement prompts left to the store |
| Desktop | Single-window docked and floating presentation, mixed DPI, graphics changes, hidden panel and Stop. Multi-window and monitor coverage remain later-phase cases. |
| Safety | Thermal watch still active with dashboard and Performance Mode; empty-property restore |
| Headsets | Quest 2, Quest 3 / 3S, Quest Pro; Rift / Rift S where the runtime still supports them |

- **Acceptance:** a milestone is accepted only when its rows have real results on at least one listed headset per
  provider, and failures are filed as items, not waived.
