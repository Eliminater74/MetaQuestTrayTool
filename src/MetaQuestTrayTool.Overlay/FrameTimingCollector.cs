using System.Globalization;
using System.Text;

namespace MetaQuestTrayTool.Overlay;

/// <summary>
/// The fields of OpenVR's Compositor_FrameTiming (openvr.h v2.5.1) this companion forwards. Copied from the native
/// struct by Program; kept separate so the dedupe and wire logic can be tested without SteamVR.
/// </summary>
public readonly record struct CompositorFrame(
    uint FrameIndex,
    double SystemTimeSeconds,
    uint NumFramePresents,
    uint NumMisPresented,
    uint NumDroppedFrames,
    uint ReprojectionFlags,
    float PreSubmitGpuMs,
    float PostSubmitGpuMs,
    float CompositorRenderGpuMs,
    float ClientFrameIntervalMs);

/// <summary>
/// Turns repeated GetFrameTimings windows (oldest to newest, overlapping between calls) into each frame exactly
/// once. A frame index that goes backwards, or a system time that goes backwards, is a reset (SteamVR restarted
/// or the scene application changed): the history is not stitched across it. A jump in frame index larger than
/// one is counted as frames this companion did not see.
/// </summary>
public sealed class FrameTimingCollector
{
    // openvr.h: VRCompositor_ReprojectionReason_Cpu = 0x01, _Gpu = 0x02, VRCompositor_ReprojectionMotion = 0x08.
    public const uint ReprojectionReasonMask = 0x03;
    public const uint ReprojectionMotion = 0x08;

    private uint? _lastIndex;
    private double _lastTime;

    public sealed record Batch(IReadOnlyList<CompositorFrame> Frames, int MissedFrames, bool Reset);

    public Batch Accept(IReadOnlyList<CompositorFrame> window)
    {
        // GetFrameTimings returns frames oldest to newest; that order is kept, so a reset inside one window is
        // seen where it happens.
        var fresh = new List<CompositorFrame>();
        var missed = 0;
        var reset = false;
        foreach (var frame in window)
        {
            if (frame.FrameIndex == 0 || !double.IsFinite(frame.SystemTimeSeconds))
            {
                continue;
            }

            if (_lastIndex is uint last)
            {
                var later = frame.SystemTimeSeconds >= _lastTime - 1e-6;
                if (frame.FrameIndex > last && later)
                {
                    missed += (int)Math.Min(int.MaxValue - missed, frame.FrameIndex - last - 1);
                }
                else if (frame.FrameIndex <= last && frame.SystemTimeSeconds <= _lastTime + 1e-6)
                {
                    // Overlap with a window already forwarded.
                    continue;
                }
                else
                {
                    // Index went down with a later time, or up with an earlier time: a new compositor run.
                    // Frames of the old run in this batch are dropped rather than stitched to the new one.
                    reset = true;
                    fresh.Clear();
                    missed = 0;
                }
            }

            fresh.Add(frame);
            _lastIndex = frame.FrameIndex;
            _lastTime = frame.SystemTimeSeconds;
        }

        return new Batch(fresh, missed, reset);
    }
}

/// <summary>
/// Wire format "frames v1" sent to the tray over the authenticated pipe (one line per connection, at most
/// <see cref="MaxPayload"/> characters after the auth prefix so the tray's 1024-byte line limit holds).
/// Each frame is "interval/appGpu/compositorGpu/code" with times in tenths of a millisecond and code made of
/// 'r' (scene texture reused: reprojection reason bit or more than one present), 'm' (motion smoothing),
/// 'd' + count (previous frame scanned out again), 'p' + count (mispresented). Example:
/// <c>frames v1 seq=7 first=4521 hz=90 gap=0 reset=0 n=2 f=111/72/11/,223/151/12/rd1</c>
/// </summary>
public static class FrameTimingWire
{
    public const int MaxPayload = 940;
    public const int MaxTenths = 65535;

    public static IReadOnlyList<string> Encode(long sequence, FrameTimingCollector.Batch batch, float displayHz)
    {
        var lines = new List<string>();
        var frames = batch.Frames;
        var index = 0;
        var first = true;
        while (index < frames.Count)
        {
            var tokens = new List<string>();
            var length = 0;
            var start = index;
            while (index < frames.Count)
            {
                var token = Token(frames[index]);
                if (tokens.Count > 0 && length + token.Length + 1 > MaxPayload - 120)
                {
                    break;
                }

                tokens.Add(token);
                length += token.Length + 1;
                index++;
            }

            var header = string.Create(CultureInfo.InvariantCulture,
                $"frames v1 seq={sequence + lines.Count} first={frames[start].FrameIndex} hz={(double.IsFinite(displayHz) && displayHz is > 0 and < 1000 ? (int)Math.Round(displayHz) : 0)} gap={(first ? batch.MissedFrames : 0)} reset={(first && batch.Reset ? 1 : 0)} n={tokens.Count} f=");
            lines.Add(header + string.Join(",", tokens));
            first = false;
        }

        return lines;
    }

    public static string Token(CompositorFrame frame)
    {
        var code = new StringBuilder();
        if ((frame.ReprojectionFlags & FrameTimingCollector.ReprojectionReasonMask) != 0 || frame.NumFramePresents > 1)
        {
            code.Append('r');
        }

        if ((frame.ReprojectionFlags & FrameTimingCollector.ReprojectionMotion) != 0)
        {
            code.Append('m');
        }

        if (frame.NumDroppedFrames > 0)
        {
            code.Append('d').Append(Math.Min(frame.NumDroppedFrames, 999u).ToString(CultureInfo.InvariantCulture));
        }

        if (frame.NumMisPresented > 0)
        {
            code.Append('p').Append(Math.Min(frame.NumMisPresented, 999u).ToString(CultureInfo.InvariantCulture));
        }

        return Tenths(frame.ClientFrameIntervalMs) + "/" + Tenths(frame.PreSubmitGpuMs + frame.PostSubmitGpuMs) + "/" + Tenths(frame.CompositorRenderGpuMs) + "/" + code;
    }

    private static string Tenths(float milliseconds)
    {
        if (!float.IsFinite(milliseconds) || milliseconds < 0)
        {
            return "0";
        }

        return Math.Min(MaxTenths, (int)Math.Round(milliseconds * 10)).ToString(CultureInfo.InvariantCulture);
    }
}
