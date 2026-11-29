# Release channels

Authoritative policy for Meta Quest Tray Tool's three release channels. Branches and promotion are in
[BRANCHING-STRATEGY.md](BRANCHING-STRATEGY.md), the in-app updater in [UPDATE-SYSTEM.md](UPDATE-SYSTEM.md), and the
step-by-step procedure in [RELEASE-CHECKLIST.md](RELEASE-CHECKLIST.md). Established 2026-11-29 (REL-006, REL-009).

## The three channels

| Channel | Branch | Tag | GitHub release | For |
| --- | --- | --- | --- | --- |
| **Stable** (default) | `main` | `vX.Y.Z` | normal release, becomes **Latest** | Ordinary users. Official production releases. |
| **Beta** | `beta` | `vX.Y.Z-beta.N` | **prerelease**, never Latest | Completed features in broader community testing. |
| **Experimental** | `experimental` | `vX.Y.Z-experimental.N` | **prerelease**, never Latest | New features, architectural changes, early implementations, developer testing. May be incomplete or break. |

Stable is a channel name; its permanent branch is `main`, which stays the GitHub default branch. `main` is not renamed.

Stable is the default update channel for new installs and for every existing install. Nothing switches a user to
Beta or Experimental except the user, on **Tray Tool → Update channel**, after a confirmation. That selector is
implemented on the `experimental` branch and reaches Beta and Stable builds when the update-channel feature is
promoted; builds without it (the v1.2.2 application on `main` and `beta`) receive Stable releases only.

## Release authority

The owner is the only release and promotion authority.

- Publishing any release (Stable, Beta or Experimental), creating a release tag, bumping the version and promoting
  between branches each need the owner's explicit authorization.
- Ordinary commits, pushes and merges never publish anything and never create tags. CI and CodeQL only validate.
- Agents prepare releases (version, changelog, notes, validation) and stop before tagging unless the owner said to
  publish that exact version.

## Version numbers

The version lives only in `Directory.Build.props` (`scripts/Set-ReleaseVersion.ps1` edits it). Supported forms:

| Form | Example | Channel |
| --- | --- | --- |
| `X.Y.Z` | `1.3.0` | Stable |
| `X.Y.Z-beta.N` | `1.3.0-beta.2` | Beta |
| `X.Y.Z-experimental.N` | `1.3.0-experimental.4` | Experimental |

Rules, enforced identically by `scripts/Resolve-ReleaseChannel.ps1` (workflows, installer build) and
`Services/Updates/ReleaseVersion.cs` (in-app updater); a test runs both on the same cases:

- Numbers are decimal with no leading zeros; X, Y and Z are at most 65534 (Windows file version limit).
- `N` starts at 1 and increases by one for each published build of that base and channel (`beta.1`, `beta.2`, …).
- Labels are exactly `beta` or `experimental`, lower case. `alpha`, `rc`, `preview`, `Beta`, build metadata (`+…`)
  and anything else are **not** releases and are refused everywhere, so they can never enter a channel.
- A Stable version has no suffix at all.
- Tags are `v` + version, lower-case `v`. A tag is never reused, moved or deleted once published.
- Windows `AssemblyVersion` and `FileVersion` are always numeric `X.Y.Z.0`, for every channel. The channel label is
  carried by the product / informational version (`1.3.0-beta.2`) and the installer name.

Examples only (not authorization to publish): `v1.2.3`, `v1.3.0`, `v2.0.0`; `v1.3.0-beta.1`, `v1.3.0-beta.2`;
`v1.3.0-experimental.1`, `v1.3.0-experimental.2`.

### Ordering

The project's version order is its promotion order:

1. The numeric base `X.Y.Z` decides first (`1.2.10` > `1.2.9`; `1.3.0-experimental.1` > `1.2.9`).
2. For the same base: **Experimental < Beta < Stable** (`1.3.0-experimental.9` < `1.3.0-beta.1` < `1.3.0`).
3. Within one channel the iteration is a number (`experimental.10` > `experimental.9`).

This deliberately differs from generic SemVer prerelease ordering, which compares labels as text and would rank
`1.3.0-experimental.1` above `1.3.0-beta.1` because "experimental" sorts after "beta". Here the Beta build is the
promotion of the Experimental work, so it is newer. Versions are never compared as plain strings.

Numbering a cycle: Experimental builds for the next version use that version's base (`1.3.0-experimental.N`). When
the work is promoted, Beta continues with the same base (`1.3.0-beta.1`), and the Stable release is `1.3.0`.
A Stable hotfix of the current release uses the next patch (`1.2.3`). Choose bases so a newer build never has a
lower base than an older one on any channel.

## GitHub Latest

- Only a Stable release is ever GitHub's **Latest** release. The Release workflow passes `make_latest: true` only for
  Stable tags and `prerelease: true` + `make_latest: false` for Beta and Experimental, then verifies after
  publishing that a prerelease did not change Latest.
- This matters because the updaters already installed (v1.1.37, v1.2.0-beta.1, v1.2.1, v1.2.2) read only
  `/releases/latest`. As long as Latest is always Stable, they only ever see Stable releases.
- If Latest is ever wrong, fix it by hand on GitHub before anything else (Edit release → "Set as the latest
  release" on the newest Stable release).

## Installer assets

Each release has exactly two assets:

| Channel | Installer | Checksum |
| --- | --- | --- |
| Stable | `MetaQuestTrayTool-Setup-1.3.0.exe` | `MetaQuestTrayTool-Setup-1.3.0.exe.sha256.txt` |
| Beta | `MetaQuestTrayTool-Setup-1.3.0-beta.1.exe` | `….exe.sha256.txt` |
| Experimental | `MetaQuestTrayTool-Setup-1.3.0-experimental.1.exe` | `….exe.sha256.txt` |

- The installer is self-contained win-x64. There is no other architecture; any other asset is ignored by the updater.
- Installers are **not code-signed** (SEC-005). The SHA-256 checksum proves the file is the one attached to the
  release, not who attached it.
- Development builds (anything not built by the Release workflow) are named `…-dev.exe`, report `+dev` in their
  product version, and show "development build" in Setup (and, in builds from `experimental`, in the app).

## Update eligibility

| Selected channel | Stable releases | Beta releases | Experimental releases |
| --- | --- | --- | --- |
| Stable | eligible | — | — |
| Beta | eligible | eligible | — |
| Experimental | eligible | eligible | eligible |

The updater offers the highest eligible release that is strictly newer than the installed build. Changing the
channel never installs anything by itself and never downgrades. Details: [UPDATE-SYSTEM.md](UPDATE-SYSTEM.md).

## One pipeline for every channel

There is one application and one build and packaging implementation for all three channels:

| | Stable | Beta | Experimental |
| --- | --- | --- | --- |
| Branch | `main` | `beta` | `experimental` |
| Example version | `1.3.0` | `1.3.0-beta.1` | `1.3.0-experimental.1` |
| Build | optimized Release | optimized Release | optimized Release |
| Official build command (Release workflow) | `build-installer.ps1 -Channel Stable -OfficialRelease` | `… -Channel Beta -OfficialRelease` | `… -Channel Experimental -OfficialRelease` |
| Output | `dist\stable\` | `dist\beta\` | `dist\experimental\` |
| Setup shows | `Meta Quest Tray Tool 1.3.0 (Stable)` | `… 1.3.0-beta.1 (Beta)` + prerelease notice | `… 1.3.0-experimental.1 (Experimental)` + prerelease notice |
| Release notes | its own CHANGELOG section | its own section, with `### Known issues` | its own section, with `### Known issues` |
| GitHub release | normal, Latest | prerelease, never Latest | prerelease, never Latest |
| In-app download and install | yes | yes, with the Update channel selector | yes, with the Update channel selector |

Stable, Beta and Experimental are distribution channels, not compiler configurations; no channel is a Debug build.
Development builds (anything not made by the Release workflow) go to `dist\development\` with a `-dev` installer name
and `+dev…` product version. Every channel installs as the same application (one AppId, one install folder, one
uninstall entry, one tray), so moving between channels is an ordinary upgrade that keeps settings, profiles, global
configuration, ADB settings, the update preference, start-with-Windows and elevation choices.

## Changelog and release notes

One `CHANGELOG.md` per branch is the only source of release notes. Each release has its own section:
`## [1.3.0]`, `## [1.3.0-beta.1]`, `## [1.3.0-experimental.1]`. `scripts/New-ReleaseNotes.ps1` turns exactly the
tagged version's section into both the GitHub release body and Setup's "What's new" page, so the installer and the
release always say the same thing and another version's or another channel's notes cannot be published by mistake.

- **Stable** sections describe production-ready changes. They contain only what is in the released commit.
- **Beta** sections describe the features under validation and **must** have a `### Known issues` heading (it may say
  "None known."), listing open problems and the hardware acceptance items (HW-0xx) still pending.
- **Experimental** sections describe early implementations and **must** have `### Known issues`, listing incomplete
  features, known problems and pending validation.
- Never describe untested features as validated; a feature waiting for hardware acceptance says so.
- Work not yet released stays under `## [Unreleased]` on the branch where it exists. Development installers use that
  section.
- Prerelease notes automatically start with a notice that the build is a prerelease, who is offered it, and how to
  return to Stable.

## Downloads

- **Stable:** `https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest` always opens the newest Stable
  release (Latest is never a prerelease), so README badges and links built on it never send Stable users to a
  prerelease. The shields.io "Latest release" badge excludes prereleases by default.
- **Beta / Experimental:** there is no GitHub "latest prerelease" link. The README and [docs/channels/](channels/)
  link a specific prerelease's page only after it is published, and say "not yet available" until then.
- Each branch's README names its own channel ([BRANCHING-STRATEGY.md](BRANCHING-STRATEGY.md#the-readme-on-each-branch)).

## Installed build versus selected channel

This applies to builds with the Update channel selector (currently from `experimental`).

- The **installed build's channel** comes from its own version (`1.3.0-experimental.2` is an Experimental build).
- The **selected update channel** is the user's preference.

They are independent: an Experimental build with Stable selected still says "Experimental" on the Tray Tool page,
in About, in the log and in support bundles, and is offered the next Stable release that is newer than it.

## Compatibility caveats

- Settings written by a newer build may contain values an older build does not know. Older builds ignore unknown
  properties, but an unknown value of a known setting makes the whole settings.json unreadable to them, and they
  fall back to their backups or defaults. The documented case: the **Air Link Stability (Workaround)** preset saves
  the codec `H264Explicit` and sliced encoding `Enabled`, which builds before 1.2.1 cannot read — choose another
  global preset before installing an older build
  ([investigation](investigations/2026-11-29-air-link-stability-workaround.md)). This is why the updater never
  downgrades and why a manual downgrade should start from a settings backup (see
  [UPDATE-SYSTEM.md](UPDATE-SYSTEM.md#switching-back-to-stable-and-downgrades)).
- The update channel itself is stored as text, so an unknown channel value never breaks settings.json.
