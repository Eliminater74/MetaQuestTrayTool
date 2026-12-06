using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Overlay;

namespace MetaQuestTrayTool.Tests;

public sealed class DesktopMonitorCaptureGraphicsTests
{
    private static DesktopMonitorKey Target(int width = 3840, int height = 2160, int rotation = 0) =>
        new(11, Guid.NewGuid(), Guid.NewGuid(), -3840, -200, width, height, rotation);

    [Fact]
    public void DirectGpuSamplingKeepsOnlyABoundedAspectPreservingIntermediate()
    {
        var scaled = DesktopMonitorFrame.ImageSize(5120, 1440, shaderSampleable: true);
        Assert.Equal((1536, 432), scaled);
        Assert.Equal((5120, 1440), DesktopMonitorFrame.ImageSize(5120, 1440, shaderSampleable: false));
        Assert.Equal((540, 960), DesktopMonitorFrame.ImageSize(2160, 3840, shaderSampleable: true));
        Assert.Equal((640, 480), DesktopMonitorFrame.ImageSize(640, 480, shaderSampleable: true));
    }

    [Fact]
    public void MonitorPoolAndWindowShareTheSameConservativeAdmissionBudget()
    {
        var budget = new DesktopTextureBudget(128L * 1024 * 1024);
        using var window = budget.CreateLease();
        using var monitor = budget.CreateLease();
        var preset = DesktopPreset.For(DesktopQuality.Balanced);
        Assert.True(window.TrySet(DesktopTextureBudget.EstimateCapture(1920, 1080, 1920, 1080, preset)));
        var monitorUpperBound = DesktopTextureBudget.EstimateCapture(5120, 2880, 5120, 2880, preset);
        Assert.False(monitor.TrySet(monitorUpperBound));
        Assert.Equal(DesktopTextureBudget.EstimateCapture(1920, 1080, 1920, 1080, preset), budget.UsedBytes);
        Assert.True(monitor.TrySet(DesktopTextureBudget.EstimateCapture(3840, 2160, 3840, 2160, preset)));
        var graphicsPath = DesktopMonitorFrame.ImageSize(3840, 2160, shaderSampleable: true);
        Assert.True(monitor.TrySet(DesktopTextureBudget.EstimateCapture(3840, 2160, graphicsPath.Width, graphicsPath.Height, preset)));
        Assert.InRange(monitor.Bytes, 2 * DesktopTextureBudget.TextureBytes(3840, 2160), 73L * 1024 * 1024);
        window.Dispose();
        monitor.Dispose();
        Assert.Equal(0, budget.UsedBytes);
    }

    [Fact]
    public void LeaseExpiredDuringNativeTopologyCheckPreventsCaptureFromStarting()
    {
        var leased = true;
        var guard = new DesktopMonitorCaptureGuard(Target(), () => true, _ => true, _ =>
        {
            leased = false;
            return DesktopCaptureState.Waiting;
        }, isLeaseFresh: () => leased);
        Assert.Equal(DesktopCaptureState.Disconnected, guard.Check(force: true));
        leased = true;
        Assert.Equal(DesktopCaptureState.Disconnected, guard.Check(force: true));
    }

    [Fact]
    public void ImmediateStopRetiresAGrantBeforeItHasBeenOpened()
    {
        using var player = new DesktopPlayer((_, _) => throw new InvalidOperationException("Expected no source open"), () => { });
        var consent = new DesktopGrant(Guid.NewGuid(), default, DesktopQuality.Low, Monitor: Target());
        player.Stop(DesktopCaptureState.Stopped, consent);
        player.Tick(visible: true, consent, 1);
        Assert.Null(player.Session);
        Assert.Equal(consent.Id, player.Report.Grant);
        Assert.Equal(DesktopCaptureState.Stopped, player.Report.State);
    }

    [Fact]
    public void PortraitHoverMapsWgcOrientedPixelsOnceAndKeepsNegativeDesktopOrigin()
    {
        var monitor = Target(1440, 2560, 90);
        var image = OpenVrFloatingDesktop.Fit(monitor.Width, monitor.Height, new(Width: 80, Height: 80));
        Assert.Null(DesktopMonitorPresentation.Hover(monitor, image, image.X - 1, image.Y));
        var topLeft = DesktopMonitorPresentation.Hover(monitor, image, image.X, image.Y);
        Assert.Equal(new DesktopPoint(-3840, -200), topLeft?.Physical);
        var center = DesktopMonitorPresentation.Hover(monitor, image, image.X + image.Width / 2, image.Y + image.Height / 2);
        Assert.Equal(new DesktopPoint(-3120, 1080), center?.Physical);
    }

    [Fact]
    public void MonitorTightCheckRunsEveryTickAndTopologyLossCannotRecoverByItself()
    {
        long now = 0;
        var fullChecks = 0;
        var live = true;
        var desktop = true;
        var sameBounds = true;
        var guard = new DesktopMonitorCaptureGuard(Target(), () => desktop, _ => sameBounds,
            _ => { fullChecks++; return live ? DesktopCaptureState.Waiting : DesktopCaptureState.TopologyChanged; }, () => now);
        Assert.Equal(DesktopCaptureState.Waiting, guard.Check(force: true));
        Assert.Equal(DesktopCaptureState.Waiting, guard.Check());
        Assert.Equal(1, fullChecks);
        sameBounds = false;
        Assert.Equal(DesktopCaptureState.TopologyChanged, guard.Check());
        sameBounds = true;
        Assert.Equal(DesktopCaptureState.TopologyChanged, guard.Check());

        var desktopGuard = new DesktopMonitorCaptureGuard(Target(), () => desktop, _ => true,
            _ => DesktopCaptureState.Waiting, () => now);
        Assert.Equal(DesktopCaptureState.Waiting, desktopGuard.Check());
        desktop = false;
        Assert.Equal(DesktopCaptureState.Restricted, desktopGuard.Check());
        desktop = true;
        Assert.Equal(DesktopCaptureState.Restricted, desktopGuard.Check());

        var fullGuard = new DesktopMonitorCaptureGuard(Target(), () => true, _ => true,
            _ => live ? DesktopCaptureState.Waiting : DesktopCaptureState.TopologyChanged, () => now);
        Assert.Equal(DesktopCaptureState.Waiting, fullGuard.Check());
        live = false;
        now = 1000;
        Assert.Equal(DesktopCaptureState.TopologyChanged, fullGuard.Check());
    }

    [Fact]
    public void SpentMonitorGrantDoesNotResumeAfterTopologyLossAndNeverInheritsInput()
    {
        var opens = 0;
        var clears = 0;
        var state = DesktopCaptureState.Waiting;
        var key = Target();
        using var player = new DesktopPlayer((grant, _) =>
        {
            Assert.Equal(key, grant.Monitor);
            opens++;
            return new SyntheticCapture(() => state);
        }, () => clears++);
        var consent = new DesktopGrant(Guid.NewGuid(), default, DesktopQuality.Low, Monitor: key);
        player.Tick(visible: true, consent with { Interaction = Guid.NewGuid() }, 1);
        Assert.Equal(0, opens);
        player.Tick(visible: true, consent, 2);
        Assert.Equal(1, opens);
        state = DesktopCaptureState.TopologyChanged;
        player.Tick(visible: true, consent, 3);
        state = DesktopCaptureState.Waiting;
        player.Tick(visible: true, consent, 4);
        Assert.Equal(1, opens);
        Assert.Equal(1, clears);
        Assert.Null(player.Session);
        Assert.Equal(DesktopCaptureState.TopologyChanged, player.Report.State);
        player.Tick(visible: true, consent with { Id = Guid.NewGuid() }, 5);
        Assert.Equal(2, opens);
    }

    private sealed class SyntheticCapture(Func<DesktopCaptureState> state) : IDesktopWindowSession
    {
        public DesktopCaptureState Validate() => state();
        public DesktopSample? ReadLatest() => new(DesktopCaptureState.Viewing, 3840, 2160, 71);
        public void Dispose() { }
    }
}
