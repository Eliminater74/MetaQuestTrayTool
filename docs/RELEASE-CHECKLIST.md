# Release checklist

The procedure every release follows, for the owner and for coding agents. Policy:
[RELEASE-CHANNELS.md](RELEASE-CHANNELS.md) · branches: [BRANCHING-STRATEGY.md](BRANCHING-STRATEGY.md) · updater:
[UPDATE-SYSTEM.md](UPDATE-SYSTEM.md) · per-release records: [TODO/20-RELEASE-READINESS.md](TODO/20-RELEASE-READINESS.md).

**Stop rule for agents:** steps 1–5 may be done when asked to prepare a release. Steps 6–8 (tag, push the tag,
publish) need the owner's explicit authorization for that exact version and channel in the current conversation.
"Prepare", "get ready" or "build" is not authorization to publish.

## 0. Decide the channel and version

| Releasing | Branch | Version | Example |
| --- | --- | --- | --- |
| Stable | `main` (or a merged `hotfix/*`) | `X.Y.Z`, higher than the last Stable | `1.2.3`, `1.3.0` |
| Beta | `beta` | `X.Y.Z-beta.N`, N = previous Beta of this base + 1 | `1.3.0-beta.1` |
| Experimental | `experimental` | `X.Y.Z-experimental.N`, N = previous + 1 | `1.3.0-experimental.1` |

Check the published tags first (`git fetch --tags; git tag --list "v1.3.0*"`): a tag is never reused. The base must
not be lower than any published release of a lower-maturity channel for the same work.

## 1. Branch is ready

- [ ] Working on the channel's branch, up to date with `origin` (`git switch <branch>; git pull --ff-only`).
- [ ] For Beta and Stable: the promotion pull request was authorized and merged (BRANCHING-STRATEGY.md).
- [ ] For Stable: every hotfix on `main` is already in `beta` (`git merge-base --is-ancestor origin/main origin/beta`).
- [ ] The branch contains the channel-aware `.github/workflows/release.yml` (it calls `Resolve-ReleaseChannel.ps1`).
      A branch with the older workflow would publish any tag as GitHub Latest.

## 2. Version

```powershell
.\scripts\Set-ReleaseVersion.ps1 -Version 1.3.0-beta.1
```

- [ ] `Directory.Build.props`: `Version` 1.3.0-beta.1, `AssemblyVersion` and `FileVersion` 1.3.0.0 (the script sets all
      three and refuses a version that does not belong on the current branch).

## 3. Notes

- [ ] `CHANGELOG.md`: move `[Unreleased]` items into `## [1.3.0-beta.1] - YYYY-MM-DD`. Prereleases say what is being
      tested and what is not hardware-accepted. Experimental features stay "opt-in" and "not hardware-accepted" until
      their HW items pass (REL-005).
- [ ] Stable only: README / wiki "latest stable release" lines, download links and `TODO.md` shipped checklist.
      Prereleases do not change the README's Stable download.
- [ ] `docs/TODO/20-RELEASE-READINESS.md`: a short record for this release (version, content, updater reachability).

## 4. Validate locally

```powershell
dotnet restore .\MetaQuestTrayTool.sln -r win-x64 --locked-mode
dotnet build .\MetaQuestTrayTool.sln -c Debug --no-restore
dotnet test  .\MetaQuestTrayTool.sln -c Debug --no-restore --no-build
dotnet build .\MetaQuestTrayTool.sln -c Release --no-restore
dotnet test  .\MetaQuestTrayTool.sln -c Release --no-restore --no-build
dotnet list .\MetaQuestTrayTool.sln package --vulnerable --include-transitive
.\scripts\build-installer.ps1      # development installer: dist\MetaQuestTrayTool-Setup-<version>-dev.exe
git diff --check
```

- [ ] Zero build warnings and errors in Debug and Release; all tests pass; no vulnerable packages.
- [ ] The development installer installs over the previous release and keeps settings and profiles.

## 5. Commit and push the branch

- [ ] Commit the version and notes (`release: prepare MetaQuestTrayTool v1.3.0-beta.1`), push the branch.
- [ ] CI and CodeQL pass on that commit.

## 6. Tag (owner authorization required)

```powershell
git tag v1.3.0-beta.1          # on the commit pushed in step 5
git push origin v1.3.0-beta.1
```

## 7. Release workflow (runs on the tag push)

The workflow refuses and publishes nothing if any check fails. It verifies:

- the tag is `vX.Y.Z`, `vX.Y.Z-beta.N` or `vX.Y.Z-experimental.N` (`scripts/Resolve-ReleaseChannel.ps1`);
- the tagged commit is reachable from `origin/main` (Stable), `origin/beta` (Beta) or `origin/experimental`
  (Experimental) — tags have no branch of their own;
- `Directory.Build.props` matches the tag, and CHANGELOG.md has its section;
- no GitHub release exists for the tag yet;
- tests, coverage floor and vulnerable-package check pass on the tagged commit;
- the official installer (`build-installer.ps1 -OfficialRelease`) and both executables report exactly the version
  (no `+dev`), and the checksum file matches.

It then publishes `MetaQuestTrayTool-Setup-<version>.exe` and its `.sha256.txt`:

| Channel | `prerelease` | `make_latest` | Afterwards it checks |
| --- | --- | --- | --- |
| Stable | false | true | GitHub Latest is this tag |
| Beta / Experimental | true | false | GitHub Latest did not change |

A manual run (**Actions → Release → Run workflow**) takes an existing tag; start it from the channel's branch so the
channel-aware workflow file is used. It never creates or moves tags.

## 8. After publishing

- [ ] The release page shows the right channel in its title and, for prereleases, the "prerelease — not for ordinary
      users" note. `https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest` still shows the newest Stable.
- [ ] Stable: run REL-003 / HW-015 (update in-app from the previous release). Prereleases: HW-033 steps for that
      channel.
- [ ] Stable: merge `main` → `beta` → `experimental` if the release commit is not there yet.
- [ ] Record the result in `docs/TODO/20-RELEASE-READINESS.md`.

## If something goes wrong

See "Recovery" in [BRANCHING-STRATEGY.md](BRANCHING-STRATEGY.md). Never delete or move a published tag, never edit a
published installer, and never mark a prerelease as Latest.
