# 08 — Wireless PCVR network analyzer

Goal: explain why Air Link, Virtual Desktop, Steam Link, or ALVR stutters, using measurements the user explicitly starts. No continuous background traffic. A test never runs during an active stream unless the user starts it and is warned.

## Observation sources and their limits

| Source | What it can see | Access |
| --- | --- | --- |
| Windows Native Wifi API (`WlanQueryInterface`, `wlan_intf_opcode_current_connection`) | PC Wi-Fi band, channel, PHY type, RSSI/quality, TX/RX rates | PC only, no admin. Many PCVR PCs are on Ethernet, so this is often empty. |
| `GetIfEntry2` / `MIB_IF_ROW2` | Ethernet link speed, errors, discards | PC only |
| `GetAdaptersAddresses`, routing table | Gateway, interface used toward the headset IP | PC only |
| Headset `dumpsys wifi` over ADB | Headset RSSI, link speed, frequency (band/channel) | Only with ADB authorized and a PCVR session (existing gate) |
| ICMP / UDP probe between PC and headset | Round-trip latency, jitter, loss | Needs a reachable headset IP; UDP throughput needs a headset-side responder that does not exist yet |
| Router | Mesh layout, other clients, airtime | **Not accessible.** Never claim router telemetry. |

Measured (probe), observed (OS-reported), and inferred (e.g. "probably 2.4 GHz because channel 6") values must be labeled differently.

---

### NET-001 · Read-only wireless snapshot
- **Priority / Status:** P2 · PLANNED
- **Description:** On demand, show PC adapter type, link speed, band/channel/RSSI (Wi-Fi), and headset band/channel/RSSI/link speed (ADB, when available). Flag 2.4 GHz, a 20 MHz channel width, and a PC on Wi-Fi as findings.
- **Acceptance:** No network traffic is generated; unavailable fields say why.
- **Files:** new `Services/Network/WirelessSnapshotService.cs`

### NET-002 · Latency and jitter probe
- **Priority / Status:** P3 · PLANNED
- **Description:** User-started ICMP probe to the headset IP for 30 s at 50 Hz: mean, p95, p99, max, and loss. Stop when a stream starts unless the user chose "during session".
- **Safety:** Small packets, bounded rate; warn that probing during a stream adds traffic.

### NET-003 · Throughput and bufferbloat test
- **Priority / Status:** P4 · RESEARCH REQUIRED
- **Description:** Needs a responder on the headset (sideloaded app or ADB-forwarded socket). Evaluate the ADB-forwarded TCP path used by Pyrowave's USB mode for a reference implementation (MIT). Measure latency under load to detect bufferbloat.

### NET-004 · Adapter power management diagnostics
- **Priority / Status:** P3 · PLANNED
- **Description:** Report Wi-Fi adapter power-saving mode and the active power plan's wireless setting. Changes only with explicit consent and with restore (see WIN-001).

### NET-005 · Recommendations engine
- **Priority / Status:** P4 · PLANNED
- **Description:** Map findings to provider-specific bitrate suggestions (e.g. lower Air Link DBRMax when headset link speed is low). Each suggestion lists the measurement it is based on.
- **Dependencies:** NET-001, NET-002, BEN-005.
