# REC-001 retained vendor original

## December 4 provenance

The retained December 4 research directory includes `backup/Daybreak-librarian-original.dll`. Windows Authenticode validated the file under Meta Platforms, Inc. The December 4 local experiment log records the same SHA-256 and valid signature for the installed original at 21:27:32 EST, immediately before recording creation of the backup. Retained December 4 Meta service logs associate the run with the Public Test Channel (PTC) update from **210.0.0.99.541** to **210.0.0.139.541** on Windows 11 26H2 build **26320.10137**. The backup establishes a signed original for the December 4 incident. No independently authenticated artifact ties that fingerprint to the November 29 observation on **26320.10022**, and the managed assembly version alone cannot identify a Meta package.

| Artifact | Managed, file and product version | Windows Authenticode | SHA-256 |
| --- | --- | --- | --- |
| Retained December 4 pre-change backup | 1.1.0.0 | Valid, Meta Platforms, Inc. | `4E61FA3859318415FBE5A4079B1925D045DFE51188A649DD3DD528F119CE7F3C` |
| Modified research DLL, identical in both archive entries and the retained copy | 1.1.0.0 | HashMismatch | `BDE86B7D00812EAB956F392D22DAE593FDFA338809B9481AC8B748192D231C22` |
| Working post-update installed DLL | 1.1.0.0 | Valid, Meta Platforms, Inc. | `485BA87E1A750A2B584B35E1CB13C2AE51711AB8D6075AA056F44D7C5EB3C4E7` |

The two valid signatures identify the same Meta signing certificate, thumbprint `4FB8B255A20FDE3C8C7123EFA02970DFC7459877`. The research assembly retains signature metadata from the source assembly. `HashMismatch` is expected after modification and shows that the original signature does not authenticate the changed bytes. Neither that result nor the recorded successful trial establishes future compatibility, correct rollback, or preservation of package verification. The pre-change backup is retained separately from the archive. Only metadata and hashes were read. The working installation and retained artifacts were left untouched.

## Supported diagnosis and vendor options

REC-001 recognizes one correlated client hot swap with a Casting install failure, Win32 path-not-found (3), `InstallTrustedFile`, the core upgrade stack, rollback, and `ErrorStartingHotSwap` (11). The two recorded build revisions and the PTC update pair define the diagnostic compatibility window. A retry in progress needs its own outcome and a later successful update can resolve the earlier failure. Production, other builds or package pairs, and insufficient evidence cannot qualify for REC-001.

Meta lists rebooting, using its current installer for installation problems and turning off headset PTC when preview software interferes with Link. A user with a resolved failure can retain the report for reference. Persistent failures can be escalated to Meta Support with a redacted report. [Meta Horizon Link troubleshooting](https://www.meta.com/help/quest/975178886590868/) · [Official Link installer](https://www.meta.com/quest/setup/)

## Approval still required

- Bind the December 4 candidate to its exact target and package in an independently reproducible disposable installation. Obtain separate provenance for any additional build or package pair before expanding support.
- Approve a trusted recovery procedure through vendor, licensing and disclaimer review. Verify package signing, transaction commit and rollback, successful update, runtime and Casting, and verified restoration or preservation of newer signed files after interruption.
- Demonstrate service and active PCVR interlocks, narrow privilege if the procedure requires it, fresh consent, and safe cleanup in the accepted environment.

The approved fingerprint list remains empty and the live operation stays disabled. The diagnostic companion can be qualified independently. [Recovery Center compatibility and limitations](../UPDATE-RECOVERY-CENTER.md)
