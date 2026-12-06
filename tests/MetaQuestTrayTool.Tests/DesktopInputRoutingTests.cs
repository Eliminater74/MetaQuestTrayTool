using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Overlay;
using MetaQuestTrayTool.Services.VrDesktop;

namespace MetaQuestTrayTool.Tests;

public sealed class DesktopInputRoutingTests
{
    private static DesktopGrant Grant(long handle) => new(Guid.NewGuid(), new(handle, 33, 44, 55),
        DesktopQuality.Low, Guid.NewGuid());

    [Fact]
    public void ViewingNeverAuthorizesControlAndRestartDropsConsent()
    {
        var host = new DesktopViewingHost(() => 0);
        var runtime = Guid.NewGuid();
        host.Observe(new(runtime, default));
        Assert.True(host.Start(Grant(1).Window, DesktopQuality.Low));
        var grant = host.Observe(new(runtime, default))!;
        Assert.Null(grant.Interaction);
        Assert.False(host.SetInteraction(grant.Id, true));
        var report = new DesktopReport(grant.Id, DesktopCaptureState.Viewing, 100, 100);
        host.Observe(new(runtime, report));
        Assert.False(host.SetInteraction(Guid.NewGuid(), true));
        Assert.True(host.SetInteraction(grant.Id, true));
        Assert.NotNull(host.Observe(new(runtime, report))!.Interaction);
        host.Leave();
        Assert.Null(host.Observe(new(Guid.NewGuid(), default)));
    }

    [Fact]
    public void ReleaseMustMatchTheSameControllerAndAuthorizedWindow()
    {
        using var route = new DesktopInputRouter((_, _, _) => true);
        var first = Grant(1);
        var second = Grant(2);
        route.Select(first);
        route.Apply(new(DashboardInputKind.Down, 0, 1), new(30, 40), 100, 100);
        Assert.False(route.Apply(new(DashboardInputKind.Up, 1, 2), new(30, 40), 100, 100));
        route.Select(second);
        Assert.False(route.Apply(new(DashboardInputKind.Up, 0, 1), new(30, 40), 100, 100));
    }

    [Fact]
    public void CancelledAuthorizationCannotBeReusedFromCachedSnapshot()
    {
        using var route = new DesktopInputRouter((_, _, _) => true);
        var grant = Grant(1);
        route.Select(grant);
        Assert.True(route.Authorized);
        route.Cancel();
        route.Select(grant);
        Assert.False(route.Authorized);
        route.Select(grant with { Interaction = Guid.NewGuid() });
        Assert.True(route.Authorized);
    }

    [Fact]
    public void RayLeavingAPanelCancelsHeldGestureWhileKeepingForegroundConsent()
    {
        using var route = new DesktopInputRouter((_, _, _) => true);
        route.Select(Grant(1));
        route.Apply(new(DashboardInputKind.Down, 0, 1), new(30, 40), 100, 100);
        route.Apply(new(DashboardInputKind.Leave, 0, 1), null, 100, 100);
        Assert.True(route.Authorized);
        Assert.False(route.Apply(new(DashboardInputKind.Up, 0, 1), new(30, 40), 100, 100));
        route.Apply(new(DashboardInputKind.Disconnect, 0, 1), null, 100, 100);
        Assert.False(route.Authorized);
    }

    [Fact]
    public void FocusLossInvalidatesQueuedKeyboardCompletion()
    {
        var intent = new DesktopKeyboardIntent();
        var first = intent.Next();
        intent.Open(first);
        intent.Cancel();
        Assert.False(intent.Complete(first, true));
        var second = intent.Next();
        intent.Open(second);
        Assert.False(intent.Complete(first, true));
        Assert.True(intent.Active);
        Assert.True(intent.Complete(second, true));
        Assert.False(intent.Complete(second, true));
    }

    [Fact]
    public void AnExpiredHostLeaseCannotQueueAnAction()
    {
        using var route = new DesktopInputRouter((_, _, _) => throw new InvalidOperationException());
        route.Select(Grant(1), Environment.TickCount64 - 1);
        Assert.False(route.Authorized);
        Assert.False(route.Submit(new(DesktopActionKind.ReplaceText, Text: "Synthetic")));
    }

    [Fact]
    public async Task SwitchingCancelsInFlightIntentAndNeverPassesTheNextWindowToIt()
    {
        using var visited = new ManualResetEventSlim();
        var result = new TaskCompletionSource<(DesktopWindowKey, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var route = new DesktopInputRouter((window, _, token) =>
        {
            visited.Set();
            result.SetResult((window, token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2))));
            return false;
        });
        var first = Grant(1);
        route.Select(first);
        Assert.True(route.Submit(new(DesktopActionKind.ReplaceText, Text: "Synthetic")));
        Assert.True(visited.Wait(TimeSpan.FromSeconds(2)));
        route.Select(Grant(2));
        var answer = await result.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal((first.Window, true), answer);
    }
}
