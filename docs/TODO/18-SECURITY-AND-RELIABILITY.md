# 18 — Security, reliability, and resource use

Earlier reviews: [../research/SECURITY-REVIEW.md](../research/SECURITY-REVIEW.md), [../SECURITY.md](../SECURITY.md). This file tracks what remains after the 2026-11-25 audit.

## Reviewed in this audit

| Area | Result |
| --- | --- |
| External processes | `ArgumentList` everywhere for adb and tools; async waits with kill-on-timeout. |
| ADB shell construction | Fixed-name commands; property names and values validated for transactions; restore values now validated (SEC-001). Custom ADB lines are user-authored shell by design. |
| Unrelated Android devices | Commands only to the classified, trusted headset serial; no automatic disconnects of other devices; no `adb kill-server`. |
| Process termination | Only user-listed overlay names (with a never-kill list), owned child processes, and SteamVR runtime processes during a SteamVR restart. |
| Overlay IPC | Current-user pipe ACL, 128-bit token via stdin, fixed-time compare, 1024-byte line limit, no elevation of the companion. |
| Updater | GitHub API over HTTPS, asset name derived from the tag, exact release-download path, size and SHA-256 from GitHub's asset digest, private temp directory, file lock until launch. Beta name fix in `ec2336e`. |
| Recovery journals | Atomic replace with `.bak`; corrupt or unsafe files fail closed and are left in place. |
| Settings import | Now untrusted: experimental opt-ins off and a review of command-capable content (SEC-002). |
| Logging | Support ZIP redacts IPs, MAC/BSSID, emails, and user paths. Custom command lines are logged when applied; see SEC-004. |

---

### SEC-001 · Validate restore values before they reach the headset shell
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · **Commit:** `a317f2a`
- **Description:** Unsafe device originals are not snapshotted. Unsafe recovery entries count as corrupt. `ClearProp` accepts only plain `debug.*` names.

### SEC-002 · Untrusted settings import
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · **Commit:** `18a2ec0`
- **Description:** Experimental opt-ins are turned off on import. Command lines, launch arguments, overlay kill names, and a disabled trust check are listed for review.

### SEC-003 · Quote values in `AdbService.SetProp`
- **Priority / Status:** P3 · READY FOR IMPLEMENTATION
- **Description:** `SetProp` passes `setprop name value` as separate arguments that adb joins for the device shell. All current callers use fixed names and numeric values, and transactions validate values, so nothing is exploitable today. Make the method itself safe: validate name and value with the transaction patterns, and reject anything else.
- **Acceptance:** Unit test that `SetProp` throws for a value containing a space, `;`, `$`, a backtick, or a quote.

### SEC-004 · Redact custom command lines in logs and support bundles
- **Priority / Status:** P3 · PLANNED
- **Description:** Custom ADB/CLI lines can contain secrets, such as Wi-Fi passwords sent with "paste text". Log a hash and length instead of the full line, and redact them from the support ZIP's settings copy.

### SEC-005 · Authenticode signing of releases
- **Priority / Status:** P3 · BLOCKED (budget)
- **Description:** Already tracked in root `TODO.md`. Prefer cloud signing with Actions secrets; never commit a key.

### SEC-006 · Keep ADB off the UI thread at startup
- **Priority / Status:** P3 · IMPLEMENTED
- **Description:** `App.OnStartup` now runs `RecoverPendingLease` and `PerformanceOverrideCoordinator.RecoverSnapshotWithoutWatch` on a background task, so a stored lease can no longer block the tray icon behind 20 s adb timeouts. A concurrent apply during recovery is refused by the property operation lock and can be retried.
- **Acceptance:** With a lease file present and no headset, the tray icon appears in under 2 s (manual check; not measured by agents).
- **Commit:** Phase 2 Stage 2 (thermal protection commit).

### SEC-007 · Dependency and supply-chain checks
- **Priority / Status:** P2 · IMPLEMENTED (keep)
- **Description:** CI runs locked restore, `dotnet list package --vulnerable --include-transitive`, CodeQL, and pinned action SHAs. Bundled `platform-tools/adb.exe` comes from Google. Record its version and hash in the release notes for each update.

## Resource use (tray runs all day)

### RES-001 · Measure idle CPU and memory
- **Priority / Status:** P2 · PLANNED
- **Description:** Measure idle CPU % and working set over 30 minutes with the main window closed, with and without a PCVR session, and record the numbers in this file. Watchers are `DispatcherTimer`s with idle cadences (`IdleCadence`); verify none spins faster than its documented interval.
- **Acceptance:** Idle CPU < 0.5 % average on a mid-range PC; no working-set growth over 8 hours.

### RES-002 · Process spawn budget
- **Priority / Status:** P3 · PLANNED
- **Description:** Count external process launches per minute (adb, nvidia-smi, powercfg, ODT CLI) when idle and when in a session. Target: zero adb launches while idle (already the v1.1.37 goal; see GPU-009 for the remaining exception).

### RES-003 · Long-session stability
- **Priority / Status:** P3 · PLANNED
- **Description:** 8-hour soak with Link sessions starting and stopping every 20 minutes. Check handle count, GDI objects, timers, and log file size.
