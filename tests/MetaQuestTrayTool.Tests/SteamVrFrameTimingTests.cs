using MetaQuestTrayTool.Overlay;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// TEL-008. Simulated Compositor_FrameTiming windows; no SteamVR is started. Physical acceptance (HW-017)
/// confirms that an overlay-type OpenVR client receives the scene application's timings.
/// </summary>
public class SteamVrFrameTimingTests
{
    private const string Token = "0123456789abcdef0123456789abcdef";
    private static readonly DateTimeOffset T0 = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    private static CompositorFrame Frame(uint index, double time, float interval = 11.1f, float gpu = 7.2f, uint presents = 1, uint flags = 0, uint dropped = 0, uint mis = 0) =>
        new(index, time, presents, mis, dropped, flags, gpu, 0.3f, 1.1f, interval);

    private static List<CompositorFrame> Window(uint from, uint to, double t0 = 100) =>
        Enumerable.Range((int)from, (int)(to - from + 1)).Select(i => Frame((uint)i, t0 + i * 0.0111)).ToList();

    [Fact]
    public void OverlappingWindowsForwardEachFrameOnce()
    {
        var collector = new FrameTimingCollector();

        var first = collector.Accept(Window(1, 128));
        var second = collector.Accept(Window(65, 192));

        Assert.Equal(128, first.Frames.Count);
        Assert.Equal(64, second.Frames.Count);
        Assert.Equal(129u, second.Frames[0].FrameIndex);
        Assert.Equal(0, second.MissedFrames);
        Assert.False(second.Reset);
        Assert.Empty(collector.Accept(Window(65, 192)).Frames);
    }

    [Fact]
    public void AGapIsCountedAndAnIndexOrClockGoingBackIsAReset()
    {
        var collector = new FrameTimingCollector();
        collector.Accept(Window(1, 100));

        var gap = collector.Accept(Window(150, 160));
        Assert.Equal(49, gap.MissedFrames);

        // SteamVR restarted: indices start again at 1 with a later system time.
        var restarted = collector.Accept([Frame(158, 101.80), Frame(159, 101.81), Frame(1, 500.0), Frame(2, 500.011)]);
        Assert.True(restarted.Reset);
        Assert.Equal([1u, 2u], restarted.Frames.Select(frame => frame.FrameIndex));
        Assert.Equal(0, restarted.MissedFrames);

        var clockBack = collector.Accept([Frame(3, 10.0)]);
        Assert.True(clockBack.Reset);

        var invalid = new FrameTimingCollector().Accept([Frame(0, 1), Frame(5, double.NaN), Frame(6, 2)]);
        Assert.Single(invalid.Frames);
    }

    [Theory]
    [InlineData(0u, 1u, 0u, 0u, "")]
    [InlineData(0x01u, 1u, 0u, 0u, "r")]
    [InlineData(0x02u, 1u, 0u, 0u, "r")]
    [InlineData(0x04u, 1u, 0u, 0u, "")]
    [InlineData(0x04u, 2u, 0u, 0u, "r")]
    [InlineData(0x0Au, 1u, 0u, 0u, "rm")]
    [InlineData(0u, 1u, 3u, 1u, "d3p1")]
    public void FrameCodesFollowTheOpenVrFlags(uint flags, uint presents, uint dropped, uint mis, string code)
    {
        // 0x04 (async reprojection mode active) alone does not mean the scene texture was reused (openvr.h).
        var token = FrameTimingWire.Token(Frame(1, 1, interval: 22.2f, gpu: 15.04f, presents: presents, flags: flags, dropped: dropped, mis: mis));
        Assert.Equal("222/153/11/" + code, token);
    }

    [Fact]
    public void EncodedLinesFitThePipeAndRoundTripThroughTheAuthenticatedHandler()
    {
        var collector = new FrameTimingCollector();
        var batch = collector.Accept(Enumerable.Range(1, 256)
            .Select(i => Frame((uint)i, 100 + i * 0.004, interval: 4.2f, gpu: 3.1f, presents: (uint)(i % 7 == 0 ? 2 : 1), dropped: (uint)(i % 50 == 0 ? 1 : 0)))
            .ToList());
        var lines = FrameTimingWire.Encode(10, batch, 240f);

        Assert.True(lines.Count >= 3);
        var received = new List<SteamVrFrameBatch>();
        foreach (var line in lines)
        {
            var wire = OverlayInteraction.AuthLine(Token, line);
            Assert.True(wire.Length <= OverlayCommands.MaxLineLength, wire.Length.ToString());
            var response = OverlayCommands.Handle(wire, null, Token, received.Add);
            Assert.StartsWith("OK frames", response, StringComparison.Ordinal);
        }

        Assert.Equal(256, received.Sum(item => item.Frames.Count));
        Assert.Equal([10L, 11L, 12L], received.Take(3).Select(item => item.Sequence));
        Assert.All(received, item => Assert.Equal(240, item.DisplayHz));
        Assert.Equal(36, received.SelectMany(item => item.Frames).Count(frame => frame.Reprojected));
        Assert.Equal(5, received.SelectMany(item => item.Frames).Sum(frame => frame.Dropped));
        Assert.Equal(4.2, received[0].Frames[0].IntervalMs);
        Assert.Equal(3.4, received[0].Frames[0].AppGpuMs, 3);
    }

    [Theory]
    [InlineData("frames v1 seq=1 first=5 hz=90 gap=0 reset=0 n=2 f=111/72/11/")]
    [InlineData("frames v1 seq=1 first=5 hz=90 gap=0 reset=0 n=1 f=111/72/11/x")]
    [InlineData("frames v1 seq=1 first=5 hz=90 gap=0 reset=0 n=1 f=111/72/11/ extra=1")]
    [InlineData("frames v1 seq=1 first=5 hz=90 gap=0 reset=2 n=1 f=111/72/11/")]
    [InlineData("frames v1 seq=1 first=5 hz=9000 gap=0 reset=0 n=1 f=111/72/11/")]
    [InlineData("frames v1 seq=1 first=5 hz=90 gap=0 reset=0 n=1 f=999999/72/11/")]
    [InlineData("frames v1 seq=1 first=99999999999 hz=90 gap=0 reset=0 n=1 f=111/72/11/")]
    [InlineData("frames v2 seq=1 first=5 hz=90 gap=0 reset=0 n=1 f=111/72/11/")]
    [InlineData("frames v1 seq=1 first=5 hz=90 gap=0 reset=0 n=1 f=111/72/11/;calc")]
    [InlineData("frames v1 seq=-1 first=5 hz=90 gap=0 reset=0 n=1 f=111/72/11/")]
    public void MalformedFrameLinesAreRefusedAndNothingIsStored(string line)
    {
        var received = new List<SteamVrFrameBatch>();
        var response = OverlayCommands.Handle(OverlayInteraction.AuthLine(Token, line), null, Token, received.Add);

        Assert.StartsWith("ERR", response, StringComparison.Ordinal);
        Assert.Empty(received);
    }

    [Fact]
    public void FrameLinesNeedTheTokenAndAReceiver()
    {
        const string line = "frames v1 seq=1 first=5 hz=90 gap=0 reset=0 n=1 f=111/72/11/";
        var received = new List<SteamVrFrameBatch>();
        Assert.Equal("ERR auth rejected", OverlayCommands.Handle("auth ffffffffffffffffffffffffffffffff " + line, null, Token, received.Add));
        Assert.Equal("ERR auth required", OverlayCommands.Handle(line, null, Token, received.Add));
        Assert.Equal("ERR frames not accepted", OverlayCommands.Handle(OverlayInteraction.AuthLine(Token, line), null, Token, frames: null));
        Assert.Empty(received);
    }

    [Fact]
    public void ApplicationFpsComesFromRenderedFramesNotTheDisplayRate()
    {
        // An application at 45 FPS on a 90 Hz display: every frame is presented twice (reprojected).
        var store = new SteamVrFrameTimingStore();
        var frames = Enumerable.Range(0, 200).Select(_ => (22.2, 15.0, 1.2, true, false, 0, 0)).ToList();
        store.Append(new SteamVrFrameBatch { Sequence = 1, DisplayHz = 90, Frames = frames }, T0);

        var summary = store.Recent(600, T0.AddSeconds(1));

        Assert.Equal(200, summary.Frames);
        Assert.Equal(90, summary.DisplayHz);
        Assert.InRange(summary.AppFps!.Value, 45.0, 45.1);
        Assert.Equal(100, summary.ReprojectedPercent);
        Assert.NotNull(summary.OnePercentLowFps);
        Assert.Contains("not the display rate", summary.ToDisplayText(), StringComparison.Ordinal);
    }

    [Fact]
    public void LowsNeedEnoughFramesAndAverageFpsIsFramesOverTime()
    {
        var few = SteamVrFrameSummary.From(
            Enumerable.Range(0, 50).Select(i => new SteamVrFrame(T0, 11.1, 7, 1, false, false, 0, 0)).ToList(), 0, 0, 90);
        Assert.Null(few.OnePercentLowFps);
        Assert.Null(few.IntervalP99Ms);
        Assert.Null(few.AppGpuP99Ms);

        var report = BenchmarkMath.FromFrameTimesMilliseconds([10, 30]);
        Assert.Equal(50, report.Average!.Value, 6);
        Assert.Equal(1000d / 30, report.Minimum!.Value, 6);
        Assert.Equal(100, report.Maximum!.Value, 6);

        Assert.Equal(new double?(3), SteamVrFrameSummary.Percentile([1, 2, 3, 4], 0.5) + 1);
        Assert.Null(SteamVrFrameSummary.Percentile([], 0.5));
    }

    [Fact]
    public void TheStoreDropsRepeatsAcceptsACompanionRestartBoundsItselfAndGoesStale()
    {
        var store = new SteamVrFrameTimingStore();
        var one = new List<(double, double, double, bool, bool, int, int)> { (11.1, 7, 1, false, false, 0, 0) };
        store.Append(new SteamVrFrameBatch { Sequence = 5, Frames = one }, T0);
        store.Append(new SteamVrFrameBatch { Sequence = 5, Frames = one }, T0);
        store.Append(new SteamVrFrameBatch { Sequence = 4, Frames = one }, T0);
        Assert.Equal(1, store.Recent(10, T0).Frames);

        store.Append(new SteamVrFrameBatch { Sequence = 0, Frames = one }, T0.AddSeconds(1));
        Assert.Equal(2, store.Recent(10, T0.AddSeconds(1)).Frames);

        store.Append(new SteamVrFrameBatch { Sequence = 1, Reset = true, MissedFrames = 7, Frames = one }, T0.AddSeconds(2));
        var summary = store.Between(T0, T0.AddSeconds(2));
        Assert.Equal(1, summary.Resets);
        Assert.Equal(7, summary.MissedFrames);

        Assert.False(store.IsFresh(T0.AddSeconds(10)));
        Assert.Equal(0, store.Recent(10, T0.AddSeconds(10)).Frames);

        var big = new SteamVrFrameTimingStore();
        var batch = Enumerable.Range(0, SteamVrFrameBatch.MaxFramesPerLine).Select(_ => (4.2, 3.0, 1.0, false, false, 0, 0)).ToList();
        for (var i = 1; i <= SteamVrFrameTimingStore.Capacity / SteamVrFrameBatch.MaxFramesPerLine + 5; i++)
        {
            big.Append(new SteamVrFrameBatch { Sequence = i, Frames = batch }, T0);
        }

        Assert.Equal(SteamVrFrameTimingStore.Capacity, big.Between(T0, T0).Frames);
    }

    [Fact]
    public void SummariesBecomeMonitorMetricsWithProvenanceAndUnavailableWhenSparse()
    {
        var sparse = SteamVrFrameSummary.From(
            Enumerable.Range(0, 10).Select(_ => new SteamVrFrame(T0, 11.1, 7, 1, false, false, 0, 0)).ToList(), 0, 0, 90);

        var metrics = sparse.ToTelemetry(T0);

        Assert.All(metrics, metric => Assert.Equal("OpenVR GetFrameTimings", metric.Source));
        Assert.Equal(MetricAvailability.Available, metrics.Single(metric => metric.Name == "SteamVrAppFps").Availability);
        var low = metrics.Single(metric => metric.Name == "SteamVrOnePercentLow");
        Assert.Equal(MetricAvailability.Unavailable, low.Availability);
        Assert.Null(low.Value);
    }
}
