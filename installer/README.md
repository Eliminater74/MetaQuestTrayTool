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
- Installer: `dist\MetaQuestTrayTool-Setup-<version>-dev.exe`
- Checksum: `dist\MetaQuestTrayTool-Setup-<version>-dev.exe.sha256.txt`

A local build is a **development build**: both executables report `<version>+dev` as their product version, the
app says "development build — not an official release", and Setup shows "(development build)". Only the Release
workflow runs `build-installer.ps1 -OfficialRelease`, which produces the official
`MetaQuestTrayTool-Setup-<version>.exe`. The version must be `X.Y.Z`, `X.Y.Z-beta.N` or `X.Y.Z-experimental.N`
(`scripts\Resolve-ReleaseChannel.ps1`); Setup's displayed name shows the channel for Beta and Experimental builds
(`Meta Quest Tray Tool 1.3.0-beta.1 (Beta)`). The script checks that the tray and overlay executables carry the
expected product and file versions.

Optional flags:

```powershell
.\scripts\build-installer.ps1 -SkipPublish   # reuse last publish\ (its versions are checked)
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
