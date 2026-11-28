# 01 — Audit findings (2026-11-25)

Independent engineering audit of `main`. Findings are classified by evidence, not by how interesting they are. "Fixed" means corrected and covered by host-side tests; it does not mean accepted on a headset.

## Baseline

| Item | Value |
| --- | --- |
| Branch | `main`, clean working tree, up to date with `origin/main` |
| Starting commit | `6cdc3ee61e8acfae8618ce58ad6ca6d6d7e884a3` (`fix(release): publish the beta as the latest public release`) |
| Latest public release | `v1.2.0-beta.1` → tag commit `81f2d888aaa39528ff8eb904fa6a8e710bd81433` |
| HEAD vs release | 1 commit ahead: `UpdateService.cs` (beta tag handling), its tests, and docs. The published installer does **not** contain that updater change. |
| SDK | `global.json` pins 8.0.424 with `latestPatch`; local SDK 8.0.426 |
| Restore | `dotnet restore MetaQuestTrayTool.sln -r win-x64 --locked-mode` — succeeded |
| Debug build (clean, `--no-incremental`) | succeeded, **0 warnings, 0 errors** |
| Tests | **412 passed, 0 failed, 0 skipped** (Debug) |
| Projects | `MetaQuestTrayTool` (WPF tray), `MetaQuestTrayTool.Overlay` (SteamVR companion), `MetaQuestTrayTool.Tests` (xUnit) |

## Severity scale

P0 critical security/corruption/safety · P1 major correctness/regression · P2 important correctness/usability/hardening · P3 minor/future · Info = reviewed, no defect.

## Findings

| ID | Sev | Title | Status | Commit / TODO |
| --- | --- | --- | --- | --- |
| AUD-001 | P1 | Headset "Experimental headset rendering" expander black-on-black in Pure Black | Fixed | `b744f3c` · UI-001 |
| AUD-002 | P2 | Light system scroll bars on dark themes | Fixed | `b744f3c` · UI-002 |
| AUD-003 | P2 | Controls drawn past the right edge at default/minimum window width | Fixed | `b744f3c` · UI-003 |
| AUD-004 | P1 | Updater download step rejects every beta installer (unreleased regression) | Fixed | `ec2336e` · REL-001 |
| AUD-005 | P1 | GPU level 7 thermal restore cannot clear an originally unset property | Fixed, HW pending | `a317f2a` · GPU-001, HW-003 |
| AUD-006 | P2 | Restore values passed to the headset shell without validation | Fixed | `a317f2a` · SEC-001 |
| AUD-007 | P1 | "Severe thermal status" safeguard could never fire | Fixed | `a317f2a` · GPU-002 |
| AUD-008 | P2 | Locked/unreadable thermal latch throws during startup | Fixed | `a317f2a` · GPU-003 |
| AUD-009 | P2 | Experimental refresh not restored when turned off; mismatch rollback also restored GPU level 7; no fingerprint gate | Fixed | `a317f2a` · GPU-004 |
| AUD-010 | P1 | UI/docs claimed firmware thermal management is unchanged by a pin; Meta documents otherwise | Fixed | `4ea614f` · GPU-005 |
| AUD-011 | P2 | Settings import trusted wholesale (opt-ins, shell commands, process kill list) | Fixed | `18a2ec0` · SEC-002 |
| AUD-012 | P1 | Released v1.2.0-beta.1 updater cannot reach a `v1.2.0-beta.N` or `v1.2.0` release | Open (release decision) | REL-002 |
| AUD-013 | P2 | Standard CPU/GPU pins 0–4 have no thermal watch although a pin overrides the OS severe-throttling step | Open | GPU-006 |
| AUD-014 | P3 | "Reset live ADB overrides" writes `refreshRate` directly, leaving a stale snapshot entry | Open | GPU-008 |
| AUD-015 | P3 | Pending restoration retries ADB every 20 s indefinitely, even with no PCVR session | Open | GPU-009 |
| AUD-016 | P3 | Startup thermal recovery runs ADB on the UI thread when a lease exists | Open | SEC-006 |
| AUD-017 | P3 | Monitor point labeled runtime evidence when only PC metrics were collected | Open | TEL-002 |
| AUD-018 | P3 | ALVR editor, Pyrowave control, and provider classifier are library-only | Documented | PRV-002, PRV-003, PRV-004 |
| AUD-019 | P3 | Rift / Rift S not identified; Quest-only pages shown without explanation | Open | LEG-001 |
| AUD-020 | P3 | Voice Commands slider and ScrollViewer corner use system styling | Open | UI-004 |
| AUD-024 | P3 | Long check box labels could not wrap (template used a horizontal StackPanel) | Fixed | `7171689` · UI-003 |
| AUD-025 | P2 | Parallel WPF STA test classes could deadlock the test host (intermittent CI hang) | Fixed | `1ec16f3` · TST-005 |
| AUD-026 | P3 | `b90e1e8` self-review: clear required a recorded applied value; null imported profiles dropped | Fixed | `b90e1e8` · GPU-001, SEC-002 |
| AUD-027 | P1 | "Apply when headset connects" rewrote GPU level 7 after the thermal watch removed it | Fixed (second review) | Phase 2 Stage 1 · GPU-006 |
| AUD-028 | P2 | Turning level 7 off with an unrelated snapshot left a false "restoration pending" latch | Fixed (second review) | Phase 2 Stage 1 · GPU-001 |
| AUD-029 | P3 | A fully rolled-back apply kept its snapshot, blocking other headsets and causing a false startup recovery | Fixed (second review) | Phase 2 Stage 1 · GPU-001 |
| AUD-030 | P3 | Reapply-block text said "after a thermal restoration" when the watch had only ended | Fixed (second review) | Phase 2 Stage 1 · GPU-005 |
| AUD-031 | P1 | Importing a bare settings.json silently imported defaults and wiped every profile | Fixed (second review) | Phase 2 Stage 3 · SEC-008 |
| AUD-032 | P1 | Imported command lines and overlay kill names still ran automatically after import | Fixed (second review) | Phase 2 Stage 3 · SEC-008 |
| AUD-033 | P3 | Frame-level benchmark average was the mean of instantaneous FPS (overstated for uneven frames) | Fixed (Phase 2) | Stage F · BEN-002 |
| AUD-034 | P3 | Overlay companion initialized OpenVR as an overlay app even when SteamVR was not running, which can launch SteamVR | Fixed (Phase 2) | Stage F · TEL-008 |
| AUD-035 | P3 | Phase 2 self-review: overlapping CPU/GPU applies could suspend each other's watch and undo the first apply's pins | Fixed (final review) | Phase 2 final · GPU-006 |
| AUD-036 | P3 | Phase 2 self-review: an imported default overlay list was quarantined though it adds nothing | Fixed (final review) | Phase 2 final · SEC-008 |
| AUD-037 | P3 | Phase 2 self-review: SteamVR status timer ticked while the Performance page was hidden | Fixed (final review) | Phase 2 final · TEL-008 |
| AUD-021 | Info | Overlay pipe: 128-bit per-process token, fixed-time compare, current-user ACL, 1024-byte line limit | No defect | — |
| AUD-022 | Info | Process termination limited to user-configured overlay names (with a never-kill list), owned children, and SteamVR runtime processes on restart | No defect | — |
| AUD-023 | Info | No `adb kill-server`; `adb disconnect` only for the saved host:port | No defect | — |

## Details

### AUD-001 — Advanced headset section invisible in Pure Black (P1, fixed)
- **Root cause:** No `Expander` style existed. WPF's default Expander template sets `Foreground` to `SystemColors.ControlTextBrush` (black), which blocks inheritance of `AppTextBrush`. The header and the plain labels inside ("Quest Pro local dimming", "Subsampled foveation") were black on `#0A0A0A`. Check boxes and combo boxes have their own templates, so only part of the content was visible and the GPU level 7 check box was hard to discover.
- **Files:** `App.xaml`, `Views/Pages/HeadsetPage.xaml`.
- **Reproduction:** Pure Black theme → Headset → look below Chromatic aberration.
- **Correction:** Implicit themed `Expander` style (full-width toggle header, visible chevron, hover/pressed/focus/disabled states); section renamed **Advanced & Experimental Options** with a description.
- **Verification:** `ThemeResourceTests` render the Expander from `App.xaml` in all three themes and require 4.5:1 text contrast. With the style removed, those tests fail. Offscreen renders of the Headset page inspected for Black, Dark, Light.

### AUD-002 — Light scroll bars (P2, fixed)
- **Root cause:** No `ScrollBar` style. **Correction:** implicit themed ScrollBar + `AppScrollThumbBrush`/`AppScrollThumbHoverBrush` per theme, ≥ 3:1 against every background brush. **Verification:** `ThemeResourceTests.ScrollBarsUseTheThemeInsteadOfTheLightSystemStyle`.

### AUD-003 — Clipped controls (P2, fixed)
- **Root cause:** Horizontal `StackPanel`s give children unlimited width. **Evidence:** offscreen layout scan at the real content width for the default 980 px window (~658 px) and the 860 px minimum (~538 px). It found the Headset GPU box and guardian buttons, Service & Startup "Start SteamVR over Link", the Game Settings "Auto-apply profiles", the Advanced update text, and the Capture FPS label past the edge. **Correction:** `WrapPanel`/`DockPanel` and `TextWrapping`. **Verification:** rescan clean; `FixedWidthHeadsetLabelsWrapInsteadOfClipping`.

### AUD-004 — Updater rejects beta installers (P1, fixed, never released)
- **Root cause:** `CheckLatestAsync` selects `MetaQuestTrayTool-Setup-1.2.0-beta.1.exe` for `v1.2.0-beta.1` (commit `6cdc3ee`), but `DownloadInstallerAsync` required `MetaQuestTrayTool-Setup-{Major}.{Minor}.{Build}.exe`. **Impact:** the next build would fail every beta update after the user accepted it. **Correction:** `IsTrustedInstallerAsset` derives the name from the tag and requires the exact release-download path. **Verification:** 18 `UpdateInstallerTrustTests`; 4 fail with the old rule.

### AUD-005 — Thermal restore could not clear level 7 (P1, fixed, hardware pending)
- **Root cause:** `debug.oculus.gpuLevel` is normally unset, so the snapshot recorded `AbsentOrEmpty`. `Restore` treated that as "setprop cannot delete it", returned `Incomplete`, and the guard retried every 20 s while level 7 stayed applied. Every existing thermal test seeded `gpuLevel=4`, so this path was never exercised.
- **Correction:** when the current value is still the one this app applied, write an empty value (`setprop name ''`, Meta's documented clear) and accept only an empty readback. A foreign value becomes `Conflict`. Rollback uses the same clear.
- **Verification:** `PropertyRestoreHardeningTests`. **Remaining:** confirm the adb quoting and runtime behavior on a Quest 3 (HW-003).

### AUD-006 — Unvalidated restore values (P2, fixed)
- **Root cause:** `AdbService.SetProp` runs `adb shell setprop name value`; adb joins arguments into one device shell command. Original values came from the device or the recovery JSON and were never validated, unlike applied values. A value with `;`, spaces, or `$(…)` would have been split or executed on the headset.
- **Correction:** refuse to snapshot unrestorable originals; treat unsafe recovery entries as corrupt (write nothing); `ClearProp` accepts only plain `debug.*` names.

### AUD-007 — Severe thermal status never detected (P1, fixed)
- **Root cause:** the guard matched words (`severe|critical|emergency|shutdown`) in `dumpsys thermalservice`, but AOSP prints `Thermal Status: <int>` (S6 in the research record). **Correction:** parse the integer; restore at ≥ 3. **Verification:** status 0/2 continue, 3/6 restore.

### AUD-008 — Latch read throws at startup (P2, fixed)
- `ExperimentalGpuThermalGuard` is constructed in `App()`. An `IOException` or `UnauthorizedAccessException` from a locked latch escaped. Now it fails closed: reapply blocked, nothing written.

### AUD-009 — Experimental refresh restoration gaps (P2, fixed)
- Turning the option off had no restore path, unlike GPU level 7. A later standard rate was written outside the snapshot, so the entry turned into a conflict. A panel mismatch called `Restore(onlyNames: null)`, which also rolled back a GPU level 7 owned by the thermal watch. The refresh write did not require a firmware fingerprint. All three are corrected.

### AUD-010 — Inaccurate thermal claim (P1, fixed)
- Meta's CPU/GPU levels page (updated 2026-11-12) says a pin overrides the OS's one-level severe-throttling reduction. The app said "Firmware thermal management is unchanged." Disclaimer, refusal text, tooltips, and wiki are corrected. CPU/GPU combo boxes now explain the pin.

### AUD-011 — Untrusted settings import (P2, fixed)
- Importing a shared backup could opt the user into GPU level 7 or 144/207 Hz. It could also add headset shell commands or process names to terminate, which run automatically later. Import now turns experimental opt-ins off and reports command-capable content for review.

### AUD-012 — Released beta updater cannot reach the next 1.2.0 build (P1, open)
- `v1.2.0-beta.1` (`81f2d88`) rejects tags that are not exactly `vX.Y.Z`. It also compares only numbers after stripping its own suffix (`1.2.0-beta.1` → `1.2.0`). A `v1.2.0-beta.2` tag is therefore rejected, and a stable `v1.2.0` is reported as "up to date". Only a stable `v1.2.1` or later reaches beta.1 users through the updater. Fixing that is not possible in code that is already installed; it is a release-numbering decision. See REL-002.

### AUD-013 … AUD-020
See the linked TODO items; each has reproduction notes and acceptance criteria.

### AUD-024 — Check box labels could not wrap (P3, fixed)
- The implicit CheckBox template put the box and label in a horizontal `StackPanel`, so a label always had unlimited width. At the minimum window width, Service & Startup's NO_UPDATES option ran about 95 px past the edge. The template is now a two-column Grid with wrapping text. Test: `LongCheckBoxLabelsWrapInsteadOfRunningPastTheEdge`.

### AUD-025 — WPF tests could deadlock in parallel (P2, fixed, test-only)
- xUnit runs classes in parallel; `ThemeResourceTests` (new) and `HotKeysLayoutTests` both build WPF objects on their own STA threads. Under extra WPF load the host hung in 2 of 3 runs (blame hang dumps). All STA WPF test classes now share a non-parallel collection; 6 of 6 runs passed under the same load. The tray app has one UI dispatcher and is not affected.

## Second independent review (Phase 2, 2026-11-25)

Starting point `50642db` (11 audit commits ahead of `origin/main`, clean tree). Debug build 0 warnings; 481 tests passed, 0 failed, 0 skipped. Each previous commit's production diff was re-read; findings below were reproduced with host-side tests that fail on the earlier code (verified by temporarily re-introducing each defect, then restoring the fix; the defective variants were not committed).

### AUD-027 — Automatic apply undid the thermal block (P1, fixed)
- **Root cause:** `HeadsetSettingsService.Apply` had one path for every caller. `HeadsetWatchService` ("Apply when headset connects") called it, which re-ran the level 7 transaction and `BeginExplicit`, and `BeginExplicit` clears `_blocked`. Only `PcvrProfileLifecycle` consulted `AutomaticReapplyBlocked`. The apply-time gate checks battery temperature only, so after a trip on Android thermal status ≥ 3 with a battery under 45 °C, the next reconnect pinned level 7 again.
- **Correction:** `HeadsetApplyOrigin` (Explicit / Automatic). Automatic applies write no CPU/GPU level while the block is set and say so in the summary. An explicit apply that writes no watched override clears an idle block (`ClearReapplyBlockAfterExplicitApply`) but never a pending restoration.
- **Tests:** `ReviewRegressionTests.OnlyAnExplicitApplyMayWriteAThermallyBlockedOverride`, `AThermalTripLeavesTheBlockThatAutomaticApplyChecks`, `AnExplicitApplyClearsAnIdleBlockButKeepsAPendingRestoration`.

### AUD-028 — False pending restoration (P2, fixed)
- **Root cause:** With level 7 off, `Apply` called `Restore(onlyNames: [gpuLevel])` whenever the recovery file existed. If that file only tracked the experimental refresh rate, `Restore` returned `Failed` ("None of the requested properties…"), and `NoteRestoreResult` recorded a non-retryable failed restoration with a persistent latch, shown on the Headset page and tray at every start.
- **Correction:** a snapshot that does not track a requested name means this app owns nothing for it; `Restore` reports that as a no-op `Restored`. `Apply` also checks `TracksProperty` first.
- **Tests:** `RestoringAnUntrackedNameOwnsNothingAndRecordsNoPendingRestoration`.

### AUD-029 — Rolled-back snapshot left behind (P3, fixed)
- **Root cause:** `ApplyCore` saves the snapshot before writing. `Rollback` restored the device but never reverted that file. The old test `ReadbackMismatchRollsBackAndRecoveryFileSurvivesARestart` asserted the file still existed. Consequences: a different headset was refused ("snapshot for a different headset"), and the next startup ran a "recovery" that set the reapply block.
- **Correction:** a rollback that verifies every property returns the file to the previous snapshot (or deletes it). An incomplete rollback keeps the new snapshot. A write that throws (for example an adb timeout after `setprop` ran) is rolled back only if it reads back as the requested value; otherwise it is left alone.
- **Tests:** `AFullyRolledBackApplyRemovesItsSnapshot`, `ARolledBackApplyRestoresThePreviousSnapshotInsteadOfDroppingIt`, `AWriteThatFailsAfterReachingTheDeviceIsRolledBack`, `AnIncompleteRollbackKeepsTheSnapshotForRecovery`; the old readback test now expects no file.

### AUD-030 — Block reason text (P3, fixed)
- The guard blocks automatic reapply after any end of a level 7 watch (by design), but the message said "after a thermal restoration". It now says the watch ended or thermal protection removed it.

### Re-reviewed with no new defect
- `ec2336e` installer trust: name derived from tag, exact path, HTTPS github.com, no query, default port; SHA-256 and size come from GitHub's asset `digest` (integrity, not publisher authenticity; see SEC-005).
- `b744f3c` / `7171689` theme resources and wrapping, `1ec16f3` STA collection: re-run, no regressions.
- `18a2ec0` import review: correct for what it does, but imported commands still run automatically after import. Tracked as SEC-008 (Phase 2 Stage 3).

### AUD-031 — Bare settings.json imported as defaults (P1, fixed)
- **Root cause:** `Import` first deserialized the file as `SettingsBackupFile`. Unknown properties are ignored and `SettingsBackupFile.Settings` defaults to `new AppSettings()`, so `backup?.Settings is not null` was always true for any JSON object. A copied `settings.json` (no wrapper) therefore replaced every setting with defaults and saved an empty profile list.
- **Correction:** `ParseImport` looks for a `Settings` object property explicitly and otherwise reads the root as `AppSettings`; non-object roots and a non-object `Settings` are refused.
- **Verification:** `ABareSettingsFileAndAnExportedBackupBothImportTheirOwnContent` fails with the old parser and passes with the new one.

### AUD-032 — Imported commands still executed automatically (P1, fixed)
- **Root cause:** `18a2ec0` counted imported command lines and showed a message, but stored them as ordinary settings. The next headset connect, global baseline, game start, or Link connect ran them.
- **Correction:** SEC-008 review flags; every automatic path checks them.

### AUD-033 — Frame-level average FPS (P3, fixed)
- `BenchmarkMath.FromFrameTimesMilliseconds` averaged instantaneous FPS (mean of 1000/t). For 10 ms and 30 ms it reported 66.7 FPS instead of 50. Average is now frames over time; median, minimum, and maximum are the inverses of the median, longest, and shortest frame time. Found while adding real per-frame SteamVR data (BEN-002).

### AUD-034 — Overlay companion could start SteamVR (P3, fixed)
- The companion called `OpenVR.Init(VRApplication_Overlay)` without checking whether SteamVR was running; an overlay-type client can launch the runtime. It now exits unless `vrserver` is already running.

## Phase 2 summary (2026-11-25 → 2026-11-28)

| Item | Value |
| --- | --- |
| Starting point | `50642db`, `main`, clean, 11 commits ahead of `origin/main` |
| Baseline | Debug build 0 warnings; 481 passed, 0 failed, 0 skipped |
| Findings fixed | AUD-027 (P1), AUD-028 (P2), AUD-029 (P3), AUD-030 (P3), AUD-031 (P1), AUD-032 (P1), AUD-033 (P3), AUD-034 (P3) |
| New subsystems | Standard-pin thermal watch (GPU-006), imported-command quarantine (SEC-008), process identity (SEC-009), headset CPU/GPU telemetry (TEL-004), SteamVR frame timing (TEL-008), USB diagnostics (USB-001), network diagnostics (NET-001), Rift notices (LEG-001/002) |
| Tests | 714 passed, 0 failed, 0 skipped (+233 in 10 new classes), Debug and Release; clean builds 0 warnings; line coverage 24.14 % |
| Not performed | Any physical headset, SteamVR, Rift, Wi-Fi, or DPI test; any in-app UI run of the development build |

### AUD-035 … AUD-037 — Phase 2 self-review corrections (P3, fixed)
- **AUD-035:** two applies at once (apply-on-connect and the Headset page) both called `PrepareExplicitApply`; the one that lost the property lock then ran `ExplicitApplyFailed`, which could start a recovery that restored the winner's freshly written pins. Fail-safe, but the watch and the headset disagreed. `PerformanceOverrideCoordinator.Apply` and `Release` are now serialized per recovery file (30 s wait). Test: `OverlappingAppliesAreSerializedAndTheLastOneOwnsTheWatch`.
- **AUD-036:** only overlay names outside the built-in list mark an imported overlay list for review. Test: `OnlyOverlayNamesBeyondTheBuiltInListAreHeldBack`.
- **AUD-037:** the 1 s SteamVR status refresh now stops when the page is hidden, as documented.

### AUD-038 — Worker logging could block the exit path (P2, fixed in Phase 3)
- `LogService.Add` used `Dispatcher.Invoke` from worker threads. During `App.OnExit` the UI thread waits for workers (the Phase 2 thermal guard's `RestoreOwnedAndStop(8 s)`, and now the OVRService recovery drain); a worker that logged during that wait blocked until the wait timed out, so the thermal restore always waited its full 8 s before running on the UI thread, and a recovery drain could not have finished. The file line is now written on the calling thread and the UI list is updated with `BeginInvoke` (EXIT-002, commit `ae72772`, whose message calls this AUD-035; that ID was already used).

## Phase 3 summary (2026-11-28)

| Item | Value |
| --- | --- |
| Starting point | `d3d6f22`, `main`, clean, equal to `origin/main`; CI run 46177144830 green (714 passed) |
| Trigger | November 26 PCVR incident ([../investigations/2026-11-26-pcvr-session-transition.md](../investigations/2026-11-26-pcvr-session-transition.md)) |
| Findings fixed | LIFE-001…003, SVC-001…002, SES-001…002, PRV-008, AUDIO-001…004, EXIT-001…003, LOG-001, LOG-002 (trusted serial), AUD-038; new DIAG-001 |
| Open from Phase 3 | AUDIO-005 (Audio page state), LOG-002 (old trace files), HW-019…HW-024 |
| Tests | 843 passed, 0 failed, 0 skipped (+129 in 9 new classes) |
| Not performed | Any headset, SteamVR, Steam Link, Air Link or audio-device run; any in-app run of the development build |

## Phase 4 summary (2026-11-28)

| Item | Value |
| --- | --- |
| Starting point | `b4ac931`, `main`, clean, equal to `origin/main`; CI 46188308178 and CodeQL 46188308108 green; no code-scanning alerts |
| Baseline | 843 passed, 0 failed, 0 skipped; Debug 0 warnings |
| Phase 3 review findings fixed | LIFE-004, LIFE-005, LIFE-006, SES-003, OXR-005, SVC-003 |
| Developer runtime findings | HELPER-001, NOTE-001 fixed; PERSIST-001 report added, cause not established |
| Tests | 895 passed, 0 failed, 0 skipped (+52) |
| Not performed | Any headset, SteamVR, Steam Link, Air Link or helper-pipe run; any in-app UI run |

