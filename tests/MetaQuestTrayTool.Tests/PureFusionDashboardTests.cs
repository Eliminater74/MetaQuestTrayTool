using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Overlay;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Modules;

namespace MetaQuestTrayTool.Tests;

public class PureFusionDashboardTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DashboardFocusAndMatchingReleaseAreRequiredToNavigate()
    {
        var state = new DashboardState();
        Press(state, 0, 7, DashboardControl.Performance);
        Assert.Equal(DashboardPage.Home, state.Page);
        state.SetActive(true);
        Point(state, DashboardInputKind.Down, 0, 7, DashboardControl.Performance);
        Point(state, DashboardInputKind.Up, 1, 8, DashboardControl.Performance);
        Assert.Equal(DashboardPage.Home, state.Page);
        Point(state, DashboardInputKind.Up, 0, 7, DashboardControl.Performance);
        Assert.Equal(DashboardPage.Performance, state.Page);
    }

    [Fact]
    public void DisconnectAndVisibilityLossCancelPendingPresses()
    {
        var state = new DashboardState();
        state.SetActive(true);
        Point(state, DashboardInputKind.Down, 0, 7, DashboardControl.Performance);
        Point(state, DashboardInputKind.Move, 1, 8, DashboardControl.QuickSettings);
        state.Apply(new(DashboardInputKind.Disconnect, 0, 7));
        Assert.False(state.IsHovered(DashboardControl.Performance));
        Assert.True(state.IsHovered(DashboardControl.QuickSettings));
        Point(state, DashboardInputKind.Up, 0, 7, DashboardControl.Performance);
        Assert.Equal(DashboardPage.Home, state.Page);
        Point(state, DashboardInputKind.Down, 1, 8, DashboardControl.QuickSettings);
        state.SetActive(false);
        state.SetActive(true);
        Point(state, DashboardInputKind.Up, 1, 8, DashboardControl.QuickSettings);
        Assert.Equal(DashboardPage.Home, state.Page);
    }

    [Fact]
    public void SettingsChangeDemandAndSliderDragStaysWithItsOwnPointer()
    {
        var state = new DashboardState();
        state.SetActive(true);
        Press(state, 1, 8, DashboardControl.QuickSettings);
        Press(state, 1, 8, DashboardControl.PcMetrics);
        var slider = DashboardLayout.Bounds(DashboardControl.Brightness);
        state.Apply(new(DashboardInputKind.Down, 0, 7, slider.X + 1, slider.Y + 5));
        state.Apply(new(DashboardInputKind.Move, 1, 8, slider.Right + 100, slider.Y));
        Assert.Equal(0, state.Brightness);
        state.Apply(new(DashboardInputKind.Move, 0, 7, slider.Right + 100, slider.Y));
        Assert.Equal(100, state.Brightness);
        state.Apply(new(DashboardInputKind.Up, 0, 7, slider.Right + 100, slider.Y));
        Press(state, 1, 8, DashboardControl.Performance);
        Assert.Equal(DashboardDemand.PerformancePaused, state.Demand);
        state.SetActive(false);
        Assert.Equal(DashboardDemand.Hidden, state.Demand);
    }

    [Fact]
    public void ScrollDoesNotNavigateAwayAndASeparateControlReturnsToTop()
    {
        var state = new DashboardState();
        state.SetActive(true);
        Press(state, 0, 7, DashboardControl.Performance);
        state.Apply(new(DashboardInputKind.Scroll, 0, 7, Scroll: -1));
        Assert.Equal(DashboardPage.Performance, state.Page);
        Assert.True(state.ShowFrameDetails);
        Press(state, 0, 7, DashboardControl.More);
        Assert.False(state.ShowFrameDetails);
    }

    [Fact]
    public void NativeMouseEventsFlipGlYAndKeepCursorIdentity()
    {
        var raw = new Valve.VR.VREvent_t
        {
            eventType = (uint)Valve.VR.EVREventType.VREvent_MouseButtonUp,
            trackedDeviceIndex = 9
        };
        raw.data.mouse = new Valve.VR.VREvent_Mouse_t
        {
            cursorIndex = 1, x = 52, y = DashboardLayout.Height - 14, button = 1
        };
        Assert.True(OpenVrDashboardInput.TryTranslate(raw, out var input));
        Assert.Equal(new DashboardInput(DashboardInputKind.Up, 1, 9, 52, 14), input);
        raw.data.mouse.button = 2;
        Assert.False(OpenVrDashboardInput.TryTranslate(raw, out _));
    }

    [Fact]
    public void HiddenSurfaceReleasesItsBufferAndNeverSubmitsUntilReopened()
    {
        var state = new DashboardState();
        using var surface = new DashboardSurface();
        var buffers = new List<byte[]>();
        void Submit(byte[] pixels) => buffers.Add(pixels);
        var view = new DashboardView();
        for (var i = 0; i < 10_000; i++)
            surface.Draw(state, view, Submit);
        Assert.Empty(buffers);
        Assert.Equal(0, surface.BufferBytes);
        state.SetActive(true);
        surface.Draw(state, view, Submit);
        surface.Draw(state, view, Submit);
        Press(state, 0, 7, DashboardControl.Performance);
        surface.Draw(state, view, Submit);
        Assert.Equal(2, buffers.Count);
        Assert.Same(buffers[0], buffers[1]);
        state.SetActive(false);
        surface.Draw(state, view, Submit);
        Assert.Equal(0, surface.BufferBytes);
        Assert.Equal(2, buffers.Count);
        state.SetActive(true);
        surface.Draw(state, view, Submit);
        Assert.NotSame(buffers[0], buffers[2]);
    }

    [Fact]
    public void ResourceFixtureMeasuresHiddenTicksAndReusedVisibleSurface()
    {
        using var surface = new DashboardSurface();
        var state = new DashboardState();
        var view = new DashboardView(Scene: "Fixture scene");
        var submissions = 0;
        Action<byte[]> submit = _ => submissions++;
        surface.Draw(state, view, submit);
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++)
            surface.Draw(state, view, submit);
        var hiddenBytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start);
        Assert.Equal(0, hiddenBytes);
        Assert.Equal(0, submissions);
        state.SetActive(true);
        surface.Draw(state, view, submit);
        var visibleBytes = surface.BufferBytes;
        for (var i = 0; i < 10_000; i++)
            surface.Draw(state, view, submit);
        Assert.Equal(1, submissions);
        state.SetActive(false);
        surface.Draw(state, view, submit);
        Assert.Equal(0, surface.BufferBytes);
        output.WriteLine($"10,000 hidden render checks: {hiddenBytes} allocated bytes, 0 uploads, {elapsed.TotalMilliseconds:F3} ms elapsed.");
        output.WriteLine($"Visible RGBA buffer: {visibleBytes:N0} bytes, one upload across 10,001 identical draws. Main buffer after closing: {surface.BufferBytes} bytes.");
    }

    [Fact]
    public void ValidatedPerformanceDemandSharesOneCollectorAndExpiresAfterLoss()
    {
        using var hub = new SharedTelemetryHub("fixture PC", () => new([], null), createTimer: _ => new SilentTimer());
        using var desktop = hub.Subscribe("desktop", TimeSpan.FromSeconds(10), _ => { });
        using var session = new DashboardTelemetry(hub);
        session.Update(DashboardDemand.Home, Now);
        Assert.Equal(1, hub.Subscribers);
        session.Update(DashboardDemand.Performance, Now);
        session.Update(DashboardDemand.Performance, Now.AddSeconds(2));
        Assert.Equal(2, hub.Subscribers);
        Assert.Equal(1, hub.Host.Activations);
        session.Expire(Now.AddSeconds(11));
        Assert.Equal(1, hub.Subscribers);
        Assert.Equal(TimeSpan.FromSeconds(10), hub.EffectiveInterval);
        session.Update(DashboardDemand.Performance, Now.AddSeconds(12));
        session.Update(DashboardDemand.Hidden, Now.AddSeconds(13));
        Assert.Equal(1, hub.Subscribers);
        session.Update(DashboardDemand.Performance, Now.AddSeconds(14));
        session.Dispose();
        Assert.Equal(1, hub.Subscribers);
    }

    [Fact]
    public void InvalidTelemetryAndUnsupportedWireValuesRemainUnavailable()
    {
        var metrics = new[]
        {
            TelemetryMetric.AvailableNumber("PcGpuUtilization", "%", 107, MetricQuality.Measured, "fixture", null, Now, null),
            TelemetryMetric.AvailableNumber("PcGpuMemoryUsed", "MiB", 3000, MetricQuality.Measured, "fixture", null, Now, null),
            TelemetryMetric.AvailableNumber("PcGpuMemoryTotal", "MiB", 2000, MetricQuality.Measured, "fixture", null, Now, null)
        };
        var reply = DashboardTelemetry.FromSample(new(1, Now, metrics, null), Now);
        Assert.Null(reply.GpuPercent);
        Assert.Null(reply.VramUsedMiB);
        Assert.Null(reply.CpuTemperature);
        Assert.Equal(2000, reply.VramTotalMiB);
        Assert.Null(DashboardTelemetry.FromSample(new(1, Now, metrics, null), Now.AddMinutes(1)).VramTotalMiB);
        Assert.Null(DashboardWire.ReadReply("OK dashboard v1 {"));
        Assert.Null(DashboardWire.ReadReply("OK dashboard v2 {}"));
    }

    [Fact]
    public void DashboardIpcRequiresAuthenticationAndOnlyAcceptsExactDemand()
    {
        var received = new List<DashboardDemand>();
        DashboardSnapshot Handle(DashboardDemand d)
        {
            received.Add(d);
            return new DashboardSnapshot(Profile: "Test profile");
        }

        string Call(string line) => OverlayCommands.Handle(line, expectedToken: "fixture", dashboard: Handle);
        Assert.StartsWith("ERR", Call("dashboard v1 performance"));
        Assert.StartsWith("ERR", Call("auth wrong dashboard v1 performance"));
        Assert.StartsWith("ERR", Call("auth fixture dashboard v1 performance extra"));
        Assert.StartsWith("ERR", Call("auth fixture dashboard v1 restart"));
        Assert.Empty(received);
        Assert.Equal("Test profile", DashboardWire.ReadReply(Call("auth fixture dashboard v1 performance"))?.Profile);
        Assert.Equal(new[] { DashboardDemand.Performance }, received);
    }

    [Fact]
    public void RuntimeLossDisposesTheFailedSessionBeforeBoundedReattachment()
    {
        var first = new RuntimeFixture();
        var second = new RuntimeFixture();
        var attempts = 0;
        using var connection = new DashboardRuntimeConnection<RuntimeFixture>(() => ++attempts == 1 ? first : second);
        Assert.Same(first, connection.Update(0));
        connection.Disconnect(100);
        Assert.True(first.Disposed);
        Assert.Null(connection.Update(1999));
        Assert.Equal(1, attempts);
        Assert.Same(second, connection.Update(2100));
        connection.Dispose();
        Assert.True(second.Disposed);
    }

    private static void Press(DashboardState state, uint cursor, uint device, DashboardControl control)
    {
        Point(state, DashboardInputKind.Down, cursor, device, control);
        Point(state, DashboardInputKind.Up, cursor, device, control);
    }

    private static void Point(DashboardState state, DashboardInputKind kind, uint cursor, uint device, DashboardControl control)
    {
        var box = DashboardLayout.Bounds(control);
        state.Apply(new(kind, cursor, device, box.X + box.Width / 2, box.Y + box.Height / 2));
    }

    private sealed class RuntimeFixture : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class SilentTimer : ITelemetryTimer
    {
        public void Change(TimeSpan dueTime, TimeSpan period) { }
        public void Dispose() { }
    }
}
