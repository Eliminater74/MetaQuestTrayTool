# Privileged IPC bridge (SEC-010)

**Status:** Experimental, on `experimental` only (not in any release yet). Implemented with automated tests; the
Windows and hardware acceptance checks in [HW-034](research/HARDWARE-ACCEPTANCE.md#hw-034--privileged-bridge-and-unelevated-control-p2)
have not been run. Tracked as SEC-010 in [TODO/18-SECURITY-AND-RELIABILITY.md](TODO/18-SECURITY-AND-RELIABILITY.md).

The bridge lets **unelevated** Meta Quest Tray Tool programs ask the **elevated tray** for status and for a small,
fixed set of changes. It is the foundation the future PureFusion VR menus will use: a SteamVR overlay or a Meta
overlay runs unelevated (SteamVR's desktop interaction cannot drive elevated windows because of Windows UIPI) and
talks to the same backend through the same API. It is **not** a VR menu, not a dashboard and not a full migration of
the desktop UI: the tray's own windows still run in the elevated process (see [Migration](#migration-status)).

Contents: [Architecture](#architecture) · [Privilege classification](#privilege-classification) ·
[Protocol](#protocol) · [Authentication and authorization](#authentication-and-authorization) ·
[Operation allowlist](#operation-allowlist) · [Elevation and consent](#elevation-and-consent) ·
[Threat model](#threat-model) · [Lifecycle and failure handling](#lifecycle-and-failure-handling) ·
[Diagnostics](#diagnostics) · [Future VR menus](#future-vr-menu-integration) · [Migration status](#migration-status) ·
[Security review](#security-review-2026-11-30) · [Tests](#tests)

## Architecture

```
 Bridge Control window (unelevated)        future SteamVR / Meta overlay menu (unelevated)
        │  MetaQuestTrayTool.exe --bridge-client         │  (same client API)
        └──────────────┬──────────────────────────────────┘
                       │  BridgeClient  (src/MetaQuestTrayTool.Bridge, no WPF / OpenVR / Meta dependency)
                       ▼
        \\.\pipe\MetaQuestTrayTool.PrivilegedBridge.v1   local only, explicit DACL + label
                       │
                       ▼  BridgeServer: token capture → authorization → version → bounded parse →
                       │  allowlist → parameter validation → policy gate → handler → read-back → reply
        Meta Quest Tray Tool (elevated tray = privileged backend)
           PrivilegedBridgeHost → PrivilegedBridgeBackend → AppBridgeBackendServices
           → the tray's existing guards and services (OVRService restart guard, OpenXR switch + read-back,
             Link registry reader, Observe Only, profile and session state)
```

| Part | Where | Responsibility |
| --- | --- | --- |
| Protocol, serializer, framing | `src/MetaQuestTrayTool.Bridge/Protocol`, `Serialization`, `Transport` | Versioned envelope, operation and status enums, typed payloads, catalog, strict JSON, length-prefixed frames |
| Transport security | `src/MetaQuestTrayTool.Bridge/Security` | Pipe security descriptors, native endpoint creation, client token capture, client authorization, endpoint verification |
| Server core | `src/MetaQuestTrayTool.Bridge/Server` | Accept loops, generic policy gate, single-mutation lock, request journal, budgets, statistics |
| Client | `src/MetaQuestTrayTool.Bridge/Client` | Connect with minimal rights, verify the endpoint, send, read, connection state, back-off, rejection self-test |
| Backend | `src/MetaQuestTrayTool/Services/Bridge` | Hosting in the tray, the operations, the tray adapter, Bridge Control launch, support report |
| Demonstration client | `src/MetaQuestTrayTool/Views/BridgeControlWindow.xaml` | Unelevated desktop window over `BridgeClient` |

**Reused, not duplicated.** The backend is the existing elevated tray process: no new elevated process, Windows
service, scheduled task or UAC prompt. Operations call the tray's existing code paths (`App.AssessOvrServiceRestart`,
`App.RestartOvrServiceAndVerifyGlobals`, `OpenXrRuntimeService.SetResult`, `LinkSettingsService.TryReadStored`,
`AutomationPolicy`), so there is one configuration owner and one writer. Bridge Control is started unelevated through
the existing session helper (`SessionHelperClient.TryLaunchExe`), the same path that starts SteamVR. Pipe I/O follows
the session helper's lessons (no BOM, bounded waits on overlapped I/O). The existing session-helper and overlay pipes
are unchanged in purpose; the session-helper client was hardened (identification-level impersonation, finding B-5).

## Privilege classification

From the audit of the tray (2026-11-30). "Elevated today" means the tray runs it in its elevated process.

| Class | Operations | Notes |
| --- | --- | --- |
| **1. Needs Administrator** | OVRService start / stop / restart (`OculusRuntimeService`), OVRService boot start type (`sc.exe config`), OpenXR `ActiveRuntime` in HKLM (64- and 32-bit views), Air Link → SteamVR `PreventDashLaunch` and `CoreChannel` (HKLM, `DashToSteamVrService`), the elevated logon task (`schtasks /Create … HighestAvailable`), closing overlay tools that run elevated, Setup (requests its own elevation) | Only these benefit from the tray's elevation. |
| **2. Needs the interactive user's context** | Meta Link encoding values (Air Link Stability preset, explicit H.264, sliced encoding, dynamic bitrate) in **HKCU**`\Software\Oculus\RemoteHeadset`; HKCU Run entry; `%APPDATA%\MetaQuestTrayTool` (settings, profiles, logs, recovery journals); Steam and Meta per-user configuration (`HKCU\Software\Valve\Steam`, Oculus libraries, `openvrpaths.vrpath`); starting Steam / SteamVR / games / Meta Horizon Link unelevated (session helper); default audio devices; monitor sleep and keep-awake; Windows HDR; hot keys, voice, notifications, tray icon | Correct today only because the elevated token is the same account as the desktop (split UAC token). See [user context](#user-context-correctness). |
| **3. Ordinary user privilege** | ADB (server and headset commands), Oculus Debug Tool CLI (believed not to need elevation; not verified), power plan switching (`powercfg`), GPU detection, update checks and downloads, process and session watching, Link probes, reading HKLM (OpenXR, service state, USB) | Could run in an unelevated frontend later. |
| **4. Never through the bridge** | Custom ADB and ODT command lines (user-authored shell), the session helper's arbitrary EXE / URI launch, game launch arguments, settings import / export (file paths), installer and updater launch, logon-task changes, ending processes by name, arbitrary registry, turning Observe Only **off**, prerelease update-channel opt-in (needs the desktop confirmation), elevation requests | Excluded by construction: none of them can be expressed in the protocol. |

### User-context correctness

- The backend accepts only clients whose token **user SID and session equal the tray's own**. When a standard user's
  tray was elevated with another administrator's credentials (over-the-shoulder UAC), the tray's HKCU and
  `%APPDATA%` belong to that administrator; the bridge then refuses the interactive user's clients
  (`DifferentUser`) instead of reading or writing the wrong profile.
- The only HKCU access through the bridge is a **read** of the stored Link values (`LinkStoredSettings`,
  `QueryRuntimeConfiguration`). Link writes stay on the desktop (Quest Link page, presets, profiles).
- The pre-existing over-the-shoulder case for the desktop UI itself (elevated tray writing another administrator's
  HKCU) is unchanged and listed under [residual limitations](#residual-limitations).

## Protocol

One request per connection; protocol version **1**.

1. Client opens `\\.\pipe\MetaQuestTrayTool.PrivilegedBridge.v1` with `FILE_READ_DATA | FILE_WRITE_DATA |
   FILE_READ_ATTRIBUTES | READ_CONTROL | SYNCHRONIZE` and `SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION`
   (the backend may identify the client, never act as it).
2. Client verifies the endpoint (owner, server session, server image) **before writing anything**.
3. Client writes an 8-byte preamble: `MQTB`, version (UInt16 LE), two zero bytes.
4. Backend captures the client token (it must read before Windows allows this), authorizes, checks the version.
5. Client writes one frame: 4-byte little-endian length + UTF-8 JSON `BridgeRequest`
   `{ProtocolVersion, RequestId (GUID), Operation, Payload?, ClientName?}`; at most **16 KiB**.
6. Backend replies with one frame `BridgeResponse` `{ProtocolVersion, RequestId, Operation, Status, Message,
   Executed, Payload?, DurationMilliseconds}`; at most **256 KiB**; then waits (≤ 5 s) for the client to close.

**Parsing rules.** System.Text.Json with only the concrete type the catalog names; no type discriminators, no
`object` members; unknown members, missing required members, duplicate member names, comments, trailing commas,
content after the object, invalid UTF-8, depth > 16, strings > 4096 characters and members > 128 characters are
refused. Enums are exact, case-sensitive declared names (integers, case variants and comma lists are refused — the
framework converter would accept `"A, B"` as `A|B`). Parse errors name the JSON path, never the offending value.

**Status codes** (`BridgeStatus`): `Success`, `UnsupportedOperation`, `InvalidRequest`, `Unauthorized`,
`IncompatibleProtocol`, `BackendUnavailable`, `AdministratorRequired`, `ChangesNotAllowed`, `ConfirmationRequired`,
`BlockedActivePcvr`, `BlockedObserveOnly`, `BlockedProfileActive`, `Busy`, `NotAvailable`, `Timeout`, `Cancelled`,
`InternalError`, `VerificationFailed`, `DuplicateRequest`, `MessageTooLarge`, `EndpointUntrusted`. Only `Success`
means the change was made **and read back**. `Executed` says whether a change was performed or started, so a timeout
or a failed read-back is never mistaken for "nothing happened" or for success.

**Timeouts.** Connect 2 s (the client never retries beyond it); preamble and request 5 s; reply write and drain 5 s;
execution budget per operation (reads 10 s, OpenXR 20 s, OVRService restart 120 s); the client waits budget + 5 s.

## Authentication and authorization

**Endpoint (Windows-enforced).** Created natively with `CreateNamedPipe`:
`PIPE_REJECT_REMOTE_CLIENTS`; `FILE_FLAG_FIRST_PIPE_INSTANCE` on the first instance (creation fails if anyone holds
the name); **all four instances created at start** and reused with `DisconnectNamedPipe`, never closed and recreated,
so the pipe is at its instance limit and nobody — this process included — can add an instance for clients to land on.
Security descriptor (SDDL), chosen from the backend's own token:

| Layout | Descriptor |
| --- | --- |
| Elevated backend | `O:BA D:P(D;;GA;;;NU)(A;;GA;;;BA)(A;;0x120083;;;<user SID>) S:(ML;;NWNR;;;ME)` |
| Unelevated backend | `D:P(D;;GA;;;NU)(A;;GA;;;<user SID>) S:(ML;;NWNR;;;ME)` |

`NU` (network logons) is denied first. `0x120083` is the client mask above: it omits `FILE_CREATE_PIPE_INSTANCE`
(0x4, which `GENERIC_WRITE` includes), `WRITE_DAC` and `WRITE_OWNER`, so an ordinary `GENERIC_WRITE` client is refused
by Windows itself. No Everyone, no Anonymous. The Medium label with no-write-up / no-read-up keeps Low-integrity and
AppContainer processes (browser sandboxes) out even as the same user; it is also set explicitly after creation and the
bridge does not start without it.

**Client (backend side).** The identity is the token Windows captured when the client opened the pipe
(`ImpersonateNamedPipeClient` at identification level → `OpenThreadToken(OpenAsSelf)` → `RevertToSelf`; the process
fails fast rather than continue impersonating). Refused, in this order: no token (`IdentityUnavailable` /
`Anonymous`), anonymous, network logon (NETWORK group), **another user**, **another session**, AppContainer,
restricting SIDs (`TokenRestrictedSids`; not `TokenHasRestrictions`, which every UAC-filtered admin token sets),
integrity below Medium, and finally — advisory only — a client executable outside the tray's folder
(`GetNamedPipeClientProcessId` can be set by the client end, so this filter only stops casual callers). The
client-supplied `ClientName` is shown in logs (sanitized) and never authorizes anything.

**Endpoint (client side).** Before sending, the client reads the server process ID and session (`GetNamedPipeServer*`),
the server image (`QueryFullProcessImageName`) and the pipe owner (`GetSecurityInfo`). Trusted only if the session is
the client's, the image is the expected `MetaQuestTrayTool.exe`, and the owner is **Administrators or SYSTEM**
(`ElevatedBackend`; a medium process cannot create an object owned by Administrators) or **the client's own user**
(`UnelevatedBackend`). By default the client sends **changes only to an `ElevatedBackend`** (finding B-3): an
impostor can only look unelevated, so it never receives a change request or a chance to fake its success.

### Policy gate for changes

Applied by the server to every mutating operation from **live** state, in this order, before any handler runs:
parameter validation (an invalid value is always `InvalidRequest`) → replay check (`DuplicateRequest`) → **changes
allowed** (`ChangesNotAllowed`) → **Observe Only** (`BlockedObserveOnly`: the backend cannot tell a person from another
same-user program, so the bridge never changes anything in that mode) → **elevated backend**
(`AdministratorRequired`) → **confirmation** (`ConfirmationRequired`) → **one change at a time** (`Busy`, never
queued). Handlers then apply the operation's own safeguards immediately before acting (below).

## Operation allowlist

| Operation | Kind / privilege | Request → response | Safeguards and failures |
| --- | --- | --- | --- |
| `QueryBackendStatus` | Read | `EmptyRequest` → `BackendStatusResponse` (version, protocol range, PID, session, elevation, integrity, changes allowed, Observe Only, profile, PCVR session, uptime) | — |
| `QueryCapabilities` | Read | → `CapabilitiesResponse` (every operation and setting with availability and the reason) | Advisory; every request is checked again |
| `QueryServiceStatus` | Read | → `ServiceStatusResponse` (OVRService only, fixed name; status, boot policy, mutation running, restart availability) | — |
| `QueryRuntimeConfiguration` | Read | → `RuntimeConfigurationResponse` (OpenXR 64/32-bit active runtime, installed runtimes, saved preference, stored Link values, PCVR session) | Link values unreadable → reported as such, never as zero |
| `ReadApprovedSetting` | Read | `ReadSettingRequest{Setting}` → value, source, writable | `OpenXrActiveRuntime`, `OpenXrPreferredRuntime`, `ObserveOnly`, `UpdateChannel`, `LinkStoredSettings` |
| `ApplyApprovedSetting` | Configuration · Administrator | `ApplySettingRequest{Setting, Value, Confirmed}` → requested, read-back, verified | Only `OpenXrActiveRuntime`, only exactly `Meta` or `SteamVR`. Refused when the runtime is not installed through **administrator-controlled sources** (finding B-1), while a game profile is active, and during a live PCVR session unless the target is the rendering runtime (`OpenXrRuntimeService.AutomaticSwitchAllowed`, read now). Same path as the tray menu: saved preference (UI thread), HKLM write, HKLM read-back → `VerificationFailed` if it differs. Idempotent. |
| `RestartRuntimeService` | Disruptive · Administrator | `RestartRuntimeServiceRequest{Confirmed}` → restarted, Link registry verified, status after | Needs confirmation. Never twice per request ID; **60 s cooldown** between bridge restarts (finding B-2); the tray's restart guard is re-run immediately before (no live VR session of any kind, no game profile, no other service operation, elevated), and the tray's own restart checks again and verifies the Link registry afterwards. A refusal at that last re-check is reported as blocked, not as a failure. |
| `QueryOperationResult` | Read | `OperationResultRequest{RequestId}` → known, pending, status, executed | Changes are recorded 15 minutes (256 entries); reads are not recorded |

**Deliberately excluded:** any generic execute / command / script operation; executable, file, registry, service or
DLL names or paths as parameters (a reflection test fails if a request type gains such a member or any other string
than `ApplySettingRequest.Value`); ADB shell; Link registry writes, profile application, PCVR recovery, OVRService
start/stop and boot policy, Air Link → SteamVR registry, monitor sleep, HDR and audio (left for a reviewed later
stage — most are user-context work that should move to the frontend, not into the backend).

## Elevation and consent

- The backend's rights come only from the tray's existing, user-approved elevation (one UAC approval, then the
  elevated logon task the user enabled). The bridge adds no elevation mechanism, no service, no task, and never
  disables or bypasses UAC.
- Clients never start the tray, never request elevation and never start privileged processes. A missing backend is
  `BackendUnavailable` / `Starting`; there is nothing that could turn a failed connection into a UAC prompt.
- If the tray is not elevated (`--no-elevate`, declined UAC), the bridge still serves reads; changes return
  `AdministratorRequired` (and the default client does not even send them).
- SteamVR, Meta Horizon Link, Meta Dash and Bridge Control are never elevated by this work.

**Settings** (Service & Startup → *Unelevated control*, `settings.json` → `Bridge`): *Serve status to unelevated
clients* (`Enabled`, default **on**) and *Allow changes from unelevated clients* (`AllowChanges`, default **off**).
Both are per-PC: a settings import never changes them, and an import without local settings cannot turn on changes.

## Threat model

**Protects against:** other Windows users and their elevated processes; other sessions (fast user switching, RDP);
remote and network-logon clients (including `\\localhost\pipe` loopback); anonymous clients; Low-integrity,
AppContainer and restricted-token processes of the same user; a process that squats the pipe name before or after the
tray (clients refuse it before sending; the backend refuses to start on a held name; no instance can be added while
it runs); impersonation of the client by the server (identification level only); oversized, malformed, deeply nested,
duplicate-member and polymorphic messages; unknown operations, settings and values; replayed request IDs; restart
storms; parallel changes; slow or silent clients.

**Does not protect against — by design, documented:**

- **Other programs running as the same user at Medium integrity.** They hold the same token as Bridge Control: they
  can open the pipe, and can inject code into an allowed executable (which defeats the advisory image filter).
  Windows offers no boundary between processes of one user at one integrity level. Therefore the allowlist contains
  only operations whose worst case through the bridge is bounded: reading tray status, setting the OpenXR runtime to
  one of two installed vendors' runtimes, and a confirmed OVRService restart that is refused during any VR session,
  game profile or Observe Only and limited to one a minute. That is why changes are **off by default**.
- **`settings.json` is writable by the same user**, so such a program could also turn `AllowChanges` on (and change
  any other tray setting) and wait for a tray restart. This is the same exposure every tray setting already has.
- **A same-user program that is already an administrator, or the user approving a UAC prompt for malware.**
- **Steam's own folder is normally writable by its user** (Steam's installer grants that); making SteamVR the system
  OpenXR runtime therefore makes OpenXR applications load files the user can modify. That is inherent to SteamVR and
  equally true when SteamVR registers itself. The bridge only ever registers SteamVR's runtime from HKLM
  AvailableRuntimes or the default Steam path, never from a user-configured location.
- **A per-user install** (Setup's "only for me" choice) puts the whole tray, including the elevated one, in a
  user-writable folder; same-user code can replace it, and no IPC design can help. The default per-machine install in
  Program Files is assumed.

No part of this design is claimed to be a certified or complete security boundary. The pipe ACL is one layer; the
narrow allowlist is the main protection.

## Lifecycle and failure handling

| Situation | Behaviour |
| --- | --- |
| Tray start | Bridge starts after the tray's services and watchers, only in the main instance that stays (after the hands-free elevation hand-over); never in the session helper, a second instance or Bridge Control. Name held by someone else → not started, logged, tray unaffected. |
| Tray exit | First shutdown step: stop listening, bounded 5 s wait for a running request (watchdog step "stop the privileged bridge", 15 s); new changes are refused as soon as `IsShuttingDown` is set. |
| Enable / disable at runtime | Service & Startup applies it off the UI thread; disabling closes the endpoint. |
| Client before backend / backend gone | `BackendUnavailable` (or `Starting` when the tray's single-instance mutex exists); Bridge Control polls every 5 s, doubling to 60 s while unavailable; it never starts anything. |
| Backend restart | Clients reconnect on their next poll; the protocol version is checked on every connection. |
| Client crash, vanished or silent client | The instance is reset and reused; silent clients are dropped after 5 s; a failing instance backs off and is retired after 50 consecutive accept failures (the others keep serving). |
| Concurrent clients | Four instances; extra clients wait up to their 2 s connect timeout (`Busy` after that). Reads run in parallel; one change at a time. |
| Duplicate request ID | A change that ran (or is running) is never run again; the duplicate gets `DuplicateRequest` with the first outcome. A request refused before anything ran (changes off, Busy, blocked) may be retried with the same ID. |
| Timeout | `Timeout` with `Executed = true` for a started change: "may still complete, not rolled back"; the outcome is recorded and can be read with `QueryOperationResult`. |
| Client cancellation | Stops the client's wait only; a started change is not undone; Bridge Control then asks for the recorded outcome. |
| UAC refused / tray not elevated | Reads work; changes `AdministratorRequired`; no prompts are shown or retried. |
| Sleep / resume, lock / unlock | Nothing session-bound is held by the endpoint; the OVRService restart guard and the existing resume handling are unchanged. Not hardware-tested (HW-034). |
| User switching | Another session's clients are refused; each user's own tray serves only its own session. |
| Update | Setup closes the tray (and the bridge) as before; the new tray starts a new endpoint. A Bridge Control window from the old version keeps working if the protocol version is still supported, and reports `Incompatible` otherwise. |

## Diagnostics

- **app.log:** bridge start (layout, instances, elevation, changes allowed) and stop; every change request with
  operation, short request ID, status, whether it executed, duration, client PID and integrity; refused clients and
  failed reads at most once a minute per kind; successful reads are only counted (Bridge Control polls).
- **Never logged:** payloads, Link values, tokens, SIDs, account names, raw client text (client names are reduced to
  32 letters, digits and separators).
- **Support ZIP** (`summary.txt` → *Privileged bridge*): enabled / changes allowed, state, protocol and endpoint,
  backend token summary (session, integrity, elevation — no account), Observe Only, endpoint layout and instances,
  connections accepted / refused, refusals by reason, request outcomes by status, last endpoint error, and the
  migration status line. It tells whether a problem is in the frontend (client state), the bridge (refusals,
  endpoint errors), the backend (outcomes) or Windows (layout, elevation).

## Future VR menu integration

A VR menu (SteamVR overlay in the existing overlay companion, or a native Meta overlay where supported) runs
unelevated and uses `BridgeClient` unchanged: `QueryCapabilities` for what to show and why something is unavailable
(every availability carries a reason), the read operations for live status, typed results for every change, and
`QueryOperationResult` after a lost reply. The library has no WPF, OpenVR or Meta dependency (enforced by a test),
does no UI-thread work and needs no simulated clicks on the desktop UI. To use it from the overlay companion, reference
`MetaQuestTrayTool.Bridge` from `MetaQuestTrayTool.Overlay.csproj` and add `MetaQuestTrayTool.Bridge.dll` to the
`CopyOverlayCompanion` file list (not done in this stage). New operations must be added to the catalog with typed
request/response records, a privilege, a kind, policy flags and tests, and reviewed against the threat model above.

## Migration status

**Only Bridge Control runs unelevated. The tray's own desktop UI still runs in the elevated backend process.**
Stage E decided against migrating the whole desktop UI in this task: every page, the tray menu, hot keys, voice and
the watchers share one process and in-memory state (`Settings.Current`, the process watcher, the thermal guard,
session watchers) with the privileged services, and the user-context work (class 2 above) runs there too. Splitting
them safely needs, in order:

1. Move user-context work out of the elevated process: Link registry writes and readback (HKCU), audio, monitor
   sleep, HDR, Run key, launches — into an unelevated tray frontend, with the backend keeping one configuration owner
   (settings written by one side only, changes requested through the bridge or a settings-sync operation).
2. Add bridge operations for each remaining class-1 action the desktop needs (OVRService start/stop and boot policy,
   PreventDashLaunch / CoreChannel, profile application with its OpenXR step, the logon task) with the same policy gate.
3. Make the tray icon, menus and pages bridge clients; keep the elevated part headless.
4. Decide how the elevated backend starts without a visible tray (the existing logon task) and how it stops when the
   frontend exits.
5. Repeat HW-034 for the whole UI under SteamVR and Meta Dash.

## Security review (2026-11-30)

Self-review of the implemented bridge (not an independent audit, not a certification).

| ID | Severity | Finding | Resolution |
| --- | --- | --- | --- |
| B-1 | **High** (fixed) | The tray resolves SteamVR's OpenXR JSON from `HKCU\Software\Valve\Steam\SteamPath` when HKLM AvailableRuntimes does not list it, then writes it to machine-wide HKLM `ActiveRuntime`. Through the bridge any same-user program could have planted a runtime JSON and had the elevated tray register it for every user. | Bridge switches use only administrator-controlled sources (`SetResult(kind, includeUserConfiguredPaths: false)`, `IsAvailableFromAdministratorSources`). Tests: `BridgeOpenXrSwitchesNeverUseTheUserWritableSteamPath`, `TheBridgeBackendUsesOnlyAdministratorSourcesForOpenXr`. The desktop and automation paths keep the old behaviour: tracked as **SEC-011**. |
| B-2 | Medium (fixed) | A same-user client could restart OVRService back to back (each restart drops the headset). | 60 s cooldown; a refused restart does not start it. `BridgeRestartsAreRateLimited`. |
| B-3 | Medium (fixed) | A same-user process squatting the pipe name passes the client check as an "unelevated backend" and could receive change requests and fake their success. | Clients send changes only to an endpoint owned by Administrators/SYSTEM (`RequireElevatedBackendForChanges`, default on). `ByDefaultChangesAreNeverSentToAnEndpointThatIsNotProvablyElevated`. |
| B-4 | Medium (fixed during testing) | `TokenHasRestrictions` is set for every UAC-filtered admin token, so the first rule refused the unelevated frontend itself; and after a vanished client, .NET left the instance "Broken", which the first reset did not clear (that instance would spin). | Restricting-SID count instead; reset through .NET `Disconnect` or `DisconnectNamedPipe`, with back-off and retirement. Found by the real-pipe tests. |
| B-5 | Low (fixed) | Existing session helper: the **elevated** tray is the client, and it connected with the default impersonation level, so whatever answers on that pipe name could try to act with the tray's token (Windows limits this without SeImpersonatePrivilege, but it should not be offered). | `TokenImpersonationLevel.Identification`; `TheSessionHelperClientAlsoGrantsOnlyIdentification`. |
| B-6 | Low (open, pre-existing) | Overlay companion telemetry pipe: the tray recreates its single instance per connection, and the companion sends its 128-bit token without checking who serves the pipe, so a same-user process taking the name between instances can capture the token (the commands behind it are harmless). | **SEC-012**: verify the server before sending, or move the companion onto the bridge. |
| B-7 | Info | Same-user Medium processes are authorized; `settings.json` can enable changes; Steam's folder is user-writable; per-user installs; the client-PID image filter is spoofable; a profile or session starting in the milliseconds between the final check and the act is not detected (as on the desktop). | Documented in the threat model; changes off by default. |

Reviewed with no finding: privilege escalation through parameters (none carry paths, keys, names or commands);
confused deputy on HKCU (same-user rule); cross-session access; untrusted deserialization; resource exhaustion
(bounded sizes, instances, journal, counters, log rate limits, timeouts); request replay and duplicate execution;
cancellation semantics; error-message disclosure (generic `InternalError`, refusal messages describe only the
client); installer and updater interaction (the new `MetaQuestTrayTool.Bridge.dll` ships in the existing publish
folder; Setup closes the tray as before).

**Untested attack surfaces:** real other-user, other-session, remote and AppContainer clients (HW-034); an elevated
backend on a real machine with SteamVR and Meta Dash interaction (HW-034); behaviour under sleep, lock and fast user
switching; a hostile process deliberately spoofing `GetNamedPipeServerProcessId` (mitigated by the owner check and
B-3, not tested).

### Residual limitations

See the threat model. Also: the desktop OpenXR switch's HKCU source (SEC-011) and the overlay pipe (SEC-012) remain
as before; an elevated tray started with another administrator's credentials still writes that administrator's HKCU
from the desktop UI; a running change continues during tray exit for up to the shutdown budget (as the desktop's own
OVRService restart does).

## Tests

`tests/MetaQuestTrayTool.Tests/PrivilegedBridge*.cs` (194 tests; one runs only elevated, two only unelevated):

- **Protocol** (`PrivilegedBridgeProtocolTests`): preamble, versions, strict parsing (allowlist names, integer / case /
  comma enums, unknown and duplicate members, missing members, malformed JSON, invalid UTF-8, depth, length), payload
  typing, catalog completeness and gating, the no-paths-or-commands reflection check, value allowlists, framing limits.
- **Authorization** (`PrivilegedBridgeAuthorizationTests`): every client rule on synthetic tokens, the image filter,
  endpoint trust rules, both security descriptors, the real process token.
- **Transport over real pipes** (`PrivilegedBridgeTransportTests`): end-to-end queries, identification-level
  impersonation (bridge and session helper), the descriptor as Windows stored it (owner, NETWORK deny, label mask and
  level), Windows refusing a `GENERIC_WRITE` client, no instance can be added, a held name stops the backend, untrusted
  endpoint gets nothing, image-filter refusal, missing backend fails fast, version mismatches, the rejection self-test,
  vanished and silent clients, 16 concurrent clients, stop/start recovery, stop during a request, log privacy.
- **Backend** (`PrivilegedBridgeBackendTests`): gate order, restart guard mapping and race, read-back failures,
  OpenXR refusals, invalid values, replay, busy, timeout with recall, client cancellation, handler failure, status,
  capabilities, settings, journal bounds, presentation text, back-off.
- **Integration and review** (`PrivilegedBridgeIntegrationTests`, `PrivilegedBridgeSecurityReviewTests`): settings
  defaults and import ownership, client mode, hosting order in `App`, unelevated launch, no UI dependency in the
  library, no generic execution path, and the B-1 / B-2 / B-3 regressions.

Mocked operations never prove Windows ACL enforcement; the tests that do use real pipes say which part Windows
enforced. Nothing in the suite touches the registry for writing, OVRService, OpenXR or a PCVR session.

### Manual acceptance (privileged change)

Run only when you choose to, with no VR session and no game running (HW-034 steps 6–7):

1. Service & Startup → *Unelevated control* → tick *Allow changes from unelevated clients*.
2. *Open Bridge Control (unelevated)*; confirm "This window … not elevated" and "Connected — elevated backend verified".
3. Note the OpenXR runtime under *Service and runtime*; press *OpenXR → SteamVR…* (or Meta), confirm.
4. Expect `Success (verified by the tray)` with `read back: <runtime>`; check
   `HKLM\SOFTWARE\Khronos\OpenXR\1\ActiveRuntime` in regedit; switch back the same way.
5. Untick *Allow changes* again if you do not want to keep it on.
