using System.Globalization;
using System.Text.RegularExpressions;

namespace MetaQuestTrayTool.Services;

/// <summary>One SteamVR compositor frame as forwarded by the overlay companion (OpenVR Compositor_FrameTiming).</summary>
public readonly record struct SteamVrFrame(
    DateTimeOffset ReceivedUtc,
    double IntervalMs,
    double AppGpuMs,
    double CompositorGpuMs,
    bool Reprojected,
    bool MotionSmoothed,
    int Dropped,
    int Mispresented);

/// <summary>
/// One validated "frames v1" line from the companion. The tray never loads OpenVR; it only parses this text.
/// Anything outside the documented shape is refused, so a malformed or hostile line cannot inject values.
/// </summary>
public sealed class SteamVrFrameBatch
{
    public long Sequence { get; init; }
    public uint FirstFrameIndex { get; init; }
    public int DisplayHz { get; init; }
    public int MissedFrames { get; init; }
    public bool Reset { get; init; }
    public IReadOnlyList<(double IntervalMs, double AppGpuMs, double CompositorGpuMs, bool Reprojected, bool Motion, int Dropped, int Mispresented)> Frames { get; init; } = [];

    public const string Prefix = "frames v1 ";
    public const int MaxFramesPerLine = 200;

    private static readonly Regex Header = new(
        @"^frames v1 seq=(?<seq>\d{1,18}) first=(?<first>\d{1,10}) hz=(?<hz>\d{1,3}) gap=(?<gap>\d{1,9}) reset=(?<reset>[01]) n=(?<n>\d{1,3}) f=(?<f>[0-9a-z/,]*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex FrameToken = new(
        @"^(?<i>\d{1,5})/(?<g>\d{1,5})/(?<c>\d{1,5})/(?<r>r)?(?<m>m)?(?:d(?<d>\d{1,3}))?(?:p(?<p>\d{1,3}))?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool TryParse(string? line, out SteamVrFrameBatch batch, out string error)
    {
        batch = new SteamVrFrameBatch();
        error = string.Empty;
        if (string.IsNullOrEmpty(line) || line.Length > OverlayCommands.MaxLineLength)
        {
            error = "empty or too long";
            return false;
        }

        var match = Header.Match(line);
        if (!match.Success)
        {
            error = "unexpected frames v1 header";
            return false;
        }

        var declared = int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture);
        var tokens = match.Groups["f"].Value.Length == 0 ? [] : match.Groups["f"].Value.Split(',');
        if (declared != tokens.Length || declared > MaxFramesPerLine)
        {
            error = "frame count does not match";
            return false;
        }

        var hz = int.Parse(match.Groups["hz"].Value, CultureInfo.InvariantCulture);
        if (hz > 1000)
        {
            error = "display rate out of range";
            return false;
        }

        if (!uint.TryParse(match.Groups["first"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var first)
            || !long.TryParse(match.Groups["seq"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var sequence))
        {
            error = "index out of range";
            return false;
        }

        var frames = new List<(double, double, double, bool, bool, int, int)>(tokens.Length);
        foreach (var token in tokens)
        {
            var frame = FrameToken.Match(token);
            if (!frame.Success)
            {
                error = "unexpected frame token";
                return false;
            }

            var interval = int.Parse(frame.Groups["i"].Value, CultureInfo.InvariantCulture) / 10.0;
            var gpu = int.Parse(frame.Groups["g"].Value, CultureInfo.InvariantCulture) / 10.0;
            var compositor = int.Parse(frame.Groups["c"].Value, CultureInfo.InvariantCulture) / 10.0;
            if (interval > 6553.5 || gpu > 6553.5 || compositor > 6553.5)
            {
                error = "time out of range";
                return false;
            }

            frames.Add((
                interval,
                gpu,
                compositor,
                frame.Groups["r"].Success,
                frame.Groups["m"].Success,
                frame.Groups["d"].Success ? int.Parse(frame.Groups["d"].Value, CultureInfo.InvariantCulture) : 0,
                frame.Groups["p"].Success ? int.Parse(frame.Groups["p"].Value, CultureInfo.InvariantCulture) : 0));
        }

        batch = new SteamVrFrameBatch
        {
            Sequence = sequence,
            FirstFrameIndex = first,
            DisplayHz = hz,
            MissedFrames = int.Parse(match.Groups["gap"].Value, CultureInfo.InvariantCulture),
            Reset = match.Groups["reset"].Value == "1",
            Frames = frames
        };
        return true;
    }
}

/// <summary>Statistics over a set of genuine per-frame records. Nothing here is derived from periodic FPS samples.</summary>
public sealed class SteamVrFrameSummary
{
    public int Frames { get; init; }
    public double? AppFps { get; init; }
    public double? OnePercentLowFps { get; init; }
    public double? PointOnePercentLowFps { get; init; }
    public double? IntervalP50Ms { get; init; }
    public double? IntervalP99Ms { get; init; }
    public double? AppGpuP50Ms { get; init; }
    public double? AppGpuP95Ms { get; init; }
    public double? AppGpuP99Ms { get; init; }
    public double? AppGpuMaxMs { get; init; }
    public double? CompositorGpuP50Ms { get; init; }
    public double? CompositorGpuP95Ms { get; init; }
    public int Reprojected { get; init; }
    public int MotionSmoothed { get; init; }
    public int Dropped { get; init; }
    public int Mispresented { get; init; }
    public int MissedFrames { get; init; }
    public int Resets { get; init; }
    public int DisplayHz { get; init; }
    public DateTimeOffset? LatestUtc { get; init; }

    public double? ReprojectedPercent => Frames == 0 ? null : 100.0 * Reprojected / Frames;

    public static SteamVrFrameSummary From(IReadOnlyList<SteamVrFrame> frames, int missedFrames, int resets, int displayHz)
    {
        if (frames.Count == 0)
        {
            return new SteamVrFrameSummary { MissedFrames = missedFrames, Resets = resets, DisplayHz = displayHz };
        }

        var intervals = frames.Select(frame => frame.IntervalMs).Where(ms => ms > 0).ToList();
        var report = BenchmarkMath.FromFrameTimesMilliseconds(intervals);
        var gpu = frames.Select(frame => frame.AppGpuMs).OrderBy(ms => ms).ToList();
        var compositor = frames.Select(frame => frame.CompositorGpuMs).OrderBy(ms => ms).ToList();
        var sortedIntervals = intervals.OrderBy(ms => ms).ToList();
        return new SteamVrFrameSummary
        {
            Frames = frames.Count,
            AppFps = report.Average,
            OnePercentLowFps = report.OnePercentLow,
            PointOnePercentLowFps = report.PointOnePercentLow,
            IntervalP50Ms = Percentile(sortedIntervals, 0.50),
            IntervalP99Ms = sortedIntervals.Count >= 100 ? Percentile(sortedIntervals, 0.99) : null,
            AppGpuP50Ms = Percentile(gpu, 0.50),
            AppGpuP95Ms = gpu.Count >= 20 ? Percentile(gpu, 0.95) : null,
            AppGpuP99Ms = gpu.Count >= 100 ? Percentile(gpu, 0.99) : null,
            AppGpuMaxMs = gpu[^1],
            CompositorGpuP50Ms = Percentile(compositor, 0.50),
            CompositorGpuP95Ms = compositor.Count >= 20 ? Percentile(compositor, 0.95) : null,
            Reprojected = frames.Count(frame => frame.Reprojected),
            MotionSmoothed = frames.Count(frame => frame.MotionSmoothed),
            Dropped = frames.Sum(frame => frame.Dropped),
            Mispresented = frames.Sum(frame => frame.Mispresented),
            MissedFrames = missedFrames,
            Resets = resets,
            DisplayHz = displayHz,
            LatestUtc = frames[^1].ReceivedUtc
        };
    }

    /// <summary>Nearest-rank percentile of an ascending list.</summary>
    public static double? Percentile(IReadOnlyList<double> ascending, double fraction)
    {
        if (ascending.Count == 0)
        {
            return null;
        }

        var rank = (int)Math.Ceiling(fraction * ascending.Count);
        return ascending[Math.Clamp(rank - 1, 0, ascending.Count - 1)];
    }

    public string ToDisplayText()
    {
        if (Frames == 0)
        {
            return "No SteamVR frames received.";
        }

        static string F(double? value, string unit = "") =>
            value is double v ? v.ToString("0.0", CultureInfo.InvariantCulture) + unit : "n/a";
        return string.Join(Environment.NewLine, [
            $"SteamVR application frames: {Frames.ToString(CultureInfo.InvariantCulture)} (OpenVR IVRCompositor::GetFrameTimings, per frame, via the overlay companion)",
            $"Application FPS {F(AppFps)} · 1% low {F(OnePercentLowFps)} · 0.1% low {F(PointOnePercentLowFps)} · display {(DisplayHz > 0 ? DisplayHz.ToString(CultureInfo.InvariantCulture) + " Hz" : "rate n/a")}",
            $"Frame interval p50 {F(IntervalP50Ms, " ms")} · p99 {F(IntervalP99Ms, " ms")}",
            $"Application GPU p50 {F(AppGpuP50Ms, " ms")} · p95 {F(AppGpuP95Ms, " ms")} · p99 {F(AppGpuP99Ms, " ms")} · max {F(AppGpuMaxMs, " ms")}",
            $"Compositor GPU p50 {F(CompositorGpuP50Ms, " ms")} · p95 {F(CompositorGpuP95Ms, " ms")}",
            $"Reprojected (scene reused) {Reprojected.ToString(CultureInfo.InvariantCulture)} ({F(ReprojectedPercent, "%")}) · motion smoothing {MotionSmoothed.ToString(CultureInfo.InvariantCulture)} · dropped {Dropped.ToString(CultureInfo.InvariantCulture)} · mispresented {Mispresented.ToString(CultureInfo.InvariantCulture)} · frames not received {MissedFrames.ToString(CultureInfo.InvariantCulture)} · compositor restarts {Resets.ToString(CultureInfo.InvariantCulture)}",
            "Application FPS counts frames the application rendered (time between WaitGetPoses calls), not the display rate; reprojected frames are not counted as rendered. 1% lows need at least 100 frames."
        ]);
    }

    public IReadOnlyList<TelemetryMetric> ToTelemetry(DateTimeOffset timestamp)
    {
        const string source = "OpenVR GetFrameTimings";
        var metrics = new List<TelemetryMetric>();
        void Add(string name, string unit, double? value, string? note = null)
        {
            metrics.Add(value is double v
                ? TelemetryMetric.AvailableNumber(name, unit, v, MetricQuality.Measured, source, "steamvr", timestamp, note)
                : TelemetryMetric.Unavailable(name, unit, source, "steamvr", timestamp, note ?? "not enough frames"));
        }

        Add("SteamVrAppFps", "FPS", AppFps, "Frames per second of application frames, from per-frame intervals.");
        Add("SteamVrOnePercentLow", "FPS", OnePercentLowFps, "From the slowest 1% of per-frame intervals.");
        Add("SteamVrAppGpuP95", "ms", AppGpuP95Ms);
        Add("SteamVrCompositorGpuP95", "ms", CompositorGpuP95Ms);
        Add("SteamVrReprojected", "%", ReprojectedPercent);
        Add("SteamVrDroppedFrames", "frames", Frames == 0 ? null : Dropped);
        return metrics;
    }
}

/// <summary>
/// Thread-safe, bounded store of per-frame records received from the companion. It keeps at most
/// <see cref="Capacity"/> frames (about 14 minutes at 144 Hz) and counts resets and frames the companion
/// reported it did not see.
/// </summary>
public sealed class SteamVrFrameTimingStore
{
    public const int Capacity = 120_000;
    public static readonly TimeSpan Freshness = TimeSpan.FromSeconds(3);

    private readonly object _gate = new();
    private readonly LinkedList<SteamVrFrame> _frames = new();
    private readonly List<(DateTimeOffset Utc, int Missed, bool Reset)> _events = [];
    private int _displayHz;
    private long _lastSequence = -1;

    public void Append(SteamVrFrameBatch batch, DateTimeOffset receivedUtc)
    {
        ArgumentNullException.ThrowIfNull(batch);
        lock (_gate)
        {
            if (batch.Sequence == 0)
            {
                // A new companion process numbers its lines from zero again.
                _lastSequence = -1;
            }

            if (batch.Sequence <= _lastSequence)
            {
                // A repeated line (the companion retried) adds nothing.
                return;
            }

            _lastSequence = batch.Sequence;
            if (batch.DisplayHz > 0)
            {
                _displayHz = batch.DisplayHz;
            }

            if (batch.Reset || batch.MissedFrames > 0)
            {
                _events.Add((receivedUtc, batch.MissedFrames, batch.Reset));
                if (_events.Count > 10_000)
                {
                    _events.RemoveRange(0, _events.Count - 10_000);
                }
            }

            foreach (var frame in batch.Frames)
            {
                _frames.AddLast(new SteamVrFrame(receivedUtc, frame.IntervalMs, frame.AppGpuMs, frame.CompositorGpuMs, frame.Reprojected, frame.Motion, frame.Dropped, frame.Mispresented));
                if (_frames.Count > Capacity)
                {
                    _frames.RemoveFirst();
                }
            }
        }
    }

    public bool IsFresh(DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            return _frames.Last is { } last && nowUtc - last.Value.ReceivedUtc <= Freshness;
        }
    }

    /// <summary>The most recent <paramref name="frames"/> frames, or nothing when the newest is stale.</summary>
    public SteamVrFrameSummary Recent(int frames, DateTimeOffset nowUtc)
    {
        lock (_gate)
        {
            if (_frames.Last is null || nowUtc - _frames.Last.Value.ReceivedUtc > Freshness)
            {
                return new SteamVrFrameSummary { DisplayHz = _displayHz };
            }

            var list = new List<SteamVrFrame>(Math.Min(frames, _frames.Count));
            for (var node = _frames.Last; node is not null && list.Count < frames; node = node.Previous)
            {
                list.Add(node.Value);
            }

            list.Reverse();
            var since = list[0].ReceivedUtc;
            var (missed, resets) = EventsSince(since, nowUtc);
            return SteamVrFrameSummary.From(list, missed, resets, _displayHz);
        }
    }

    /// <summary>Frames received in [fromUtc, toUtc], for a benchmark's measured window after warm-up.</summary>
    public SteamVrFrameSummary Between(DateTimeOffset fromUtc, DateTimeOffset toUtc)
    {
        lock (_gate)
        {
            var list = _frames.Where(frame => frame.ReceivedUtc >= fromUtc && frame.ReceivedUtc <= toUtc).ToList();
            var (missed, resets) = EventsSince(fromUtc, toUtc);
            return SteamVrFrameSummary.From(list, missed, resets, _displayHz);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _frames.Clear();
            _events.Clear();
            _lastSequence = -1;
        }
    }

    private (int Missed, int Resets) EventsSince(DateTimeOffset fromUtc, DateTimeOffset toUtc)
    {
        var missed = 0;
        var resets = 0;
        foreach (var (utc, gap, reset) in _events)
        {
            if (utc < fromUtc || utc > toUtc)
            {
                continue;
            }

            missed += gap;
            resets += reset ? 1 : 0;
        }

        return (missed, resets);
    }
}
