# PureFusion VR — planning index

PureFusion VR is the long-term vision for this project: a free, open-source, modular PCVR environment that can
manage Meta, SteamVR and OpenXR games from one lightweight interface. The [SteamVR dashboard](DASHBOARD-INPUT-AND-LIBRARY.md)
and [shared PCVR library](../../PCVR-GAME-LIBRARY.md) are implemented locally on `experimental`. Installed launch,
headset, and active-session measurements remain open. MetaQuestTrayTool continues as a standalone utility.

Created 2026-11-28 (Phase 3). Part of the authoritative TODO system: items are listed in
[MASTER-TODO.md](../MASTER-TODO.md) and use the `PFVR-` prefix (checked: no other prefix uses it).

## Documents

| File | Contents |
| --- | --- |
| [MASTER-ROADMAP.md](MASTER-ROADMAP.md) | Milestones 0–13, item index, dependencies, exit criteria |
| [PRODUCT-AND-ARCHITECTURE.md](PRODUCT-AND-ARCHITECTURE.md) | Vision, design principles, Lite / Full editions and feature matrix, modular architecture, project organization, resource budgets, Performance Mode |
| [DASHBOARD-INPUT-AND-LIBRARY.md](DASHBOARD-INPUT-AND-LIBRARY.md) | Dashboard and menus, independent dual-controller input, unified Meta + Steam library, launching, VR desktop |
| [RUNTIME-INTEGRATION.md](RUNTIME-INTEGRATION.md) | Meta, SteamVR/OpenVR and OpenXR backends, runtime compatibility matrix, independence levels 1–3 |
| [LINK-AUTOTUNE-DOCTOR.md](LINK-AUTOTUNE-DOCTOR.md) | PureFusion Link, AutoTune, PCVR Doctor (extends 11, 12 and 17) |
| [SECURITY-LICENSING-DISTRIBUTION.md](SECURITY-LICENSING-DISTRIBUTION.md) | Entitlements, security, licensing and dependency policy, Steam / Meta / GitHub distribution, positioning |
| [TESTING-AND-HARDWARE-ACCEPTANCE.md](TESTING-AND-HARDWARE-ACCEPTANCE.md) | Test strategy, measurement methodology, physical acceptance |
| [AI-INTEGRATION.md](AI-INTEGRATION.md) | Optional Bring-Your-Own-Key AI: provider architecture, setup center, free-only mode and spending controls, local inference, hardware profile, validated recommendations, credentials and privacy (PFVR-026…PFVR-032; planning only) |
| [HEADSET-RESOURCE-OPTIMIZATION.md](HEADSET-RESOURCE-OPTIMIZATION.md) | Read-only Headset Resource Analyzer and the temporary PCVR Resource Optimization Mode (PFVR-033, PFVR-034; planning only) |
| [RESEARCH-SOURCES.md](RESEARCH-SOURCES.md) | Every source used, with date, version, licence, verified capability and evidence class |

Topics the suggested structure listed separately (Lite/Full, budgets, dashboard, input, library, per-runtime files,
compatibility matrix, independence, virtual desktop) are consolidated into these files to avoid near-empty documents.

## Item format

Every `PFVR-` item states: priority and status; motivation; technical requirements; dependencies; interfaces;
compatibility constraints; security; licensing; performance; acceptance criteria; hardware validation; references.
Fields that do not apply say so.

**Statuses:** `RESEARCH` (open questions), `PLANNED` (understood, not started), `BLOCKED` (named dependency),
`PROPOSED` (needs a developer decision). No `PFVR-` item is `IN PROGRESS` or `COMPLETED`.

**Evidence classes** (used in every claim about a runtime or project): **Official** (vendor documentation),
**Source** (confirmed in source code or headers), **Researched** (independent reports, inventories),
**Community** (user reports, forum posts), **Hypothesis** (not yet verified).

## Rules for this roadmap

- Every module follows [../../RESOURCE-EFFICIENCY.md](../../RESOURCE-EFFICIENCY.md): nothing optional runs or loads
  until used, one shared collector per telemetry source, heavy work in on-demand companion processes, no module gets
  Administrator rights it does not need.
- Do not let PureFusion planning displace MetaQuestTrayTool reliability or release work (Milestone 0 is the current
  product).
- No entitlement bypass, no extraction of platform authentication, no redistribution of proprietary libraries, no
  modification of installed runtime files, no unsupported claims that a runtime is unnecessary.
- No project is created and no production component is renamed until a milestone is approved by the developer.
- No promotional material and no claims about features that do not exist.
