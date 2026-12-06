# VR Desktop

The current Experimental implementation uses a shared workspace with up to four floating application or physical
monitor panels. Choose **Windows** or **Monitors** in the dashboard. For a monitor, select the exact display and
confirm the full-display disclosure on the same surface. The whole monitor can include other applications and
notifications. **Stop Viewing**, dashboard closure, and topology invalidation end capture. See
[PureFusion VR workspaces](VR-WORKSPACES.md) for layout, placement and performance controls.

Controller actions use Windows UI Automation for the selected, separately authorized foreground application.
Monitor panels are view only. Their hover marker uses oriented physical pixels, including negative desktop
origins. Windows owns protected-content behavior and the capture indicator. Saved layouts carry placement and
quality preferences plus a hashed monitor identity where available. Each showing requires fresh consent.

## Phase 1 implementation record

Phase 1 introduced an Experimental, view-only SteamVR dashboard page for one explicitly selected Windows
application window. It requires a Windows user desktop with Windows Graphics Capture support (Windows 10 version
1903 or later) and a hardware Direct3D 11 device on the SteamVR compositor's adapter. The existing tray and
companion remain .NET 8 applications. The companion builds against the Windows 11 24H2 SDK and checks for newer
API features at runtime.

## Using VR Desktop

1. Open **VR Desktop** in the tray's main window and choose **Start PureFusion VR**. The companion waits for
   SteamVR to run.
2. In the headset, open the SteamVR dashboard, select **PureFusion VR**, and open **Desktop**.
3. On the PC, refresh the application window list as needed. Choose an eligible row, press **Select Window**,
   choose a quality preset, and press **Start Viewing**.
4. The window fits inside the dashboard panel. **Smaller** and **Larger** set 50%, 75%, or 100% viewing scale.
   **Float** offers a second, view-only OpenVR overlay to the right of the headset view when the runtime supports
   it. **Dock** returns the picture to the dashboard. The dashboard owns both modes and their Stop control.
5. Use **Stop Viewing** on either surface, or leave the headset's Desktop page. A new start is required after
   closing the panel or restarting SteamVR.

The tray shows eligibility, capture state, source resolution, measured acquisition FPS and nominal texture
storage. The dashboard shows a live indicator, source resolution and actionable states for waiting, a closed or
minimized target, graphics changes, restricted capture, unsupported capture and failures.

## Data and resource flow

- **Enumeration and authorization.** The tray lists up to 128 visible top-level application windows using
  Win32 and DWM. Selection remains local and memory-only. The explicit start creates one revocable grant bound
  to the current visible Dashboard visit. The grant carries the window handle, process and thread IDs, process
  creation time, and preset. Titles, image paths, and pixels are absent from the pipe. The companion checks the
  HWND and user/session/integrity policy, including again after creating the Windows capture item.
- **Capture.** The existing unelevated companion calls the supported Win32
  [CreateForWindow API](https://learn.microsoft.com/en-us/windows/win32/api/windows.graphics.capture.interop/nf-windows-graphics-capture-interop-igraphicscaptureiteminterop-createforwindow).
  The app's window selection and Start Viewing are the consent flow. Windows supplies its normal capture
  indicator. The session requests a single window. It disables cursor capture and secondary windows on Windows
  versions that expose those controls.
- **Presentation.** A two-buffer
  [free-threaded frame pool](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.direct3d11captureframepool.createfreethreaded)
  yields DXGI surfaces. The companion drains at most two frames per acquisition deadline and drops the older
  one. It copies the valid content region to a reusable GPU texture. Direct3D 11 shaders fit and letterbox the
  image in a reusable RGBA texture submitted through Valve's
  [SetOverlayTexture](https://github.com/ValveSoftware/openvr/wiki/IVROverlay%3A%3ASetOverlayTexture).
  The existing dashboard renderer uploads UI chrome when it changes. Captured pixels stay off the CPU in
  product code. Microsoft C#/WinRT supplies the capture projection and Vortice supplies Direct3D bindings
  inside the companion.
- **Stop and failure paths.** Leaving Desktop, hiding the dashboard or floating panel, Stop, source closure,
  minimization, protection, graphics changes, SteamVR exit or loss of the authenticated tray lease clear the
  submitted image and dispose the capture resources. Reports are bound to the grant. Runtime/page reentry
  requires a new grant. During resize the old frame is cleared and the frame pool is recreated before fresh
  pixels are displayed. Adapter/device loss or a move to another monitor ends the grant. Reopen Desktop if
  needed and start again. The tray does not create a second companion or acquire another telemetry collector.
- **Input.** The docked panel maps the SteamVR pointer through the actual fitted rectangle to source pixels.
  The hover marker is clipped to the image. Letterbox margins accept no content hover. Focus leave, controller
  disconnect, resize, scale change, navigation and stop clear pointer state. Floating mode keeps its controls
  on the dashboard. Windows input is disabled in both modes.

## Quality and measurement

| Preset | Composited texture | Acquisition and presentation limit |
| --- | --- | --- |
| Low | 768 × 480 | 12 FPS |
| Balanced (default) | 1152 × 720 | 20 FPS |
| High | 1536 × 960 | 30 FPS |

Each source dimension is limited to 4,096 pixels and their product to 8,847,360 pixels. The GPU scales to the
preset canvas. Windows Graphics Capture uses the source's size for its frame pool. On Windows 11 24H2 or later
the session also sets Windows' [minimum update interval](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscapturesession.minupdateinterval?view=winrt-26100).
Earlier versions are paced on the consuming side. The nominal MiB estimate covers the capture pool, source
texture and presentation textures. Driver allocation, compositor allocations and total PCVR frame-time impact
require installed measurements.

Synthetic coverage includes authenticated grants, expiry, restart, bounded frame draining, pointer mappings,
hide/cancel and device/target failure. An unelevated generated WPF window verifies actual WGC output, Direct3D
composition through a test-only one-pixel readback, protected-target rejection, resize and texture reuse, minimize,
and source closure. Run the opt-in fixture from an interactive Windows desktop.

```powershell
$env:PUREFUSION_TEST_NATIVE_DESKTOP = '1'
dotnet test .\MetaQuestTrayTool.sln -c Release --no-restore --no-build --filter FullyQualifiedName~VrDesktopNativeTests
```

See [resource measurements](RESOURCE-EFFICIENCY.md#vr-desktop-phase-1) and the
[physical acceptance checklist](research/HARDWARE-ACCEPTANCE.md#purefusion-vr-desktop-acceptance).

## Privacy and follow-on scope

VR Desktop starts with no granted capture. It accepts a same-user, same-session, unelevated application window
on the active Windows Default input desktop. Known Windows credential/security processes, standard dialogs,
cloaked windows and windows declaring capture restrictions are ineligible. Windows enforces its capture and
protected-content rules. An application can draw a sign-in form inside its own selected window. Stop viewing
before entering credentials there. The feature keeps no screenshots, frame files, recordings or external
streams. The privileged bridge exposes no capture or input commands.

The grant, capture-session interface, presentation target and fitted-coordinate transformation provide extension
points for multiple sources and panels. A later input phase needs separate authorization, target focus checks,
and reliably released or cancelled input. Monitor capture, multiple simultaneous windows, persistent/pinned or
movable panels, source selection in VR, virtual keyboard and OpenXR presentation are future work.
