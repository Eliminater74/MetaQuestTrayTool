# Project documentation

| Document | Description |
| --- | --- |
| [TODO/README.md](TODO/README.md) | **Development TODO system and roadmap** — start here for planned work, audit findings, priorities, and hardware validation requests |
| [research/HEADSET-PERFORMANCE-LEVELS.md](research/HEADSET-PERFORMANCE-LEVELS.md) | Sourced CPU/GPU level, ADB pin/clear, and thermal research (2026-11-25) |
| [investigations/2026-11-29-monitor-sleep-during-pcvr.md](investigations/2026-11-29-monitor-sleep-during-pcvr.md) | Automatic monitor sleep during PCVR: confirmed-session rules, Windows APIs, state model, power-request ownership, limits (WIN-009, HW-032) |
| [investigations/2026-11-29-air-link-stability-workaround.md](investigations/2026-11-29-air-link-stability-workaround.md) | Air Link Stability (Workaround) preset: observed known-good registry state (`HEVC=0`, `NumSlices=5`), why ODT edits reverted, persistence and restart rules, limits |
| [investigations/issue-12-link-freeze.md](investigations/issue-12-link-freeze.md) | Issue #12 freeze call-path audit; ADB reconnect and session-edge suspects; no proven compositor freeze |
| [investigations/issue-4-device-cache-selection.md](investigations/issue-4-device-cache-selection.md) | v1.1.30 detection repair, regressions and remaining tester-validation limits |
| [investigations/issue-4-v1.1.29-follow-up.md](investigations/issue-4-v1.1.29-follow-up.md) | Hotkey layout repair and skipped-write diagnostics |
| [investigations/v1.1.29-control-audit.md](investigations/v1.1.29-control-audit.md) | Control inventory, fixes, observed CLI/ODT values and verification limits |
| [ODT-REGISTRY.md](ODT-REGISTRY.md) | Oculus Debug Tool registry observations, verification limits, and CLI reference |
| [VOICE-AND-HOTKEYS.md](VOICE-AND-HOTKEYS.md) | Global hotkeys and voice command phrases (incl. SteamVR Home and smart / Link / ADB screenshots) |
| [../CHANGELOG.md](../CHANGELOG.md) | What's new per release (also shown in Setup and the in-app updater) |
| [media/README.md](media/README.md) | Screenshots and demo video |
| [SECURITY.md](SECURITY.md) | Update verification, local-data privacy, and device/process safety |
| [PRIVILEGED-BRIDGE.md](PRIVILEGED-BRIDGE.md) | **Privileged IPC bridge** (SEC-010, Experimental): unelevated clients and the elevated tray, privilege classification, protocol 2, allowlist, OpenXR trust policy (SEC-011), overlay endpoint (SEC-012), threat model, client API, migration inventory, security reviews, HW-034 / HW-035 |
| [INSTALLATION-SECURITY.md](INSTALLATION-SECURITY.md) | **Installation security** (SEC-013, Experimental): the tray runs elevated only from an administrator-only folder; audit, per-user and development builds, migration, limits, HW-036 |
| [RESOURCE-EFFICIENCY.md](RESOURCE-EFFICIENCY.md) | **Resource efficiency and modular architecture** — permanent rules, audit and measured baseline, targets, measurement procedure, module lifecycle, companion processes, shared telemetry, resource profiles, HW-037 |
| [PCVR-GAME-LIBRARY.md](PCVR-GAME-LIBRARY.md) | **PCVR Game Library (Experimental)** — desktop and SteamVR controls, provider availability, game profiles, session ownership and recovery |
| [VR-DESKTOP.md](VR-DESKTOP.md) · [VR-WORKSPACES.md](VR-WORKSPACES.md) | **VR Desktop (Experimental)** · Windows capture, shared workspaces, controller authorization, privacy and acceptance |
| [TODO/PUREFUSION-VR/AI-INTEGRATION.md](TODO/PUREFUSION-VR/AI-INTEGRATION.md) | Future optional BYOK AI (planning only, nothing implemented) |
| [TODO/PUREFUSION-VR/HEADSET-RESOURCE-OPTIMIZATION.md](TODO/PUREFUSION-VR/HEADSET-RESOURCE-OPTIMIZATION.md) | Future Headset Resource Analyzer and PCVR Resource Optimization Mode (planning only) |
| [RELEASE-CHANNELS.md](RELEASE-CHANNELS.md) | **Release channels** — Stable / Beta / Experimental, version and tag rules, version ordering, GitHub Latest, eligibility |
| [BRANCHING-STRATEGY.md](BRANCHING-STRATEGY.md) | **Branches** — `main` (Stable), `beta`, `experimental`; promotion, hotfix propagation, recovery, protection recommendations |
| [UPDATE-SYSTEM.md](UPDATE-SYSTEM.md) | **In-app updater** — channel setting, release discovery, verification, install safeguards, older updaters, downgrades |
| [UPDATE-RECOVERY-CENTER.md](UPDATE-RECOVERY-CENTER.md) | **Update Recovery Center** (Experimental) for Meta Horizon Link diagnostics, REC-001 compatibility, vendor guidance, and the draft recovery disclaimer |
| [RELEASE-CHECKLIST.md](RELEASE-CHECKLIST.md) | **Release procedure** for the owner and agents (publishing needs owner authorization) |
| [../CONTRIBUTING.md](../CONTRIBUTING.md) · [../CLAUDE.md](../CLAUDE.md) | Contributor and coding-agent instructions |
| [channels/](channels/) | Per-channel pages for users: [Stable](channels/STABLE.md), [Beta](channels/BETA.md), [Experimental](channels/EXPERIMENTAL.md) (download, expectations, reporting bugs, returning to Stable), and the [README banners](channels/README-BANNERS.md) of each branch |
| [research/ADVANCED-PCVR-BASELINE.md](research/ADVANCED-PCVR-BASELINE.md) | Advanced headset performance research baseline, Pyrowave reference commit, and what is not imported |
| [../README.md](../README.md) | User guide, download, and feature inventory |
| [wiki/](wiki/) | GitHub Wiki source (user guide, troubleshooting, videos) |
| [GitHub Wiki](https://github.com/Eliminater74/MetaQuestTrayTool/wiki) | Published wiki |
| [../ROADMAP.md](../ROADMAP.md) | Current product summary, done phases, later / non-goals |
| [../TODO.md](../TODO.md) | Remaining work + shipped checklist |
| [../REDDIT.md](../REDDIT.md) | Reddit announcement draft. The current download is v1.2.2 (stable). |
| [../installer/README.md](../installer/README.md) | Build the Windows Setup.exe |

Settings and profiles live in `%AppData%\MetaQuestTrayTool\` (`settings.json`, `profiles.json`, activity log).

**Mid-session note:** an elevated tray cannot be clicked from SteamVR — use HotKeys, voice, and automation. See [VOICE-AND-HOTKEYS.md](VOICE-AND-HOTKEYS.md). On `experimental`, the unelevated Bridge Control window ([PRIVILEGED-BRIDGE.md](PRIVILEGED-BRIDGE.md)) is the first step toward menus SteamVR can click; it is not hardware-tested yet (HW-034).
