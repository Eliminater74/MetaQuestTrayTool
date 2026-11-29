# Stable channel

**Branch `main` · tags `vX.Y.Z` · GitHub's Latest release · recommended for everyone.**

Stable releases are the official production releases of Meta Quest Tray Tool. They contain only features that went
through Experimental and Beta and were validated, and they are the only releases GitHub marks as **Latest**.

## Download

- **Latest Stable:** [github.com/Eliminater74/MetaQuestTrayTool/releases/latest](https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest)
  — always the newest Stable release, never a prerelease.
- Each release has `MetaQuestTrayTool-Setup-X.Y.Z.exe` and `MetaQuestTrayTool-Setup-X.Y.Z.exe.sha256.txt`. Run the
  Setup; it installs over an existing copy and keeps your settings and profiles in `%AppData%\MetaQuestTrayTool\`.
- Installers are not code-signed. The `.sha256.txt` file proves the download is the file attached to the release
  (`Get-FileHash .\MetaQuestTrayTool-Setup-X.Y.Z.exe -Algorithm SHA256`), not who published it.

## Updates

Installed copies check GitHub on start and on a schedule (Tray Tool → Check for updates). On the Stable channel they
are offered only Stable releases. Every installed version back to v1.1.37 reaches new Stable releases in-app.

## Trying Beta or Experimental

Builds that include **Tray Tool → Update channel** (currently from the `experimental` branch) let you opt into **Beta** (upcoming releases, may have unresolved
issues) or **Experimental** (development builds, may be incomplete). Opting in asks for confirmation and installs
nothing by itself. See [BETA.md](BETA.md) and [EXPERIMENTAL.md](EXPERIMENTAL.md). Until a Stable release includes the
selector, a prerelease can be installed by downloading its Setup from its release page.

## Reporting problems

Open an issue on [GitHub](https://github.com/Eliminater74/MetaQuestTrayTool/issues) with your version (Info page or
About), what you did and what happened. **Info → Export support ZIP** collects sanitized logs and settings
summaries; review it before attaching.

Policy: [RELEASE-CHANNELS.md](../RELEASE-CHANNELS.md).
