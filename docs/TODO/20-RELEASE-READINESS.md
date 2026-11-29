# 20 — Release readiness

Releases are the developer's decision.

## v1.2.2 release (2026-11-29, developer-authorized)

| Item | Value |
| --- | --- |
| Version | `Version 1.2.2`, `AssemblyVersion` / `FileVersion` `1.2.2.0`; tag `v1.2.2`; asset `MetaQuestTrayTool-Setup-1.2.2.exe` plus its `.sha256.txt` sidecar |
| Content | REL-008 (Setup closes every `adb.exe`), watchdog slow-step logging at information level, HW-031 recorded |
| Updaters | v1.1.37, v1.2.0-beta.1 and v1.2.1 accept the numeric tag and asset name; 1.2.2 is newer than each |

## v1.2.1 release (2026-11-29, developer-authorized)

| Item | Value |
| --- | --- |
| Version | `Directory.Build.props` `Version 1.2.1`, `AssemblyVersion` / `FileVersion` `1.2.1.0`; tag `v1.2.1`; asset `MetaQuestTrayTool-Setup-1.2.1.exe` plus its `.sha256.txt` sidecar |
| REL-002 checklist | Items 1–5 done in this release. Item 6 (in-app update from an installed beta.1, REL-003 / HW-015) not run; `NumericReleasePolicyTests` cover the v1.1.37 and beta.1 rules |
| Release blockers found during preparation | EXIT-004: Exit hung while the session helper ran (pipe deadlock), fixed with EXIT-005 as a backstop. WIN-001 / INST-001 and EXIT-004 are confirmed by automated tests; HW-029 and HW-031 confirm them in the running app |
| Known issues shipped | See CHANGELOG 1.2.1 "Known issues" (OculusDebugToolCLI `0xC0000409` on Meta Horizon Link 210, downgrade limitation, unsigned installer, experimental features opt-in) |

## State on 2026-11-25 (before v1.2.1)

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
- **Priority / Status:** P1 · IMPLEMENTED in v1.2.1 (2026-11-29); end-to-end in-app update (item 6, REL-003 / HW-015) still to run
- **Released behavior, re-read from tag `v1.2.0-beta.1` (`81f2d88`) in Phase 2:**
  - `CheckLatestAsync` reads `/releases/latest`. A release marked prerelease, or a tag with a suffix, is treated as **"up to date"** (it returns the current version; it does not show an error, as an earlier version of this item said).
  - Otherwise the tag must match `^v\d+\.\d+\.\d+$`; the installed `1.2.0-beta.1` parses as `1.2.0`, and an update is offered only when the published number is greater.
  - The asset must be exactly `MetaQuestTrayTool-Setup-{Major}.{Minor}.{Build}.exe` under `https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/{tag}/`, with a GitHub `sha256:` digest and a size.

  | Next public tag | What beta.1's updater does |
  | --- | --- |
  | `v1.2.0-beta.2` or any suffixed tag | "You are on the latest version". Manual download needed. |
  | `v1.2.0` | "You are on the latest version" (1.2.0 is not greater than 1.2.0). |
  | **`v1.2.1`** (chosen) | Offered and installed, if the checklist below holds. |
- **v1.2.1 publishing checklist (for the release task, not done here):**
  1. `Directory.Build.props`: `Version` `1.2.1`, `AssemblyVersion`/`FileVersion` `1.2.1.0`; installer `MyAppVersion` `1.2.1`; `CHANGELOG.md` `[Unreleased]` → `[1.2.1] - <date>`.
  2. Tag exactly `v1.2.1` (no suffix, lower-case `v`).
  3. GitHub release **not** marked prerelease and marked **latest** (beta.1 reads `/releases/latest` and skips prereleases).
  4. Asset named exactly `MetaQuestTrayTool-Setup-1.2.1.exe`, uploaded to that release so GitHub records its `digest` (`sha256:`) and size; no second asset with a similar name.
  5. Release notes: the v1.1.37 updater (read from tag `v1.1.37`: same `^v\d+\.\d+\.\d+$` tag rule, same `Setup-{X.Y.Z}.exe` name, digest required) and the beta.1 updater both accept this release, so both can update in-app; experimental features remain opt-in and hardware-unverified (REL-005).
  6. REL-003 / HW-015: install beta.1, then update in-app to the candidate published to a draft or a fork.
- **Tests:** `NumericReleasePolicyTests` model the released beta.1 rules and assert the current updater offers v1.2.1 to beta.1 and expects the same asset name; release candidates and malformed tags are still handled.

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

### REL-007 · Installer integrity versus authenticity
- **Priority / Status:** P2 · DOCUMENTED (review 2026-11-28); signing still SEC-005
- **Finding:** The updater checks the asset name derived from the tag, the exact release-download path on github.com (HTTPS, default port, no query), the size from release metadata (and the HTTP Content-Length when present), and SHA-256 against the GitHub-provided asset `digest`; it writes to a private temp directory with `FileMode.CreateNew`, deletes a partial or mismatched file, and re-verifies and locks the file until launch. Redirects to GitHub's download host are followed by HttpClient; the hash, not the redirect host, is what is trusted.
- **Limitation:** the digest and the file come from the same GitHub release, so this proves the download matches what was uploaded, not who uploaded it. A compromised GitHub account or release could ship a matching hash. Installers are not Authenticode-signed (SEC-005, blocked on budget); the updater does not claim a signature.
- **Possible improvement (not implemented):** publish a detached signature or a hash in a second channel the attacker would also need to control, and verify it before launch.

### REL-008 · Setup closes every adb.exe before install / uninstall
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · shipped in v1.2.2 · HW pending
- **Report (2026-11-29):** installing v1.2.1 by hand over an existing copy stopped with "DeleteFile failed; code 5. Access is denied." on `C:\Program Files\Meta Quest Tray Tool\platform-tools\adb.exe`.
- **Root cause:** the tray leaves its ADB server running after sessions and at exit (v1.1.37 design). Setup closed only the tray: the original fix (`3aad55c`, Aug 12: `adb kill-server` plus `taskkill /IM adb.exe /F` in `PrepareToInstall` and uninstall) was removed in `ca6b72a` (v1.1.20) so Setup would not end other tools' ADB, and nothing replaced it. In-app updates were unaffected: `AdbService.KillServerForUpdate` ends the tray's own `adb.exe` before starting Setup.
- **Correction (developer decision):** `CloseAllAdb()` force-closes **every** `adb.exe` (`taskkill /IM adb.exe /F`, then 500 ms) after the tray is closed in `PrepareToInstall` and in uninstall; `adb.exe` is back in `CloseApplicationsFilter` as a backstop. Other tools' ADB servers end too and restart when next used. No `adb kill-server` step: Inno's `Exec` cannot time out, and a wedged server could stall Setup.
- **Tests:** `InstallerScriptTests` read the script: every adb.exe is force-closed, install closes the tray then ADB, uninstall closes ADB, the Restart Manager filter lists the tray, the overlay and adb.exe, and Setup never waits on an ADB command. The script compiles with ISCC.
- **Acceptance:** with the tray's ADB server running (connect a headset, exit the tray), run the next Setup by hand: it completes without the access-denied prompt.

