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

## Preserve working features (every change)

A regression in something the owner already relies on costs more than a missing feature. These rules apply to every
coding agent (Claude, Codex and others; [AGENTS.md](AGENTS.md) repeats them):

1. **Extend before replacing.** Add new capabilities to the existing window, page, service or flow. Rewriting or
   replacing a working UI or service in place needs the owner's approval first.
2. **Reuse, do not duplicate.** One authoritative service per data source (one installed-game inventory,
   `PcvrGameLibrary` on `experimental`; one shared collector per telemetry source) and one shared style per kind of
   UI element (`App.xaml`). Do not add a second window, page, sidebar entry, list or style for something that already
   exists.
3. **Never silently remove a feature.** Removing or hiding a feature, sidebar entry, button, setting or behavior needs
   the owner's approval and a CHANGELOG entry. Consolidating duplicates is allowed only when what remains keeps every
   capability, and the change says what moved where.
4. **Keep the UI the owner knows.** Keep the layout, names, artwork, wording and navigation of existing windows unless
   the owner approves a redesign. The fixed sidebar footer (Donate, About, author, version) is not changed and never
   scrolls.
5. **Validate what users see.** For UI changes, render the shipped XAML at representative sizes
   (`tests/MetaQuestTrayTool.Tests/ShippedXamlHost.cs` on `experimental`) and look at the result; view-model tests
   alone are not enough. Produce screenshots before handing the owner an installer.
6. **Document intentional behavior changes** in CHANGELOG.md and the TODO category file in the same change.
7. **Fix regressions before new features.** A reported regression in previously working behavior takes priority over
   new work on the same branch.

## Resources and privileges (every feature)

Large feature set, small resource footprint: the tray runs all day next to VR games. The architecture document is
`docs/RESOURCE-EFFICIENCY.md` on `experimental`.

1. No unnecessary always-running services; do not initialize unused optional features at startup.
2. No duplicate hardware or performance monitoring: one shared collector per source, consumers subscribe.
3. Never render hidden VR interfaces continuously; never make continuous or unnecessary AI requests.
4. No heavyweight dependency without a stated justification; no AI SDK or VR renderer in the always-running tray.
5. Bound every history and cache; no unnecessary permanent companion processes.
6. A module releases everything it owns (timers, handles, processes, subscriptions) when it becomes inactive.
7. Measure significant resource changes before calling them an improvement; say when a saving is only by construction.
   Never force garbage collection or trim the working set to make numbers look smaller.
8. Keep the core lightweight; keep optional features independent of administrator rights. Optional modules run
   unelevated and reach Administrator-only operations only through the privileged bridge's allowlist.
9. Code that may run elevated starts programs by their full path (System32 or the protected install folder), never by
   bare name, and never loads third-party DLLs; the tray must not run elevated from a folder standard users can change.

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
