# Experimental channel

**Branch `experimental` · tags `vX.Y.Z-experimental.N` · GitHub prereleases · for developers and early testers.**

Experimental builds contain new features, architectural changes and early implementations. They are full, optimized
builds, but features may be **incomplete, unstable or changed before release**, and some have not been tested on
hardware at all. Experimental releases are GitHub **prereleases** and never GitHub's Latest release. Do not use them
on a system you depend on for a VR session you cannot interrupt.

## Download

- Experimental releases are listed on the [releases page](https://github.com/Eliminater74/MetaQuestTrayTool/releases)
  with the **Pre-release** label and a tag such as `v1.3.0-experimental.1`. The Setup is
  `MetaQuestTrayTool-Setup-1.3.0-experimental.1.exe`, with its `.sha256.txt` checksum next to it.
- **Latest Experimental release: [v1.3.0-experimental.1](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.3.0-experimental.1)** (2026-11-29, the first one) — [installer](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.3.0-experimental.1/MetaQuestTrayTool-Setup-1.3.0-experimental.1.exe) · [SHA-256](https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.3.0-experimental.1/MetaQuestTrayTool-Setup-1.3.0-experimental.1.exe.sha256.txt). Read its **Known issues** before installing: monitor sleep and the update channels are not hardware-validated yet (HW-032, HW-033). GitHub has no "latest prerelease" link, so this page is updated with each Experimental release; all of them are on the releases page.
- Files named `…-dev.exe`, or a version ending in `+dev…`, are local development builds, not releases.
- Running an Experimental Setup installs over your existing Meta Quest Tray Tool (one app, not a second copy) and keeps
  your settings and profiles. Setup shows "(Experimental)" and a prerelease notice.

## Getting Experimental updates in the app

Choose **Tray Tool → Update channel → Experimental** and confirm. Experimental receives Experimental, Beta and
Stable releases: whichever is newest. If you installed an Experimental Setup by hand while the channel was Stable or
Beta, the tray asks once whether to switch; nothing changes unless you choose Yes.

## Known issues and pending validation

Each Experimental release lists them under **Known issues** in its notes. Work currently on the `experimental`
branch (and not on `beta` or `main`) that is implemented with automated tests but **not hardware-validated**:

| Feature | Validation item |
| --- | --- |
| PCVR Display Management (automatic monitor sleep during a confirmed PCVR session) | HW-032 |
| Update channels (Stable / Beta / Experimental selector, channel-aware updater) | HW-033 |

The full list: [HARDWARE-ACCEPTANCE.md](../research/HARDWARE-ACCEPTANCE.md) and the CHANGELOG's `[Unreleased]` section on
the `experimental` branch.

## Testing and useful diagnostics

1. Note the exact version from **About** (it shows the build's channel and your selected update channel).
2. Reproduce the problem once with the log open (**Log** page), then **Info → Export support ZIP**. Useful files in
   it: `summary.txt` (build and channel), `updates.txt` (last update check, skipped releases, install steps),
   `session-trace.txt`, `display-management.txt`.
3. Open an issue on [GitHub](https://github.com/Eliminater74/MetaQuestTrayTool/issues) titled with the version
   (`v1.3.0-experimental.1: …`), with your headset, connection type, what you did, expected and actual result, and the
   ZIP (review it first; it is sanitized but contains hardware details).
4. If a feature has a hardware checklist (HW-0xx), say which steps you ran and their results.

## Returning to Stable

Choose **Tray Tool → Update channel → Stable (Recommended)**. Your Experimental build stays installed — the app never
downgrades — and you are offered the next Stable release that is newer than it. To return to an older Stable right
away, export your settings first (Advanced → Export settings…), then install that Stable Setup by hand; features that only exist
in the Experimental build simply stop (see
[UPDATE-SYSTEM.md](../UPDATE-SYSTEM.md#switching-back-to-stable-and-downgrades)).

Policy: [RELEASE-CHANNELS.md](../RELEASE-CHANNELS.md).
