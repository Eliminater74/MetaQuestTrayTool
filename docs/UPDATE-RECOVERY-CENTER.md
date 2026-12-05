# Update Recovery Center

Open **Update Recovery Center…** from the Experimental tray’s main window. The tray starts one unelevated companion process for the window and reuses that window on a second click. Closing the window or ending the tray connection cancels active checks and releases the process when the work returns. Opening vendor guidance is a handoff to Meta’s support site. Follow those instructions after ending your PCVR session. [Meta Horizon Link troubleshooting](https://www.meta.com/help/quest/975178886590868/)

## What the checks read

- The overview shows the detected client version, Windows build and revision, and Meta update channel. The diagnostic results show both Oculus service states. A source can report **Unknown** when its evidence is unavailable.
- **Check for Update Problems** reads at most six distinct log tails, up to 512 KiB each, from bounded, nonrecursive samples of known Oculus and OVRLibraryService folders. It considers files modified in the last 30 days. An explicit target version in the service log is labeled separately from a version read from a staged client.
- **Installation Integrity Check** inspects a fixed list of DLL paths, reports SHA-256 and uses Windows Authenticode policy with a local certificate and revocation cache. A trust result describes Windows’ local decision at check time. REC-001 requires independently approved fingerprints before a binary repair can be enabled. [Microsoft WinTrust data reference](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_data)
- **Export Diagnostic Report** includes derived findings, component-relative names, versions, service status, Windows error codes, and fingerprints. It omits raw log lines, full local paths, and IPC authorization data. **Recovery History** shows local journal entries, including handoffs to vendor guidance.

## REC-001 · Meta Daybreak update failure

The owner observed the issue on November 29 and December 4, 2026, on Windows 11 26H2 builds **26320.10022** and **26320.10137** with Meta Horizon Link PTC **210.0.0.99.541** attempting to update to **210.0.0.139.541**. The pattern correlates ErrorStartingHotSwap (11), Win32 error 3, Daybreak.Core.Io.InstallTrustedFile, HotSwapNonWholeFiles, PerformBlockInTransactionDeprecated, and a failure in the Casting directory in one attempt. The presence of a transaction stack frame alone is insufficient evidence of rollback. The check reports explicit rollback evidence separately.

The owner reported two successful experimental recoveries on the same computer. The private reference archive was inspected as data. Production suitability, package schemas on other builds, binary provenance, licensing, and restoration acceptance remain open. The diagnostic may report a matching, incomplete, unsupported, or historical configuration. REC-001 binary repair remains disabled.

## Companion and recovery boundaries

The tray and companion exchange a short-lived, single-use grant over inherited standard input and an authenticated local pipe. Windows account, session, integrity, pipe ownership, registered process identity, exact application build, and a per-launch secret are checked before the diagnostic engine starts. The tray keeps the connection open for the window’s lifetime. The Recovery Center uses the existing bridge security primitives and exposes only focus and lifetime signals on this connection. Its current operations require no administrative privileges. A future privileged recovery needs a dedicated allowlisted bridge operation and a fresh server-side gameplay and recovery-policy check.

The launch protocol protects integration on the local Windows desktop. A user or administrator who can replace or modify the host’s binaries or inject into the running host controls that trust boundary. Administrator launches retain the existing protected-installation checks. Source redistribution follows the project license. [Project license](../LICENSE.txt)

The local journal lives under the current account’s Local AppData in the MetaQuestTrayTool recovery folder. The restoration engine uses operation-specific, compiled targets with verified original and expected post-operation hashes. It refuses redirected paths and unexpected file contents, saves state before replacement, and verifies the new file afterward. If the host or companion exits, a pending journal remains available for inspection and a fresh restoration decision. This development build has no approved Meta file repair target, so **Restore Original Files** is unavailable in the window. Automated restoration tests exercise synthetic files in temporary directories.

## Experimental recovery disclaimer

**Draft wording pending legal review before any public distribution.** The in-app draft is identified as **2026-12-05-draft.1**.

MetaQuestTrayTool and PureFusion VR are independently developed, unofficial projects. They have no affiliation with, endorsement from, or support obligation from Meta. Meta and its licensors retain their rights in their software, names, and assets.

Experimental recovery may modify third-party software. The operation may fail or cause instability, data corruption, interruptions, or loss of functionality. Backups and restoration can fail and cannot guarantee a return to the prior state. Before authorizing an operation, review its scope, prerequisites, and verification and restoration instructions. You voluntarily accept the risks of the specific operation to the extent permitted by applicable law.

The project software is provided “as is” under the repository license. Warranty limitations and any applicable liability limits are subject to applicable law and any rights that law preserves. Third-party software and data remain subject to their own licenses, terms, and applicable law. Users and distributors must respect restrictions on use, modification, copying, and distribution. The integrated companion carries the project’s copyright and license notices. [Project license](../LICENSE.txt)

An experimental operation requires a fresh acknowledgment of all five statements for that individual operation. The dialog starts with every box cleared. The journal records the recovery ID, disclaimer version, and UTC consent time. Consent cannot be reused or override a disabled procedure.
