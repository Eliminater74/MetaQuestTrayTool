#if OVERLAY_DESKTOP
namespace MetaQuestTrayTool.Overlay;
#else
namespace MetaQuestTrayTool.Services.VrDesktop;
#endif

internal readonly record struct DesktopRect(double X, double Y, double Width, double Height);
internal readonly record struct DesktopPoint(int X, int Y);

internal static class DesktopGeometry
{
    public static DesktopRect Fit(DesktopRect panel, int width, int height, double scale)
    {
        if (width <= 0 || height <= 0 || !Positive(panel.Width) || !Positive(panel.Height) || !Positive(scale))
            return default;
        var factor = Math.Min(panel.Width / width, panel.Height / height) * Math.Min(1, scale);
        var fittedWidth = width * factor;
        var fittedHeight = height * factor;
        return new(panel.X + (panel.Width - fittedWidth) / 2, panel.Y + (panel.Height - fittedHeight) / 2,
            fittedWidth, fittedHeight);
    }

    public static DesktopPoint? Map(DesktopRect image, double x, double y, int width, int height)
    {
        if (width <= 0 || height <= 0 || !Positive(image.Width) || !Positive(image.Height))
            return null;
        var u = (x - image.X) / image.Width;
        var v = (y - image.Y) / image.Height;
        return u >= 0 && u < 1 && v >= 0 && v < 1 ? new((int)(u * width), (int)(v * height)) : null;
    }

    private static bool Positive(double value) => double.IsFinite(value) && value > 0;
}
