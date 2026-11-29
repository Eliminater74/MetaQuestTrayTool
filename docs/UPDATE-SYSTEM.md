# Update system

How the in-app updater finds, verifies and installs releases on each channel. Channel policy:
[RELEASE-CHANNELS.md](RELEASE-CHANNELS.md). Code: `src/MetaQuestTrayTool/Services/UpdateService.cs` and
`src/MetaQuestTrayTool/Services/Updates/`. Tests: `ReleaseVersionTests`, `ReleaseChannelEligibilityTests`,
`GitHubReleaseDiscoveryTests`, `UpdateDownloadVerificationTests`, `UpdateChannelSettingsTests`,
`TrayToolUpdateChannelLayoutTests`, `ReleaseWorkflowTests`, plus the legacy `NumericReleasePolicyTests` and
`UpdateInstallerTrustTests`.

> **Where this is available.** The in-app **Update channel** selector, the channel-aware updater described here
> and the build-identity display ("development build" in About and on the Tray Tool page) are implemented on the
> `experimental` branch and reach Beta and Stable when that feature is promoted. Builds from `main` and `beta`
> today (the v1.2.2 application) use the earlier updater: it reads GitHub's Latest release only, so it is offered
> Stable releases only (see [Existing installs](#existing-installs-v1137--v122)). The release pipeline (packaging,
> checksums, prerelease classification, GitHub Latest protection) is the same on all three branches.

## Settings

**Tray Tool → Update channel**, next to "Check for updates on start" and "Also check while running":

| Option | Description shown |
| --- | --- |
| Stable (Recommended) | Receive official production releases only. Recommended for most users. |
| Beta | Receive upcoming releases before they become Stable. Beta builds may contain unresolved issues. |
| Experimental | Receive the latest experimental development releases. Features may be incomplete, unstable or subject to change. |

Below the selector the page shows the **installed version and its own channel** (and "development build" for a
non-release build) and, separately, the **selected update channel**. About, the log at start, system info and
support bundles show both too.

- Stable is the default. `settings.json` from v1.2.2 and earlier has no `Tray.UpdateChannel`, which reads as Stable,
  so existing installs stay on Stable. No migration step writes anything else.
- The value is stored as text (`"UpdateChannel": "Beta"`). Missing, empty, numeric, unknown or malformed values read
  as Stable and are rewritten as Stable at the next load (logged once as a warning); they never make settings.json
  unreadable.
- Choosing Beta or Experimental asks for confirmation (default No) and explains the risk; choosing No keeps the
  previous channel. Choosing a channel never installs anything.
- Choosing a channel below the installed build (for example Stable on an Experimental build) explains that the
  installed version stays and nothing is downgraded, and offers to open the official Stable release page.
- **A prerelease installed by hand** (a Beta or Experimental Setup run over an install whose channel would not offer
  that channel's later builds) is offered its own channel once, a few seconds after start: "Switch the update channel
  to Beta?" (default No). The channel changes only on Yes; the version that was asked about is remembered
  (`Tray.InstalledChannelOfferShownFor`), so it is asked once per installed version. Not asked during a PCVR session
  or game profile (asked at a later start instead), and never for Stable or development builds.
- **Export** writes the channel (and the exporting build's channel as `BuildChannel`). **Import** keeps this PC's
  channel and lists it under "Kept from this PC" when the backup differs, so a backup can neither opt a PC into
  prereleases nor silently move it off them.

## Discovery

`GitHubReleaseClient.DiscoverAsync` reads `GET https://api.github.com/repos/Eliminater74/MetaQuestTrayTool/releases`
(not `/releases/latest`, which never returns prereleases):

- 100 releases per page, newest first; the next page is requested only while GitHub's `Link` header says there is
  one, up to 3 pages (300 releases). The next-page URL is built locally, never taken from the response.
- No authentication: public, unauthenticated requests only. No token exists in the app, so none can be logged.
- An in-memory ETag per page makes repeated checks conditional (`If-None-Match`); a `304 Not Modified` reuses the
  previous list and does not count against GitHub's rate limit.
- Each request has a 30-second timeout. Network errors, timeouts, HTTP 408 and 5xx are retried twice (after 1 s and
  3 s). A rate limit (403 with `x-ratelimit-remaining: 0`, or 429 / `Retry-After`) is not retried; the message says
  when it resets.
- Any failure (network, timeout, rate limit, HTTP error, malformed JSON, oversized response) is reported as "Could not
  check for updates … This does not mean you are up to date." It is never reported as "no update".
- Scheduled checks keep the existing cadence (on start, then the selected interval, default weekly; the hourly timer
  only tests whether a check is due).

### Validation of each release

A release is considered only if all of these hold (`GitHubReleaseClient.Validate`); otherwise it is skipped with a
reason that appears in the log for manual checks and in the support bundle:

1. `tag_name` is a supported tag (`vX.Y.Z`, `vX.Y.Z-beta.N`, `vX.Y.Z-experimental.N`; see RELEASE-CHANNELS.md).
   The channel comes from the tag only, never from the title or the notes.
2. `draft` is `false`.
3. `prerelease` agrees with the tag: Stable tags must not be prereleases, Beta and Experimental tags must be.
   An Experimental tag published as a normal release is offered to no one. (The historical v1.2.0-beta.1 was
   published as a normal release and is skipped by this rule; v1.2.1 and v1.2.2 are newer anyway.)
4. Exactly one asset named exactly `MetaQuestTrayTool-Setup-<version>.exe` and one named
   `MetaQuestTrayTool-Setup-<version>.exe.sha256.txt`, both `state: uploaded`, both served from
   `https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/<tag>/<name>` (HTTPS, default port, no query),
   with a plausible size (installer ≤ 300 MB, checksum ≤ 4 KB). Any other asset (another architecture, a zip, a
   portable build) is ignored; the installer is x64 and the PC must run 64-bit Windows.
5. If GitHub reports a `digest` for the installer, it must be a SHA-256.

## Choosing the update

`UpdateSelector.Decide` (pure, fully tested):

1. Keep releases whose channel is eligible for the selected channel (cumulative: Stable ⊂ Beta ⊂ Experimental).
2. Take the highest by the project's version order (base version, then Experimental → Beta → Stable, then
   iteration as a number). A second release with the same version is ignored and reported.
3. Offer it only if it is **strictly newer** than the installed build. Results: update available, up to date,
   installed build newer than the channel, no release on this channel, or installed version not comparable.

Examples: Experimental selected with `1.3.0-experimental.2` installed is offered `1.3.0-beta.1` (its promotion);
Beta selected with `1.3.0-beta.5` installed is offered `1.3.0` (the final release); Stable selected with
`1.3.0-experimental.2` installed is offered nothing until a Stable release newer than it exists (`1.3.0` or later).

An installed version with an unrecognized prerelease label but a numeric base (a hand-built `1.3.0-rc.1`) compares
as the lowest prerelease of that base (`1.3.0-experimental.1`). A version with no numeric base is not compared.

## Prompt and notifications

- The prompt names the installed build and its channel, the available release and its channel
  (`v1.3.0-beta.1 (Beta)`), and the selected channel; Beta and Experimental offers include the channel's
  description. The notification says the same (`v1.3.0-beta.1 (Beta) is ready to install`).
- No means stay on the current version. A scheduled check does not ask again for a release declined while the tray
  keeps running; Check now always asks again. Changing the channel clears that memory.
- Check now on a channel below the installed build explains "Your update channel is Stable. Your currently installed
  Experimental version (v…) is newer than the newest Stable release (v…). Automatic downgrading will not occur."
  and offers the official Stable release page.

## Download and verification

`GitHubReleaseClient.DownloadAsync`, the same for every channel:

1. Download the checksum asset (≤ 4 KB, 30-second timeout). It must be a single `HASH  name` line (sha256sum format)
   that names this installer exactly. If GitHub supplied a digest, the two must agree.
2. Download the installer into a new private folder under `%TEMP%` (`MetaQuestTrayTool-<guid>`, ACL: this user and
   SYSTEM only) with `FileMode.CreateNew`. The HTTP `Content-Length`, when present, and the bytes read must equal the
   release metadata size.
3. The file's SHA-256 must equal the checksum. On any failure or cancellation the partial file and its folder are
   deleted.
4. Before installing, the file is hashed again and kept open (locked) through `Process.Start`
   (`InstallerIntegrity.VerifyAndLock`), so it cannot be replaced between check and launch.

**Integrity is not authenticity.** The checksum and the installer come from the same GitHub release, so this proves
the file is the one attached to the release, not who attached it. Installers are not Authenticode-signed (SEC-005);
the updater does not claim a signature (REL-007). Nothing other than the verified Setup.exe is ever executed: no
scripts, no other assets, no remote commands.

## Install safeguards

`UpdateService.LaunchInstallerAndExit` refuses to start Setup when:

- the file was not downloaded and verified by this tray process (`VerifiedDownloadRegistry`);
- the release is no longer eligible for the channel selected **now**, or is not newer than the installed build. The
  channel is re-checked after the download finishes and again right before launch; changing the channel also
  deletes every downloaded installer that is no longer eligible. A Beta installer downloaded before switching back to
  Stable can therefore never be installed;
- a **PCVR session** (Meta Link, Air Link, Steam Link, Virtual Desktop) or a **game profile** is active
  (`UpdateInstallGuard`). If the session state cannot be read, it is treated as active. A scheduled check during a
  session does not prompt; it shows one notification ("can be installed after your PCVR session or game ends"). The updater never
  stops or restarts OVRService or SteamVR;
- the **settings backup** fails. Before Setup runs, settings and profiles are exported to
  `%AppData%\MetaQuestTrayTool\update-backups\settings-before-<version>-<time>.json` (newest five kept), the same
  format as Advanced → Export settings…, so a later migration can be undone with Import.

Only one check or download runs at a time; a second Check now says one is in progress. Then, as before: the tray
stops its own headset watcher and packaged `adb.exe`, asks the session helper to quit, starts Setup and exits.
Setup closes any remaining tray process and every `adb.exe`, replaces the files in place (same AppId, same folder),
keeps `%AppData%\MetaQuestTrayTool` and restarts the tray. The single-instance rules are unchanged: the new tray
starts only after the old process has exited.

## Logging and support bundles

- Every check logs one line: installed build, selected channel, releases read / valid / skipped, newest eligible
  release, result and offered release. Manual checks also log the reasons releases were skipped; scheduled checks do
  not.
- Downloads log the size, the SHA-256 and that it matched the release checksum (and GitHub's digest), plus every
  refusal (channel changed, not newer, PCVR session, backup failed).
- Support bundles contain `updates.txt`: installed build and channel, development-build marker, selected channel,
  schedule, the last check (result, comparison, up to 12 skipped releases with reasons, rate-limit reset) and the last
  download / install step. `summary.txt` and `settings-summary.txt` show the installed build and the selected
  channel. No tokens, no release notes, no paths outside `%TEMP%` / `%AppData%` (which support export redacts).

## End-to-end pipeline

Build → package → publish → discover → download → verify → install → restart, the same for every channel:

| Step | Where | Guarantee |
| --- | --- | --- |
| Build and package | `build-installer.ps1 -Channel <C> -OfficialRelease` in the Release workflow | Optimized Release build of the tagged commit on the channel's branch; tray and overlay carry exactly the version; installer named `MetaQuestTrayTool-Setup-<version>.exe` with its checksum; "What's new" from this version's CHANGELOG section |
| Publish | `release.yml` publish job | Created as a **draft** (invisible to the public API and to updaters), assets verified against the built files (names, sizes, GitHub digest = local SHA-256), then published: Stable as Latest, prereleases as prereleases that never change Latest |
| Discover | `GitHubReleaseClient` | Reads the public release list; accepts only the matching tag, prerelease flag and asset names |
| Download, verify | `GitHubReleaseClient.DownloadAsync` | Checksum file agrees with GitHub's digest; size and SHA-256 match |
| Install | `UpdateService.LaunchInstallerAndExit` | Still eligible and newer; no PCVR session or game profile; settings backed up; installer locked; tray exits; Setup closes `adb.exe` and installs over the same app |
| Restart | Setup's finish page | "Launch Meta Quest Tray Tool" (checked by default) starts the new version, which keeps the selected channel |

The release workflow's last step reads the public, unauthenticated release list (what the updater reads) and fails
if the new release is not there with both assets.

## Existing installs (v1.1.37 … v1.2.2)

| Installed | Its updater reads | Sees | How it gets the channel selector |
| --- | --- | --- | --- |
| v1.1.37 | `/releases/latest`, tag `^v\d+\.\d+\.\d+$`, asset `Setup-X.Y.Z.exe`, digest required | Stable only | Next Stable release |
| v1.2.0-beta.1 | same rules as v1.1.37 | Stable only | Next Stable release |
| v1.2.1, v1.2.2 | `/releases/latest`, any `v` tag, asset name from the tag, digest required | whatever Latest is — always Stable under this policy | Next Stable release |

None of them needs a prerelease first. They keep working as long as each Stable release is GitHub Latest, keeps the
`v` + numeric tag, the `MetaQuestTrayTool-Setup-X.Y.Z.exe` asset name, and its GitHub digest — all of which the
Release workflow guarantees. Beta and Experimental releases are prereleases and never Latest, so these updaters never
see them. Historical releases and their assets are not modified.

A user who wants a prerelease before the next Stable release can download its Setup from the release page and run
it over the existing install; settings are kept. The selector then appears with Stable still selected.

## Switching back to Stable and downgrades

Switching to Stable changes the preference only. The installed build stays until a Stable release newer than it is
published, which the updater then offers normally. Automatic downgrading is not implemented and must not be.

A manual downgrade (installing an older Setup by hand) is possible but unsupported:

1. Export settings first (Advanced → Export settings…), or use the newest file in `update-backups` made before the newer build
   was installed.
2. Settings written by a newer build can contain values an older build cannot read; it then falls back to its
   backups or defaults. Known case: the Air Link Stability (Workaround) preset (`H264Explicit`, sliced `Enabled`)
   needs 1.2.1 or later — choose another global preset before downgrading below 1.2.1.
3. Features missing from the older build (for example PCVR Display Management) simply stop; their settings are
   ignored and come back if the newer build is reinstalled.
4. Run the older Setup; it installs over the same folder. Import the backup if the older build reset anything.

A supported downgrade path would need a settings schema version and per-version migration in reverse; it is not
planned (see REL-006 in docs/TODO/20-RELEASE-READINESS.md).

## Development builds

Every build not made by the Release workflow is a development build: product / informational version
`X.Y.Z+dev` (or `+<label>`), "development build — not an official release" in About, the Tray Tool page, the log and
support bundles, and an installer named `…-dev.exe`. A development build compares by its version like any build
(the `+dev` metadata is ignored for ordering), so a dev build of `1.2.2` sees `1.2.2` as up to date.
