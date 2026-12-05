# Update Recovery Center Phase 2 evidence

## Package and desktop scope

The starting installer was the Experimental development build from **0e4d5c9122bd233f34ae90b0cf907ec70d72278c**. Its local SHA-256 was independently recomputed as `3B2DD301AB73ADA563B4E33F7AA8F5C947B16C17598DB46CEBF9BE408C226D40`. The packaged tray and companion reported the same build identity.

The installed tray was running on the test PC, and a Windows Sandbox or Hyper-V test desktop was unavailable. A disposable standard-token host loaded the actual packaged tray launcher assembly beside the actual packaged WPF companion. The test confirmed an authenticated window at standard integrity, focus requests retaining the same process, process exit and launcher release on close, reopen after close, companion termination leaving the host usable, clean companion exit on host shutdown, successful host restart, and companion exit when the restarted host was terminated.

This isolates the packaged launcher and process lifecycle. Full installed-tray startup and main-window navigation, installer upgrade and uninstall, and elevated tray to standard companion acceptance still require a disposable Windows desktop. The three existing elevated bridge tests likewise require a high-integrity test host.

## Field evidence

- **November 29.** The retained librarian log records an explicit rollback and code 49 during icon generation. A later generic exit code zero is also present. These are negative controls for identifying an update failure or successful core upgrade.
- **December 4.** Retained runtime service logs record package-version mismatches for core runtime and installer components while moving from **210.0.0.99.541** to **210.0.0.139.541**. The mismatch entries precede the old tail-only sampling window. A later runtime service startup header reports **210.0.0.139.541**. The header’s runtime build label does not establish the selected update channel.
- The source logs were used read-only. Regression fixtures reconstruct selected message formats with synthetic identifiers. The full reported `InstallTrustedFile`/Casting hot-swap chain was unavailable in the retained records consulted, so the full-signature fixture remains synthetic. The private archive supplied context and stayed outside the project.
- The updated WPF companion’s on-demand scan read six logs and reported two earlier failure groups, with no complete REC-001 signature. It showed **210.0.0.139.541** from the most recent sampled runtime startup, an unknown staged version, and **Historical update failure**. The application reported a later startup on the target without recommending recovery of the functioning installation.

## Automated verification

Debug and Release each built with zero warnings and passed 1,817 tests, with the three Windows elevation cases skipped. Release line coverage was 37.87% across all four product assemblies. Tests used temporary file fixtures for the backup, replacement and interrupted-operation cases.

## Pending acceptance

In a disposable Windows desktop, verify installer upgrade and uninstall, the Recovery Center button from the actual main window in both integrity layouts, unelevated companion identity, report export, and closing or restarting either process. Run the three elevated bridge cases separately from real Meta or headset operation. Binary repair requires approval of the specific target, publisher provenance, licensing, backup, PCVR interlock, and restoration.
