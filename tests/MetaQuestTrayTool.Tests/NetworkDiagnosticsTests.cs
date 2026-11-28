using System.Net;
using MetaQuestTrayTool.Services.Diagnostics;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// NET-001. WifiInfo lines follow Android's WifiInfo.toString() field names; whether "cmd wifi status" is
/// readable by the adb shell user on each Horizon OS build is HW-018.
/// </summary>
public class NetworkDiagnosticsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    private const string Connected5GHz =
        "Wifi is enabled\nWifi scanning is only available when wifi is enabled\n==== Primary ClientModeManager instance ====\n"
        + "WifiInfo: SSID: \"home\", BSSID: 02:00:00:00:00:00, MAC: 02:00:00:00:00:00, IP: /192.168.1.50, Security type: 2, Supplicant state: COMPLETED, "
        + "Wi-Fi standard: 11ax, RSSI: -48, Link speed: 1201Mbps, Tx Link speed: 1201Mbps, Max Supported Tx Link speed: 2401Mbps, Rx Link speed: 864Mbps, "
        + "Max Supported Rx Link speed: 2401Mbps, Frequency: 5180MHz, Net ID: 0, Metered hint: false, score: 60\n@@dumpsys\n";

    private static HostInterfaceInfo Nic(int index, HostLinkType type, long? speed, string ip = "192.168.1.10", int prefix = 24, bool gateway = true, bool isVirtual = false, string description = "Adapter") =>
        new(index, "nic" + index, description, type, speed, [IPAddress.Parse(ip)], [prefix], gateway, isVirtual);

    [Fact]
    public void AConnectedHeadsetWifiInfoLineIsParsed()
    {
        var wifi = NetworkDiagnostics.ParseHeadsetWifi(Connected5GHz);

        Assert.True(wifi.Connected);
        Assert.Equal("11ax", wifi.Standard);
        Assert.Equal(-48, wifi.RssiDbm);
        Assert.Equal(1201, wifi.TxLinkSpeedMbps);
        Assert.Equal(864, wifi.RxLinkSpeedMbps);
        Assert.Equal(2401, wifi.MaxTxLinkSpeedMbps);
        Assert.Equal(5180, wifi.FrequencyMHz);
        Assert.Equal("5 GHz", wifi.Band);
        Assert.Equal(36, wifi.Channel);
        Assert.Equal(IPAddress.Parse("192.168.1.50"), wifi.Address);
    }

    [Theory]
    [InlineData("Wifi is disabled\n@@dumpsys\n", "turned off")]
    [InlineData("WifiInfo: SSID: <unknown ssid>, BSSID: <none>, IP: /0.0.0.0, Supplicant state: DISCONNECTED, RSSI: -127, Link speed: -1Mbps, Frequency: -1MHz", "not connected")]
    [InlineData("cmd: Can't find service: wifi\n@@dumpsys\n", "no WifiInfo line")]
    [InlineData("", "no Wi-Fi status output")]
    public void MissingOrDisconnectedWifiIsUnavailableWithAReason(string output, string reason)
    {
        var wifi = NetworkDiagnostics.ParseHeadsetWifi(output);

        Assert.False(wifi.Connected);
        Assert.Null(wifi.RssiDbm);
        Assert.Null(wifi.FrequencyMHz);
        Assert.Contains(reason, wifi.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDumpsysWifiInfoLineIsAFallback()
    {
        var wifi = NetworkDiagnostics.ParseHeadsetWifi("@@dumpsys\nmWifiInfo SSID: \"x\", BSSID: 02:00:00:00:00:00, IP: /10.0.0.7, Supplicant state: COMPLETED, Wi-Fi standard: 11ac, RSSI: -61, Link speed: 433Mbps, Frequency: 2437MHz");
        Assert.True(wifi.Connected);
        Assert.Equal("2.4 GHz", wifi.Band);
        Assert.Equal(6, wifi.Channel);
    }

    [Theory]
    [InlineData(2412, "2.4 GHz", 1)]
    [InlineData(2437, "2.4 GHz", 6)]
    [InlineData(2484, "2.4 GHz", 14)]
    [InlineData(5180, "5 GHz", 36)]
    [InlineData(5745, "5 GHz", 149)]
    [InlineData(5955, "6 GHz", 1)]
    [InlineData(6115, "6 GHz", 33)]
    [InlineData(1000, null, null)]
    public void BandAndChannelComeFromTheCentreFrequency(int mhz, string? band, int? channel)
    {
        Assert.Equal(band, NetworkDiagnostics.BandFromFrequency(mhz));
        Assert.Equal(channel, NetworkDiagnostics.ChannelFromFrequency(mhz));
    }

    [Theory]
    [InlineData(6, "802.11n", "2.4 GHz")]
    [InlineData(36, "802.11ac", "5 GHz")]
    [InlineData(37, "802.11ax", null)]
    [InlineData(5, "802.11be", null)]
    [InlineData(6, null, null)]
    public void AHostChannelAloneDoesNotPinTheBandForWifiSixAndSeven(int channel, string? standard, string? band)
    {
        Assert.Equal(band, NetworkDiagnostics.HostBand(channel, standard).Band);
    }

    [Fact]
    public void EthernetAtHundredMegabitsIsAPotentialLimitAndGigabitIsNot()
    {
        var slow = NetworkDiagnostics.Diagnose([Nic(10, HostLinkType.Ethernet, 100_000_000)], null, NetworkDiagnostics.ParseHeadsetWifi(Connected5GHz), 10, null, T0);
        Assert.Contains(slow.Findings, f => f.Level == NetworkFindingLevel.Attention && f.Text.Contains("potentially limited host network link", StringComparison.Ordinal));
        Assert.Contains(slow.Findings, f => f.Text.Contains("toward the headset", StringComparison.Ordinal));
        Assert.Contains(slow.Findings, f => f.Text.Contains("same IPv4 subnet", StringComparison.Ordinal));

        var fast = NetworkDiagnostics.Diagnose([Nic(10, HostLinkType.Ethernet, 1_000_000_000)], null, null, 10, null, T0);
        Assert.DoesNotContain(fast.Findings, f => f.Level == NetworkFindingLevel.Attention);
        Assert.Contains(fast.Findings, f => f.Text.Contains("negotiated 1 Gbps", StringComparison.Ordinal));
    }

    [Fact]
    public void APcOnWifiIsNotedAndItsWifiIsNeverReportedAsTheHeadsets()
    {
        var hostWifi = new HostWifiInfo("802.11ax", 80, 1_200_000, 960_000, 36, null, false, null);

        var report = NetworkDiagnostics.Diagnose([Nic(7, HostLinkType.WiFi, 1_200_000_000)], hostWifi, headset: null, routeInterfaceIndex: null, null, T0);

        Assert.Contains(report.Findings, f => f.Text.StartsWith("PC is using Wi-Fi", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Text.Contains("PC Wi-Fi: 802.11ax, channel 36 (band not determined)", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Text.Contains("Nothing about the headset's Wi-Fi is inferred from the PC", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Findings, f => f.Text.StartsWith("Headset is connected", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Text.Contains("default route", StringComparison.Ordinal));
    }

    [Fact]
    public void AHeadsetOnTwoPointFourGigahertzOrAnotherSubnetIsCalledOut()
    {
        var headset = NetworkDiagnostics.ParseHeadsetWifi(Connected5GHz.Replace("5180MHz", "2437MHz", StringComparison.Ordinal).Replace("192.168.1.50", "192.168.2.50", StringComparison.Ordinal));

        var report = NetworkDiagnostics.Diagnose([Nic(10, HostLinkType.Ethernet, 1_000_000_000)], null, headset, 10, null, T0);

        Assert.Contains(report.Findings, f => f.Level == NetworkFindingLevel.Attention && f.Text.Contains("on 2.4 GHz", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Level == NetworkFindingLevel.Attention && f.Text.Contains("different IPv4 subnets", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Text.Contains("Channel width is not reported", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Findings, f => f.Text.Contains("latency is", StringComparison.OrdinalIgnoreCase) || f.Text.Contains("packet loss is", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AnUndeterminedRouteMultipleInterfacesAndHostErrorsAreExplicit()
    {
        var headset = NetworkDiagnostics.ParseHeadsetWifi(Connected5GHz);
        var report = NetworkDiagnostics.Diagnose(
            [Nic(3, HostLinkType.Other, null, "172.20.0.1", 20, gateway: false, isVirtual: true, description: "Hyper-V Virtual Ethernet Adapter"), Nic(10, HostLinkType.Ethernet, 2_500_000_000)],
            null,
            headset,
            routeInterfaceIndex: null,
            null,
            T0);

        Assert.Contains(report.Findings, f => f.Level == NetworkFindingLevel.Unavailable && f.Text.Contains("could not be determined", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Text.Contains("Multiple interfaces are present", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Text.Contains("Ethernet", StringComparison.Ordinal) && f.Text.Contains("2.5 Gbps", StringComparison.Ordinal));

        var failed = NetworkDiagnostics.Diagnose([], null, new HeadsetWifiInfo { Error = "the headset is not connected to Wi-Fi" }, null, "access denied", T0);
        Assert.Contains(failed.Findings, f => f.Text.StartsWith("PC network interfaces could not be read", StringComparison.Ordinal));
        Assert.Contains(failed.Findings, f => f.Text.Contains("not connected to Wi-Fi", StringComparison.Ordinal));
        Assert.Contains("not measurements of throughput, latency, jitter, or packet loss", failed.ToDisplayText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("192.168.1.10", "192.168.1.50", 24, true)]
    [InlineData("192.168.1.10", "192.168.2.50", 24, false)]
    [InlineData("10.0.0.5", "10.0.200.9", 16, true)]
    [InlineData("10.0.0.5", "10.0.200.9", 0, false)]
    public void SubnetComparisonUsesThePrefix(string a, string b, int prefix, bool same)
    {
        Assert.Equal(same, NetworkDiagnostics.SameSubnet(IPAddress.Parse(a), IPAddress.Parse(b), prefix));
    }

    [Fact]
    public void TheHeadsetCommandIsBoundedAndReadOnlyAndHostReadsDoNotThrow()
    {
        var command = NetworkDiagnostics.HeadsetWifiCommand;
        Assert.Contains("head -n 40", command, StringComparison.Ordinal);
        Assert.Contains("grep -m 2", command, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "connect-network", "start-scan", "set-", "svc wifi", "settings put", "forget" })
        {
            Assert.DoesNotContain(forbidden, command, StringComparison.Ordinal);
        }

        var (interfaces, error) = HostNetworkReader.ReadInterfaces();
        Assert.Null(error);
        Assert.All(interfaces, nic => Assert.True(nic.LinkSpeedBitsPerSecond is null or > 0));
        _ = HostNetworkReader.ReadWifi();
        Assert.Null(HostNetworkReader.BestInterfaceFor(null));
        Assert.True(HostNetworkReader.LooksVirtual("Hyper-V Virtual Ethernet Adapter"));
        Assert.False(HostNetworkReader.LooksVirtual("Intel(R) Wi-Fi 6E AX211 160MHz"));
    }
}
