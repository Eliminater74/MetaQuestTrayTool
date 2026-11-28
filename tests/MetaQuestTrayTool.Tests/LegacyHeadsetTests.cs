using MetaQuestTrayTool.Services.Diagnostics;

namespace MetaQuestTrayTool.Tests;

/// <summary>LEG-001 / LEG-002. Rift S PID 0x0051 is community-reported; HW-013 confirms it on a real unit.</summary>
public class LegacyHeadsetTests
{
    private static UsbDeviceObservation Device(ushort pid, ushort vid = 0x2833) => new()
    {
        InstanceId = $@"USB\VID_{vid:X4}&PID_{pid:X4}\5&123",
        VendorId = vid,
        ProductId = pid,
        Speed = UsbNegotiatedSpeed.Super,
        PortVendorId = vid,
        PortProductId = pid
    };

    [Theory]
    [InlineData((ushort)0x0051, LegacyHeadsetKind.RiftS)]
    [InlineData((ushort)0x0031, LegacyHeadsetKind.RiftCv1)]
    [InlineData((ushort)0x2031, LegacyHeadsetKind.RiftCv1)]
    [InlineData((ushort)0x0021, LegacyHeadsetKind.RiftDk2)]
    [InlineData((ushort)0x0001, LegacyHeadsetKind.RiftDk1)]
    [InlineData((ushort)0x0211, LegacyHeadsetKind.None)]
    [InlineData((ushort)0x0137, LegacyHeadsetKind.None)]
    [InlineData((ushort)0x0186, LegacyHeadsetKind.None)]
    public void RiftProductIdsAreRecognizedAndSensorsOrQuestsAreNot(ushort pid, LegacyHeadsetKind expected)
    {
        Assert.Equal(expected, LegacyHeadsetDetector.Classify(0x2833, pid));
        Assert.Equal(LegacyHeadsetKind.None, LegacyHeadsetDetector.Classify(0x2BEC, pid));
    }

    [Fact]
    public void TheNoticeNamesWhatDoesAndDoesNotApplyAndIsEmptyWithoutARift()
    {
        var riftS = LegacyHeadsetDetector.Detect([Device(0x0211), Device(0x0051)]);
        Assert.True(riftS.Detected);
        Assert.Contains("Rift S detected (PC-connected headset)", riftS.Notice, StringComparison.Ordinal);
        Assert.Contains("no ADB", riftS.Notice, StringComparison.Ordinal);
        Assert.Contains("Oculus Debug Tool", riftS.Notice, StringComparison.Ordinal);
        Assert.Contains("not yet confirmed on hardware", riftS.Notice, StringComparison.Ordinal);

        var none = LegacyHeadsetDetector.Detect([Device(0x0186), Device(0x0211)]);
        Assert.False(none.Detected);
        Assert.Equal(string.Empty, none.Notice);
    }

    [Fact]
    public void TheUsbCheckCallsARiftAPcHeadsetAndExpectsNoLinkSession()
    {
        var report = UsbLinkDiagnostics.Diagnose([Device(0x0051)], trustedSerial: "1WMHH000000000", linkSessionActive: false, null, DateTimeOffset.UtcNow);

        Assert.Contains(report.Findings, f => f.Text.Contains("Rift S (PC-connected headset) is connected", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Findings, f => f.Text.Contains("no active Link session", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Findings, f => f.Text.Contains("trusted headset", StringComparison.Ordinal));
    }
}
