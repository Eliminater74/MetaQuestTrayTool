# Privileged IPC bridge (SEC-010)

**Status:** Experimental, on `experimental` only (not in any release yet). Phase 1 (protocol 1) and phase 2
(protocol 2: OVRService start / stop / startup type, PreventDashLaunch, the shared OpenXR trust policy SEC-011, the
overlay endpoint SEC-012, the client status API and the mixed-integrity harness) are implemented with automated tests.
The acceptance checks in [HW-034](research/HARDWARE-ACCEPTANCE.md#hw-034--privileged-bridge-and-unelevated-control-p2)
and the Windows-boundary checks in [HW-035](research/HARDWARE-ACCEPTANCE.md#hw-035--privileged-bridge-windows-boundaries-p2)
have not been run. Tracked as SEC-010 to SEC-012 in [TODO/18-SECURITY-AND-RELIABILITY.md](TODO/18-SECURITY-AND-RELIABILITY.md).

The bridge lets **unelevated** Meta Quest Tray Tool programs ask the **elevated tray** for status and for a small,
fixed set of changes. It is the foundation the future PureFusion VR menus will use: a SteamVR overlay or a Meta
overlay runs unelevated (SteamVR's desktop interaction cannot drive elevated windows because of Windows UIPI) and
talks to the same backend through the same API. It is **not** a VR menu, not a dashboard and not a full migration of
the desktop UI: the tray's own windows still run in the elevated process (see [Migration](#migration-status)).

Contents: [Architecture](#architecture) · [Privilege classification](#privilege-classification) ·
[Protocol](#protocol) · [Authentication and authorization](#authentication-and-authorization) ·
[Operation allowlist](#operation-allowlist) · [OpenXR trust policy](#openxr-runtime-trust-policy-sec-011) ·
[Overlay endpoint](#overlay-companion-endpoint-sec-012) · [Elevation and consent](#elevation-and-consent) ·
[Threat model](#threat-model) · [Lifecycle and failure handling](#lifecycle-and-failure-handling) ·
[Diagnostics](#diagnostics) · [Client API for VR menus](#common-client-api-for-vr-menus) ·
[Privilege separation](#privilege-and-user-context-separation) · [Migration status](#migration-status) ·
[Security review](#security-review) · [Tests](#tests)

## Architecture

```
 Bridge Control window (unelevated)        future SteamVR / Meta overlay menu (unelevated)
        │  MetaQuestTrayTool.exe --bridge-client         │  (same client API)
        └──────────────┬──────────────────────────────────┘   (overlay companion: own pipe, SEC-012)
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
| Client status API | `src/MetaQuestTrayTool.Bridge/Client/BridgeSnapshot.cs`, `BridgeStatusMonitor.cs` | One current picture of the backend for any frontend: availability and reasons per control, polling with back-off |
| OpenXR trust policy | `src/MetaQuestTrayTool/Services/OpenXrRuntimeTrust.cs`, `WindowsOpenXrRuntimeEnvironment.cs` | SEC-011: one validation for every OpenXR registration, desktop and bridge |
| Demonstration client | `src/MetaQuestTrayTool/Views/BridgeControlWindow.xaml` | Unelevated desktop window over `BridgeStatusMonitor` and `BridgeClient` |
| Test client | `tests/MetaQuestTrayTool.BridgeProbe` | Test-only process for the mixed-integrity harness; never packaged |

**Reused, not duplicated.** The backend is the existing elevated tray process: no new elevated process, Windows
service, scheduled task or UAC prompt. Operations call the tray's existing code paths (`App.AssessOvrServiceRestart`,
`App.RestartOvrServiceAndVerifyGlobals`, `OpenXrRuntimeService.SetResult` with its trust policy,
`OculusRuntimeService.Start` / `Stop` / `SetBootStartEnabled`, `DashToSteamVrService.SetPreventDashLaunch`,
`LinkSettingsService.TryReadStored`, `AutomationPolicy`), so there is one configuration owner and one writer. Bridge Control is started unelevated through
the existing session helper (`SessionHelperClient.TryLaunchExe`), the same path that starts SteamVR. Pipe I/O follows
the session helper's lessons (no BOM, bounded waits on overlapped I/O). The existing session-helper and overlay pipes
are unchanged in purpose; the session-helper client was hardened (identification-level impersonation, finding B-5)
and the overlay pipe on both ends ([SEC-012](#overlay-companion-endpoint-sec-012)).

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

One request per connection; protocol versions **1 and 2** (the backend answers each connection at the version its
preamble names; see [versioning](#operation-allowlist)).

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
execution budget per operation (reads 10 s, approved settings 20 s, OVRService start and stop 45 s, restart 120 s); the
client waits budget + 5 s.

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
parameter validation (an invalid value is always `InvalidRequest`) → protocol version of the operation and setting
(`UnsupportedOperation` on an older connection) → replay check (`DuplicateRequest`) → **changes
allowed** (`ChangesNotAllowed`) → **Observe Only** (`BlockedObserveOnly`: the backend cannot tell a person from another
same-user program, so the bridge never changes anything in that mode) → **elevated backend**
(`AdministratorRequired`) → **confirmation** (`ConfirmationRequired`) → **one change at a time** (`Busy`, never
queued). Handlers then apply the operation's own safeguards immediately before acting (below).

## Operation allowlist

Protocol 2. Every change needs *Allow changes*, no Observe Only, an elevated tray, and runs one at a time; the column
lists what each adds.

| Operation | Since | Kind / privilege | Request → response | Safeguards and failures |
| --- | --- | --- | --- | --- |
| `QueryBackendStatus` | 1 | Read | `EmptyRequest` → `BackendStatusResponse` (version, protocol range, PID, session, elevation, integrity, changes allowed, Observe Only, profile, PCVR session, uptime) | — |
| `QueryCapabilities` | 1 | Read | → `CapabilitiesResponse` (every operation and setting the connection's protocol knows, with availability and the reason) | Advisory; every request is checked again |
| `QueryServiceStatus` | 1 | Read | → `ServiceStatusResponse` (OVRService only, fixed name; status, startup type, mutation running, restart/stop availability) | — |
| `QueryRuntimeConfiguration` | 1 | Read | → `RuntimeConfigurationResponse` (OpenXR 64/32-bit active runtime, which runtimes pass the SEC-011 policy, saved preference, stored Link values, PCVR session) | Link values unreadable → reported as such, never as zero |
| `ReadApprovedSetting` | 1 (2 for the last three) | Read | `ReadSettingRequest{Setting}` → value, source, writable | `OpenXrActiveRuntime`, `OpenXrPreferredRuntime`, `ObserveOnly`, `UpdateChannel`, `LinkStoredSettings`, `OvrServiceStartup`, `PreventDashLaunch`, `CoreChannel` |
| `ApplyApprovedSetting` → `OpenXrActiveRuntime` | 1 | Configuration · Administrator | `ApplySettingRequest{Setting, Value, Confirmed}` → requested, read-back, verified | Exactly `Meta` or `SteamVR`. The runtime must pass the [OpenXR trust policy](#openxr-runtime-trust-policy-sec-011) (a refusal is `NotAvailable`, nothing written). Refused while a game profile is active, and during a live PCVR session unless the target is the rendering runtime. Same path as the tray menu: saved preference (UI thread), policy, HKLM write, read-back → `VerificationFailed` if it differs. |
| `ApplyApprovedSetting` → `OvrServiceStartup` | 2 | Configuration · Administrator | same | Exactly `Automatic` or `Manual`; **needs confirmation**; refused while another service operation runs or when OVRService is missing. Same code as Service & Startup: startup type plus the saved Manual-at-boot preference the tray re-applies. Does not touch the running service, so a session is not affected. Read back from the service configuration. |
| `ApplyApprovedSetting` → `PreventDashLaunch` | 2 | Configuration · Administrator | same | Exactly `On` or `Off`; **needs confirmation**. The Service & Startup checkbox's call, on the UI thread (it owns the Dash → SteamVR watch): it also updates the saved preference, may start SteamVR when Meta Link is already connected, saves SteamVR as the OpenXR preference in the SteamVR-over-Link setup (a preference only; any later switch goes through the trust policy), and sets CoreChannel to NO_UPDATES only if the owner chose that on the desktop. Does not restart OVRService. Read back from HKLM. |
| `RestartRuntimeService` | 1 | Disruptive · Administrator | `RestartRuntimeServiceRequest{Confirmed}` → restarted, Link registry verified, status after | Needs confirmation. The tray's restart guard re-run immediately before (no live VR session of any kind, no game profile, no other service operation, elevated); the tray's own restart checks again and verifies the Link registry. **60 s cooldown shared with stop.** |
| `StartRuntimeService` | 2 | Configuration · Administrator | `EmptyRequest` → `RuntimeServiceControlResponse` (status before / after, changed) | Already running → success, nothing done. Busy while another service operation runs. Read back as Running, else `VerificationFailed`. Idempotent. |
| `StopRuntimeService` | 2 | Disruptive · Administrator | `StopRuntimeServiceRequest{Confirmed}` → `RuntimeServiceControlResponse` | Needs confirmation; the restart guard re-checked immediately before; the shared 60 s cooldown; already stopped → success, nothing done; read back as not Running. Never twice per request ID. |
| `QueryOperationResult` | 1 | Read | `OperationResultRequest{RequestId}` → known, pending, status, executed | Changes are recorded 15 minutes (256 entries); reads are not recorded |

**Versioning.** The backend accepts protocol 1 and 2 and answers each connection at its own version: a protocol 1
client never sees protocol 2 operations or settings in `QueryCapabilities` (its strict parser would refuse unknown
names), and a protocol 2 operation or setting sent on a protocol 1 connection is `UnsupportedOperation`. A protocol 2
client gets `IncompatibleProtocol` from a protocol 1 tray.

**Confirmation is the client's statement.** `Confirmed = true` means the client says a person agreed; a hostile
same-user program can set it too. It prevents accidental changes by honest clients, not abuse — which is why changes
are opt-in, narrow, re-checked and rate-limited.

**Deliberately excluded:** any generic execute / command / script operation; executable, file, registry, service or
DLL names or paths as parameters (a reflection test fails if a request type gains such a member or any other string
than `ApplySettingRequest.Value`); ADB shell; **CoreChannel writes** (they can move Meta's PC software to another
update channel); **PCVR recovery** (a composite of mostly per-user steps — the frontend should compose it from
individual operations); **per-user settings** (Link encoding values, the Air Link Stability preset, H.264 / HEVC,
sliced encoding, bitrate, audio, monitor sleep, update channel, profiles) — those need no elevation and belong in the
unelevated frontend ([separation](#privilege-and-user-context-separation)); the logon task; Observe Only off.

## OpenXR runtime trust policy (SEC-011)

Every path that writes HKLM `ActiveRuntime` — tray menu, hot keys, voice, Game Settings, Info, PCVR Ready, status
chips, Steam Link assist (automatic), Dash → SteamVR, recovery, game profiles and their restore, and the bridge — goes
through `OpenXrRuntimeService.SetResult`, which chooses and inspects the manifest with `OpenXrRuntimeTrustPolicy`
**immediately before writing** and never writes a refused one. A source test fails if any other file writes the
Khronos key.

**Candidates**, in order (a path seen twice keeps its most trusted source): HKLM `AvailableRuntimes` entries
(administrator-registered **only when that key and its parent are administrator-only by their real ACL**, else
user-configured); the vendors' default paths (`Program Files\Meta Horizon\…`, `Program Files\Oculus\…`,
`Program Files (x86)\Steam\…`); Steam's HKLM `InstallPath` (user-configured unless its key is administrator-only — on
real installs Steam grants BUILTIN\Users Full Control on that key); HKCU `SteamPath` (always user-configured). The
current `ActiveRuntime` is **not** a candidate: an earlier tray could have been led to write a planted path there. A
profile restore reuses only the captured runtime's kind, never its path.

**Checks** on each candidate: local absolute `.json` path on a fixed drive (no UNC, `\\?\`, device, relative or
alternate-stream forms); at most 64 KiB; valid OpenXR manifest whose `runtime.library_path` names an existing `.dll`
inside the manifest's own folder tree; no junction or symbolic link on any component, and the path Windows resolves
(`GetFinalPathNameByHandle`) must be the requested one; then **protection from the real ACLs**: manifest, library,
their folders and every folder above them must not let anyone but SYSTEM, Administrators or service SIDs change,
replace or re-permission them (owner included; inherit-only entries ignored; deny entries not credited).

| Verdict | When | Result |
| --- | --- | --- |
| Trusted | all checks pass | registered |
| Trusted with warning | administrator-registered, structurally valid, but files writable by standard users — how Steam installs SteamVR | registered; the result and support bundle say so |
| Refused | any structural check fails, or not protected and not administrator-registered | nothing written; the reason and a remedy ("let SteamVR register itself: SteamVR → Settings → OpenXR → Set SteamVR as OpenXR Runtime") |

On the owner's PC (read-only check, 2026-11-30): Meta's 64- and 32-bit runtimes are **Trusted**; SteamVR (registered by
its installer, Steam folder user-writable) is **Trusted with warning** — switching keeps working. **Changed
behaviour:** a SteamVR install that is not registered in `AvailableRuntimes` and sits in a user-writable folder (a
custom Steam folder found only through Steam's settings) is now refused with that explanation, where the tray
previously registered it. A protected custom location still works. The policy never changes ACLs, moves files or
edits other configuration. Diagnostics name built-in groups but never personal accounts.

## Overlay companion endpoint (SEC-012)

The overlay companion (`overlay\MetaQuestTrayTool.Overlay.exe`, unelevated, the future SteamVR menu host) talks to the
tray's `MetaQuestTrayTool.PerformanceOverlay` pipe with a 128-bit token the tray hands over on standard input (never
the command line, never logged).

- **Companion (`OverlayPipeClient`)**: verifies the endpoint with the bridge's verifier **before writing anything** —
  served from this session, by `..\MetaQuestTrayTool.exe`, owned by Administrators/SYSTEM or this user — so a process
  that takes the name receives nothing; identification-level impersonation only; bounded connect, write, read and
  reply size; 1 s → 30 s back-off after failures, reported once per kind without the token or command.
- **Tray (`OverlayIpcServer`)**: one instance created once (first-instance flag) and **reused**, so there is no gap in
  which another process can take the name; NETWORK denied; Medium no-write-up / no-read-up label; each client's token
  must be this user and session at Medium or higher, not AppContainer or restricted, from this app's folder; the
  token is still required on every line.
- **Fixed defect found while auditing:** the server set `ReadTimeout` on an asynchronous pipe, which throws
  (`CanTimeout` is false), so it dropped every connection — the overlay telemetry pipe could never have answered.
  Timeouts now use cancellation. Physical SteamVR acceptance (OVL-001 / HW-014 / HW-017) is still pending.
- **Limits:** a same-user process can read the companion's or the tray's memory and so the token; the commands behind
  it are harmless (snapshot, frame timing, benchmark stop acknowledgement).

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
and stop storms; parallel changes; slow or silent clients; a runtime manifest planted through user-writable
configuration or redirected through a junction.

**Does not protect against — by design, documented:**

- **Other programs running as the same user at Medium integrity.** They hold the same token as Bridge Control: they
  can open the pipe, set `Confirmed`, and inject code into an allowed executable (which defeats the advisory image
  filter). Windows offers no boundary between processes of one user at one integrity level. The allowlist therefore
  contains only operations whose worst case is bounded and visible: reading tray status; choosing between two
  installed, policy-checked OpenXR runtimes; OVRService start, stop (refused during any VR session or game profile, at
  most one stop or restart a minute) and startup type; PreventDashLaunch. That is why changes are **off by default**.
- **`settings.json` is writable by the same user**, so such a program could also turn `AllowChanges` on (and change
  any other tray setting) and wait for a tray restart — the same exposure every tray setting already has.
- **A same-user program that is already an administrator, or the user approving a UAC prompt for malware.**
- **Steam's own folder is writable by standard users** (Steam's installer grants that), so registering SteamVR makes
  OpenXR applications load files users can modify — inherent to SteamVR and equally true when SteamVR registers
  itself; the policy registers it only as SteamVR's installer registered it, and says so.
- **The installation folder** must be administrator-only for any of this to hold: the backend's code and the client and
  endpoint image checks rest on it. Since SEC-013 (2026-11-30) the tray refuses to run elevated — so the bridge serves
  reads only — from a folder standard users can change (per-user install, copied or development build), except a
  development build started with `--dev-allow-unprotected-elevation`
  ([INSTALLATION-SECURITY.md](INSTALLATION-SECURITY.md)).

No part of this design is claimed to be a certified or complete security boundary. The pipe ACL is one layer; the
narrow allowlist is the main protection.

## Lifecycle and failure handling

| Situation | Behaviour |
| --- | --- |
| Tray start | Bridge starts after the tray's services and watchers, only in the main instance that stays (after the hands-free elevation hand-over); never in the session helper, a second instance or Bridge Control. Name held by someone else → not started, logged, tray unaffected. |
| Tray exit | First shutdown step: stop listening, bounded 5 s wait for a running request (watchdog step "stop the privileged bridge", 15 s); new changes are refused as soon as `IsShuttingDown` is set. |
| Enable / disable at runtime | Service & Startup applies it off the UI thread; disabling closes the endpoint. |
| Client before backend / backend gone | `BackendUnavailable` (or `Starting` when the tray's single-instance mutex exists); `BridgeStatusMonitor` polls every 5 s, doubling to 60 s while unavailable; it never starts anything. |
| Backend restart | Clients reconnect on their next poll; the protocol version is checked on every connection. |
| Client crash, vanished or silent client | The instance is reset and reused; silent clients are dropped after 5 s; a failing instance backs off and is retired after 50 consecutive accept failures (the others keep serving). |
| Concurrent clients | Four instances; extra clients wait up to their 2 s connect timeout (`Busy` after that). Reads run in parallel; one change at a time — a second change is `Busy`, never queued. |
| Duplicate request ID | A change that ran (or is running) is never run again; the duplicate gets `DuplicateRequest` with the first outcome. A request refused before anything ran (changes off, Busy, blocked) may be retried with the same ID. |
| Timeout | `Timeout` with `Executed = true` for a started change: "may still complete, not rolled back"; the outcome is recorded and can be read with `QueryOperationResult`. |
| Client cancellation | Stops the client's wait only; a started change is not undone; Bridge Control then asks for the recorded outcome. |
| UAC refused / tray not elevated | Reads work; changes `AdministratorRequired`; no prompts are shown or retried. |
| Sleep / resume, lock / unlock | Nothing session-bound is held by the endpoint; the OVRService restart guard and the existing resume handling are unchanged. Not hardware-tested (HW-034). |
| User switching | Another session's clients are refused; each user's own tray serves only its own session. |
| Update | Setup closes the tray (and the bridge) as before; the new tray starts a new endpoint. An older Bridge Control keeps working at its protocol version; a newer one against an older tray reports `Incompatible`. |

## Diagnostics

- **app.log:** bridge start (layout, instances, elevation, changes allowed) and stop; every change request with
  operation, short request ID, status, whether it executed, duration, client PID and integrity; refused clients and
  failed reads at most once a minute per kind; successful reads are only counted (Bridge Control polls); OpenXR
  refusals by the trust policy.
- **Never logged:** payloads, Link values, tokens, SIDs, account names, raw client text (client names are reduced to
  32 letters, digits and separators).
- **Support ZIP** (`summary.txt`): *Privileged bridge* (enabled / changes allowed, state, protocol and endpoint,
  backend token summary — session, integrity, elevation, no account — Observe Only, endpoint layout and instances,
  connections accepted / refused, refusals by reason, request outcomes by status, last endpoint error, migration
  status) and *OpenXR runtime check (SEC-011)* (per runtime: trusted, trusted with warning, or the refusal reason). It
  tells whether a problem is in the frontend (client state), the bridge (refusals, endpoint errors), the backend
  (outcomes) or Windows (layout, elevation, runtime ACLs).

## Common client API for VR menus

`MetaQuestTrayTool.Bridge` (no WPF, OpenVR, OpenXR or Meta dependency — enforced by a test) gives every frontend the
same calls:

- `BridgeClient` — typed requests for every operation, endpoint verification, connection state, timeouts and
  cancellation (stops the wait; a started change is not undone).
- `BridgeStatusMonitor` — keeps a current `BridgeSnapshot` (status, capabilities, OVRService, runtime) with
  `SnapshotChanged` on the thread pool, 5 s polling backing off to 60 s, never starting anything.
- `BridgeSnapshot.CanRequest(operation)` / `CanChange(setting, value)` — whether to offer a control and, if not, the
  tray's own sentence (changes are never offered to an endpoint not proven elevated); `NeedsConfirmation(...)`.
- `QueryOperationResult` after a timeout or lost reply.

Bridge Control is built on exactly this API, so the desktop and a future SteamVR or Meta menu behave the same. The
overlay companion already references the library (SEC-012); a SteamVR menu there needs no new transport.

## Privilege and user-context separation

| Service / area | Needs | Today | Ready for an unelevated frontend? |
| --- | --- | --- | --- |
| Link encoding values (Air Link Stability, H.264 / HEVC, sliced encoding, bitrate) — `LinkSettingsService` over `ILinkSettingsRegistry` | this user (HKCU) | elevated tray | **Yes in code** (privilege-neutral, testable seam); blocked by settings ownership (`settings.json` written by the tray) |
| Game and global profiles, preset catalog, update channel, app preferences — `SettingsService`, `ProfileService` | this user (`%APPDATA%`) | elevated tray | Code is privilege-neutral; needs one owner (frontend) and a settings hand-off |
| Audio switching, monitor sleep, HDR, hot keys, voice, notifications, tray icon | this user's desktop session | elevated tray | Yes in principle; each is wired to `App` services and timers |
| Launches (SteamVR, games, Meta Horizon Link) | this user | session helper (unelevated) | Yes — already unelevated |
| ADB, ODT CLI, power plan, probes and watchers | no special rights | elevated tray | Yes in principle |
| OVRService start / stop / restart / startup type, OpenXR ActiveRuntime, PreventDashLaunch | Administrator | elevated tray **and bridge** | Backend operations exist |
| CoreChannel, logon task, profile apply's OpenXR step, PCVR recovery's service steps | Administrator | elevated tray | Not yet (excluded above) |

There is one writer per value today: the tray. Per-user operations do not cross the bridge, so the bridge creates no
second writer.

## Migration status

**Only Bridge Control (and the overlay companion) run unelevated. The tray's own desktop UI still runs in the
elevated backend process.** The whole desktop was not moved in this task: every page, the tray menu, hot keys, voice
and the watchers share one process and in-memory state (`Settings.Current`, the process watcher, the thermal guard,
session watchers) with the privileged services.

| Area | Today | Target |
| --- | --- | --- |
| Startup | `MetaQuestTrayTool.exe` elevates itself once, then the elevated logon task starts it | logon task starts a headless elevated backend; the user's normal start (Run key) starts the unelevated frontend |
| Windows, tray icon, notifications | elevated tray | unelevated frontend |
| Settings and profiles | elevated tray writes `settings.json` | frontend owns per-user settings; backend receives only what it needs (OpenXR preference, service options) |
| Per-user services | elevated tray | frontend |
| Elevated services | elevated tray | backend, reached only through the bridge |
| Backend process ownership | the tray is the backend | backend process with no UI; frontend never starts it with elevation |
| Single instance | Global mutex for the tray | one backend (Global mutex) and one frontend per session |
| Shutdown | tray's watchdog-bounded exit | frontend exit asks the backend to restore and stop (bridge operation); backend keeps its watchdog |
| Updater / installer | elevated tray launches verified Setup | backend launches Setup on the frontend's request; Setup closes both |

**Smallest safe next step (not done here):** move the Quest Link page's Link registry reads and writes to a
frontend-owned settings path while the tray still runs elevated — it needs no elevation, has a tested seam and its
own read-back. It was not done in this task because settings ownership (one writer for `settings.json`) has to move
with it, which touches every page; doing it halfway would create the duplicate writer this design forbids. The
bridge operations added here (service control, startup type, PreventDashLaunch) were the prerequisite for moving the
Service & Startup page.

## Security review

Self-reviews of the implemented bridge (not independent audits, not certifications).

**Phase 1 (2026-11-30, SEC-010):**

| ID | Severity | Finding | Resolution |
| --- | --- | --- | --- |
| B-1 | **High** (fixed; generalized by SEC-011) | The bridge could have made the elevated tray register a SteamVR runtime JSON found through user-writable HKCU. | Phase 1: bridge-only restriction. Phase 2: the shared trust policy (C-1). |
| B-2 | Medium (fixed) | Back-to-back OVRService restarts. | 60 s cooldown, now shared with stop. |
| B-3 | Medium (fixed) | A squatter passes as an "unelevated backend" and could fake change results. | Changes only to an Administrators/SYSTEM-owned endpoint. |
| B-4 | Medium (fixed during testing) | `TokenHasRestrictions` refused every UAC-filtered client; a vanished client left an instance spinning. | Restricting-SID count; shared instance reset with back-off. |
| B-5 | Low (fixed) | The elevated tray offered its token for impersonation to the session helper pipe. | Identification level. |
| B-6 | Low → fixed in phase 2 | Overlay companion sent its token unchecked. | SEC-012 (C-2). |
| B-7 | Info | Same-user Medium processes are trusted by design; see the threat model. | Documented. |

**Phase 2 (2026-11-30, SEC-011 / SEC-012 / protocol 2):**

| ID | Severity | Finding | Resolution |
| --- | --- | --- | --- |
| C-1 | **High** (fixed) | Every OpenXR path (desktop, hot keys, voice, automation, profiles, recovery) could register a runtime found through user-writable configuration machine-wide; Steam's HKLM `InstallPath` key is user-writable too, so "HKLM" was not a trust signal; a profile restore wrote back a captured path. | One trust policy inside `SetResult`; sources trusted by their key's real ACL; ACL, redirection and manifest checks; ActiveRuntime not a candidate; restores reuse the kind only. `OpenXrRuntimeTrustTests`. |
| C-2 | Medium (fixed) | Overlay companion sent its token without verifying the server; the tray recreated its instance after every client (a gap another process could fill); no client identity check, no NETWORK deny. | `OverlayPipeClient` verification; persistent instance; token-based client checks; NETWORK deny; NWNR label. `OverlayEndpointTests`. |
| C-3 | Medium (fixed, functional) | The overlay server's `ReadTimeout` on an asynchronous pipe threw, so it never answered. | Cancellation-based timeouts; `TheTrayAnswersEveryConnectionNotJustTheFirst`. |
| C-4 | Info | `Confirmed` and the client name are the client's statements. | Documented; never used for authorization. |
| C-5 | Low | The path checks refuse 8.3 short names, junctioned folders and cloud placeholders even when legitimate. | Fails closed with the reason; documented. |
| C-6 | Low | `PreventDashLaunch` through the bridge can start SteamVR (as on the desktop) and, by the owner's desktop choice, set CoreChannel NO_UPDATES. | Confirmation; documented; CoreChannel itself is not writable through the bridge. |
| C-7 | Low (fixed, diagnostics) | A client that opened a newly created instance and closed before the server waited on it (ERROR_NO_DATA) was reset silently and not counted as a refusal; found through an intermittent test failure under load. Nothing was ever accepted or sent. | Counted as `closed-before-preamble`; `AClientThatLeavesBeforeTheServerWaitsIsRecognized` reproduces the order deterministically. |
| P-1 | Medium (pre-existing) | Setup's "only for me" option installs the elevated tray in a user-writable folder. | **Fixed by SEC-013** (2026-11-30): no elevation from unprotected folders; see INSTALLATION-SECURITY.md. HW-036 pending. |
| P-2 | Low (pre-existing) | The session helper pipe grants its user full control, so a same-user process could answer the elevated tray's launch requests (no impersonation since B-5). | Documented; launches are user-level. |

Reviewed with no new finding: request replay and duplicate execution (journal per change, including stop);
cooldown bypass by parallel requests (one change at a time, cooldown inside it); protocol downgrade or smuggling of
protocol 2 operations on a protocol 1 connection (refused); confused deputy on HKCU (same-user rule; per-user writes
do not cross the bridge); resource exhaustion; malformed requests; cancellation and timeout semantics; installer and
updater (the probe is test-only and never packaged; the overlay now ships `MetaQuestTrayTool.Bridge.dll` beside it).

**Untested attack surfaces:** a different Windows user, a different session and a real remote machine (HW-035); a
process deliberately spoofing `GetNamedPipeServerProcessId`; behaviour under sleep, lock and fast user switching; the
overlay pipe with SteamVR running (OVL-001).

### Residual limitations

See the threat model. Also: an elevated tray started with another administrator's credentials still writes that
administrator's HKCU from the desktop UI; a running change continues during tray exit for up to the shutdown budget
(as the desktop's own OVRService restart does).

## Tests

`PrivilegedBridge*`, `OpenXrRuntimeTrustTests` and `OverlayEndpointTests` in `tests/MetaQuestTrayTool.Tests` (328
tests; three run only elevated, two only unelevated):

- **Protocol, authorization, transport, backend, integration, review** (phase 1, extended): strict parsing, versions
  1–2, allowlist reflection, client rules on synthetic tokens, real-pipe enforcement (descriptor as stored, NETWORK
  deny, label, identification level, no added instance, held name, untrusted endpoint gets nothing), policy gate
  order, replay, busy, timeout with recall, cancellation, deterministic in-flight tests.
- **Expansion** (`PrivilegedBridgeExpansionTests`): start / stop / startup type / PreventDashLaunch success with
  read-back, already-in-state, refusals, confirmation, verification failures, shared cooldown, simultaneous
  disruptive requests, replayed stop, CoreChannel read-only, protocol 1 gating, snapshot reasons, monitor back-off,
  Bridge Control availability.
- **SEC-011** (`OpenXrRuntimeTrustTests`): trusted, warned and refused runtimes, user-writable manifests and folders,
  Steam's user-writable HKLM key, planted default-path runtimes, library outside the folder, malformed / oversized
  manifests, unsafe paths, junctions (fake and a **real junction**), final-path redirection, owners, ancestors,
  inherit-only and deny entries, fall-through, 32-bit view, write denial, profile restore, cache vs write, and a source
  scan proving every write goes through the policy. A read-only test reports this machine's real verdicts.
- **SEC-012** (`OverlayEndpointTests`): verified tray gets the token, an unverified endpoint receives zero bytes,
  verifier decisions, missing and silent trays, rejected clients, wrong token, persistent instance, held name,
  NETWORK deny and label, back-off, no token in any diagnostic.
- **Mixed integrity** (`PrivilegedBridgeMixedIntegrityTests`, test-only `MetaQuestTrayTool.BridgeProbe` client
  started with a reduced copy of the test token): see below.

Mocked operations never prove Windows enforcement; the real-pipe and reduced-token tests say which part Windows
enforced. Nothing in the suite writes the registry, controls OVRService, changes OpenXR or touches a PCVR session.

### Windows enforcement actually tested

| Scenario | How | Result |
| --- | --- | --- |
| Medium client process → elevated (High) backend | probe with Administrators deny-only, Medium label, on an elevated test run (CI) | authorized; endpoint verified as elevated; mocked privileged operation runs; Windows refuses that client `GENERIC_WRITE` and grants the bridge rights — **passes on CI only** (local runs are unelevated) |
| Medium client in another process → backend of the same integrity | same probe, unelevated run | authorized, verifies the backend, self-test refused, real client image checked |
| Low-integrity client | probe with Low label | **Windows refuses the open** (access denied); no connection accepted |
| Restricted (write-restricted) token | probe with restricting SIDs | Windows lets it open; the backend refuses it; no connection accepted |
| SMB loopback (`\\localhost\pipe`) | test process, Server service running | never reaches the backend (Win32 64 on the owner's PC) |
| Different Windows user, different session, real remote machine | not automatable without creating accounts or machines | **not tested** — HW-035 |

### Manual acceptance (privileged change)

Run only when you choose to, with no VR session and no game running (HW-034):

1. Service & Startup → *Unelevated control* → tick *Allow changes from unelevated clients*.
2. *Open Bridge Control (unelevated)*; confirm "This window … not elevated" and "Connected — elevated backend verified".
3. Note the OpenXR runtime under *Service and runtime*; press *OpenXR → SteamVR…* (or Meta), confirm; expect
   `Success (verified by the tray)` with `read back: <runtime>`; check `HKLM\SOFTWARE\Khronos\OpenXR\1\ActiveRuntime`
   in regedit; switch back.
4. Optionally: *Startup: Manual…* then *Startup: Automatic…* (check `services.msc` each time); *PreventDashLaunch: On…*
   then *Off…* if you use Air Link → SteamVR.
5. Untick *Allow changes* again if you do not want to keep it on.

### Installation and module review (2026-11-30)

Self-review of SEC-013 and the module foundation against the bridge (not an independent audit):

| ID | Severity | Finding | Resolution |
| --- | --- | --- | --- |
| D-1 | Medium (fixed) | P-1: elevated tray from user-writable folders. | SEC-013 gate; step-down; Setup page. |
| D-2 | Medium (fixed) | Elevated code started `sc.exe`, `powercfg.exe` and `nvidia-smi` by bare name (current directory searched before System32; nvidia-smi could fall through to PATH); Setup did the same with `taskkill.exe` / `schtasks.exe`. | Full System32 / driver paths; source test. GitHub `main` (`e9a47c1`) and GitHub `experimental` (`5ba7e18`, via SEC-013) have the source. As of 2026-12-04 GitHub `beta` (`191126b`) did not; the local beta carry did. Not in published v1.2.2 (`1f24c53`) or v1.3.0-experimental.1 (`4414219`). Real-PC check not run. |
| D-3 | Low (fixed) | The current directory was in the elevated tray's DLL search order. | `SetDllDirectory("")` first; `DefaultDllImportSearchPaths(System32)`; current directory set to the app folder. |
| D-4 | Low (open) | An elevated tray falls back to ADB from user folders if the bundled ADB is missing. | SEC-014. |
| D-5 | Info | Optional modules (RES-004) run in the tray's process and therefore with its token. | Rule: a module that does not need Administrator must move to an unelevated companion before it loads third-party code; no third-party DLL is loaded into the elevated tray; AI and VR modules are planned unelevated and reach Administrator only through this allowlist (RESOURCE-EFFICIENCY.md). |
| D-6 | Info | Module lifecycle races (concurrent acquire / release, release during activation, consumer callbacks). | Serialized transitions, callbacks outside the lock, 64-way parallel test; the telemetry hub's collector ignores a sample finished after its release. |

Reviewed with no new finding: the SEC-011 / SEC-012 protections (unchanged; SEC-011's rules are now shared code, its
tests unchanged and passing), same-user trust limits (unchanged), shutdown and cancellation of the new module host
(released at exit in the watchers step, bounded by the shutdown watchdog), update and installer behaviour (Setup keeps its install mode).
