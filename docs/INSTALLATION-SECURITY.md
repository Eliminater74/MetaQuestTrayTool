# Installation security (SEC-013)

**Status:** implemented on `experimental` (2026-11-30) with automated tests; Windows acceptance HW-036 has not been run.
Tracking: [TODO/18-SECURITY-AND-RELIABILITY.md](TODO/18-SECURITY-AND-RELIABILITY.md#sec-013--never-run-elevated-from-a-user-writable-installation).
Threat model of the privileged parts: [PRIVILEGED-BRIDGE.md](PRIVILEGED-BRIDGE.md#threat-model).

## The problem

The tray runs elevated (one UAC approval, then an elevated logon task, "hands-free" start). An elevated process runs
`MetaQuestTrayTool.exe` and loads its self-contained .NET runtime, its assemblies and native libraries from the folder it
is installed in — some of them lazily, while it runs. If a program running as an ordinary user can change any file in
that folder (or the folder itself, or a folder above it), it can run code as Administrator at the next start, or even
in the running elevated tray. That was possible with:

- Setup's **"Install for me only"** choice (`%LOCALAPPDATA%\Programs\Meta Quest Tray Tool`, owned by the user);
- a **copied or portable build** in a user folder;
- **development builds** in `bin\` or `publish\dev-*` folders.

The default **all-users installation** (`C:\Program Files\Meta Quest Tray Tool`) is administrator-only and was never
affected. The owner's installation was checked read-only on 2026-11-30: protected (692 files and folders, 112 ms).

## Audit (2026-11-30)

| Area | Finding | Result |
| --- | --- | --- |
| Installer AppId and modes | One AppId for all channels. `PrivilegesRequired=admin` with `PrivilegesRequiredOverridesAllowed=dialog`: all users (default, `{autopf}` = Program Files) or "only for me" (`{autopf}` = `%LOCALAPPDATA%\Programs`). `UsePreviousPrivileges` default: an update keeps the earlier mode | Per-user mode kept as a legitimate unelevated install; now explained in Setup |
| Install folder ACLs | Setup sets no `Permissions:`; the folder inherits Program Files' ACL (users read and run only) | Unchanged; a test keeps Setup from loosening it |
| Program Files | Protected by ACL, not by name | The check reads ACLs; a writable folder called "Program Files" is refused, a protected folder with any name is accepted |
| Manifest | `asInvoker`; elevation by `runas` and the logon task | Unchanged |
| Start with Windows | HKCU Run (unelevated) or a `HighestAvailable` logon task running `{exe}` | The task is never created for an unprotected folder; an existing one for this executable is removed when found |
| Elevated scheduled task | Created by the tray itself from the running executable's path | See above |
| Helper processes | Session helper (same exe, unelevated); Bridge Control (same exe, unelevated); overlay companion (unelevated, Explorer token) | Unchanged; no new elevated process |
| Privileged bridge | Hosted by the elevated tray; client image checks are advisory | Its trust now rests on a protected folder; see the bridge threat model |
| Dependency loading | Self-contained runtime and assemblies from the app folder (TPA list); our P/Invokes are all System32 DLLs | `DefaultDllImportSearchPaths(System32)` on the tray and the bridge library; the app folder must be protected |
| DLL search path | Default order searched the current directory for libraries missing from System32 | `SetDllDirectory("")` before anything loads |
| Programs started by name | `sc.exe`, `powercfg.exe` (elevated tray) and `taskkill.exe`, `schtasks.exe` (elevated Setup) were started by bare name; CreateProcess searches the current directory before System32. `nvidia-smi` was started by bare name and could fall through to PATH | Full System32 paths; nvidia-smi only from System32 or `Program Files\NVIDIA Corporation\NVSMI`; the tray's current directory is its own folder; a source test forbids bare names |
| Overlay companion | Unelevated; loads SteamVR's `openvr_api.dll` from Steam's (user-writable) folder | Unchanged: it never runs elevated, so that is not an elevation path |
| Update installation | Verified Setup from GitHub, private temp folder, handle held until launch | Unchanged; a per-user install updates per-user (Setup keeps its mode) |
| ADB | Bundled `platform-tools\adb.exe` first; falls back to Android SDK / SideQuest folders under the user profile when the bundled one is missing | In a protected install the bundled one always exists (deleting it needs Administrator); fallback recorded as SEC-014 (Low) |
| Portable / development builds | Same executable, user-writable folders | Refused like a per-user install; development-only switch below |
| Repair / uninstall | Uninstall removes the Run value and the task (now by System32 path), keeps `%AppData%` | Unchanged otherwise |

## What the tray does now

`InstallLocationTrustPolicy` ([`Services/InstallationTrust.cs`](../src/MetaQuestTrayTool/Services/InstallationTrust.cs))
checks the folder of the running executable with the SEC-011 rules, now shared as `FileSystemProtection`:

- local fixed drive, absolute path, no UNC, device, relative or alternate-stream form;
- no junction or symbolic link on any component of the path, and the path Windows resolves
  (`GetFinalPathNameByHandle`) equals the requested one;
- every folder above it: no untrusted principal may delete, rename or re-permission the next folder;
- the folder and **every file and folder inside it** (junctions inside are refused, not followed): owned by SYSTEM,
  Administrators or a service SID, and no allow entry for anyone else that grants write, append, delete, change
  permissions or ownership (inherit-only entries ignored, deny entries not credited);
- at most 5,000 entries; unreadable permissions, unlistable folders or too many entries are *Unverifiable*, which is
  treated as not protected.

It never changes an ACL. Verdicts: **Protected**, **UserWritable**, **Unverifiable**. `ElevationLocationGate` decides:

| Situation | Behaviour |
| --- | --- |
| Protected | Unchanged: automatic elevation, elevated logon task, Restart as Administrator |
| Not protected, started unelevated | No UAC request, no elevated logon task. The log, Service & Startup, System info and the support bundle say why; a tray notification says so once per start when the user's settings ask for Administrator. Everything that needs no Administrator works; Administrator-only actions fail as they do today when UAC is declined, and the bridge serves reads only |
| Not protected, started elevated (old logon task, *Run as administrator*) | Before anything else starts: removes the elevated logon task **only if it starts this executable** (a task that starts another installation — for example the Program Files one next to a development build — is left alone), keeps Start with Windows as the standard Startup entry, then starts an unelevated copy (`--restart --no-elevate --unelevated-restart`) on the shell's token and exits without the exit sequence (nothing was started). If no unelevated copy can be started (no shell after 15 s), it explains and exits rather than keep running elevated |
| Still elevated after that hand-over | No standard-user token exists (for example UAC turned off, where every program of the account already runs as Administrator): it keeps running, without the elevated logon task. There is no standard-user boundary to protect in that configuration |
| Hands-free start / Restart as Administrator / *Start as Administrator* checkbox | Refused with the explanation (information, not an error) |

Settings are not changed except `StartWithWindowsAsAdministrator` (false when the task is removed). `AutomaticElevation`
keeps the user's choice, so an all-users reinstall resumes hands-free start.

### Development builds

Development builds (product version with `+dev…` build metadata; every build that is not made by the Release
workflow) refuse elevation from their folder like any other unprotected install. To test elevated features from a
build folder, start it with **`--dev-allow-unprotected-elevation`**: that run may be elevated (the UAC hand-over passes
the switch on), the log and the support bundle say so, and the persistent elevated logon task is still never created.
Official releases have no build metadata and ignore the switch. Use it only on your own machine for testing.

### Setup

- Setup uses Windows Restart Manager for locked package files. The optional post-install tray launch uses the
  installed executable's full path and the original user's token.
- Choosing "Install for me only" shows a page: the folder is changeable by the account, so the tray runs without
  Administrator rights; what that turns off; how to move to the all-users installation.
- The all-users default and the install folder's permissions are unchanged (tests guard both).

## Existing installations (migration)

Nothing is migrated or modified automatically, and the owner's installation was not touched during development.

| Existing installation | After updating to this build |
| --- | --- |
| All users (Program Files) | No change. Hands-free start keeps working |
| Per user ("only for me"), hands-free elevation on | The update installs per-user again (Setup keeps the mode). At the next start the elevated logon task (if it starts this copy) is replaced by the standard Startup entry and the tray runs unelevated; a notification explains why |
| Portable copy in a user folder | Runs unelevated; nothing is registered for it |

**Moving a per-user installation to all users** (to get Administrator features back): uninstall Meta Quest Tray Tool
(Settings → Apps), then run Setup and keep "Install for all users". Kept: settings, global defaults, game profiles, Air
Link Stability configuration, update channel, ADB settings and logs (all in `%AppData%\MetaQuestTrayTool`, which
uninstall never deletes), the application identity (same AppId) and single-instance behaviour. Start with Windows: the
uninstaller removes the Startup entry and the task; tick *Start with Windows* again if it was on (hands-free elevation,
when enabled, registers the task again by itself on the first elevated start).

## Remaining limitations

- **A user who approves a UAC prompt for a modified executable** is outside any application's control; the tray only
  stops asking for, and persisting, elevation from unprotected folders.
- **Same-user code in a protected install** can still use the bridge within its allowlist and edit `settings.json`
  (unchanged; see the bridge threat model).
- **Steam's folder** stays user-writable by Steam's design; SteamVR runtimes keep their SEC-011 "trusted with warning"
  verdict, and the overlay companion that loads `openvr_api.dll` from it is never elevated.
- **ADB fallback** from user folders when the bundled ADB is missing (SEC-014, Low).
- **Program paths (SEC-015):** as of 2026-12-04, GitHub `main` has the hotfix (`e9a47c1`, PR #38) and GitHub
  `experimental` (`5ba7e18`) already has the SEC-013 path checks. GitHub `beta` (`191126b`) does not; the local `beta`
  carry does. The published installers do not: v1.2.2 is `1f24c53`, and v1.3.0-experimental.1 is `4414219`. The
  real-PC check has not been run. The installation-folder gate remains experimental only and is not in a published
  installer.
- **Windows acceptance (HW-036)** — per-user install, task replacement, the hand-over at logon, Setup's page, an
  all-users reinstall — has not been run. Mocked tests do not prove Windows behaviour.
