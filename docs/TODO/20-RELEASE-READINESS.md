# 20 — Release readiness

Releases are the developer's decision. This audit did not change the version, create tags, build an installer for publishing, or publish anything.

## State on 2026-11-25

| Item | Value |
| --- | --- |
| Published | `v1.2.0-beta.1` (tag → `81f2d88`), marked as GitHub's latest release |
| Previous stable | `v1.1.37` |
| `Directory.Build.props` | `Version 1.2.0-beta.1`, `AssemblyVersion/FileVersion 1.2.0.0` (numeric, as Windows requires) |
| Installer | Inno Setup, `OutputBaseFilename=MetaQuestTrayTool-Setup-{version}`, closes `MetaQuestTrayTool.Overlay.exe` before replacing files |
| CI | locked restore, Release build, tests with coverage, coverage floor, vulnerable-package check, self-contained publish smoke (checks `adb.exe` is present) |
| Unreleased fixes on `main` | Updater beta-tag handling (`6cdc3ee`), beta installer trust (`ec2336e`), UI/theme (`b744f3c`), restoration and thermal fixes (`a317f2a`), thermal disclosure (`4ea614f`), import hardening (`18a2ec0`) |

---

### REL-001 · Updater accepts the beta installer name
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · **Commit:** `ec2336e`
- **Description:** See AUD-004. Needs HW-015 before the next release.

### REL-002 · Released beta.1 updater cannot reach the next 1.2.0 build
- **Priority / Status:** P1 · BLOCKED (developer decision)
- **Description:** Read from tag `v1.2.0-beta.1` (`81f2d88`):
  - `CheckLatestAsync` rejects any tag that is not exactly `vX.Y.Z` ("invalid version tag").
  - It parses its own version `1.2.0-beta.1` as `1.2.0` and offers an update only when `LatestVersion > CurrentVersion`.
  - It downloads only `MetaQuestTrayTool-Setup-{Major}.{Minor}.{Build}.exe`.

  So for beta.1 users:

  | Next public tag | What beta.1's updater does |
  | --- | --- |
  | `v1.2.0-beta.2` | Error: invalid version tag. Manual download needed. |
  | `v1.2.0` | "You are on the latest version" (1.2.0 is not greater than 1.2.0). Manual download needed. |
  | `v1.2.1` or later (stable tag) | Offered and installed. Asset `MetaQuestTrayTool-Setup-1.2.1.exe` matches the old rule. |
- **Recommendation:** If beta.1 users should update in-app, publish the next stable as `v1.2.1` or later. If the next public build must be `v1.2.0` or `v1.2.0-beta.2`, say clearly in the release notes, README, and announcement that beta.1 users must download it manually.
- **Acceptance:** Release notes state which path applies; REL-003 performed from an installed beta.1.

### REL-003 · Updater end-to-end test before release
- **Priority / Status:** P1 · PLANNED (manual)
- **Description:** Install the previous public installer, publish the candidate to a draft or test repository fork, and run the in-app update. Confirm download, SHA-256 check, installer launch, and restart. Covers HW-015.

### REL-004 · Version and changelog consistency check in CI
- **Priority / Status:** P3 · PLANNED
- **Description:** Fail the release workflow if the tag, `Directory.Build.props` `Version`, the installer `MyAppVersion`, and the top `CHANGELOG.md` release heading disagree. `scripts/Extract-Changelog.ps1` already parses the changelog.

### REL-005 · Release notes discipline
- **Priority / Status:** P2 · PLANNED
- **Description:** Every experimental feature in release notes keeps "opt-in" and "not hardware-accepted" until GPU-011/HW-005 and HW-008 pass. Library-only integrations (ALVR, Pyrowave) are not listed as features.

### REL-006 · Prerelease channel setting
- **Priority / Status:** P4 · PLANNED
- **Description:** Today the updater follows `/releases/latest` only. If betas will again be published as GitHub prereleases, add an opt-in "include prereleases" setting that reads `/releases` and filters by `IsReleaseTag`; keep stable-only as the default.
