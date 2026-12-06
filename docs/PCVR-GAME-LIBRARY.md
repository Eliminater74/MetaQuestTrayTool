# PCVR Game Library and game sessions

Phase 2 is implemented on the local Experimental branch. The desktop and SteamVR dashboard share one installed
inventory, game preferences, and session state. Physical launch, controller, and resource acceptance are open.

## Open the library

- On the PC, select **Game Settings → Steam & Meta library** (or **Advanced → Steam + Meta Library → View &
  Import**). This is the original library window: each installed game is listed with its cover art, name and
  "Steam · process" line. Search and filter by storefront, sort by recent play or show favorites only, open
  **Session history**, or choose **Add favorite** for a title. The details show installation, launch availability,
  runtime requirements, and the associated profile. **Add selected** creates or edits a personal profile without
  launching.
- In SteamVR, open the **PureFusion VR** dashboard and select **Game Library**. Browse **All games**, **Favorites**,
  or **Recent**. Select a title for its details, profile, and launch controls. SteamVR owns dashboard focus and laser
  routing. Use SteamVR's dashboard control to close the panel and resume interaction with the running game.

Both surfaces read one inventory. The desktop lists every installed Steam and Meta game and your custom entries;
Steam runtime components are not listed. The SteamVR dashboard offers only titles Steam lists as SteamVR games,
Meta titles and custom entries. Steam names come from the app manifest, then SteamVR's app list, then the
installation folder, so a game is never shown as `appid_<number>` when a better name exists.

The desktop saves association and policy. The dashboard can choose or remove an existing profile, and follows the
saved policy at launch. A newly associated profile starts at **Never apply**. Desktop and dashboard show
progress from the same session manager. Cancel is available while PureFusion VR is still preparing launch.

## Provider capabilities

| Storefront | Inventory and observation | Launch |
| --- | --- | --- |
| Steam | Installed Steam manifests. Running identity comes from verified SteamVR scene data or an exact installed executable where the title supplies one. | Requires a verified cached VR launch mode and complete SteamVR installation. SteamVR OpenXR titles also require the matching active 64-bit OpenXR runtime and a live dashboard companion for scene observation. The verified Valve client receives Steam's fixed game launch request. A Steam game without a verified VR launch mode (a desktop game) starts on the desktop through the same verified client with Steam's `steam://run` request, as the original library did. That is not a game session: no session profile, power plan or history applies, and the SteamVR dashboard does not offer it. |
| Meta Horizon Link | Installed Meta inventory. An exact known executable can provide read-only game detection while a Meta streaming connection is confirmed. | Use Meta Horizon Link to start the title. A supported entitlement-preserving launch operation is unavailable in this library. |
| Custom | Personal entries with an installation path can appear in the desktop inventory. | Provider launch is unavailable. |

The Windows user launches Steam without elevation, including when the tray is elevated. The tray checks for an
existing Steam client it can verify as unelevated and for Valve's signature on the local client file. A store still
handles authentication, entitlement, install updates, and any prompts. A game can be unavailable if Steam's cached
metadata is missing, the required runtime is inactive, or its running state cannot be established. Storefront,
rendering runtime, and headset connection are independent. Running SteamVR alone establishes neither Steam Link
nor the connection used to render a particular game.

## Game session profiles

1. Edit a personal profile in **Profiles**. Choose an installed **Game session power plan** or keep the active plan.
2. In the desktop library, select the game and that profile. Choose **Never apply**, **Ask before applying**, or
   **Apply automatically**, and select **Save association**.
3. **Never apply** launches without using the profile. **Ask before applying** lets you confirm a launch with or
   without it. **Apply automatically** applies the expressly associated profile when you request launch. Externally
   started games may appear in history and are observed without applying a library profile.

Personal profiles keep applying on their own: with **Auto-apply profiles** on, a Steam, Meta or custom personal
profile applies its Debug Tool, Link, OpenXR, headset and priority settings when its game process starts, however
the game was started, and restores the global defaults when it exits. It never changes the Windows power plan. A game
session's profile changes only the Windows power plan and restores only that. Because the two never write the same
setting, neither can overwrite or restore the other's changes. A managed launch is refused while a personal profile
is active, so one profiled game runs at a time.

The reversible setting in this milestone is the active Windows power plan. Game plan writes require the
unelevated tray and automatic switching in Windows Power Options to be off. A Steam launch with a game power
plan also requires the live SteamVR dashboard companion so the tray can observe a launcher handing off to the
game scene. Enable it from **Performance → Start PureFusion VR**. A supported OpenVR title with an exact executable
identity can launch without an automatic power plan using process observation alone. Observe Only blocks new profile
writes. Existing profiles without a game plan can still be associated. Headset refresh, render and encoding
settings, Quest GPU or CPU overrides, process priority, custom commands, and runtime switching stay outside this
session transaction. Apply those through their existing explicitly supported controls. Some need a reconnect or
runtime restart and remain deferred for automatic game sessions.

## Session architecture and recovery

- `PcvrGameLibrary` owns installed inventory, provider identities, favorites, preferences, and recent session history.
  `PcvrLaunchProviders` checks installation and runtime capability before dispatch. The desktop and authenticated
  dashboard issue selections and launch requests against the same shared data.
- `PcvrGameSessionManager` advances selection, request, profile preparation, dispatch, running, exit, restoration,
  and completion. Refusals, errors and interruptions are reported through the same status. There is one managed
  launch at a time. The existing process watcher tracks confirmed running games and handles overlapping observed
  games conservatively before releasing an owned profile. It never stops a game to complete a transition.
- `PcvrGameProfileTransaction` flushes a journal before changing the installed Windows plan. The record binds the
  original and expected plan to the game and session and distinguishes preparation from a write attempt. It records
  dispatch time and later the observed process ID and creation time. Without a recorded process, restart recovery
  waits at least two minutes after the recorded attempt before considering restoration. The compare before restore preserves a different
  plan selected during the game. A plan that was already active requires no write or lease. If Windows cannot
  confirm the prior plan, recovery stays pending. A launch or exit can leave recovery pending while SteamVR
  processes remain and scene observation is interrupted, even after the launch timeout. Malformed or unreadable
  records also block new writes.
- Power plan comparison and activation use separate Windows operations. A new selection of the same expected plan
  cannot be distinguished from the plan the app applied, and a concurrent Windows change can race the final read.
  Recovery compares the actual plan before each restore attempt and serializes the tray's own writes.
- SteamVR scene events use the existing dashboard companion. The tray reuses its process watcher, retains cached
  inventory during an active session and serves bounded dashboard pages. The library requests no artwork for its
  shared session inventory, and adds no companion process or telemetry collector.

Host fixtures cover the provider launch boundary, shared session transitions, profile policy and rollback, dashboard
messages and controls, and recovery. Installed Windows and headset evidence is tracked in
[the hardware checklist](research/HARDWARE-ACCEPTANCE.md#purefusion-vr-library-and-game-session-acceptance).

## VR desktop interaction foundation

The internal foundation defines display and window enumeration, explicit selection and capture consent, pull-based
frame delivery, and mapping a focused controller pointer into a captured frame. Capture resources are released
when the surface becomes hidden or the caller cancels. Unknown and restricted targets are filtered, and pointer
authorization is revoked on focus loss. Synthetic providers exercise the contracts. Windows capture, application
wiring and input delivery remain future work under
[PFVR-013](TODO/PUREFUSION-VR/DASHBOARD-INPUT-AND-LIBRARY.md#pfvr-013--vr-desktop-and-productivity-modules-milestone-8).
