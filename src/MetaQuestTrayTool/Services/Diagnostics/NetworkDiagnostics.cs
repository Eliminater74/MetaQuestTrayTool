using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MetaQuestTrayTool.Services.Diagnostics;

public enum HostLinkType
{
    Ethernet,
    WiFi,
    Other
}

/// <summary>One active host network interface. Speed is the negotiated link speed Windows reports, not throughput.</summary>
public sealed record HostInterfaceInfo(
    int Index,
    string Name,
    string Description,
    HostLinkType Type,
    long? LinkSpeedBitsPerSecond,
    IReadOnlyList<IPAddress> IPv4,
    IReadOnlyList<int> PrefixLengths,
    bool HasGateway,
    bool IsVirtual);

/// <summary>Host Wi-Fi connection details from the Native Wifi API (WlanQueryInterface).</summary>
public sealed record HostWifiInfo(
    string? Standard,
    int? SignalQualityPercent,
    long? RxRateKbps,
    long? TxRateKbps,
    int? Channel,
    string? Band,
    bool BandInferred,
    string? Error);

/// <summary>Headset Wi-Fi from Android's WifiInfo (cmd wifi status / dumpsys wifi). Unknown fields stay null.</summary>
public sealed record HeadsetWifiInfo
{
    public bool Connected { get; init; }
    public string? Standard { get; init; }
    public int? RssiDbm { get; init; }
    public int? LinkSpeedMbps { get; init; }
    public int? TxLinkSpeedMbps { get; init; }
    public int? RxLinkSpeedMbps { get; init; }
    public int? MaxTxLinkSpeedMbps { get; init; }
    public int? FrequencyMHz { get; init; }
    public IPAddress? Address { get; init; }
    public string? Error { get; init; }

    public string? Band => NetworkDiagnostics.BandFromFrequency(FrequencyMHz);
    public int? Channel => NetworkDiagnostics.ChannelFromFrequency(FrequencyMHz);
}

public enum NetworkFindingLevel
{
    Info,
    Attention,
    Unavailable
}

public sealed record NetworkFinding(NetworkFindingLevel Level, string Text);

public sealed class NetworkReport
{
    public IReadOnlyList<NetworkFinding> Findings { get; init; } = [];
    public DateTimeOffset CheckedUtc { get; init; }

    public string ToDisplayText()
    {
        var text = new StringBuilder();
        text.AppendLine("Network check (read-only; no traffic was generated) at " + CheckedUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) + ":");
        foreach (var finding in Findings)
        {
            text.AppendLine((finding.Level switch
            {
                NetworkFindingLevel.Attention => "! ",
                NetworkFindingLevel.Unavailable => "? ",
                _ => "· "
            }) + finding.Text);
        }

        text.Append("Negotiated link speeds and signal readings are what each side reports. They are not measurements of throughput, latency, jitter, or packet loss, and router-side conditions are not visible to this app.");
        return text.ToString();
    }
}

/// <summary>
/// NET-001 interpretation. Pure. Host and headset observations are kept separate: a PC Wi-Fi reading is never
/// shown as the headset's, and nothing is declared good or bad from a link speed alone.
/// </summary>
public static class NetworkDiagnostics
{
    /// <summary>
    /// The single headset command: Android's WifiInfo through "cmd wifi status" (Android 11+), with the WifiInfo
    /// line from dumpsys as a fallback. Bounded output; read-only; no scan is started.
    /// </summary>
    public const string HeadsetWifiCommand =
        "cmd wifi status 2>/dev/null | head -n 40; echo @@dumpsys; dumpsys wifi 2>/dev/null | grep -m 2 -E 'mWifiInfo|WifiInfo:'; true";

    private static readonly Regex WifiInfoField = new(@"(?<key>Wi-Fi standard|RSSI|Link speed|Tx Link speed|Rx Link speed|Max Supported Tx Link speed|Frequency|IP|Supplicant state):\s*(?<value>[^,]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static HeadsetWifiInfo ParseHeadsetWifi(string? output)
    {
        var text = output ?? string.Empty;
        if (text.Trim().Length == 0)
        {
            return new HeadsetWifiInfo { Error = "no Wi-Fi status output" };
        }

        var line = text.Split('\n').FirstOrDefault(row => row.Contains("Supplicant state", StringComparison.Ordinal) || row.Contains("WifiInfo", StringComparison.Ordinal) && row.Contains("RSSI", StringComparison.Ordinal));
        if (line is null)
        {
            var disabled = text.Contains("Wifi is disabled", StringComparison.OrdinalIgnoreCase);
            return new HeadsetWifiInfo { Error = disabled ? "Wi-Fi is turned off on the headset" : "no WifiInfo line (not readable on this build, or not connected)" };
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in WifiInfoField.Matches(line))
        {
            fields.TryAdd(match.Groups["key"].Value, match.Groups["value"].Value.Trim());
        }

        int? Mbps(string key) =>
            fields.TryGetValue(key, out var raw) && Regex.Match(raw, @"^(-?\d+)\s*Mbps$") is { Success: true } m
            && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
                ? value
                : null;

        int? rssi = fields.TryGetValue("RSSI", out var rssiText) && int.TryParse(rssiText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) && r is < 0 and > -127 ? r : null;
        int? frequency = fields.TryGetValue("Frequency", out var frequencyText)
            && Regex.Match(frequencyText, @"^(\d{4})\s*MHz$") is { Success: true } f
            && int.TryParse(f.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mhz) && mhz is >= 2400 and <= 7200 ? mhz : null;
        IPAddress? address = null;
        if (fields.TryGetValue("IP", out var ipText) && IPAddress.TryParse(ipText.Trim().TrimStart('/'), out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !ip.Equals(IPAddress.Any))
        {
            address = ip;
        }

        var state = fields.TryGetValue("Supplicant state", out var supplicant) ? supplicant : null;
        var connected = string.Equals(state, "COMPLETED", StringComparison.OrdinalIgnoreCase) || (state is null && rssi is not null && frequency is not null);
        return new HeadsetWifiInfo
        {
            Connected = connected,
            Standard = fields.TryGetValue("Wi-Fi standard", out var standard) ? standard : null,
            RssiDbm = connected ? rssi : null,
            LinkSpeedMbps = connected ? Mbps("Link speed") : null,
            TxLinkSpeedMbps = connected ? Mbps("Tx Link speed") : null,
            RxLinkSpeedMbps = connected ? Mbps("Rx Link speed") : null,
            MaxTxLinkSpeedMbps = connected ? Mbps("Max Supported Tx Link speed") : null,
            FrequencyMHz = connected ? frequency : null,
            Address = connected ? address : null,
            Error = connected ? null : "the headset is not connected to Wi-Fi (supplicant " + (state ?? "unknown") + ")"
        };
    }

    public static string? BandFromFrequency(int? mhz) => mhz switch
    {
        >= 2400 and < 2500 => "2.4 GHz",
        >= 5150 and < 5925 => "5 GHz",
        >= 5925 and <= 7125 => "6 GHz",
        _ => null
    };

    /// <summary>IEEE 802.11 channel numbering from the centre frequency.</summary>
    public static int? ChannelFromFrequency(int? mhz) => mhz switch
    {
        2484 => 14,
        >= 2412 and <= 2472 => (mhz - 2407) / 5,
        >= 5150 and < 5925 => (mhz - 5000) / 5,
        >= 5955 and <= 7115 => (mhz - 5950) / 5,
        _ => null
    };

    /// <summary>
    /// Host band from channel and PHY. 802.11ax/be radios can be on 6 GHz, whose channel numbers overlap the 2.4 and
    /// 5 GHz ones, so for them a channel number alone does not determine the band.
    /// </summary>
    public static (string? Band, bool Inferred) HostBand(int? channel, string? standard)
    {
        if (channel is not int value)
        {
            return (null, false);
        }

        var mayBe6GHz = standard is null || standard.Contains("ax", StringComparison.Ordinal) || standard.Contains("be", StringComparison.Ordinal);
        if (mayBe6GHz)
        {
            return (null, false);
        }

        return value switch
        {
            >= 1 and <= 14 => ("2.4 GHz", true),
            >= 32 and <= 177 => ("5 GHz", true),
            _ => (null, false)
        };
    }

    public static string PhyName(uint dot11PhyType) => dot11PhyType switch
    {
        4 => "802.11a",
        5 => "802.11b",
        6 => "802.11g",
        7 => "802.11n",
        8 => "802.11ac",
        9 => "802.11ad",
        10 => "802.11ax",
        11 => "802.11be",
        _ => "unknown PHY " + dot11PhyType.ToString(CultureInfo.InvariantCulture)
    };

    public static bool SameSubnet(IPAddress a, IPAddress b, int prefixLength)
    {
        if (prefixLength is < 1 or > 32)
        {
            return false;
        }

        var left = BitConverterHost(a);
        var right = BitConverterHost(b);
        var mask = prefixLength == 32 ? uint.MaxValue : ~(uint.MaxValue >> prefixLength);
        return (left & mask) == (right & mask);
    }

    private static uint BitConverterHost(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }

    public static NetworkReport Diagnose(
        IReadOnlyList<HostInterfaceInfo> interfaces,
        HostWifiInfo? hostWifi,
        HeadsetWifiInfo? headset,
        int? routeInterfaceIndex,
        string? hostError,
        DateTimeOffset checkedUtc)
    {
        var findings = new List<NetworkFinding>();
        if (hostError is not null)
        {
            findings.Add(new(NetworkFindingLevel.Unavailable, "PC network interfaces could not be read: " + hostError));
        }

        var physical = interfaces.Where(item => !item.IsVirtual).ToList();
        var route = routeInterfaceIndex is int index ? interfaces.FirstOrDefault(item => item.Index == index) : null;
        if (route is null && headset?.Address is not null)
        {
            findings.Add(new(NetworkFindingLevel.Unavailable, "The PC interface used to reach the headset could not be determined."));
        }

        var primary = route ?? physical.FirstOrDefault(item => item.HasGateway) ?? interfaces.FirstOrDefault(item => item.HasGateway);
        var routeLabel = route is not null ? "toward the headset" : "for the default route (the route to the headset was not determined)";
        if (primary is not null)
        {
            var speed = FormatSpeed(primary.LinkSpeedBitsPerSecond);
            switch (primary.Type)
            {
                case HostLinkType.Ethernet:
                    findings.Add(new(NetworkFindingLevel.Info, $"PC is connected through Ethernet ({primary.Description}) {routeLabel}; negotiated {speed}."));
                    if (primary.LinkSpeedBitsPerSecond is long bits && bits <= 100_000_000)
                    {
                        findings.Add(new(NetworkFindingLevel.Attention, "A potentially limited host network link has been detected: the PC's wired link negotiated 100 Mbps or less, which can cap wireless streaming bitrates set above it."));
                    }

                    break;
                case HostLinkType.WiFi:
                    findings.Add(new(NetworkFindingLevel.Attention, $"PC is using Wi-Fi ({primary.Description}) {routeLabel}; negotiated {speed}. Streaming then crosses the air twice (PC to router and router to headset); a wired PC-to-router connection removes one wireless hop."));
                    if (hostWifi is not null)
                    {
                        findings.Add(hostWifi.Error is not null
                            ? new(NetworkFindingLevel.Unavailable, "PC Wi-Fi details unavailable: " + hostWifi.Error)
                            : new(NetworkFindingLevel.Info, string.Create(CultureInfo.InvariantCulture,
                                $"PC Wi-Fi: {hostWifi.Standard ?? "PHY unknown"}, channel {(hostWifi.Channel?.ToString(CultureInfo.InvariantCulture) ?? "?")}{(hostWifi.Band is null ? " (band not determined)" : " (" + hostWifi.Band + (hostWifi.BandInferred ? ", from the channel" : string.Empty) + ")")}, signal quality {(hostWifi.SignalQualityPercent?.ToString(CultureInfo.InvariantCulture) ?? "?")}%, rates rx {FormatKbps(hostWifi.RxRateKbps)} / tx {FormatKbps(hostWifi.TxRateKbps)}.")));
                    }

                    break;
                default:
                    findings.Add(new(NetworkFindingLevel.Info, $"PC uses {primary.Description} {routeLabel}; negotiated {speed}."));
                    break;
            }
        }
        else if (hostError is null)
        {
            findings.Add(new(NetworkFindingLevel.Unavailable, "No active PC network interface with a gateway was found."));
        }

        var active = interfaces.Count(item => item.HasGateway || item.IPv4.Count > 0);
        if (active > 1)
        {
            findings.Add(new(NetworkFindingLevel.Info, $"Multiple interfaces are present ({active} with an IPv4 address, including virtual or VPN adapters); the one listed above is the one that matters for this route."));
        }

        if (headset is null)
        {
            findings.Add(new(NetworkFindingLevel.Unavailable, "Headset Wi-Fi telemetry is unavailable: no trusted headset was reachable over ADB. Nothing about the headset's Wi-Fi is inferred from the PC."));
        }
        else if (headset.Error is not null)
        {
            findings.Add(new(NetworkFindingLevel.Unavailable, "Headset Wi-Fi telemetry is unavailable: " + headset.Error + "."));
        }
        else
        {
            var band = headset.Band;
            findings.Add(new(NetworkFindingLevel.Info, string.Create(CultureInfo.InvariantCulture,
                $"Headset is connected through {(band ?? "an undetermined band")}{(headset.Channel is int channel ? " (channel " + channel.ToString(CultureInfo.InvariantCulture) + ")" : string.Empty)}, {headset.Standard ?? "standard unknown"}, RSSI {(headset.RssiDbm is int rssi ? rssi.ToString(CultureInfo.InvariantCulture) + " dBm" : "unknown")}, link speed tx {(headset.TxLinkSpeedMbps ?? headset.LinkSpeedMbps)?.ToString(CultureInfo.InvariantCulture) ?? "?"} / rx {headset.RxLinkSpeedMbps?.ToString(CultureInfo.InvariantCulture) ?? "?"} Mbps (max supported tx {headset.MaxTxLinkSpeedMbps?.ToString(CultureInfo.InvariantCulture) ?? "?"} Mbps). Channel width is not reported by the headset.")));
            if (band == "2.4 GHz")
            {
                findings.Add(new(NetworkFindingLevel.Attention, "The headset is on 2.4 GHz, whose channels are narrower and more crowded than 5 or 6 GHz; wireless PCVR streaming normally uses 5 or 6 GHz."));
            }

            if (headset.Address is not null && route is not null && route.IPv4.Count > 0)
            {
                var same = route.IPv4.Select((address, i) => (address, prefix: i < route.PrefixLengths.Count ? route.PrefixLengths[i] : 0))
                    .Any(pair => SameSubnet(pair.address, headset.Address, pair.prefix));
                findings.Add(same
                    ? new(NetworkFindingLevel.Info, "PC and headset are on the same IPv4 subnet.")
                    : new(NetworkFindingLevel.Attention, "PC and headset are on different IPv4 subnets; traffic may pass through a router hop or a guest/mesh network."));
            }
        }

        return new NetworkReport { Findings = findings, CheckedUtc = checkedUtc };
    }

    public static string FormatSpeed(long? bitsPerSecond) => bitsPerSecond switch
    {
        null or <= 0 => "an unknown link speed",
        >= 1_000_000_000 => (bitsPerSecond.Value / 1_000_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + " Gbps",
        _ => (bitsPerSecond.Value / 1_000_000d).ToString("0", CultureInfo.InvariantCulture) + " Mbps"
    };

    private static string FormatKbps(long? kbps) => kbps is long value && value > 0
        ? (value / 1000d).ToString("0", CultureInfo.InvariantCulture) + " Mbps"
        : "?";
}
