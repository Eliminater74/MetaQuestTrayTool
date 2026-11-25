# 09 — USB Link diagnostics

Existing pieces: Meta USB vendor IDs in `LinkConnectionProbeService`; the Power page's USB selective-suspend setting (changed only by the user); ADB transport detection (USB vs wireless).

Prefer measured diagnostics and recommendations over tweaks. Do not change USB power settings without explicit consent and a restore path.

---

### USB-001 · Negotiated USB speed for the headset
- **Priority / Status:** P2 · PLANNED
- **Description:** Find the headset's USB device node (Meta VID) with SetupAPI/CfgMgr32. Ask its parent hub `IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX` (and `_V2` for SuperSpeed flags) for the negotiated speed. Report USB 2.0 High Speed vs USB 3.x SuperSpeed.
- **Motivation:** A USB 2 connection is the most common cause of low Link bitrate ceilings.
- **Compatibility:** No admin required for hub IOCTLs on most systems; fall back to "unknown".
- **Acceptance:** Shows "USB 3.2 Gen 1 (5 Gbps)" or "USB 2.0 (480 Mbps)" with the source.
- **Hardware:** Quest on a USB 2 port and a USB 3 port (HW-012).

### USB-002 · Controller and topology
- **Priority / Status:** P3 · PLANNED
- **Description:** Identify the host controller (vendor/device ID, driver) and other devices on the same root hub, to flag shared bandwidth.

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
