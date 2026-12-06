# PureFusion VR workspaces

Desktop Phase 3 uses one tray-owned workspace and the existing unelevated SteamVR companion. The tray and the
headset's **Desktop** page operate on the same panel identities. Use an existing Single, Dual, Triple or Quad
layout, or create and name a layout in the tray. Lower **Panel limit** to reserve resources for the game.

## Use a workspace

- Open **VR Desktop** in the tray, start PureFusion VR, and open **Desktop** in the SteamVR dashboard.
- Refresh the available-window list. Select an eligible application and choose **Add Window**. Each added
  window gets its own capture and floating overlay. Choose a panel to adjust its quality, placement or control mode.
- **Placement** changes horizontal and vertical offsets, distance, physical width and height, yaw and pitch.
  Headset-relative placement follows the current headset. Standing placement takes a tracked headset pose at
  placement time and anchors to SteamVR's standing origin. Reset restores that slot's default position.
- **Hide** releases capture for that panel. **Show** revalidates its window and creates a fresh grant.
  **Close** removes the panel. **Hide All** and **Close All** act on the whole workspace.
- **Save Layout** stores slot placement, quality and workspace options. Load or switch to restore a layout.
  The tray stores layout names and slot preferences in the app's local data folder. A saved layout has no
  application identity, HWND, window title, captured content or interaction grant. Add windows explicitly after loading.

## Graphics and budgets

Each panel has a Windows Graphics Capture item, a two-frame pool, a reusable source texture and a reusable
presentation texture. All live panels share one hardware D3D11 device, immediate context and shader pipeline.
The companion chooses the SteamVR DXGI adapter. Each acquisition drains at most two frames and keeps the newer
one. A rolling one-second limit bounds aggregate acquisition attempts. The selected panel is scheduled first.
Fit and letterboxing preserve the captured image's physical aspect ratio when panel dimensions change.

| Capture preset | Estimated texture cap | Aggregate FPS ceiling | Primary / secondary FPS ceilings |
| --- | ---: | ---: | ---: |
| Gaming | 128 MiB | 30 | 18 / 8 |
| Balanced | 224 MiB | 50 | 24 / 14 |
| Productivity | 384 MiB | 90 | 30 / 22 |

Individual Low, Balanced and High quality still cap output at 12, 20 and 30 FPS. The scheduler divides the
remaining aggregate capacity across secondary panels. Texture admission accounts for row-pitch and allocation
alignment and for overlapping WGC pools during resize. Driver and SteamVR memory can be higher. Optional
adaptive mode reduces secondary output quality and cadence when estimated allocation or DXGI memory pressure
is high. The tray reports per-panel metrics and the estimated workspace total. Capture presets apply to the
companion's capture workload and leave Windows power plans, game graphics, GPU clocks and headset settings outside
the workspace control path.

When a panel has no grant, it has no capture pool or texture. Hiding or leaving the workspace, disconnecting the
tray, restarting SteamVR, and losing the graphics device retire the relevant grants. A new start acquires a
fresh capture. The shared device is released after the final capture closes.

## Interaction and privacy

The user selects a single panel and clicks **Allow Controller** in the tray, then brings that application's
window to the Windows foreground. The companion routes only to verified accessibility controls under that
exact window. Supported actions are invoke, focus on an ordinary editable field, vertical scroll and submitting
replacement text from the SteamVR keyboard into a validated writable non-password field. The keyboard binds
the exact field before it opens. Apps without the necessary Windows UI Automation patterns stay viewable.

Panel selection, placement, visibility changes, window identity changes, and authorization loss cancel pending
gestures. A controller press only becomes an action on a matching release. The Windows action is a scoped UI
Automation operation. There are no synthetic Windows key or mouse holds to release. The companion checks
foreground identity and the same user, desktop and integrity boundary again before it acts. The tray supplies
grants over the existing SEC-012 local pipe. It accepts bounded typed workspace commands and sends eligible
labels only to the verified companion. Raw Windows handles come from tray-issued grants. The pipe carries no
pixels, entered text, arbitrary command lines or generic privileged operations.

## Evidence and remaining work

The generated native fixture exercises one through four concurrent WGC windows on the shared device and
measures acquisition, composition and resources without SteamVR. Synthetic checks cover bounded budgets,
status and IPC validation, layouts, restore without capture, hide and close, independent windows, and interaction
cancellation. Installed SteamVR placement, input focus, headset presentation, and in-game resource measurements
are deferred. [Hardware checklist](research/HARDWARE-ACCEPTANCE.md#purefusion-vr-workspace-acceptance)

An isolated Balanced fixture on Windows 11 build 26320 measured the following acquisition and GPU composition
rates. DXGI samples describe the test process, including its graphics device and generated windows.

| Generated windows | Acquisition and composition FPS by panel | Estimated capture textures | DXGI local process usage |
| --- | --- | ---: | ---: |
| 1 | 17.9 | 4.1 MiB | 12.7 MiB |
| 2 | 18.6, 13.3 | 8.3 MiB | 17.3 MiB |
| 3 | 18.7, 12.7, 13.3 | 12.4 MiB | 21.8 MiB |
| 4 | 18.6, 9.3, 9.3, 8.0 | 16.5 MiB | 26.4 MiB |

The fixture finished with zero reserved capture bytes after independent resize, minimize, hide and repeated
creation and teardown. Short-run process CPU deltas were too coarse to estimate scaling. The measured rates
describe Direct3D composition, with headset presentation and game frame time still open.

The display catalog prepares monitor identities, bounds, DPI, ordering and stale-topology checks for Phase 4.
It provides metadata only. Full-monitor capture, virtual displays, and persistent or pinned workspaces remain
future work.
