# Installer (OTT-style Setup.exe)

Users double-click **`MetaQuestTrayTool-Setup-x.y.z.exe`** and get a normal Windows install (Program Files, Start Menu, optional Desktop shortcut, Uninstall entry) — same idea as classic Oculus Tray Tool.

## What the installer includes

- Self-contained **win-x64** build (no separate .NET install for end users)
- Bundled Google **platform-tools** ADB
- App icon, Start Menu shortcut, optional Desktop icon
- Stops a running tray instance before upgrade/uninstall
- Closes **every** running `adb.exe` before upgrade/uninstall, so `platform-tools\adb.exe` can be replaced; other tools' ADB servers (SideQuest, Android Studio) are closed too and restart when next used (`InstallerScriptTests` guard this)
- Leaves `%AppData%\MetaQuestTrayTool` settings/profiles alone on uninstall

## Build the Setup.exe (maintainer)

### 1. Install Inno Setup 6 (once)

```powershell
winget install --id JRSoftware.InnoSetup -e --accept-package-agreements --accept-source-agreements
```

The GitHub Release workflow downloads the pinned upstream Inno Setup installer and verifies its
SHA-256 digest before running it.

### 2. Run the build script

From the repo root:

```powershell
.\scripts\build-installer.ps1
```

Output:

- Published app: `publish\win-x64\`
- Installer: `dist\MetaQuestTrayTool-Setup-<version>.exe`
- Checksum: `dist\MetaQuestTrayTool-Setup-<version>.exe.sha256.txt`

Optional flags:

```powershell
.\scripts\build-installer.ps1 -SkipPublish   # reuse last publish\
.\scripts\build-installer.ps1 -Version 1.0.1 # override Directory.Build.props version
```

### Manual steps (same as the script)

```powershell
dotnet restore .\src\MetaQuestTrayTool\MetaQuestTrayTool.csproj -r win-x64 --locked-mode
dotnet publish .\src\MetaQuestTrayTool\MetaQuestTrayTool.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishReadyToRun=true `
  -o .\publish\win-x64

& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" `
  /DMyAppVersion=1.2.1 `
  /DMyAppFileVersion=1.2.1.0 `
  /DPublishDir=..\publish\win-x64 `
  .\installer\MetaQuestTrayTool.iss
```

## GitHub Actions

| Workflow | Trigger | Result |
| --- | --- | --- |
| **CI** (`.github/workflows/ci.yml`) | Push/PR to `main`, manual | Locked restore + build + tests + coverage gate + publish smoke test |
| **CodeQL** (`.github/workflows/codeql.yml`) | Push/PR to `main`, weekly, manual | C# security analysis |
| **Release** (`.github/workflows/release.yml`) | Push tag `v*` (for example `v1.2.1` or `v1.2.0-beta.1`), manual | Pinned Inno Setup + Setup.exe + SHA-256 sidecar + GitHub Release. A beta tag is published as the latest public release. The beta stays in the version number. A manual run can set **prerelease** to publish a GitHub pre-release that is not Latest. |

Tag a stable release:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

A beta tag such as `v1.2.0-beta.1` uses the same workflow and is the latest public release unless a manual run sets **prerelease**. Windows file version and the installer version resource stay numeric (`1.2.0.0`). The displayed setup name keeps the suffix. The installer asset name keeps it too: `MetaQuestTrayTool-Setup-1.2.0-beta.1.exe`.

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
