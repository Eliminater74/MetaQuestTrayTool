# PureFusion VR workspaces

Desktop Phases 3 and 4 use one tray-owned workspace and the existing unelevated SteamVR companion. The tray
and the headset's **Desktop** page operate on the same panel identities. Use Single, Dual, Triple or Quad,
create a named workspace, or duplicate a saved layout in the tray. Lower the panel limit to reserve resources.

## Use a workspace

- Open **VR Desktop** in the tray, start PureFusion VR, and open **Desktop** in the SteamVR dashboard.
- Refresh **Windows** or **Monitors**. Choose **Add Window** for an eligible application. For a monitor,
  select the display and confirm the full-display disclosure. Each authorized source gets its own floating
  overlay. Select a panel to adjust quality and placement. Controller control is available for eligible applications.
- **Placement** changes horizontal and vertical offsets, distance, physical width and height, yaw and pitch.
  Headset-relative placement follows the current headset. Standing placement takes a tracked headset pose at
  placement time and anchors to SteamVR's standing origin. Reset restores that slot's default position.
- **Stop Viewing** releases capture for that panel. Showing an application revalidates its window.
  Showing a monitor always requires a new confirmation. **Close** removes the panel. **Hide All** and
  **Close All** act on the whole workspace.
- **Save Layout** stores placement, quality and workspace options. Layouts may remember a monitor's hashed
  stable identity and display name. Loading or duplicating a layout restores preferences and marks missing
  displays unavailable. Layouts carry no raw display handle, window identity, frame, entered text or grant.
  The tray placement preview draws panel outlines without rendering captured content.

## Monitor identity and consent

Win32 monitor geometry and DPI are matched to connected, unambiguous physical paths from Windows Connecting
and Configuring Displays. The list shows friendly name, primary status, desktop origin, oriented resolution,
refresh, rotation and scale when available. Mirrored or ambiguous routes, head-mounted display paths, and
unverified connectors are unavailable for capture. The catalog does not provision displays.

The monitor request creates a one-shot prompt for the exact display and topology. The prompt expires after
20 seconds and belongs to its originating tray or headset surface and visible visit. Confirming revalidates
the display. The companion independently checks the exact handle and topology around native item creation,
checks the active Windows input desktop and physical bounds while capturing, and periodically rechecks the full
topology. Display changes retire the grant. Restore and reconnection require a fresh confirmation for the exact
display. Windows Graphics Capture uses the supported monitor interop and leaves its indicator and content
protections in force. [Microsoft capture interop](https://learn.microsoft.com/en-us/windows/win32/api/windows.graphics.capture.interop/nf-windows-graphics-capture-interop-igraphicscaptureiteminterop-createformonitor)

## Graphics and budgets

Each panel has a Windows Graphics Capture item, a two-frame pool, a reusable source texture and a reusable
presentation texture. All live panels share one hardware D3D11 device, immediate context and shader pipeline.
The companion chooses the SteamVR DXGI adapter. Each acquisition drains at most two frames and keeps the newer
one. A rolling one-second limit bounds aggregate acquisition attempts. The selected panel is scheduled first.
Fit and letterboxing preserve the captured image's physical aspect ratio when panel dimensions change.
Monitor sources may be up to 8,192 pixels on either axis and 33,177,600 pixels total, subject to the same budget.
The legacy application window cap remains 4,096 pixels per axis and 8,847,360 pixels total. A shader-readable
monitor frame can be downscaled into a reusable texture within 1,536 × 960 pixels. The capture
pool still needs full source resolution. Admission reserves full-size fallback storage before starting WGC.
A configuration may exceed the budget even when its source dimensions are supported.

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

The monitor overlay only renders hover feedback. It maps the fitted panel to the already-oriented WGC image
and then to physical desktop coordinates, including negative origins. Monitor selection provides no authority to
interact with the applications displayed there. Other applications and notifications can appear in the capture.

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

Phase 4 adds desktop metadata and synthetic GPU validation. The development session did not provide an
authorized disposable display for full-monitor pixel measurements. Full-monitor WGC performance, mixed
application/monitor presentation in a headset, and actual gameplay GPU and frame-time impact remain open.
[Monitor acceptance](research/HARDWARE-ACCEPTANCE.md#purefusion-vr-monitor-acceptance)

The native metadata probe verified one eligible 3,440 × 1,440 primary display at 180 Hz and 100% scale. In the
final Release GPU fixture, generated 3,840 × 2,160 textures downscaled to 1,536 × 864 and composed alongside a
generated 1,280 × 720 texture at 19.6 FPS. The mixed reservation was 85.5 MiB and DXGI reported 90.9 MiB of
local process memory. The hypothetical 4K panel reservation fell from 98.3 to 71.6 MiB once the frame proved
shader-readable. The final Release sample used 2.0% of one logical CPU. An isolated Debug run measured 25.6%,
so the brief process CPU samples do not establish monitor capture cost. Monitor acquisition and
motion-to-photon latency still need measurement.

Per-source grants, budget reservations, capture frames and the OpenVR presentation boundary provide extension
points for later optimization, curvature and alternative presentation runtimes. Virtual displays and external
streaming are outside this phase.
