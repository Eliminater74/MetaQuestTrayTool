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
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED · HARDWARE VALIDATION REQUIRED (HW-018)
- **Implementation (Phase 2):** Performance page → **Check network connection** (explicit). No packet is sent and no scan is started.
  - Host: `HostNetworkReader.ReadInterfaces` (System.Net.NetworkInformation: up interfaces, type, negotiated speed, IPv4 and prefix, gateway; Hyper-V/VPN/VirtualBox/VMware/TAP/WireGuard/Tailscale/ZeroTier adapters marked virtual). Route: `GetBestInterface` (iphlpapi) for the headset's IPv4 address when known; otherwise the first physical interface with a gateway, labeled "default route". Host Wi-Fi: Native Wifi API `WlanQueryInterface` current connection (PHY, signal quality, rx/tx rate) and channel number, only when the chosen interface is Wi-Fi.
  - Headset: one bounded ADB command (`cmd wifi status | head -n 40`, then the dumpsys `WifiInfo` line as fallback), only when a trusted headset is ready. Parsed fields: supplicant state, Wi-Fi standard, RSSI, link / tx / rx / max-supported link speed, frequency (band and channel computed from it), IPv4 address. SSID, BSSID, and MAC are not shown or logged.
  - Findings: PC on Ethernet with negotiated speed; ≤ 100 Mbps wired link flagged as a potential limit; PC on Wi-Fi (two wireless hops); PC Wi-Fi details; headset band/channel/standard/RSSI/link speed; 2.4 GHz flagged; PC and headset on different subnets flagged; multiple interfaces; route not determined; headset telemetry unavailable with the reason.
- **Rules kept:** host readings are never shown as the headset's; nothing is declared good or bad from a link speed alone; channel width is reported unavailable (WifiInfo does not carry it); a host 802.11ax/be channel number does not determine the band because 6 GHz channel numbers overlap.
- **Host verification (2026-11-28, developer PC):** one 10 GbE interface found, `GetBestInterface` returned its index, and the absent WLAN service (desktop without Wi-Fi) was reported as unavailable instead of failing.
- **Tests:** `NetworkDiagnosticsTests` (28 cases incl. theories).
- **Files:** `Services/Diagnostics/NetworkDiagnostics.cs`, `Services/Diagnostics/HostNetworkReader.cs`, `Services/HeadsetSettingsService.cs` (`ReadHeadsetWifi`), `Views/Pages/PerformancePage.xaml(.cs)`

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

## Next stage: active measurements (research record, Phase 2, 2026-11-28)

Nothing below is implemented. Each test must be started by the user, be time- and rate-bounded, show what traffic it sends, and stop (or refuse to start) when a PCVR stream is active unless the user explicitly chose "during session".

| Measurement | Approach | Prerequisites | Limits to state in the UI |
| --- | --- | --- | --- |
| Reachability | ICMP echo to the headset IPv4 from NET-001 (`System.Net.NetworkInformation.Ping`), 5 packets | Headset IP known; Horizon OS must answer ICMP (unverified, HW-018) | No reply does not prove the network is down (ICMP may be filtered) |
| Round-trip latency and jitter (NET-002) | 30 s at 20–50 Hz, small payload; report median, p95, p99, max, stddev of successive differences | Same | ICMP RTT includes the headset's network stack scheduling; it is not motion-to-photon or encode latency |
| Packet loss | Same series; count timeouts | Same | Loss under light ICMP load is not loss under a 200 Mbps stream |
| Sustained throughput (NET-003) | TCP/UDP to a responder on the headset. There is no responder today. Candidates: an ADB-forwarded socket (measures ADB/USB, not Wi-Fi) or a sideloaded app (not installed automatically; out of scope) | A responder the user installs knowingly | Must never run during a stream by default |
| Bufferbloat | Latency series while a throughput test runs | NET-003 | Same |
| Congestion / stability | Repeated NET-001 snapshots and NET-002 series over a session, stored with timestamps | DOC-009 history | Correlation only; no router telemetry is available |
| Adaptive bitrate recommendations (NET-005) | Map measured loss/jitter and headset link speed to provider bitrate suggestions, each citing the measurement used | NET-002, BEN-005 | Suggestions are hypotheses until an A/B (ENC-003) confirms them |

