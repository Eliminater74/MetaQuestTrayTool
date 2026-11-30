# Branching strategy

Authoritative branch and promotion rules. Channels, versions and tags: [RELEASE-CHANNELS.md](RELEASE-CHANNELS.md).
Publishing: [RELEASE-CHECKLIST.md](RELEASE-CHECKLIST.md).

## Permanent branches

| Branch | Channel | Purpose |
| --- | --- | --- |
| `main` | Stable | Production-ready code and authorized Stable releases. GitHub default branch. |
| `beta` | Beta | Completed features undergoing broader validation. |
| `experimental` | Experimental | Active development and early implementations. |

All three are permanent: they are never deleted, renamed, force-pushed or rewritten. `main` keeps its name so
existing links, workflows and installed updaters keep working. `main-backup` (v1.1.35) is a historical branch and is
left as it is.

### How the branches were established (2026-11-29)

| Branch | Created from | Contents |
| --- | --- | --- |
| `main` | unchanged | `1f24c53`, the published v1.2.2 Stable release |
| `beta` | `origin/main` at `1f24c53` | identical to v1.2.2; nothing was promoted to establish it |
| `experimental` | local `main` at `d23c21b` | v1.2.2 + the unpublished PCVR Display Management (monitor sleep) commits `6e05ebf`, `d23c21b` + the release-channel work |

The monitor-sleep work (WIN-009, HW-032 pending) is therefore on `experimental` only. The local `main` was moved
back to `origin/main` after `experimental` held those commits, so a plain `git push` from `main` cannot publish them.

The channel-aware release tooling and workflows were then promoted on their own (REL-011, owner-authorized):
pull request [#33](https://github.com/Eliminater74/MetaQuestTrayTool/pull/33) carried `c9faaa1` and `92042e0` as
`ce477a1` and `1a7c007` into `main` (merge `47861fb`), and `main` was merged forward into `beta` (`dac8aa4`) and
`experimental` (`0512be8`). All three branches now run the same channel-aware CI, CodeQL and Release workflows.

The three-channel packaging pipeline followed the same way (REL-013): pull request
[#34](https://github.com/Eliminater74/MetaQuestTrayTool/pull/34) carried `90d34fe` as `625b8a6`, plus the Stable README
banner, into `main` (merge `ec89e68`), then `main` was merged forward into `beta` and `experimental`. The shared
release documentation was promoted with it (owner-authorized, documentation only).

## Development flow

```
feature/* or fix/*  →  experimental  →  beta  →  main
                         (develop)      (validate)  (release)
hotfix/*  (from main) →  main  →  merged forward into beta and experimental
```

1. **New work starts from `experimental`.** Create `feature/<name>` or `fix/<name>` from `experimental` for anything
   larger than a small commit, open a pull request into `experimental`, and merge when CI and CodeQL pass. Small
   changes may be committed to `experimental` directly.
2. **Promote to Beta** only with the owner's authorization, once a feature is complete and reviewed: open a pull
   request `experimental` → `beta` (or a promotion branch that carries only the approved commits, when
   `experimental` also holds unfinished work), merge it with a merge commit after CI and CodeQL pass.
3. **Promote to Stable** only with the owner's authorization, once the Beta has been validated (automated tests,
   the relevant hardware acceptance items, no open regressions): pull request `beta` → `main`, merge commit.
4. **Release** only with the owner's authorization: set the version, tag the commit on the channel's branch, push the
   tag ([RELEASE-CHECKLIST.md](RELEASE-CHECKLIST.md)).

Rules:

- Use merge commits for promotions (`--no-ff`); do not squash or rebase promoted history, so the same commits exist on
  every branch and later promotions merge cleanly.
- Never commit unreleased work directly to `main` or `beta`; they only receive promotions and hotfixes.
- No automation merges or promotes. Branch pushes and merges never publish releases or create tags.
- Feature branches are temporary; delete them after they are merged.
- Dependabot opens pull requests against `main` (its default). Merge security updates into `main` like a hotfix and
  carry them forward; other dependency updates may instead be retargeted to `experimental`.

### Partial promotion

When `experimental` holds both finished and unfinished work, promote only the finished part:

```powershell
git switch -c promote/<feature> origin/beta
git cherry-pick -x <commit>...        # or merge a feature branch that was based on beta
# pull request promote/<feature> → beta
```

Record in the pull request which `experimental` commits it carries. When those commits later reach `experimental`'s
own promotion, Git sees the cherry-picked changes as already applied.

## Stable hotfixes

1. `git switch -c hotfix/<name> origin/main`
2. Fix, add tests, pull request `hotfix/<name>` → `main`. Merge with the owner's authorization after CI and CodeQL pass.
3. If the owner authorizes a hotfix release: set the next patch version (`1.2.3`) on `main` and tag it
   ([RELEASE-CHECKLIST.md](RELEASE-CHECKLIST.md)).
4. **Carry the fix forward immediately**, so a later promotion cannot drop it:

   ```powershell
   git switch beta;         git pull; git merge --no-ff origin/main   # main → beta
   git switch experimental; git pull; git merge --no-ff origin/beta   # beta → experimental
   ```

   Resolve conflicts on `beta` and `experimental`, never by changing `main`. If the fix does not apply to newer code,
   still merge (resolving the conflict in favor of the newer code) so Git records that `main` is contained.
5. Before any promotion into `main`, confirm `git merge-base --is-ancestor origin/main origin/beta` succeeds, i.e.
   every Stable fix is already in Beta.

## Validation gates

| Into | Required |
| --- | --- |
| `experimental` | CI (locked restore, build, all tests, coverage floor with every `src` project measured, vulnerable-package check, publish smoke) and CodeQL pass |
| `beta` | The above; feature complete and reviewed; documentation and CHANGELOG `[Unreleased]` updated; owner authorization |
| `main` | The above; Beta validated by the community or the owner; hardware acceptance items for the promoted features run or explicitly accepted as pending by the owner; owner authorization |

CI and CodeQL run on pushes and pull requests for all three branches (`.github/workflows/ci.yml`,
`.github/workflows/codeql.yml`). CodeQL's weekly schedule runs on `main` only, because GitHub runs scheduled
workflows on the default branch; `beta` and `experimental` are scanned on every push and pull request.

**Workflow files travel with the branch.** A push, pull request or tag runs the workflow files of that commit, so a
release is governed by the `release.yml` and scripts in its own tagged commit. Before tagging, check that the commit
contains the current release tooling (RELEASE-CHECKLIST.md step 1). Release infrastructure (workflows, `scripts/`,
`installer/`, `Directory.Build.props`) is kept in commits of its own, separate from application features, so it can
be promoted to `beta` and `main` without promoting unfinished features.

## Shared and branch-specific documentation

Release and contributor documentation is **identical on all three branches**, so a merge in either direction never
conflicts on it. Where it describes something that exists only on one branch (today: the update-channel selector and
the channel-aware updater on `experimental`), it says so explicitly. Shared files:

`CLAUDE.md`, `CONTRIBUTING.md`, `installer/README.md`, `docs/RELEASE-CHANNELS.md`, `docs/BRANCHING-STRATEGY.md`,
`docs/RELEASE-CHECKLIST.md`, `docs/UPDATE-SYSTEM.md`, `docs/SECURITY.md`, `docs/channels/*.md`, `docs/TODO/README.md`,
`docs/wiki/Getting-Started.md`, `docs/wiki/Shell-and-Tray.md`.

**Branch-specific** files describe only what that branch contains: `README.md` (banner, features, downloads),
`CHANGELOG.md` (that branch's `[Unreleased]` work), `docs/README.md`, `docs/TODO/*` other than its README,
`TODO.md`, `ROADMAP.md`, feature investigations and the wiki pages of unpromoted features. When a feature is
promoted, its documentation moves with it and the shared files drop the "only on `experimental`" notes.

Owner-authorized documentation-only changes to `main` may be committed directly and carried forward like a hotfix;
CI, including the README banner check, runs on the push.

## The README on each branch

`README.md` is shared, except for a short banner at the top that names the branch and its channel:

```markdown
<!-- release-channel-banner: experimental -->
> **You are on the `experimental` branch — the Experimental channel.** …
<!-- /release-channel-banner -->
```

`main` carries the Stable banner, `beta` the Beta banner, `experimental` the Experimental banner; each links to its
page in [docs/channels/](channels/). CI (`scripts/Test-BranchReadme.ps1`) fails a push to, or a pull request into, a
permanent branch whose README names another branch. A promotion merges the source README, so **after merging
`experimental` → `beta` or `beta` → `main`, put the target branch's banner back** before opening or merging the
pull request (the banner texts are in [channels/README-BANNERS.md](channels/README-BANNERS.md)). A hotfix carried
forward (`main` → `beta` → `experimental`) keeps each branch's own banner the same way.

## Branch protection (recommendation, not applied)

There are no branch protection rules or rulesets on the repository today (checked 2026-11-29). Recommended, for the
owner to decide:

- `main` and `beta`: require a pull request, require the CI and CodeQL checks, block force-pushes and deletion.
- `experimental`: block force-pushes and deletion.
- Tags `v*`: a tag ruleset that restricts creation to the owner and blocks updates and deletion, so a published tag
  cannot be moved.

## Recovery

| Problem | Fix |
| --- | --- |
| A commit landed on `main` or `beta` by mistake (not released) | `git revert` it on that branch (never rewrite history); re-apply it on `experimental` if it belongs there |
| A promotion merged too much | Revert the merge commit on the target branch (`git revert -m 1 <merge>`); before promoting the same work again, revert that revert |
| A prerelease became GitHub Latest | On GitHub, set the newest Stable release as Latest, then mark the prerelease as a prerelease; check `/releases/latest` |
| A wrong release was published | Do not delete or re-tag it. Mark it as a prerelease (so no updater offers it to Stable users) and publish a corrected, higher version |
| A Stable fix is missing from `beta` / `experimental` | Merge `main` → `beta` → `experimental` as in "Stable hotfixes" |
