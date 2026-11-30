# Contributing

Meta Quest Tray Tool uses three permanent branches and three release channels. Read these before changing code or
preparing a release:

| Document | Covers |
| --- | --- |
| [docs/BRANCHING-STRATEGY.md](docs/BRANCHING-STRATEGY.md) | `experimental` → `beta` → `main`, feature and hotfix branches, promotion, recovery |
| [docs/RELEASE-CHANNELS.md](docs/RELEASE-CHANNELS.md) | Stable / Beta / Experimental, version and tag formats, ordering, GitHub Latest |
| [docs/RELEASE-CHECKLIST.md](docs/RELEASE-CHECKLIST.md) | The step-by-step release procedure and who may publish |
| [docs/UPDATE-SYSTEM.md](docs/UPDATE-SYSTEM.md) | The in-app updater, eligibility, verification, install safeguards |
| [docs/TODO/README.md](docs/TODO/README.md) | Planned work, statuses, hardware validation |

## In short

- Start new work from `experimental` (`feature/<name>` or `fix/<name>`), and open pull requests into `experimental`.
- `beta` and `main` receive only owner-authorized promotions and hotfixes (`hotfix/<name>` from `main`, then merged
  forward into `beta` and `experimental`).
- Only the owner publishes releases, creates tags, bumps versions and promotes between branches. Pushes and merges
  never publish anything.
- Versions: `X.Y.Z` (Stable), `X.Y.Z-beta.N` (Beta), `X.Y.Z-experimental.N` (Experimental), set only in
  `Directory.Build.props` with `scripts/Set-ReleaseVersion.ps1`.

## Build and test

```powershell
dotnet restore .\MetaQuestTrayTool.sln -r win-x64 --locked-mode
dotnet build .\MetaQuestTrayTool.sln -c Release --no-restore
dotnet test .\MetaQuestTrayTool.sln -c Release --no-restore --no-build
```

Restore with `-r win-x64 --locked-mode` first; a plain restore fails the lock file check (NU1004). Every local and CI
build is a development build (`+dev` in its product version, `-dev` installer name); only the Release workflow builds
official installers.

## Installers

One script builds every channel ([installer/README.md](installer/README.md)):

```powershell
.\scripts\build-installer.ps1                                   # development installer of the current version
.\scripts\build-installer.ps1 -Version 1.3.0-beta.1 -OutputRoot artifacts\test   # test another channel's packaging
.\scripts\build-installer.ps1 -Channel Beta -PlanOnly           # show what the official Beta build would produce
```

Official installers (`-Channel <Stable|Beta|Experimental> -OfficialRelease`) are built only by the Release workflow
from a tag on the channel's branch ([docs/RELEASE-CHECKLIST.md](docs/RELEASE-CHECKLIST.md)).

## Documentation

Release and contributor documentation is identical on `main`, `beta` and `experimental`; `README.md`, `CHANGELOG.md`
and planning files are branch-specific ([docs/BRANCHING-STRATEGY.md](docs/BRANCHING-STRATEGY.md#shared-and-branch-specific-documentation)).
Each version's release notes are its own `## [<version>]` section in `CHANGELOG.md`; Beta and Experimental sections
need `### Known issues` ([docs/RELEASE-CHANNELS.md](docs/RELEASE-CHANNELS.md#changelog-and-release-notes)).

## Resources and privileges

The tray runs all day next to VR games: **large feature set, small resource footprint.** Every change follows the rules
in `CLAUDE.md` ("Resources and privileges"): nothing optional runs or loads until it is used and it releases everything
when it stops; one shared collector per telemetry source; bounded histories and caches; heavy work (VR rendering,
capture, local AI) in on-demand companion processes; resource claims measured, not assumed; optional features
unelevated, and elevated code never starts programs by bare name or loads third-party DLLs. Architecture and the
measurement procedure: `docs/RESOURCE-EFFICIENCY.md` on the `experimental` branch.

## Scratch files

Never delete files with wildcards or recursive cleanups in `TEMP\`, `artifacts\`, `publish\`, `dist\` or anywhere
outside your own work: those git-ignored folders hold the owner's own files. Delete only files you created, by exact
path, or keep scratch work in a folder of your own and remove that folder by name.

Security issues: report them privately through the repository's GitHub security-advisory process.
