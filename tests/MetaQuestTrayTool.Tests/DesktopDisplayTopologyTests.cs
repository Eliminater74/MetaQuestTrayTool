using MetaQuestTrayTool.Overlay;

namespace MetaQuestTrayTool.Tests;

public sealed class DesktopDisplayTopologyTests
{
    [Fact]
    public void StableEnumerationPreservesRevisionAndTopologyChangesRevokeAuthorization()
    {
        var primary = new DesktopDisplay(new("monitor-a", "display-a"), new(0, 0, 1920, 1080), 125, true, 1);
        var secondary = new DesktopDisplay(new("monitor-b", "display-b"), new(-2560, 0, 0, 1440), 150, false, 2);
        DesktopDisplay[] enumeration = [secondary, primary];
        var catalog = new DesktopDisplayTopology(() => enumeration);
        Assert.True(catalog.Refresh());
        var runtime = Guid.NewGuid();
        var grant = new DesktopDisplayAuthorization(Guid.NewGuid(), runtime, catalog.Revision, secondary.Key);
        Assert.True(grant.IsCurrent(runtime, catalog));
        Assert.Equal(144, secondary.EffectiveDpi);
        Assert.Equal(2560, secondary.Bounds.Width);

        enumeration = [primary, secondary];
        Assert.False(catalog.Refresh());
        enumeration = [primary, secondary with { Bounds = new(-1920, 0, 0, 1080) }];
        Assert.True(catalog.Refresh());
        Assert.False(grant.IsCurrent(runtime, catalog));
        enumeration = [primary];
        Assert.True(catalog.Refresh());
        Assert.Single(catalog.Displays);
    }
}
