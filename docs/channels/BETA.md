# Beta channel

**Branch `beta` · tags `vX.Y.Z-beta.N` · GitHub prereleases · for community testing.**

Beta builds contain completed features that are being validated by the community before they become Stable. They are
full, optimized builds of the same application, but they may still have unresolved issues. Beta releases are GitHub
**prereleases** and never GitHub's Latest release.

## Download

- Beta releases are listed on the [releases page](https://github.com/Eliminater74/MetaQuestTrayTool/releases) with the
  **Pre-release** label and a tag such as `v1.3.0-beta.1`. The Setup is `MetaQuestTrayTool-Setup-1.3.0-beta.1.exe`,
  with its `.sha256.txt` checksum next to it.
- **No Beta release has been published yet.** This page will not link to one before it exists.
- Running a Beta Setup installs over your existing Meta Quest Tray Tool (one app, not a second copy) and keeps your
  settings and profiles. Setup shows "(Beta)" and a prerelease notice.

## Getting Beta updates in the app

The **Update channel** setting is in builds that include the update-channel feature (currently Experimental builds;
Beta and Stable builds once it is promoted). Builds without it receive Stable releases only, so install a Beta Setup
by hand to try it. With the setting: choose **Tray Tool → Update channel → Beta** and confirm. Beta receives new Beta builds and Stable releases, never
Experimental builds. If you installed a Beta Setup by hand while the channel was Stable, the tray asks once whether to
switch to Beta; nothing changes unless you choose Yes.

## What to expect

- Each Beta's release notes have a **Known issues** section: read it before installing.
- Features may still be waiting for hardware acceptance (the HW items in
  [HARDWARE-ACCEPTANCE.md](../research/HARDWARE-ACCEPTANCE.md)); your results help them become Stable.
- With the channel-aware updater, updates are never installed during a PCVR session or a profiled game, and
  settings are backed up to `%AppData%\MetaQuestTrayTool\update-backups` before Setup runs.

## Reporting bugs

Open an issue on [GitHub](https://github.com/Eliminater74/MetaQuestTrayTool/issues) titled with the Beta version
(`v1.3.0-beta.1: …`). Include what you did, what you expected, what happened, your headset and connection (Air Link,
Link cable, Steam Link, Virtual Desktop), and a support ZIP (**Info → Export support ZIP**; it contains
`updates.txt` with your installed build and channel). Review the ZIP before attaching it.

## Returning to Stable

In builds with the Update channel setting, choose **Tray Tool → Update channel → Stable (Recommended)**. Your Beta build stays installed — the app never
downgrades — and you are offered the next Stable release that is newer than it. To go back to an older Stable right
away, export your settings first (Advanced → Export settings…), then install that Stable Setup by hand (see
[UPDATE-SYSTEM.md](../UPDATE-SYSTEM.md#switching-back-to-stable-and-downgrades)).

Policy: [RELEASE-CHANNELS.md](../RELEASE-CHANNELS.md).
