# PureFusion VR — testing and hardware acceptance

Planning only (2026-11-28). Back to [README](README.md) · [MASTER-ROADMAP](MASTER-ROADMAP.md). The current product's
checklist is [19-TESTING-AND-HARDWARE-VALIDATION.md](../19-TESTING-AND-HARDWARE-VALIDATION.md) and
[docs/research/HARDWARE-ACCEPTANCE.md](../../research/HARDWARE-ACCEPTANCE.md).

### PFVR-024 · Testing and hardware acceptance
- **Priority / Status:** P2 · PLANNED.
- **Automated (every milestone):**
  - Pure decision logic (session model, coordinators, planners, budgets) tested with fake clocks and replayed
    traces, no sleeps, isolated data directories, no real settings — the Phase 3 pattern
    (`November26IncidentReplayTests`).
  - Companion protocols tested with in-memory pipes; malformed and unauthenticated messages rejected.
  - Library parsers tested on recorded manifest fixtures (no real store folders).
  - Resource tests: idle loops, timers and captures are stopped when hidden (asserted through injected schedulers).
- **Measurement (PFVR-009):** PresentMon and SteamVR frame timing captures, per-process CPU / memory counters,
  DXGI VRAM budget, ABBA ordering, two hardware tiers; results stored with method and versions.
- **Physical acceptance (community testers, never fabricated, nothing overheated on purpose):**

| Area | Rows |
| --- | --- |
| Providers | Meta wired Link, Meta Air Link, Steam Link, SteamVR over Link / Air Link, Virtual Desktop (SteamVR and VDXR modes) |
| Transitions | Steam Link → Air Link, Air Link → Steam Link, SteamVR exit and deliberate relaunch, tray exit during a session |
| Dashboard | Opens from SteamVR dashboard; hidden cost; no game input leak; accessibility options |
| Dual controller | Both pointers hover and click independently; haptics per hand; single-pointer mode; MultiCursor behavior on SteamVR |
| Library / launch | Meta-only title, Steam-only title, OpenXR title on each runtime; entitlement prompts left to the store |
| Desktop | Window and monitor capture, mixed DPI, multiple monitors, capture stops when hidden |
| Safety | Thermal watch still active with dashboard and Performance Mode; empty-property restore |
| Headsets | Quest 2, Quest 3 / 3S, Quest Pro; Rift / Rift S where the runtime still supports them |

- **Acceptance:** a milestone is accepted only when its rows have real results on at least one listed headset per
  provider, and failures are filed as items, not waived.
