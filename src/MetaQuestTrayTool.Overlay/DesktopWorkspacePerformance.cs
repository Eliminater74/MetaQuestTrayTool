#nullable enable
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Overlay;

internal sealed class DesktopTextureBudget(long capacityBytes)
{
    public long CapacityBytes { get; set; } = capacityBytes;
    public long UsedBytes { get; private set; }
    public Lease CreateLease() => new(this);

    internal static long TextureBytes(int width, int height)
    {
        // Budget a conservative row pitch and allocation granularity. The driver may have additional overhead.
        var stride = ((long)width * 4 + 255) / 256 * 256;
        return (stride * height + 65535) / 65536 * 65536;
    }

    internal static long EstimateCapture(int sourceWidth, int sourceHeight, int imageWidth, int imageHeight,
        DesktopPreset preset, bool chrome = false) =>
        TextureBytes(sourceWidth, sourceHeight) * DesktopCaptureQueue.Capacity
        + TextureBytes(imageWidth, imageHeight)
        + TextureBytes(preset.CanvasWidth, preset.CanvasHeight)
        + (chrome ? TextureBytes(DashboardLayout.Width, DashboardLayout.Height) : 0);

    internal sealed class Lease(DesktopTextureBudget owner) : IDisposable
    {
        private bool _disposed;
        public long Bytes { get; private set; }

        public bool TrySet(long bytes)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (bytes < 0 || (bytes > Bytes && bytes - Bytes > owner.CapacityBytes - owner.UsedBytes))
                return false;
            owner.UsedBytes += bytes - Bytes;
            Bytes = bytes;
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            owner.UsedBytes -= Bytes;
            Bytes = 0;
            _disposed = true;
        }
    }
}

internal readonly record struct DesktopWorkspaceProfile(int MemoryMiB, int AggregateFps, int PrimaryFps, int SecondaryFps);

internal static class DesktopWorkspacePerformance
{
    public static DesktopWorkspaceProfile For(DesktopWorkspacePreset profile) => profile switch
    {
        DesktopWorkspacePreset.Gaming => new(128, 30, 18, 8),
        DesktopWorkspacePreset.Balanced => new(224, 50, 24, 14),
        DesktopWorkspacePreset.Productivity => new(384, 90, 30, 22),
        _ => throw new ArgumentOutOfRangeException(nameof(profile))
    };

    /// <summary>The caller orders the selected visible panel first and never supplies more than four.</summary>
    public static DesktopPreset[] Plan(DesktopWorkspaceOptions options, DesktopQuality[] ordered, bool pressure)
    {
        var result = new DesktopPreset[Math.Min(ordered.Length, options.MaxPanels)];
        Fill(options, ordered, result, pressure);
        return result;
    }

    public static void Fill(DesktopWorkspaceOptions options, ReadOnlySpan<DesktopQuality> ordered,
        Span<DesktopPreset> result, bool pressure)
    {
        var profile = For(options.Preset);
        var remaining = profile.AggregateFps;
        for (var i = 0; i < result.Length; i++)
        {
            var adaptiveSecondary = i > 0 && options.Adaptive && pressure;
            var quality = adaptiveSecondary ? DesktopQuality.Low : ordered[i];
            var preset = DesktopPreset.For(quality);
            var cap = i == 0 ? profile.PrimaryFps : profile.SecondaryFps;
            if (adaptiveSecondary)
                cap = Math.Max(2, cap / 2);
            var slotsAfter = result.Length - 1 - i;
            var available = i == 0 ? remaining - slotsAfter : remaining / (slotsAfter + 1);
            var fps = Math.Clamp(Math.Min(preset.FramesPerSecond, cap), 1, available);
            result[i] = preset with { FramesPerSecond = fps };
            remaining -= fps;
        }
    }
}
