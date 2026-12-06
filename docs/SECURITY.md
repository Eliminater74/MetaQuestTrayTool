# Security and trust

## Updates

The in-app updater accepts only the exact `MetaQuestTrayTool-Setup-{version}.exe` asset from
the project's HTTPS GitHub release URL, so the v1.2.2 asset is `MetaQuestTrayTool-Setup-1.2.2.exe`
(a beta suffix, when a tag has one, stays in the name). Before it launches an installer, it
validates the release tag, download size, and GitHub-published SHA-256 digest. The checkers
shipped in v1.1.37, v1.2.0-beta.1 and v1.2.1 accept the numeric `v1.2.2` tag and its installer name.
Installers are not Authenticode-signed; the digest proves the download matches what was
uploaded to the release, not who uploaded it (REL-007).

The channel-aware updater (Stable / Beta / Experimental, on the `experimental` branch until released) applies the
same checks to every channel and adds more: it accepts only `vX.Y.Z`, `vX.Y.Z-beta.N` and `vX.Y.Z-experimental.N`
tags whose GitHub prerelease flag matches the tag, requires exactly one x64 installer and its `.sha256.txt` from
this repository's download path, requires that checksum file to name the installer and agree with GitHub's digest,
re-checks the selected channel after the download and before launch (a channel change deletes ineligible
downloads), never installs an older or equal version, never installs during a PCVR session or game profile, and
backs up settings first. It sends no credentials and runs nothing but the verified Setup.exe. Beta and Experimental
releases are GitHub prereleases and never Latest, so the updaters in v1.1.37 – v1.2.2, which read only Latest, never
see them. Details: [UPDATE-SYSTEM.md](UPDATE-SYSTEM.md).

v1.1.31+ builds also download into a private random temp directory, re-check the
installer size and SHA-256 immediately before launch, and hold the verified installer handle
open while starting Setup so a local process cannot replace the file between download and run.

v1.1.25+ installer builds generate a `MetaQuestTrayTool-Setup-{version}.exe.sha256.txt`
sidecar. The Release workflow verifies that sidecar against the generated Setup.exe
before uploading both files to GitHub Releases.

The Release workflow installs a pinned Inno Setup upstream installer and verifies its SHA-256
digest before building Setup.exe. CI also runs CodeQL, Dependabot coverage, test coverage
collection, and locked `win-x64` restores so package-lock drift is reviewable.

Release installers are not currently Authenticode-signed. Windows SmartScreen may therefore
show an additional warning. Maintainers should sign release installers with an
organization-controlled Authenticode certificate and timestamp service when one is available;
the release workflow should verify the signature before publishing.

## Local data

Settings, profiles, and logs are stored under `%AppData%\MetaQuestTrayTool\`. Logs rotate at
approximately 5 MiB and redact labeled headset serial, fingerprint, and Wi-Fi SSID values.
Use **Clear log** before sharing diagnostics, and review an exported report for hardware,
installation-path, and network details.

The Info page can export a support ZIP. That ZIP uses an allowlisted settings summary instead
of raw `settings.json`, includes counts for profiles/custom commands instead of their text,
includes a short performance-diagnostics note, and applies extra redaction for user-profile
paths, IP endpoints, serial/fingerprint/SSID labels, and long device-like tokens. A trusted
headset serial passed into that diagnostics note is replaced before export. Review the ZIP
before sending it to anyone.

## Experimental headset properties

Quest 3 GPU level 7 and 144/207 Hz refresh requests are off by default. They write only
`debug.oculus.gpuLevel` or `debug.oculus.refreshRate` through a snapshot bound to one headset
serial. A missing battery temperature refuses GPU level 7, and so does a missing firmware
fingerprint. While an override owned by this app is applied, a bounded watch samples battery
temperature and restores that property if the reading is missing, stale, or at the gate, and
also when that watch is cancelled or the application exits. A failed restore stays recorded and
blocks automatic reapplication. The 45 °C battery gate is not a GPU junction limit and not a
universal hardware limit. They do not write `debug.oculus.forceDisplayScaling`, and they do not delete an
originally unset property. A later apply keeps the first original value. A readback is not a GPU
clock, an effective panel rate, or a delivered frame rate. The review is recorded in
`docs/research/SECURITY-REVIEW.md`.

## Performance overlay

The Performance page can open named pipe `MetaQuestTrayTool.PerformanceOverlay` for the current
user only. Administrators are not granted access. The pipe is labeled medium integrity and is
not a network listener. Each command must present the token created when the pipe starts, and a
command line has a 1,024-character cap. Reads and writes time out after two seconds. The
command list is fixed. ADB, shell, command chaining, and direct profile commands are rejected.
The tray does not load `openvr_api.dll`. The dashboard overlay runs in
`MetaQuestTrayTool.Overlay.exe`. The token is written to that process's standard input, not its
command line. An elevated tray starts the companion with the interactive Explorer token and does
not fall back to an elevated process. If SteamVR or the native library is missing, the companion
exits and the tray keeps running. That has not been accepted inside a headset. A process that
can read this tray's memory can still recover the token.

The Experimental Game Library sends typed actions for recently issued game and profile rows. The tray checks
the requested row, saved policy and selected profile before accepting launch. Steam dispatch validates the app
ID and VR mode and checks the Valve-signed client image, the running client's identity, and the interactive user
token. Meta manifest executable metadata can support read-only process recognition. Store authentication and
entitlement stay with the store. The library grants no new privileged bridge operations. A configured Windows
power plan is the only reversible setting under this session path. Game plan writes and recovery run with the
unelevated tray and accept installed power scheme GUIDs. See [PCVR Game Library](PCVR-GAME-LIBRARY.md).

VR Desktop adds a versioned, bounded heartbeat to the same authenticated pipe. The tray grants capture only
after the user explicitly selects and starts a window while the headset's Desktop page is active. The companion
validates the handle and process identity against the current unelevated user and session, checks the input
desktop and applies the OS capture rules. The grant expires on hidden, disconnected or replaced visits. The pipe
contains no titles, file paths, captured content or input commands. DWM metadata queries resolve from System32
in the tray. SEC-013 and SEC-015 hardware gates remain open. [VR Desktop](VR-DESKTOP.md)

The workspace protocol accepts typed panel and layout commands scoped to the current dashboard visit.
Candidate IDs resolve only in the tray's bounded window catalog and grants are revalidated at capture.
Interactive authorization comes from an explicit tray action, applies to one selected foreground window,
and expires on a changed or revoked grant. The companion routes supported UI Automation patterns locally and
binds keyboard text to a verified focused non-password field. Saved layouts carry only local presentation
preferences. [Workspace authorization](VR-WORKSPACES.md#interaction-and-privacy)

Full-display capture requires a separate, same-surface confirmation for one physical display. The one-shot
consent binds the visible visit, exact display identity, bounds and topology. The unelevated companion verifies
those facts again before native capture, checks the active Windows input desktop, and stops on invalidation.
Monitor overlays send no Windows input. Layouts retain a hashed display preference without a capture grant.
SEC-013, SEC-015 and privileged bridge acceptance remain on their existing tracks. [Monitor consent](VR-WORKSPACES.md#monitor-identity-and-consent)

## Device and process actions

Custom ADB commands require a classified VR headset and, by default, explicit trust for that
headset. Update cleanup does not stop shared ADB servers or unrelated ADB clients. Overlay
cleanup first requests a normal close and, if needed, terminates only the named process rather
than its child process tree.

Report security issues privately through the repository's GitHub security-advisory process.
