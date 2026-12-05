# Update Recovery Center

Open **Update Recovery Center…** from the Experimental tray’s main window. The tray starts one unelevated companion process for the window and reuses that window on a second click. Closing the window or ending the tray connection cancels active checks and releases the process when the work returns. Opening vendor guidance is a handoff to Meta’s support site. Follow those instructions after ending your PCVR session. [Meta Horizon Link troubleshooting](https://www.meta.com/help/quest/975178886590868/)

## What the checks read

- The dashboard shows the detected client version, update target and channel, Windows build and revision, and the current update assessment. The diagnostic results show both Oculus service states. **Healthy in sampled checks** requires readable logs, a detected client and version, and both services running. An unchecked installation or unreadable logs leave the update state unknown. A later verified outcome can mark an earlier failure resolved. An update retry leaves the outcome pending.
- **Check for Update Problems** samples up to six recent logs from known Oculus and OVRLibraryService folders. It reads up to 128 KiB from the head and 512 KiB from the tail, with a hard boundary between separated segments. The channel setting is reported separately from the build label in a runtime startup line.
- **Installation Integrity Check** inspects a fixed list of DLL paths, reports SHA-256 and uses Windows Authenticode policy with a local certificate and revocation cache. A trust result describes Windows’ local decision at check time. REC-001 requires independently approved fingerprints before a binary repair can be enabled. [Microsoft WinTrust data reference](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_data)
- **Export Diagnostic Report** includes derived findings, component-relative names, versions, service status, Windows error codes, and fingerprints. It omits raw log lines, full local paths, and IPC authorization data. **Recovery History** shows local journal entries, including handoffs to vendor guidance.

## REC-001 · Meta Daybreak update failure

The owner observed the issue on November 29 and December 4, 2026, on Windows 11 26H2 builds **26320.10022** and **26320.10137** with Meta Horizon Link PTC **210.0.0.99.541** attempting to update to **210.0.0.139.541**. The pattern correlates ErrorStartingHotSwap (11), Win32 error 3, Daybreak.Core.Io.InstallTrustedFile, HotSwapNonWholeFiles, PerformBlockInTransactionDeprecated, and a failure in the Casting directory in one attempt. The presence of a transaction stack frame alone is insufficient evidence of rollback. The check reports explicit rollback evidence separately.

The owner reported two successful experimental recoveries on the same computer. A separately retained December 4 backup of the pre-change Daybreak assembly has a valid Meta Authenticode signature and matches the experiment's recorded original hash. The modified archive's expected hash mismatch and the successful trial provide no assurance of transaction safety, signed package verification, future compatibility, or restoration. The currently installed signed assembly has a different fingerprint. Live REC-001 repair remains disabled. [Retained originals and research findings](investigations/2026-12-05-rec001-retained-original.md)

The recognizer ties the client hot swap, Casting install path, Win32 path-not-found, rollback, upgrade stack, and exit 11 to the same attempt. When a later retry starts, the report waits for that outcome before suggesting next steps. An old error without a qualifying current failure never enables recovery.

| Compatibility check | Current result |
| --- | --- |
| Current REC-001 signature on either recorded Windows build and PTC package pair | Diagnose the failure, check the installed candidate and display the reason live repair is unavailable |
| Missing package version, unknown channel, unreadable assembly or incomplete failure evidence | Report what is known and provide official Meta guidance |
| Different Windows build or revision, channel or package pair | Unsupported for REC-001 |
| Invalid Authenticode, unapproved original fingerprint or unapproved recovery procedure | Live repair unavailable. The approved original fingerprint list is empty |
| Verified later runtime or updater success | Earlier failure shown as resolved when the sampled evidence establishes the outcome |

For a current problem, use Meta's supported troubleshooting or installer after ending the PCVR session. Contact Meta Support with a redacted report if the failure persists. [Meta Horizon Link troubleshooting](https://www.meta.com/help/quest/975178886590868/)

The retained December 4 logs show core package version mismatches for runtime and installer components, followed by the runtime starting on the exact target version in a later session. The retained November 29 logs include an icon-generation transaction rollback. A core package mismatch counts as one failed attempt within the correlated block. Download completion and unrelated service exit codes provide no confirmation of a core upgrade. A later startup on the target can make earlier recorded failures historical. Missing evidence leaves the current outcome unconfirmed. [Phase 2 evidence and acceptance](investigations/2026-12-05-recovery-center-phase-2.md)

## Companion and recovery boundaries

The tray and companion exchange a short-lived, single-use grant over inherited standard input and an authenticated local pipe. Windows account, session, integrity, pipe ownership, registered process identity, exact application build, and a per-launch secret are checked before the diagnostic engine starts. The tray keeps the connection open for the window’s lifetime. The Recovery Center uses the existing bridge security primitives and exposes only focus and lifetime signals on this connection. Its current operations require no administrative privileges. A future privileged recovery needs a dedicated allowlisted bridge operation and a fresh server-side gameplay and recovery-policy check.

The launch protocol protects integration on the local Windows desktop. A user or administrator who can replace or modify the host’s binaries or inject into the running host controls that trust boundary. Administrator launches retain the existing protected-installation checks. Source redistribution follows the project license. [Project license](../LICENSE.txt)

The local journal lives under the current account’s Local AppData in the MetaQuestTrayTool recovery folder. Selecting a history entry shows whether the active artifact and backup are still eligible for restoration. Missing or corrupt backups, unreadable journals, inaccessible files, insufficient staging space, and changed or newer contents can make restoration unavailable. The restoration engine independently checks the journal and approved fingerprints, saves state before replacement, rechecks the PCVR safety gate, and verifies the resulting file. A pending journal remains available for inspection after a host or companion exit. If the verified original is already in place, fresh consent can close the entry without replacing it. Live Meta file restoration requires approval of a Meta recovery target.

An authenticated Debug companion exposes a separate development rehearsal. It uses a fixed synthetic file in a disposable installation, with operation-specific consent, progress and cancellation, a verified backup, a persistent journal, simulated update exit codes, and final artifact verification. It can rehearse success or failure and restore an interrupted or failed fixture with fresh consent. An unexpected or newly updated file stays in place. The Release dashboard offers read-only diagnostics, eligibility, history, report export, the disclaimer, official Meta guidance and a link to the [MetaQuestTrayTool project](https://github.com/Eliminater74/MetaQuestTrayTool).

The Release companion has standard-token packaged-file evidence. Installed launch, upgrade, uninstall, mixed-integrity communication and physical PCVR cases still require acceptance before diagnostics-only Experimental distribution. They can be verified while live repair stays disabled. [Installed-system acceptance checklist](research/RECOVERY-INSTALLED-ACCEPTANCE.md)

## Experimental recovery disclaimer

**Draft wording pending legal review before any public distribution.** The in-app draft is identified as **2026-12-05-draft.2**.

MetaQuestTrayTool and PureFusion VR are independently developed, unofficial projects. They have no affiliation with, endorsement from, or support obligation from Meta. Meta and its licensors retain their rights in their software, names, and assets.

Experimental recovery may modify third-party software. The operation may fail or cause instability, data corruption, failed updates, interruptions, or loss of functionality. Backups and restoration can fail and cannot guarantee a return to the prior state. Before authorizing an operation, review its scope, prerequisites, and verification and restoration instructions. You voluntarily accept the risks of the specific operation to the extent permitted by applicable law.

The project software is provided “as is” under the repository license. Warranty limitations and any applicable liability limits are subject to applicable law and any rights that law preserves. Third-party software and data remain subject to their own licenses, terms, and applicable law. Users and distributors must respect restrictions on use, modification, copying, and distribution. The integrated companion carries the project’s copyright and license notices. [Project license](../LICENSE.txt)

An experimental operation requires a fresh acknowledgment of all five statements for that individual operation. The dialog starts with every box cleared. Consent expires after five minutes and is bound to the recovery ID, operation ID, and backup or restore action. The journal records those values with the disclaimer version and UTC consent time. Existing draft.1 journals remain readable and any later restoration requires fresh consent under the current draft. A disabled procedure presents the disclaimer in preview mode.
