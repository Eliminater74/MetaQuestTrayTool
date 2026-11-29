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
| `experimental` | CI (locked restore, build, all tests, coverage floor, vulnerable-package check, publish smoke) and CodeQL pass |
| `beta` | The above; feature complete and reviewed; documentation and CHANGELOG `[Unreleased]` updated; owner authorization |
| `main` | The above; Beta validated by the community or the owner; hardware acceptance items for the promoted features run or explicitly accepted as pending by the owner; owner authorization |

CI and CodeQL run on pushes and pull requests for all three branches (`.github/workflows/ci.yml`,
`.github/workflows/codeql.yml`). CodeQL's weekly schedule runs on `main` only, because GitHub runs scheduled
workflows on the default branch; `beta` and `experimental` are scanned on every push and pull request.

**Workflow files travel with the branch.** A push, pull request or tag runs the workflow files of that commit.
Until the channel-aware workflows are promoted to `beta` and `main`, those branches still run the previous versions
(CI and CodeQL only for `main`, and a release workflow that would publish any tag as Latest). Do not tag a Beta or
Stable release from a commit that does not contain the channel-aware `release.yml`.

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
