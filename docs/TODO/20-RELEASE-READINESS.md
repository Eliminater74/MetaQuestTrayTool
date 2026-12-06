# 20 — Release readiness

Releases are the developer's decision. Since 2026-11-29 every release follows the three-tier system:
[RELEASE-CHANNELS.md](../RELEASE-CHANNELS.md) (policy), [BRANCHING-STRATEGY.md](../BRANCHING-STRATEGY.md) (branches),
[RELEASE-CHECKLIST.md](../RELEASE-CHECKLIST.md) (procedure), [UPDATE-SYSTEM.md](../UPDATE-SYSTEM.md) (updater).

## v1.3.0-experimental.1 release (2026-11-29, owner-authorized) — first Experimental release

| Item | Value |
| --- | --- |
| Release | [https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.3.0-experimental.1](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.3.0-experimental.1) — GitHub prerelease, not a draft, published 2026-11-30 02:52 UTC; release id 462859881 |
| Version and commit | `Version 1.3.0-experimental.1`, `AssemblyVersion` / `FileVersion` `1.3.0.0`; release commit `4414219` on `experimental`; annotated tag `v1.3.0-experimental.1` (tag object `27efad9`) → `4414219` |
| Assets | `MetaQuestTrayTool-Setup-1.3.0-experimental.1.exe`, 79,707,558 bytes, SHA-256 `e509b77cc3e33898c59e9c550a56ced75f92a7ed2d32c0439473e8b7c1d9789e` (checksum file and GitHub digest agree); `MetaQuestTrayTool-Setup-1.3.0-experimental.1.exe.sha256.txt`, 116 bytes |
| Installer metadata | product version `1.3.0-experimental.1` (no `+dev`), file version `1.3.0.0`; the workflow checked the tray and overlay report exactly `1.3.0-experimental.1` |
| Pre-release checks | CI and CodeQL passed on `4414219` (runs 46326758580, 46326758544); local Debug / Release 0 warnings, 1366 / 1366 tests, coverage 30.01 %, no vulnerable packages; development installer of `4414219` built and inspected (no PDBs, What's new with Known issues) |
| Release workflow | First run [46327147654](https://github.com/Eliminater74/MetaQuestTrayTool/actions/runs/46327147654) (tag push): validate and build passed, **publish failed** in its draft pre-check (quoted `jq` filter mangled by pwsh on Linux) before creating anything — no draft, no release, Latest unchanged. Fixed in `c19072e` (CI 46342729700 and CodeQL 46342729701 passed), then a manual run of the fixed workflow from `experimental` for the existing tag: [46343135785](https://github.com/Eliminater74/MetaQuestTrayTool/actions/runs/46343135785) — validate, build and publish passed; draft created, assets verified on GitHub, published as prerelease with `make_latest false`; Latest still v1.2.2; release visible in the public list with both assets. The tag was not moved |
| Public verification (2026-11-29) | Unauthenticated API: prerelease, not draft, two uploaded assets, notes with the version, prerelease notice and Known issues (HW-032, HW-033). Installer downloaded to a separate folder (not run): size, SHA-256, checksum file and GitHub digest match; version resource as above |
| Live discovery (simulated, new updater code against the public API, nothing installed) | 62 releases read, 16 valid. Installed 1.2.2: Stable → up to date; Beta → up to date; Experimental → **offers v1.3.0-experimental.1** with the right installer and checksum, and the updater's own download verified it end to end. Installed 1.3.0-experimental.1: Experimental → up to date (equal); Stable and Beta → installed build newer than the channel, nothing offered (no downgrade); installing it with Stable selected is refused |
| Installed updaters | GitHub Latest is v1.2.2: the v1.2.2 updater sees nothing newer; v1.2.1 is offered v1.2.2; the v1.1.37 / v1.2.0-beta.1 rule accepts only the numeric Latest tag — none of them can see the prerelease |
| Not yet tested | An in-app install of a published release, and an Experimental-to-Experimental update (needs v1.3.0-experimental.2): HW-033 |

## Three-tier release channels (2026-11-29, on `experimental`, not released)

| Item | Value |
| --- | --- |
| Branches | `main` = Stable (unchanged, `1f24c53` = v1.2.2, still the default branch), `beta` = Beta (created from `1f24c53`), `experimental` = Experimental (v1.2.2 + PCVR Display Management `6e05ebf`/`d23c21b` + this work) |
| Tags | `vX.Y.Z`, `vX.Y.Z-beta.N`, `vX.Y.Z-experimental.N`; nothing else is a release |
| GitHub Latest | Stable only; prereleases are published with `prerelease: true`, `make_latest: false` and checked afterwards |
| In-app | Tray Tool → Update channel (Stable default); cumulative eligibility; no downgrade; PCVR-session guard; pre-update settings backup |
| Installed updaters | v1.1.37, v1.2.0-beta.1, v1.2.1, v1.2.2 read only `/releases/latest` and therefore see only Stable releases; they get the selector with the next Stable release |
| Version | unchanged: `1.2.2` (`1.2.2+dev` in development builds) |
| Promoted | REL-011: release tooling and workflows on `main` (PR #33, merge `47861fb`), `beta` (`dac8aa4`) and `experimental` (`0512be8`) |
| Promoted | REL-013: three-channel packaging pipeline on `main` (PR #34, merge `ec89e68`), release documentation on `main` (`4775c84`), carried forward to `beta` (`311da84`, Beta banner) and `experimental` (`f531d2f`) |
| Published | `v1.3.0-experimental.1` (first Experimental release, prerelease; see above) |
| Pending | HW-033 (in-app installs and a real Experimental-to-Experimental update). REL-014 completed 2026-11-30: `release.yml` is identical on all three branches |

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
- **Priority / Status:** P3 · IMPLEMENTED (partial, with REL-009): the Release workflow refuses a tag whose version differs from `Directory.Build.props` (including `AssemblyVersion` / `FileVersion`) or has no CHANGELOG section, and the installer version comes from the same value; CI checks that `Directory.Build.props` holds a supported version. Checking that the section is the top release heading is still open
- **Description:** Fail the release workflow if the tag, `Directory.Build.props` `Version`, the installer `MyAppVersion`, and the top `CHANGELOG.md` release heading disagree. `scripts/Extract-Changelog.ps1` already parses the changelog.

### REL-005 · Release notes discipline
- **Priority / Status:** P2 · PLANNED
- **Description:** Every experimental feature in release notes keeps "opt-in" and "not hardware-accepted" until GPU-011/HW-005 and HW-008 pass. Library-only integrations (ALVR, Pyrowave) are not listed as features.

### REL-006 · Update channel setting (Stable / Beta / Experimental)
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HW pending (HW-033) · on `experimental`, not released
- **Description:** Tray Tool → Update channel with Stable (Recommended, default), Beta and Experimental; prerelease opt-in needs a confirmation; the installed build's own channel is shown separately from the selection. The updater reads `/releases` (paginated, conditional requests, rate-limit and failure aware), accepts only `vX.Y.Z`, `vX.Y.Z-beta.N`, `vX.Y.Z-experimental.N` whose GitHub prerelease flag matches the tag and that carry exactly the x64 installer and its `.sha256.txt`, and offers the highest eligible release that is strictly newer than the installed build (base version, then Experimental → Beta → Stable, then iteration). Downloads are checked against the checksum file and GitHub's digest; eligibility is re-checked after the download and before launch, and a channel change deletes ineligible downloads. No install during a PCVR session or game profile; settings are backed up to `update-backups` first.
- **Compatibility:** settings.json without the value (v1.2.2 and earlier) reads as Stable; unknown values read as Stable without breaking the file; import keeps this PC's channel. No downgrade, ever; switching back to Stable explains that. A supported downgrade path would need a settings schema version and reverse migrations; not planned.
- **Tests:** `ReleaseVersionTests`, `ReleaseChannelEligibilityTests`, `GitHubReleaseDiscoveryTests`, `UpdateDownloadVerificationTests`, `UpdateChannelSettingsTests`, `TrayToolUpdateChannelLayoutTests`.
- **Files:** `Models/ReleaseChannel.cs`, `Models/TrayToolSettings.cs`, `Services/Updates/*`, `Services/UpdateService.cs`, `Views/Pages/TrayToolPage.xaml(.cs)`, `docs/UPDATE-SYSTEM.md`.
- **Acceptance:** HW-033.

### REL-007 · Installer integrity versus authenticity
- **Priority / Status:** P2 · DOCUMENTED (review 2026-11-28; channel updater 2026-11-29); signing still SEC-005
- **2026-11-29:** the channel-aware updater also downloads the release's `.sha256.txt` and requires it to name the installer and agree with GitHub's digest; the same checks apply to every channel. Still integrity, not authenticity.
- **Finding:** The updater checks the asset name derived from the tag, the exact release-download path on github.com (HTTPS, default port, no query), the size from release metadata (and the HTTP Content-Length when present), and SHA-256 against the GitHub-provided asset `digest`; it writes to a private temp directory with `FileMode.CreateNew`, deletes a partial or mismatched file, and re-verifies and locks the file until launch. Redirects to GitHub's download host are followed by HttpClient; the hash, not the redirect host, is what is trusted.
- **Limitation:** the digest and the file come from the same GitHub release, so this proves the download matches what was uploaded, not who uploaded it. A compromised GitHub account or release could ship a matching hash. Installers are not Authenticode-signed (SEC-005, blocked on budget); the updater does not claim a signature.
- **Possible improvement (not implemented):** publish a detached signature or a hash in a second channel the attacker would also need to control, and verify it before launch.

### REL-009 · Channel-aware Release workflow, CI and CodeQL on all three branches
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED (static checks and script tests) · first live run passed with v1.3.0-experimental.1 (after the fix in REL-014) · on all three branches
- **Finding:** the previous `release.yml` published every pushed `v*` tag as GitHub Latest (that is how v1.2.0-beta.1 became Latest and a non-prerelease), and its manual mode created the tag on the default branch's head.
- **Implementation:** `release.yml` takes only existing tags; `scripts/Resolve-ReleaseChannel.ps1` classifies the tag (same rules as the in-app parser, cross-checked by a test); the tagged commit must be reachable from `origin/main`, `origin/beta` or `origin/experimental` for its channel; `Directory.Build.props` and CHANGELOG must match; an existing release is never edited; build (read-only token) and publish (`contents: write`) are separate jobs; Stable is published with `make_latest: true`, prereleases with `prerelease: true`, `make_latest: false`, and the job verifies GitHub Latest afterwards; Stable releases serialize on one concurrency group. CI and CodeQL run on pushes and pull requests for `main`, `beta` and `experimental`; CI also checks the version and that its build is marked as a development build.
- **Tests:** `ReleaseWorkflowTests`.
- **Files:** `.github/workflows/*.yml`, `scripts/Resolve-ReleaseChannel.ps1`, `scripts/Set-ReleaseVersion.ps1`.

### REL-010 · Development builds cannot pass for official releases
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · on `experimental`
- **Implementation:** `Directory.Build.props` adds SemVer build metadata (`+dev`, or `-p:DevelopmentBuildLabel=…`) to the informational / product version unless `-p:OfficialRelease=true`, which only the Release workflow passes (`build-installer.ps1 -OfficialRelease`). The app shows "development build — not an official release" (About, Tray Tool, log, support bundles); local installers are named `…-dev.exe` and Setup says "(development build)"; prerelease installers show their channel. `build-installer.ps1` checks the tray and overlay executables' product and file versions (and no longer rejects prerelease versions with `-SkipPublish`).
- **Tests:** `ReleaseVersionTests.TheTestedAssemblyIsADevelopmentBuild`, `ReleaseWorkflowTests` (props, installer script, Inno script).
- **Private candidate:** `-PrivateCandidate` uses the committed Experimental version and emits local files with revision-specific private names and metadata. Setup and the tray display the private identifier. The updater still requires a strictly newer eligible public version. [Owner testing guide](../PRIVATE-OWNER-TESTING.md).

### REL-011 · Channel-aware workflows on `beta` and `main` before their first release
- **Priority / Status:** P1 · COMPLETED (2026-11-29, owner-authorized): PR [#33](https://github.com/Eliminater74/MetaQuestTrayTool/pull/33) merged into `main` as `47861fb` (CI and CodeQL passed on the PR), carried forward to `beta` (`dac8aa4`) and `experimental` (`0512be8`); `git show origin/main:.github/workflows/release.yml` and the `beta` copy call `Resolve-ReleaseChannel.ps1`
- **Description:** A tag runs the `release.yml` of the tagged commit. `beta` and `main` still carry the previous workflow (CI and CodeQL only for `main`; any tag published as Latest), so a Beta or Stable tag there would bypass the channel rules. Before the first Beta or the next Stable release, promote the tooling and workflow commits `c9faaa1` (`Directory.Build.props`, `scripts/Resolve-ReleaseChannel.ps1`, `scripts/Set-ReleaseVersion.ps1`, `scripts/build-installer.ps1`, `installer/MetaQuestTrayTool.iss`) and `92042e0` (`.github/workflows`) to `beta` and `main` — they contain neither the monitor-sleep nor the updater code — or promote the whole release-channel work.
- **Acceptance:** `git show origin/beta:.github/workflows/release.yml` and the same for `main` contain `Resolve-ReleaseChannel.ps1`; CI runs on a push to `beta`.

### REL-012 · One build, package and publish pipeline for all three channels
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · development installers built for all three channels · first live release run passed with v1.3.0-experimental.1 (draft-first publish verified) · on all three branches
- **Gaps found (audit 2026-11-29):** one shared `publish\win-x64` and `dist\` for every channel and development build; no branch, clean-tree or `-Channel` check; installers could not be test-packaged for another channel without editing `Directory.Build.props`; `installer\WHATSNEW.txt` (tracked) rewritten by every build; release notes and Setup's "What's new" built by two implementations; Stable not named in Setup; releases created public and filled afterwards.
- **Implementation:** `build-installer.ps1 -Channel Stable|Beta|Experimental [-OfficialRelease]` is the one script. Official builds: channel's branch (or a tag commit on `origin/<branch>`), clean tree, version = props, Release configuration, output `publish\<channel>\` and `dist\<channel>\`. Development builds: `+dev.<branch>.<commit>[.dirty]`, `-dev.exe`, `publish\development\<channel>\`, `dist\development\`, `-Version` override for packaging tests, `-OutputRoot` for isolated folders, `-PlanOnly`. Checks tray, overlay and ADB presence, product and numeric file versions of both executables and Setup, no symbols. `scripts\New-ReleaseNotes.ps1` makes both the release body and the "What's new" page from the version's own CHANGELOG section (Known issues required for prereleases; prerelease and development notices). Setup names every channel; one AppId. `release.yml` builds with `-Channel … -OfficialRelease`, then creates a draft, verifies both assets on GitHub (names, state, size, digest = local SHA-256), publishes (Stable Latest, prereleases never), and checks the public list the updater reads. CI checks the README branch banner (`scripts\Test-BranchReadme.ps1`) and plans all three channels. The app offers, once, the channel of a prerelease installed by hand (default No).
- **Validated locally (2026-11-29):** development installers `MetaQuestTrayTool-Setup-1.2.2-dev.exe`, `…-1.3.0-beta.1-dev.exe` and `…-1.3.0-experimental.1-dev.exe` built with ISCC into an isolated folder from version overrides (props unchanged); versions and labels inspected; nothing installed. Not validated: an official (`-OfficialRelease`) build outside a tag checkout, the draft-first publish against GitHub, an in-app update from a published prerelease (HW-033).
- **Tests:** `ReleasePipelineTests`, `InstalledChannelOfferTests`, `ReleaseWorkflowTests`.

### REL-013 · Promote the three-channel pipeline and the README banners to `beta` and `main`
- **Priority / Status:** P1 · COMPLETED (2026-11-29, owner-authorized). PR [#34](https://github.com/Eliminater74/MetaQuestTrayTool/pull/34) (CI and CodeQL passed) carried `90d34fe` as `625b8a6` and the Stable banner (`1a291d4`) into `main`, merge `ec89e68`. The owner also authorized the documentation-only promotion: the shared release and contributor docs (identical on all three branches, see BRANCHING-STRATEGY "Shared and branch-specific documentation") plus a Stable-accurate README and CHANGELOG went to `main` as `4775c84`; `main` was merged into `beta` with the Beta banner (`311da84`) and `beta` into `experimental` (`f531d2f`). The update-channel selector, the one-time channel offer and monitor sleep stay on `experimental`.
- **Description:** REL-012's infrastructure commit `90d34fe` (workflows, `scripts\`, `installer\`) contains no application code and must reach `beta` and `main` before their next release, together with each branch's README banner (the CI banner check fails a branch without its banner). Proposed: one pull request into `main` with the infrastructure commit and the Stable banner, carried forward to `beta` (Beta banner) and `experimental` as in REL-011. The one-time channel offer is application code and stays on `experimental` until the update-channel feature is promoted.
- **Acceptance:** CI, including `Test-BranchReadme.ps1`, passes on `main` and `beta`; `scripts\build-installer.ps1 -Channel Stable -PlanOnly` works on `main`.

### REL-014 · Carry the release-workflow draft-check fix to `beta` and `main`
- **Priority / Status:** P1 · COMPLETED (2026-11-30, owner-authorized): PR [#35](https://github.com/Eliminater74/MetaQuestTrayTool/pull/35) (`b4bd150`, the same change as `c19072e`) merged into `main` as `f82d86d` after its CI, CodeQL and GitGuardian checks passed; carried forward to `beta` (`9436583`) and `experimental` (`ac92008`, which keeps experimental's own CHANGELOG — its `[Unreleased]` already records the fix). CI and CodeQL passed on all three merge commits. `git rev-parse <branch>:.github/workflows/release.yml` is `e1288b0` on `main`, `beta` and `experimental`; the README banner check passed on each branch. Releases unchanged: v1.2.2 is still GitHub Latest, v1.3.0-experimental.1 is still a prerelease, no Beta release exists. No application code was part of the promotion.
- **Finding:** the publish job's leftover-draft check passed a quoted `jq` filter to `gh`; pwsh on the Linux runner sent the quotes as `\"`, so the first publish run of v1.3.0-experimental.1 failed before creating anything (run 46327147654).
- **Fix:** `c19072e` filters the release list in PowerShell; `ReleaseWorkflowTests.NoNativeCommandArgumentCarriesEmbeddedQuotes` guards all workflows. It is on `experimental` only, so `release.yml` on `beta` and `main` still has the bug: a Beta or Stable release would fail the same way (also before creating anything).
- **Acceptance:** `.github/workflows/release.yml` is byte-identical on all three branches again.

### REL-008 · Setup handles its locked ADB files during install and uninstall
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED · shipped in v1.2.2 · HW pending
- **Report (2026-11-29):** installing v1.2.1 by hand over an existing copy stopped with "DeleteFile failed; code 5. Access is denied." on `C:\Program Files\Meta Quest Tray Tool\platform-tools\adb.exe`.
- **Root cause:** the tray leaves its ADB server running after sessions and at exit (v1.1.37 design). Setup closed only the tray: the original fix (`3aad55c`, Aug 12: `adb kill-server` plus `taskkill /IM adb.exe /F` in `PrepareToInstall` and uninstall) was removed in `ca6b72a` (v1.1.20) so Setup would not end other tools' ADB, and nothing replaced it. In-app updates were unaffected: `AdbService.KillServerForUpdate` ends the tray's own `adb.exe` before starting Setup.
- **Shipped history:** v1.2.2 force-closed every `adb.exe` and listed ADB in the Restart Manager filter.
- **Private candidate regression:** the first private Setup required manual tray closure because `AppMutex` ran before install preparation. The replacement requests graceful exit through Windows Restart Manager for the verified tray PID and start time. Its upgrade gate keeps companions from reopening while files are replaced. The tray keeps Meta Horizon Link running and releases its own ADB file. The previous private tray uses a restricted compatibility path based on its saved settings and available recovery state.
- **Permanent regression coverage:** `InstallerScriptTests` and `InstallerShutdownTests` cover request scope, busy recovery, power-plan restoration, file-removal scope and post-install launch wiring. Run `tests/InstallerShutdownProbe/Test-UpgradeShutdown.ps1` with Inno Setup available to exercise the Windows request, locked companion file, settings preservation and timeout against a disposable tray. Repeat in an elevated terminal with `-RequireElevated`. The probe exits before installing files.
- **Acceptance:** in a disposable Windows installation, upgrade while the tray, dashboard and idle Recovery Center are open. Repeat for standard and elevated tray, busy recovery, locked bundled ADB with a second ADB copy, and a deliberate timeout. Verify restart, settings preservation and uninstall. Installed evidence remains open.

