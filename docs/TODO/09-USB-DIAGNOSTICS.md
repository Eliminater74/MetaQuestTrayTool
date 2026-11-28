# 09 — USB Link diagnostics

Existing pieces: Meta USB vendor IDs in `LinkConnectionProbeService`; the Power page's USB selective-suspend setting (changed only by the user); ADB transport detection (USB vs wireless).

Prefer measured diagnostics and recommendations over tweaks. Do not change USB power settings without explicit consent and a restore path.

---

### USB-001 · Negotiated USB speed for the headset
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HARDWARE VALIDATION REQUIRED (HW-012)
- **Implementation (Phase 2):** Performance page → **Check USB connection** (explicit, read-only, no ADB). `UsbTopologyReader` enumerates `GUID_DEVINTERFACE_USB_DEVICE` with SetupAPI, keeps Meta vendor IDs 0x2833 and 0x2BEC (the IDs the Link probe already uses), reads the port number (`SPDRP_ADDRESS`), walks parents with CfgMgr32, opens the parent hub's `GUID_DEVINTERFACE_USB_HUB` interface, and asks it `IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX` (speed, device descriptor, connection status), `_EX_V2` (SuperSpeed / SuperSpeedPlus operating flags, port protocols, device capability), and `IOCTL_USB_GET_PORT_CONNECTOR_PROPERTIES` (companion port, Type-C). The VID/PID in the descriptor the hub returns must match the device, so a wrong port mapping never shows a speed. `UsbLinkDiagnostics.Diagnose` turns that into findings.
- **Findings:** USB 3.x SuperSpeed / SuperSpeedPlus negotiated; USB 2.0 detected ("bandwidth may limit Link quality or bitrate") with a hint only when evidence supports it; very low speeds; speed unavailable with the reason; multiple Meta devices; association with the trusted headset by USB serial (last instance-ID segment); external hubs; headset on USB without an active Link session.
- **Host verification (2026-11-28, developer PC, no headset):** 13 USB devices enumerated without administrator rights; every port descriptor matched its device; USB 3.2 drives reported SuperSpeed with USB 3 port protocols, USB 2 devices High/Full speed; AMD xHCI controller and up to two external hubs identified.
- **Finding during verification:** on xHCI a USB 3 socket is two hub ports. A device running at USB 2 sits on the USB 2 half, whose `_EX_V2` protocols never include USB 3. "This port has no USB 3" is therefore never inferred from that bit; a companion port (connector properties) is used instead, and without one nothing is claimed about the socket.
- **Never claimed:** cable quality, measured throughput, or a Link session from USB data alone.
- **Tests:** `UsbLinkDiagnosticsTests` (21 cases) including a reader smoke test that enumerates the host's devices.
- **Files:** `Services/Diagnostics/UsbTopologyReader.cs`, `Services/Diagnostics/UsbLinkDiagnostics.cs`, `Views/Pages/PerformancePage.xaml(.cs)`

### USB-002 · Controller and topology
- **Priority / Status:** P3 · IMPLEMENTED (controller and hub depth) · PLANNED (shared-hub neighbours)
- **Description:** The check names the host controller (friendly name, or vendor from the PCI ID) and counts external hubs between the headset and the root hub. Listing the other devices on the same hub, to flag shared bandwidth, is not done yet.

### USB-003 · Disconnect history
- **Priority / Status:** P3 · PLANNED
- **Description:** Record device arrival and removal events for the headset during a session (`RegisterDeviceNotification` or WMI `Win32_DeviceChangeEvent`) in the session flight recorder.

### USB-004 · Charging versus drain over Link
- **Priority / Status:** P3 · PLANNED
- **Description:** Sample battery level and current (`dumpsys battery`) during a wired session to report "charging", "holding", or "draining N %/h". Meta notes a Link cable counts as power for the charging boost even when the battery drains.

### USB-005 · Selective suspend diagnostics
- **Priority / Status:** P3 · PLANNED
- **Description:** Report the active plan's USB selective-suspend value next to the headset's port; link to the existing Power page control. No automatic change.

### USB-006 · Throughput / cable stability test
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** A bulk transfer test needs a headset-side endpoint. Evaluate `adb push`/`pull` of a temporary file as a rough, clearly labeled measure (it measures ADB, not the Link transport).
