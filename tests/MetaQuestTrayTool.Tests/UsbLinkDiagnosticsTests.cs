using MetaQuestTrayTool.Services.Diagnostics;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// USB-001 / USB-002. Interpretation is tested with simulated observations. The reader smoke test enumerates
/// whatever USB devices this machine has; it proves the SetupAPI/IOCTL calls work without admin rights, not
/// anything about a Quest (HW-012).
/// </summary>
public class UsbLinkDiagnosticsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    private static UsbDeviceObservation Quest(
        UsbNegotiatedSpeed speed,
        string serial = "2G0YC5ZG8L0123",
        bool? portUsb3 = null,
        bool? companion = null,
        ushort? bcd = 0x0320,
        int hubs = 0,
        ushort? portPid = 0x0186) => new()
    {
        InstanceId = @"USB\VID_2833&PID_0186\" + serial,
        VendorId = 0x2833,
        ProductId = 0x0186,
        Description = "Quest 3",
        Port = 4,
        Speed = speed,
        PortSupportsUsb3 = portUsb3,
        HasCompanionPort = companion,
        DescriptorUsbVersion = bcd,
        PortVendorId = 0x2833,
        PortProductId = portPid,
        ExternalHubs = hubs,
        ControllerInstanceId = @"PCI\VEN_1022&DEV_15B6&SUBSYS_00000000&REV_00\4&1"
    };

    [Theory]
    [InlineData((byte)0, null, null, UsbNegotiatedSpeed.Low)]
    [InlineData((byte)1, null, null, UsbNegotiatedSpeed.Full)]
    [InlineData((byte)2, null, null, UsbNegotiatedSpeed.High)]
    [InlineData((byte)2, false, false, UsbNegotiatedSpeed.High)]
    [InlineData((byte)3, null, null, UsbNegotiatedSpeed.Super)]
    [InlineData((byte)2, true, false, UsbNegotiatedSpeed.Super)]
    [InlineData((byte)3, true, true, UsbNegotiatedSpeed.SuperPlus)]
    [InlineData((byte)9, null, null, UsbNegotiatedSpeed.Unknown)]
    public void SpeedComesFromTheV2FlagsFirstThenTheExSpeedField(byte ex, bool? super, bool? superPlus, UsbNegotiatedSpeed expected)
    {
        Assert.Equal(expected, UsbLinkDiagnostics.Classify(ex, super, superPlus));
    }

    [Fact]
    public void ASuperSpeedQuestIsReportedWithoutAThroughputClaim()
    {
        var report = UsbLinkDiagnostics.Diagnose([Quest(UsbNegotiatedSpeed.Super)], "2G0YC5ZG8L0123", linkSessionActive: true, null, T0);

        Assert.Contains(report.Findings, f => f.Text.Contains("USB 3.x SuperSpeed (5 Gbps signalling) negotiated", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Text.Contains("is your trusted headset", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Findings, f => f.Level == UsbFindingLevel.Attention);
        var text = report.ToDisplayText();
        Assert.Contains("not a throughput measurement", text, StringComparison.Ordinal);
        Assert.Contains("controller", text, StringComparison.Ordinal);
    }

    [Fact]
    public void UsbTwoOnAUsbThreeSocketPointsAtThePathWithoutBlamingTheCable()
    {
        var report = UsbLinkDiagnostics.Diagnose([Quest(UsbNegotiatedSpeed.High, portUsb3: false, companion: true)], null, true, null, T0);

        var finding = Assert.Single(report.Findings, f => f.Level == UsbFindingLevel.Attention);
        Assert.Contains("USB 2.0 connection detected", finding.Text, StringComparison.Ordinal);
        Assert.Contains("may be USB 2 only", finding.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("faulty", finding.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bad cable", finding.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AUsbTwoHalfWithoutACompanionMakesNoClaimAboutTheSocket()
    {
        // On xHCI the USB 2 half of a USB 3 socket reports only USB 2, so "port has no USB 3" is never inferred from it.
        var report = UsbLinkDiagnostics.Diagnose([Quest(UsbNegotiatedSpeed.High, portUsb3: false, companion: false, bcd: 0x0200)], null, true, null, T0);

        var finding = Assert.Single(report.Findings, f => f.Level == UsbFindingLevel.Attention);
        Assert.DoesNotContain("does not report USB 3", finding.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("socket has a USB 3", finding.Text, StringComparison.Ordinal);

        var capable = UsbLinkDiagnostics.Diagnose([Quest(UsbNegotiatedSpeed.High, portUsb3: false, companion: false, bcd: 0x0320)], null, true, null, T0);
        Assert.Contains(capable.Findings, f => f.Text.Contains("headset reports USB 3 support", StringComparison.Ordinal));
    }

    [Fact]
    public void UnknownSpeedAndAMismatchedPortAreUnavailableNotGuessed()
    {
        var unknown = UsbLinkDiagnostics.Diagnose([Quest(UsbNegotiatedSpeed.Unknown) with { SpeedError = "hub could not be opened (Win32 5)" }], null, true, null, T0);
        Assert.Contains(unknown.Findings, f => f.Level == UsbFindingLevel.Unavailable && f.Text.Contains("connection speed unavailable (hub could not be opened", StringComparison.Ordinal));

        var mismatch = UsbLinkDiagnostics.Diagnose([Quest(UsbNegotiatedSpeed.Super, portPid: 0x0137)], null, true, null, T0);
        Assert.Contains(mismatch.Findings, f => f.Text.Contains("reported a different device", StringComparison.Ordinal));
        Assert.DoesNotContain(mismatch.Findings, f => f.Text.Contains("negotiated.", StringComparison.Ordinal));
    }

    [Fact]
    public void ChargingOnlyOrAdbOnlyUsbIsNotCalledALinkSession()
    {
        var report = UsbLinkDiagnostics.Diagnose([Quest(UsbNegotiatedSpeed.Super)], null, linkSessionActive: false, null, T0);
        Assert.Contains(report.Findings, f => f.Text.Contains("no active Link session was detected", StringComparison.Ordinal));

        var unknownLink = UsbLinkDiagnostics.Diagnose([Quest(UsbNegotiatedSpeed.Super)], null, linkSessionActive: null, null, T0);
        Assert.Contains(unknownLink.Findings, f => f.Level == UsbFindingLevel.Unavailable && f.Text.Contains("Link session state", StringComparison.Ordinal));
    }

    [Fact]
    public void MultipleMetaDevicesHubsAndAnUnassociatedHeadsetAreCalledOut()
    {
        var report = UsbLinkDiagnostics.Diagnose(
            [Quest(UsbNegotiatedSpeed.Super, serial: "AAA", hubs: 2), Quest(UsbNegotiatedSpeed.Super, serial: "BBB")],
            "BBB",
            true,
            null,
            T0);

        Assert.Contains(report.Findings, f => f.Text.Contains("2 Meta USB devices", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Text.Contains("could not be associated with your trusted headset (different USB serial)", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Text.Contains("2 external hub(s)", StringComparison.Ordinal));
    }

    [Fact]
    public void NoMetaDeviceAndAnEnumerationErrorAreReportedPlainly()
    {
        var other = Quest(UsbNegotiatedSpeed.Super) with { VendorId = 0x046D, InstanceId = @"USB\VID_046D&PID_C548\5&1" };
        Assert.Contains(UsbLinkDiagnostics.Diagnose([other], null, null, null, T0).Findings, f => f.Text.StartsWith("No Meta USB device", StringComparison.Ordinal));
        Assert.Contains(UsbLinkDiagnostics.Diagnose([], null, null, "SetupDiGetClassDevs failed (Win32 5).", T0).Findings, f => f.Level == UsbFindingLevel.Unavailable);
    }

    [Theory]
    [InlineData(@"USB\VID_2833&PID_0186\2G0YC5ZG8L0123", true, (ushort)0x2833, (ushort)0x0186, "2G0YC5ZG8L0123")]
    [InlineData(@"USB\VID_2BEC&PID_0005\1WMHH000000000", true, (ushort)0x2BEC, (ushort)0x0005, "1WMHH000000000")]
    [InlineData(@"USB\VID_2833&PID_0186&MI_00\6&3A2B&0&0000", true, (ushort)0x2833, (ushort)0x0186, null)]
    [InlineData(@"USB\ROOT_HUB30\4&2B1F", false, (ushort)0, (ushort)0, null)]
    public void InstanceIdsYieldVendorProductAndSerial(string instanceId, bool parsed, ushort vid, ushort pid, string? serial)
    {
        Assert.Equal(parsed, UsbLinkDiagnostics.TryParseVidPid(instanceId, out var v, out var p));
        Assert.Equal(vid, v);
        Assert.Equal(pid, p);
        Assert.Equal(serial, UsbLinkDiagnostics.SerialFromInstanceId(instanceId));
    }

    [Fact]
    public void ControllerVendorAndBcdAreFormattedForDisplay()
    {
        Assert.Equal("AMD", UsbLinkDiagnostics.ControllerVendor(@"PCI\VEN_1022&DEV_15B6"));
        Assert.Equal("ASMedia", UsbLinkDiagnostics.ControllerVendor(@"PCI\VEN_1B21&DEV_2142"));
        Assert.Null(UsbLinkDiagnostics.ControllerVendor(@"USB4\ROOT_DEVICE_ROUTER\5&1"));
        Assert.Equal("3.2", UsbLinkDiagnostics.FormatBcd(0x0320));
        Assert.Equal("2.0", UsbLinkDiagnostics.FormatBcd(0x0200));
        Assert.Equal("?", UsbLinkDiagnostics.FormatBcd(null));
    }

    [Fact]
    public void TheReaderRunsWithoutAdminAndNeverReportsASpeedForAMismatchedPort()
    {
        var (devices, error) = UsbTopologyReader.ReadDevices(_ => true);

        Assert.Null(error);
        foreach (var device in devices.Where(device => device.Speed != UsbNegotiatedSpeed.Unknown))
        {
            Assert.Equal(device.VendorId, device.PortVendorId);
            Assert.Equal(device.ProductId, device.PortProductId);
        }
    }
}
