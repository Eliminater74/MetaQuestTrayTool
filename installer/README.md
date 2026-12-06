# Installer (OTT-style Setup.exe)

Users double-click **`MetaQuestTrayTool-Setup-x.y.z.exe`** and get a normal Windows install (Program Files, Start Menu, optional Desktop shortcut, Uninstall entry) — same idea as classic Oculus Tray Tool.

## What the installer includes

- Self-contained **win-x64** build (no separate .NET install for end users)
- Bundled Google **platform-tools** ADB
- App icon, Start Menu shortcut, optional Desktop icon
- During an upgrade, Setup uses Windows Restart Manager to request graceful exit from the tray identified by its installed path, PID and start time. The tray closes its companions and releases its bundled ADB files. Setup waits for a clean exit and releases the upgrade gate before the selected post-install launch.
- If active recovery, an unverified older tray, or a locked file prevents Setup from continuing, the wizard explains the blocker. For uninstall, exit the tray first. Uninstall can defer removal of locked package files until restart.
- Leaves `%AppData%\MetaQuestTrayTool` and untracked install-folder files in place on uninstall.

## Build the Setup.exe (maintainer)

### 1. Install Inno Setup 6 (once)

```powershell
winget install --id JRSoftware.InnoSetup -e --accept-package-agreements --accept-source-agreements
```

The GitHub Release workflow downloads the pinned upstream Inno Setup installer and verifies its
SHA-256 digest before running it.

### 2. Run the build script

`scripts\build-installer.ps1` is the one build and packaging script for every channel. Every installer is an
optimized, self-contained win-x64 **Release** build; Stable, Beta and Experimental are distribution channels, not
compiler configurations. The channel comes from the version (`X.Y.Z`, `X.Y.Z-beta.N`, `X.Y.Z-experimental.N`).

| Build | Command | Rules | Output |
| --- | --- | --- | --- |
| Official Stable | `.\scripts\build-installer.ps1 -Channel Stable -OfficialRelease` | Release workflow only: branch `main` (or a tag commit on `origin/main`), clean tree, version = `Directory.Build.props` | `publish\stable\`, `dist\stable\MetaQuestTrayTool-Setup-1.3.0.exe` |
| Official Beta | `.\scripts\build-installer.ps1 -Channel Beta -OfficialRelease` | same, branch `beta` | `publish\beta\`, `dist\beta\MetaQuestTrayTool-Setup-1.3.0-beta.1.exe` |
| Official Experimental | `.\scripts\build-installer.ps1 -Channel Experimental -OfficialRelease` | same, branch `experimental` | `publish\experimental\`, `dist\experimental\MetaQuestTrayTool-Setup-1.3.0-experimental.1.exe` |
| Private owner testing | `.\scripts\build-installer.ps1 -PrivateCandidate -OutputRoot artifacts\owner-test` | clean local `experimental`, existing props version, SDK 8.0.428, fresh Release publish | `dist\private\MetaQuestTrayTool-Setup-<version>-private.<commit>.exe` under the selected root |
| Development | `.\scripts\build-installer.ps1` | any branch, uncommitted changes allowed | `publish\development\<channel>\`, `dist\development\MetaQuestTrayTool-Setup-<version>-dev.exe` |
| Packaging test | `.\scripts\build-installer.ps1 -Version 1.3.0-beta.1 -OutputRoot artifacts\packaging-test` | development build of any supported version; `Directory.Build.props` is not changed | under the given folder |
| Plan only | add `-PlanOnly` to any of the above | validates everything, prints the plan as JSON, builds nothing | — |

Each installer gets a `.sha256.txt` checksum next to it. A private build requires a fresh output location for that
commit and embeds the owner guide, consolidated changelog and package notices. Other builds reuse their own publish
folder. The older `publish\win-x64\` and `dist\*.exe` files are outside these outputs.

A **development build** reports `<version>+dev.<branch>.<commit>[.dirty]` as the product version of both executables
(`-DevelopmentBuildLabel` names it differently; Explorer → Properties → Details shows it), Setup shows
"(development build)" and a notice, the file name ends in `-dev.exe`, and builds from `experimental` also say
"development build — not an official release" in About and on the Tray Tool page.

The script checks, for every build: the version and channel (`scripts\Resolve-ReleaseChannel.ps1`), that `-Channel`
matches the version, that the tray (also the session helper), the overlay companion and the bundled ADB are present,
that both executables carry exactly the expected product and numeric file versions, that no `.pdb` or other
development artifact is in the package, and that Setup's own file version is numeric `X.Y.Z.0`.

### What Setup shows

- Title and pages: `Meta Quest Tray Tool 1.3.0 (Stable)`, `… 1.3.0-beta.1 (Beta)`, `… 1.3.0-experimental.1 (Experimental)`.
- The "What's new" page is generated for exactly that version by `scripts\New-ReleaseNotes.ps1` (the same text as
  the GitHub release notes). Beta and Experimental builds start with a prerelease notice (it installs over the
  existing app, keeps settings, does not change the update channel, how to return to Stable); development builds
  start with a development-build notice.
- All channels install as the same application: one AppId, one folder, one Start Menu entry, one uninstall entry.
  Upgrading between channels keeps `%AppData%\MetaQuestTrayTool\` (settings, profiles, global configuration, ADB
  settings, update preference), start-with-Windows and elevation choices, and the single-instance rules.

Optional flags:

```powershell
.\scripts\build-installer.ps1 -SkipPublish   # reuse this build's publish folder (its versions are checked)
.\scripts\build-installer.ps1 -DevelopmentBuildLabel dev.experimental.abc1234   # name the development build
```

### Manual steps (same as the script)

```powershell
dotnet restore .\src\MetaQuestTrayTool\MetaQuestTrayTool.csproj -r win-x64 --locked-mode
dotnet publish .\src\MetaQuestTrayTool\MetaQuestTrayTool.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishReadyToRun=true `
  -o .\publish\win-x64

& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" `
  /DMyAppVersion=1.2.2 `
  /DMyAppFileVersion=1.2.2.0 `
  /DPublishDir=..\publish\win-x64 `
  .\installer\MetaQuestTrayTool.iss
```

## GitHub Actions

| Workflow | Trigger | Result |
| --- | --- | --- |
| **CI** (`.github/workflows/ci.yml`) | Push/PR to `main`, `beta`, `experimental`; manual | Locked restore + build + tests + coverage gate + vulnerable-package check + version check + publish smoke test. Never publishes. |
| **CodeQL** (`.github/workflows/codeql.yml`) | Push/PR to `main`, `beta`, `experimental`; weekly on `main`; manual | C# security analysis |
| **Release** (`.github/workflows/release.yml`) | Push of an existing release tag; manual run with an existing tag | Validates the tag (`vX.Y.Z`, `vX.Y.Z-beta.N`, `vX.Y.Z-experimental.N`) and that its commit is on `main`, `beta` or `experimental` respectively, then builds the official Setup.exe + SHA-256 sidecar with pinned Inno Setup and publishes the GitHub Release. Stable becomes Latest; Beta and Experimental are prereleases and never Latest. Never creates tags or edits an existing release. |

Releases are the owner's decision; the procedure is [docs/RELEASE-CHECKLIST.md](../docs/RELEASE-CHECKLIST.md).
Windows file versions and the installer version resource stay numeric (`1.3.0.0`) for every channel; the displayed
Setup name and the asset name keep the label: `MetaQuestTrayTool-Setup-1.3.0-beta.1.exe`. Installers are not
code-signed; the `.sha256.txt` sidecar proves integrity, not the publisher.

## Files

| File | Purpose |
| --- | --- |
| `MetaQuestTrayTool.iss` | Inno Setup script |
| `LICENSE.txt` | Shown on the license page |
| `WHATSNEW.txt` | Generated from `CHANGELOG.md` — shown before install so users can review changes |
| `WELCOME.txt` | Short product overview (kept for docs / reference) |
| `../scripts/build-installer.ps1` | One-shot publish + changelog extract + compile |
| `../scripts/Extract-Changelog.ps1` | Pulls one version section from `CHANGELOG.md` |
| `../CHANGELOG.md` | Source of truth for release / update / installer notes |
