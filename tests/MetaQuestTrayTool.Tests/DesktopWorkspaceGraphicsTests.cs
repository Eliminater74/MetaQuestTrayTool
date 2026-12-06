using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Overlay;

namespace MetaQuestTrayTool.Tests;

public sealed class DesktopWorkspaceGraphicsTests
{
    [Fact]
    public void ReservationsAreAggregateAndResizeCannotOvershoot()
    {
        var budget = new DesktopTextureBudget(100);
        using var first = budget.CreateLease();
        using var second = budget.CreateLease();
        Assert.True(first.TrySet(60));
        Assert.True(second.TrySet(30));
        Assert.False(second.TrySet(41));
        Assert.Equal(90, budget.UsedBytes);
        first.Dispose();
        Assert.True(second.TrySet(90));
        Assert.Equal(90, budget.UsedBytes);
    }

    [Theory]
    [InlineData(DesktopWorkspacePreset.Gaming, 30)]
    [InlineData(DesktopWorkspacePreset.Balanced, 50)]
    [InlineData(DesktopWorkspacePreset.Productivity, 90)]
    public void ScheduleStaysWithinTheProfileWhilePrioritizingSelection(DesktopWorkspacePreset profile, int maximum)
    {
        var settings = new DesktopWorkspaceOptions(4, profile, true);
        var plan = DesktopWorkspacePerformance.Plan(settings, [DesktopQuality.High, DesktopQuality.High, DesktopQuality.High, DesktopQuality.High], true);
        Assert.Equal(4, plan.Length);
        Assert.True(plan[0].FramesPerSecond > plan[1].FramesPerSecond);
        Assert.All(plan.Skip(1), preset => Assert.Equal(DesktopPreset.For(DesktopQuality.Low).CanvasWidth, preset.CanvasWidth));
        Assert.InRange(plan.Sum(item => item.FramesPerSecond), 4, maximum);
    }

    [Fact]
    public void NonAdaptiveQualityPreservesResolutionWhileCapsStillApply()
    {
        var plan = DesktopWorkspacePerformance.Plan(new(4, DesktopWorkspacePreset.Gaming, false),
            [DesktopQuality.High, DesktopQuality.High, DesktopQuality.High, DesktopQuality.High], true);
        Assert.All(plan, preset => Assert.Equal(DesktopPreset.For(DesktopQuality.High).CanvasWidth, preset.CanvasWidth));
        Assert.InRange(plan.Sum(item => item.FramesPerSecond), 4, 30);
    }

    [Fact]
    public void RectCompensatesForNonNativePhysicalPanelAspect()
    {
        var rect = OpenVrFloatingDesktop.Fit(1920, 1080, new(Width: 150, Height: 50));
        Assert.Equal(480, rect.Height, 4);
        var physicalWidth = rect.Width * 150 / DashboardLayout.Width;
        Assert.Equal(1920d / 1080, physicalWidth / 50, 4);
    }

    [Fact]
    public void FrameLimitCountsAcrossPanelsAndDoesNotResetWithPresetChanges()
    {
        var limiter = new WorkspaceFrameLimiter();
        limiter.Update(0, 2);
        Assert.True(limiter.Take());
        Assert.True(limiter.Take());
        Assert.False(limiter.Take());
        limiter.Update(999, 1);
        Assert.False(limiter.Take());
        limiter.Update(1000, 1);
        Assert.True(limiter.Take());
        Assert.False(limiter.Take());
    }
}
