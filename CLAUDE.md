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

## Build, test, documentation

- `dotnet restore .\MetaQuestTrayTool.sln -r win-x64 --locked-mode` before building or testing, or restore fails with
  NU1004. Debug and Release must build with zero warnings; run both test suites.
- Planning and statuses live in [docs/TODO/README.md](docs/TODO/README.md): update the category file and the
  MASTER-TODO table in the same change, and never mark hardware items as verified without a real test.
- Development builds go to their own `publish\dev-<name>` folder; never overwrite another development build or a
  published installer, and do not launch the app unless asked.
