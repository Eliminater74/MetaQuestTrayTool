using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Overlay;

namespace MetaQuestTrayTool.Tests;

public sealed class PhysicalMonitorCatalogTests
{
    private static readonly DesktopDisplay Main = new(new("raw-a", "DISPLAY1"),
        new(0, 0, 3840, 2160), 125, true, 1001);
    private static readonly DesktopDisplay Side = new(new("raw-b", "DISPLAY2"),
        new(-1440, -200, 0, 2360), 175, false, 1002);

    private static DesktopDisplayCatalog.ActivePath MainPath => new("DISPLAY1", "CCD-A", "Primary OLED",
        10, true, 1, 1, 60000, 1001, "route-1", "mode-primary");
    private static DesktopDisplayCatalog.ActivePath SidePath => new("DISPLAY2", "CCD-B", "Rotated LCD",
        5, true, 1, 2, 144, 1, "route-2", "mode-side");

    [Fact]
    public void CcdAndGdiProducePhysicalCoordinatesWithDifferentDpiAndOrientedSizes()
    {
        var targets = DesktopDisplayCatalog.ResolveCaptureTargets([Side, Main], [SidePath, MainPath]);
        Assert.All(targets, display => Assert.True(display.Eligible));
        var primary = targets[0];
        Assert.True(primary.Info.Primary);
        Assert.Equal(59940, primary.Info.RefreshMilliHz);
        Assert.Equal(125, primary.Info.ScalePercent);
        var secondary = targets[1];
        Assert.Equal("Rotated LCD", secondary.Info.Name);
        Assert.Equal((-1440, -200, 1440, 2560, 90), (secondary.Key.X, secondary.Key.Y, secondary.Key.Width,
            secondary.Key.Height, secondary.Key.Rotation));
        Assert.Equal(144000, secondary.Info.RefreshMilliHz);
        Assert.Equal(175, secondary.Info.ScalePercent);
        Assert.NotEqual(primary.Key.Identity, secondary.Key.Identity);
        Assert.Equal(primary.Key.Topology, secondary.Key.Topology);
        Assert.Equal(DesktopCaptureState.Waiting, DesktopDisplayCatalog.ValidateCapture(secondary.Key, targets));
    }

    [Fact]
    public void IdentityIsStableAcrossOrderingAndRefreshButConsentIsBoundToTheExactTopology()
    {
        var original = DesktopDisplayCatalog.ResolveCaptureTargets([Main, Side], [MainPath, SidePath]);
        var reordered = DesktopDisplayCatalog.ResolveCaptureTargets([Side, Main], [SidePath, MainPath]);
        Assert.Equal(original, reordered);

        var changedPeer = DesktopDisplayCatalog.ResolveCaptureTargets([Main with { ScalePercent = 150 }, Side], [MainPath, SidePath]);
        Assert.Equal(original[1].Key.Identity, changedPeer[1].Key.Identity);
        Assert.Equal(DesktopCaptureState.TopologyChanged, DesktopDisplayCatalog.ValidateCapture(original[1].Key, changedPeer));

        var changedMode = DesktopDisplayCatalog.ResolveCaptureTargets([Main, Side], [MainPath, SidePath with { RefreshNumerator = 60 }]);
        Assert.Equal(DesktopCaptureState.TopologyChanged, DesktopDisplayCatalog.ValidateCapture(original[1].Key, changedMode));
        Assert.Equal(DesktopCaptureState.TopologyChanged, DesktopDisplayCatalog.ValidateCapture(original[1].Key,
            DesktopDisplayCatalog.ResolveCaptureTargets([Main], [MainPath])));

        var differentDisplayOnSameHandle = DesktopDisplayCatalog.ResolveCaptureTargets([Main, Side],
            [MainPath, SidePath with { Identity = "CCD-C" }]);
        Assert.NotEqual(original[1].Key.Identity, differentDisplayOnSameHandle[1].Key.Identity);
        Assert.Equal(DesktopCaptureState.TopologyChanged,
            DesktopDisplayCatalog.ValidateCapture(original[1].Key, differentDisplayOnSameHandle));
    }

    [Theory]
    [InlineData(15u)]
    [InlineData(16u)]
    [InlineData(17u)]
    [InlineData(uint.MaxValue)]
    public void UnverifiedConnectorsNeverBecomeCaptureTargets(uint connector)
    {
        var target = Assert.Single(DesktopDisplayCatalog.ResolveCaptureTargets([Main], [MainPath with { Connector = connector }]));
        Assert.False(target.Eligible);
        Assert.Equal(DesktopCaptureState.Restricted, DesktopDisplayCatalog.ValidateCapture(target.Key, [target]));
    }

    [Fact]
    public void UnavailableForcedClonedAndAmbiguousDisplaysAreIneligible()
    {
        Assert.False(Assert.Single(DesktopDisplayCatalog.ResolveCaptureTargets([Main], [MainPath with { Available = false }])).Eligible);
        Assert.False(Assert.Single(DesktopDisplayCatalog.ResolveCaptureTargets([Main], [MainPath with { TargetFlags = 4 }])).Eligible);
        Assert.False(Assert.Single(DesktopDisplayCatalog.ResolveCaptureTargets([Main], [MainPath with { Rotation = 0 }])).Eligible);
        Assert.False(Assert.Single(DesktopDisplayCatalog.ResolveCaptureTargets([Main],
            [MainPath, SidePath with { Source = MainPath.Source }])).Eligible);
        Assert.All(DesktopDisplayCatalog.ResolveCaptureTargets([Main, Side], [MainPath, SidePath with { Identity = "ccd-a" }]),
            display => Assert.False(display.Eligible));
        Assert.False(Assert.Single(DesktopDisplayCatalog.ResolveCaptureTargets([Main], null)).Eligible);
        Assert.False(Assert.Single(DesktopDisplayCatalog.ResolveCaptureTargets([Main], [MainPath with { Identity = "" }])).Eligible);
    }
}
