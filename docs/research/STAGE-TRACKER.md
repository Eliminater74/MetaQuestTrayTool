# Stage tracker

Starting HEAD: `52d961bb5a456f8cd44313a5fbec266cfe789704` (`release: prepare v1.1.37`).

Final verification on 2026-11-24, before the documentation commit:

- Release `dotnet test MetaQuestTrayTool.sln -c Release -r win-x64 --no-restore`: 312 passed, 0 failed, 0 skipped.
- Debug build of the app project: succeeded, 0 warnings.
- Release build: succeeded as part of the test run.
- Self-contained publish smoke to `publish/local-smoke` produced `MetaQuestTrayTool.exe`. That directory is local output and is not part of the commit.
- Installer was not rebuilt. The public version was not changed.
- No physical headset, ALVR server, or Pyrowave install was exercised.

| Stage | Commit | Host verification |
| --- | --- | --- |
| 0 Baseline | `6f08835712b32eb5c77c55a798eb768dff5fbc6d` | 231 passed before new tests. |
| 1 Capability discovery | `379f9654c433299d3e7b0b9158d200558872be53` | 21 capability tests. |
| 2 Property transactions | `474a5c5abdb87e146cc48afbfded710acdebff84` | 7 transaction tests. |
| 3 GPU level 7 | `eea8d175b095c96316f705f5b1384f85202d5a8f` | 20 GPU and override tests. |
| 4 Headset telemetry | `b98317f2f93e432bb0afffefe3449cb5cb18d073` | 8 parser tests. |
| 4 PC and streaming telemetry | `8b78ebf3610af9738f8c0ab213fca609c222466b` | 9 probe tests. |
| 5 Dashboard and analyzer | `e7f42fb92983dd268ba2c29f1d788214b2630ebb` | 15 analyzer and override tests. UI build succeeded. |
| 6 Benchmarks | `4a8cb1b058c7c78c26e6e2ea42be73d9c9595ebc` | 7 benchmark tests. |
| 7 Experimental refresh | `2977d8ae0ad86d1a8b992eadc6486dc1eab7b882` | 19 refresh and override tests. Scaling property is not written. |
| 8 Overlay pipe | `01a1c8c31eff090a00c95dbfd225df6aca220f20` | Release build. OpenVR overlay not loaded. |
| 9–13 Providers, ALVR, Pyrowave, profiles, diagnostics | `40e373e90db3d3658206755388f73ff2ca5e5b6f` | 13 integration tests. |
| 14 Full regression | `866b54ba80cf22a661139b7938b934dbf9a11d07` | 312 passed. That result was not a security review. |
| 15 Documentation | `866b54ba80cf22a661139b7938b934dbf9a11d07` | Version number was not changed. |

## Independent review

Review start: `866b54ba80cf22a661139b7938b934dbf9a11d07`.

| Review stage | Commit | What changed |
| --- | --- | --- |
| B Recovery | `2d560a3966f34cf8a40e67ad3fa49661c2599e6d` | A later apply keeps the first original. A fingerprint change writes nothing. |
| C GPU and refresh | `c130dd498b5478fbbb4bf90dc84e79da433af5c2` | Missing battery temperature refuses GPU level 7. Panel rate is parsed separately from property readback. |
| E Benchmarks | `2e180485f4c3077534685dec5bbfb7ab4608d595` | Timed 30/60/300 second sessions, warm-up, cancel, history, and comparison guards. |
| F Overlay pipe | `cb44381fa7851eeed124516d1ecb9d78099a1a45` | Per-process token and 1024-byte read limit. OpenVR stays unloaded. |
| G ALVR | `75970268cbb5fede1d809eaffe405ede0ee24052` | Generic numeric editor removed. One allowlisted plain number. No running-server override. |
| H Pyrowave | `8ab22c882b2152bbbbb197aee0152c79ecd8a4b7` | Settings are reported. Unverified schema paths are not written. |
| I Profiles | `66c1a5449a58c8ebb152442535cce8072e136b40` | Preferences are evaluated on apply and do not launch a provider. |
| D Dashboard | `c901c2223565c4c391da1324927d5f7cf2da165e` | Source labels, CSV/JSON export, and PC benchmark controls. |
| J Security review | `a5426af7283cf6d18470972155f789e7738b13e1` | Review notes and regression tests. See `SECURITY-REVIEW.md`. |

Final host verification after those commits:

- `dotnet restore MetaQuestTrayTool.sln -r win-x64 --locked-mode`
- Debug build: succeeded, 0 warnings.
- Release build: succeeded, 0 warnings.
- `dotnet test MetaQuestTrayTool.sln -c Release -r win-x64 --no-restore --collect:"XPlat Code Coverage"`: 332 passed, 0 failed, 0 skipped.
- `scripts/Test-Coverage.ps1`: line coverage 15.96%, floor 8%.
- Publish smoke wrote `publish/local-smoke/MetaQuestTrayTool.exe`.
- `scripts/build-installer.ps1` wrote `dist/MetaQuestTrayTool-Setup-1.1.37.exe` (53.3 MB). It was not published and the public version was not changed.
- No physical headset, ALVR server, or Pyrowave install was used.

Hardware acceptance remains outstanding. See `HARDWARE-ACCEPTANCE.md`.

## Host-side completion

Start: `53536cc907e1bf420dac5a1aa2b630edea180a73`.

| Stage | Commit | What changed |
| --- | --- | --- |
| 1 Thermal watch | `b293168` | Samples battery temperature only while GPU level 7 is applied and restores that property. |
| 2 Recovery | `ad2420d` | Corrupt files, reboot, overlap, and stale ownership fail closed. The first snapshot stays. |
| 3 Live monitor | `7fbb928`, `f4408ff` | Session monitor and Performance page. Unavailable metrics stay unavailable. |
| 4 Comparisons | `5ca936b` | PC GPU A/B and ABBA with restoration. Refresh and bitrate comparisons are not offered. |
| 5 Overlay process | `17b520d` | Separate process, Valve openvr v2.5.1. The tray does not load it. |
| 6 ALVR | `cf6afd6` | Existing bitrate and resolution leaves while the server is stopped. |
| 7 Pyrowave | `535714a` | SetValues body from control.py at 1b529ef. RestartSteamvr is not sent. |
| 8 Profiles | `49c708d` | Opted-in GPU level 7 when the provider and headset match. Other preferences stay unapplied. |
| 9 Security | `56c6796` | Command-shaped provider and session input writes nothing. |
| Overlay publish | `d871a0d` | The self-contained companion is included in the publish directory. |

Final host verification on 2026-11-24:

- `dotnet restore MetaQuestTrayTool.sln -r win-x64 --locked-mode` succeeded.
- Debug build of the app project: succeeded, 0 warnings.
- `dotnet test MetaQuestTrayTool.sln -c Release -r win-x64 --no-restore --collect:"XPlat Code Coverage"`: 368 passed, 0 failed, 0 skipped.
- `scripts/Test-Coverage.ps1`: line coverage 17.33%, floor 8%.
- `scripts/build-installer.ps1` wrote `dist/MetaQuestTrayTool-Setup-1.1.37.exe` (75.6 MB) and `publish/win-x64/overlay/MetaQuestTrayTool.Overlay.exe`. The installer was not published. The public version was not changed.
- No physical headset, ALVR server, Pyrowave dashboard, or SteamVR session was used.

The named pipe is not the overlay. Stored preferences are not profile application except the opted-in GPU path above. Provider detection is not complete provider management.

## Integration and reliability audit

Start: `399cddb48cb614a879f02303a687f5797d299465`. The public version stayed 1.1.37. Nothing was pushed or published.

| Stage | Commit | What changed |
| --- | --- | --- |
| A Thermal lifecycle | `8d824d5` | An owned GPU level 7 watch restores on cancellation, shutdown, sample budget, and unreadable samples. A replaced watch does not restore. A failed restore stays pending and blocks automatic reapply. |
| B Recovery | `e40701f` | A snapshot cancelled before any write is discarded. GPU level 7 refuses a missing fingerprint. |
| C Overlay | `166228d` | Elevated tray starts the companion unelevated. Pipe ACL is the current user, with a medium integrity label. SteamVR quit is acknowledged. Mouse input is requested and was not executed. |
| D Telemetry | `55dcb50` | The Performance page stops sampling and the companion when it unloads. |
| E Benchmarks | `5b69536` | Identical PC samples are refused. ABBA order is A-B-B-A. |
| F Pyrowave | `83f563e` | A post requires a parsed `video.pyrowave` object and rejects RestartSteamvr and UpdateClientList. No page posts it. |
| F ALVR | none | Library-only. No production caller and no unsafe in-library running-server bypass. No new editor was added. |
| G Profiles | `1687cb7` | A profile does not take restore ownership of a GPU level 7 value it did not apply. |
| H Installer | `39ceccf` | Setup closes the overlay companion before replacing files. The second runtime was left in place. |

Host verification after those commits, on 2026-11-24:

- `dotnet restore MetaQuestTrayTool.sln -r win-x64 --locked-mode` succeeded.
- Debug build of the app project: succeeded, 0 warnings.
- Release build of the app project: succeeded, 0 warnings. `dotnet build MetaQuestTrayTool.sln -c Release -r win-x64` fails with NETSDK1134, so the solution was not built with a RID.
- `dotnet test tests/MetaQuestTrayTool.Tests/MetaQuestTrayTool.Tests.csproj -c Release -r win-x64 --no-restore --collect:"XPlat Code Coverage"`: 376 passed, 0 failed, 0 skipped. That project is the only test project.
- `scripts/Test-Coverage.ps1`: line coverage 17.80%, floor 8%.
- `scripts/build-installer.ps1` wrote `dist/MetaQuestTrayTool-Setup-1.1.37.exe` (75.6 MB), its SHA-256 file, and `publish/win-x64/overlay/MetaQuestTrayTool.Overlay.exe`. The installer was not published.
- No physical headset, ALVR server, Pyrowave dashboard, or SteamVR session was used. The installer was not run against a machine that already had the companion open, and it was not installed into a path containing spaces.

## Independent engineering audit (2026-11-25)

Start: `6cdc3ee61e8acfae8618ce58ad6ca6d6d7e884a3`. Findings and roadmap: [../TODO/01-AUDIT-FINDINGS.md](../TODO/01-AUDIT-FINDINGS.md), [../TODO/MASTER-TODO.md](../TODO/MASTER-TODO.md).

| Commit | What changed |
| --- | --- |
| `b744f3c` | Advanced & Experimental Options expander readable in every theme; themed scroll bars; clipped rows wrap. |
| `ec2336e` | Updater download step accepts the beta installer name the check selects. |
| `a317f2a` | Restore clears an unset original; unsafe restore values refused; numeric Android thermal status; latch fails closed; experimental refresh released when turned off. |
| `4ea614f` | Thermal disclosure matches Meta's documentation that a pin overrides the OS severe-throttling step. |
| `18a2ec0` | Settings import treated as untrusted. |
| `3cf475c` | Research record for CPU/GPU levels, pins, and thermal effects. |
| `1daa080` | `docs/TODO/` planning system. |
| `b90e1e8` | Self-review: clear only with a recorded applied value; null imported profiles dropped. |
| `1ec16f3` | WPF STA tests in one non-parallel collection (intermittent test-host deadlock). |
| `7171689` | Long check box labels wrap. |

Final host verification on 2026-11-25:

- `dotnet restore MetaQuestTrayTool.sln -r win-x64 --locked-mode`: up to date.
- Debug build, `--no-incremental`: succeeded, 0 warnings, 0 errors.
- Release build, `--no-incremental`: succeeded, 0 warnings, 0 errors.
- `dotnet test -c Release --no-build --blame-hang-timeout 120s --collect:"XPlat Code Coverage"`: 481 passed, 0 failed, 0 skipped (baseline 412).
- `scripts/Test-Coverage.ps1`: line coverage 19.22 %, floor 8 %.
- `dotnet list package --vulnerable --include-transitive`: no vulnerable packages in any project.
- Self-contained publish (ReadyToRun, win-x64) to a temp folder outside the repo: `MetaQuestTrayTool.exe`, `platform-tools/adb.exe`, and `overlay/MetaQuestTrayTool.Overlay.exe` present.
- Desktop UI: offscreen renders of the Headset page in Pure Black, Dark, and Light, and a layout scan of every page at the default (658 px) and minimum (538 px) content width. The running tray was not launched from source because the installed tray was running (single instance) and settings paths cannot be redirected.
- The installer was not built. The version, tags, and releases were not changed. No physical headset was used.

