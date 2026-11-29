# Release checklist

The procedure every release follows, for the owner and for coding agents. Policy:
[RELEASE-CHANNELS.md](RELEASE-CHANNELS.md) · branches and README banners: [BRANCHING-STRATEGY.md](BRANCHING-STRATEGY.md) ·
updater: [UPDATE-SYSTEM.md](UPDATE-SYSTEM.md) · per-release records: [TODO/20-RELEASE-READINESS.md](TODO/20-RELEASE-READINESS.md).

**Publishing any channel requires all ten:**

1. the correct branch, 2. the correct version, 3. an optimized Release build, 4. complete automated validation,
5. the correct installer, 6. the correct checksum, 7. accurate release notes, 8. the correct GitHub classification
(Stable = Latest, prereleases never Latest), 9. confirmation that the updater can discover the release, and
**10. the owner's explicit authorization for that exact version and channel.**

**Stop rule for agents:** steps 0–5 may be done when asked to prepare a release. Steps 6–8 (tag, push the tag,
publish) need the owner's explicit authorization for that exact version and channel in the current conversation.
"Prepare", "get ready" or "build" is not authorization to publish.

## 0. Decide the channel and version

| Releasing | Branch | Version | Example |
| --- | --- | --- | --- |
| Stable | `main` | `X.Y.Z`, higher than the last Stable | `1.2.3`, `1.3.0` |
| Beta | `beta` | `X.Y.Z-beta.N`, N = previous Beta of this base + 1 | `1.3.0-beta.1` |
| Experimental | `experimental` | `X.Y.Z-experimental.N`, N = previous + 1 | `1.3.0-experimental.1` |

```powershell
git fetch --tags origin
git tag --list "v1.3.0*"          # a tag is never reused
```

The base must not be lower than a published release of a lower-maturity channel for the same work.

## 1. Branch is ready

```powershell
git switch beta                   # main / beta / experimental
git pull --ff-only
git status                        # must be clean
.\scripts\Test-BranchReadme.ps1 -Branch beta
```

- [ ] For Beta and Stable: the promotion pull request was authorized and merged, and the README banner is the target
      branch's own (BRANCHING-STRATEGY.md).
- [ ] For Stable: every hotfix on `main` is already in `beta`: `git merge-base --is-ancestor origin/main origin/beta`.
- [ ] The branch has the current release tooling: `.github/workflows/release.yml` calls `Resolve-ReleaseChannel.ps1`
      and `New-ReleaseNotes.ps1`, and `scripts/build-installer.ps1` takes `-Channel`.

## 2. Version

```powershell
.\scripts\Set-ReleaseVersion.ps1 -Version 1.3.0-beta.1
```

- [ ] `Directory.Build.props`: `Version` 1.3.0-beta.1, `AssemblyVersion` and `FileVersion` 1.3.0.0 (the script sets all
      three and refuses a version whose channel does not belong to the current branch).

## 3. Notes

- [ ] `CHANGELOG.md`: move the `[Unreleased]` items that are in this commit into `## [1.3.0-beta.1] - YYYY-MM-DD`.
      Beta and Experimental sections need a `### Known issues` heading (unfinished work, open problems, pending HW
      items; "None known." if empty). Never call an untested feature validated (REL-005).
- [ ] Check the generated notes exactly as they will be published and shown by Setup:

  ```powershell
  .\scripts\New-ReleaseNotes.ps1 -Version 1.3.0-beta.1 -Format Markdown
  .\scripts\New-ReleaseNotes.ps1 -Version 1.3.0-beta.1 -Format PlainText
  ```

- [ ] README "Release channels" table and [docs/channels/](channels/): Stable releases update the Stable row and download
      links; the first Beta / Experimental release replaces "Not yet available" with a link to that release's page.
      Never link a release before it exists.
- [ ] `docs/TODO/20-RELEASE-READINESS.md`: a short record for this release (version, content, updater reachability).

## 4. Validate locally

```powershell
dotnet restore .\MetaQuestTrayTool.sln -r win-x64 --locked-mode
dotnet build .\MetaQuestTrayTool.sln -c Debug --no-restore
dotnet test  .\MetaQuestTrayTool.sln -c Debug --no-restore --no-build
dotnet build .\MetaQuestTrayTool.sln -c Release --no-restore
dotnet test  .\MetaQuestTrayTool.sln -c Release --no-restore --no-build
dotnet list .\MetaQuestTrayTool.sln package --vulnerable --include-transitive
.\scripts\build-installer.ps1 -Channel Beta -PlanOnly     # what the official build will produce
.\scripts\build-installer.ps1                             # development installer of this version
git diff --check
```

- [ ] Zero build warnings and errors in Debug and Release; all tests pass; no vulnerable packages.
- [ ] The development installer (`dist\development\MetaQuestTrayTool-Setup-1.3.0-beta.1-dev.exe`) shows
      "(Beta)" and the prerelease notice, installs over the previous release and keeps settings and profiles.

## 5. Commit and push the branch

```powershell
git commit -am "release: prepare MetaQuestTrayTool v1.3.0-beta.1"
git push
```

- [ ] CI (including the README banner check) and CodeQL pass on that commit.

## 6. Tag (owner authorization required)

```powershell
git tag v1.3.0-beta.1          # on the commit pushed in step 5
git push origin v1.3.0-beta.1
```

## 7. Release workflow (runs on the tag push)

It refuses, and publishes nothing, if any check fails:

1. **validate** — the tag is `vX.Y.Z`, `vX.Y.Z-beta.N` or `vX.Y.Z-experimental.N`; the commit is reachable from
   `origin/main`, `origin/beta` or `origin/experimental` respectively; `Directory.Build.props` matches; the CHANGELOG
   section exists (with Known issues for prereleases); no release exists for the tag.
2. **build** (read-only token) — tests, coverage floor, vulnerable-package check, then the one shared packaging script:

   | Channel | Command | Output |
   | --- | --- | --- |
   | Stable | `.\scripts\build-installer.ps1 -Channel Stable -OfficialRelease` | `dist\stable\MetaQuestTrayTool-Setup-1.3.0.exe` + `.sha256.txt` |
   | Beta | `.\scripts\build-installer.ps1 -Channel Beta -OfficialRelease` | `dist\beta\MetaQuestTrayTool-Setup-1.3.0-beta.1.exe` + `.sha256.txt` |
   | Experimental | `.\scripts\build-installer.ps1 -Channel Experimental -OfficialRelease` | `dist\experimental\MetaQuestTrayTool-Setup-1.3.0-experimental.1.exe` + `.sha256.txt` |

   The script itself refuses another branch, a dirty tree, a version that is not `Directory.Build.props`, or a Debug
   build; it checks that the tray and overlay report exactly the version and that no symbols ship. The workflow
   then checks the checksum and the product versions again and writes the release notes with `New-ReleaseNotes.ps1`.
3. **publish** (`contents: write`) — creates a **draft** with exactly the two assets, verifies them on GitHub (names,
   upload state, sizes, GitHub digest = local SHA-256), then publishes:

   | Channel | `prerelease` | `make_latest` | Afterwards it checks |
   | --- | --- | --- | --- |
   | Stable | false | true | GitHub Latest is this tag |
   | Beta / Experimental | true | false | GitHub Latest did not change |

   and that the public release list (what the updater reads) shows the release with both assets.

A manual run (**Actions → Release → Run workflow**) takes an existing tag; start it from the channel's branch. It never
creates or moves tags. If a run stops after creating the draft, the draft stays invisible to users and updaters;
review it, delete it by hand and run the workflow again.

## 8. After publishing

- [ ] The release page shows the channel in its title; prereleases show "Pre-release" and the "not for ordinary users"
      notice. `https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest` still shows the newest Stable.
- [ ] The updater discovers it. Stable: an install of the previous Stable release is offered it by **Check for updates**
      (REL-003 / HW-015). Beta / Experimental: a build with the Update channel selector, set to that channel, is
      offered it by **Check now** (HW-033 in `docs/research/HARDWARE-ACCEPTANCE.md` on `experimental`).
- [ ] Stable: merge `main` → `beta` → `experimental` (restore each branch's README banner).
- [ ] Record the result in `docs/TODO/20-RELEASE-READINESS.md`.

## If something goes wrong

See "Recovery" in [BRANCHING-STRATEGY.md](BRANCHING-STRATEGY.md). Never delete or move a published tag, never edit a
published installer, and never mark a prerelease as Latest.
