# Notes for coding agents

Read [CONTRIBUTING.md](CONTRIBUTING.md) first. The rules below are the ones the owner should never have to repeat.

## Branches and releases

- Three permanent branches: `experimental` (Experimental channel, active development), `beta` (Beta channel,
  validation), `main` (Stable channel, GitHub default). Never rename, delete, force-push or rewrite them.
- New work goes to `experimental` (or a `feature/*` / `fix/*` branch from it). Do not commit unreleased work to
  `beta` or `main`. Urgent Stable fixes: `hotfix/*` from `main`, then merge `main` → `beta` → `experimental`.
- Promotions (`experimental` → `beta` → `main`), version bumps, tags and publishing each need the owner's explicit
  authorization for that exact step. "Prepare a release" is not authorization to tag or publish.
- Versions: `X.Y.Z`, `X.Y.Z-beta.N`, `X.Y.Z-experimental.N` only (no rc / alpha / preview), in
  `Directory.Build.props` via `scripts/Set-ReleaseVersion.ps1`; `AssemblyVersion` / `FileVersion` stay `X.Y.Z.0`.
  Tags are `v` + version and are never reused or moved.
- Only Stable releases may become GitHub Latest; Beta and Experimental are prereleases. The Release workflow
  enforces this; never set Latest by hand on a prerelease.
- Procedure: [docs/RELEASE-CHECKLIST.md](docs/RELEASE-CHECKLIST.md). Policy:
  [docs/RELEASE-CHANNELS.md](docs/RELEASE-CHANNELS.md), [docs/BRANCHING-STRATEGY.md](docs/BRANCHING-STRATEGY.md),
  [docs/UPDATE-SYSTEM.md](docs/UPDATE-SYSTEM.md).

## Packaging (one script, every channel)

- `scripts/build-installer.ps1` is the only build and packaging implementation. Official builds are made only by the
  Release workflow: `-Channel Stable|Beta|Experimental -OfficialRelease` (clean tree, channel branch, version from
  `Directory.Build.props`, optimized Release, output `dist\<channel>\`). Never run `-OfficialRelease` to "test".
- Development installers: `.\scripts\build-installer.ps1` (props version) or `-Version 1.3.0-beta.1 -OutputRoot
  artifacts\<folder>` for packaging tests without editing the version file. Output `dist\development\…-dev.exe`,
  product version `+dev.<branch>.<commit>[.dirty]`. `-PlanOnly` validates and prints the plan without building.
  Never run an installer on the owner's machine.
- Release notes and Setup's "What's new" both come from `scripts/New-ReleaseNotes.ps1` and the version's own
  `## [<version>]` section in CHANGELOG.md; Beta / Experimental sections need `### Known issues`.
- Each permanent branch's README starts with its own channel banner (`docs/channels/README-BANNERS.md`); restore the
  target branch's banner after a promotion merge — CI checks it.
- Keep release infrastructure (workflows, `scripts/`, `installer/`, `Directory.Build.props`) in commits separate from
  application features, so it can be promoted alone.

## Build, test, documentation

- `dotnet restore .\MetaQuestTrayTool.sln -r win-x64 --locked-mode` before building or testing, or restore fails with
  NU1004. Debug and Release must build with zero warnings; run both test suites.
- Planning and statuses live in [docs/TODO/README.md](docs/TODO/README.md): update the category file and the
  MASTER-TODO table in the same change, and never mark hardware items as verified without a real test.
- Development builds go to their own `publish\dev-<name>` folder; never overwrite another development build or a
  published installer, and do not launch the app unless asked.
- Release and contributor docs are identical on all three branches; `README.md`, `CHANGELOG.md`, `docs/README.md`
  and planning files are branch-specific and describe only what that branch contains
  ([docs/BRANCHING-STRATEGY.md](docs/BRANCHING-STRATEGY.md#shared-and-branch-specific-documentation)).

## Deleting files

- **Never delete with wildcards, globs or recursive cleanups** (`rm TEMP/*.txt`, `rm -rf TEMP/*`,
  `Remove-Item TEMP\* -Recurse`, `git clean`, `del *.log`) anywhere the owner keeps files: `TEMP\`, `artifacts\`,
  `publish\`, `dist\`, `tools\`, the repository root, or any folder outside the repository. The owner keeps their own
  scripts, notes, recordings and builds in these folders, and they are git-ignored, so a deleted file cannot be
  recovered.
- Delete only scratch files **you created in this session**, each by its **exact path**, after confirming it is
  yours. Better: put scratch files in a new folder of your own (for example `TEMP\agent-<task>\`) and, when done,
  remove only that folder by its exact name.
- If you are unsure whether a file is yours, leave it and say so.
