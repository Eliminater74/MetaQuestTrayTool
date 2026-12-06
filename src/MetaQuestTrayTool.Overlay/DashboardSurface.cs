#nullable enable
using System.Globalization;
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Overlay;

public sealed record DashboardView(
    DashboardSnapshot? Host = null,
    bool HeadsetConnected = false,
    string? Headset = null,
    string? HeadsetDriver = null,
    string? Scene = null,
    string? ControllerStatus = null,
    double? FrameInterval = null,
    double? CompositorGpu = null,
    uint? Dropped = null,
    uint? Reprojected = null,
    string? RuntimeVersion = null,
    bool InputAvailable = true);

/// <summary>One reusable main texture buffer. Hidden dashboards own no main surface and submit no frames.</summary>
public sealed partial class DashboardSurface : IDisposable
{
    private const uint Ink = 0xfff4f2e9;
    private const uint Muted = 0xffc9bbaa;
    private const uint Accent = 0xffe8de63;
    private const uint OnAccent = 0xff2c2615;
    private const uint Amber = 0xff81c3fa;
    private byte[]? _pixels;
    private long _revision = -1;
    private DashboardView? _last;

    public int BufferBytes => _pixels?.Length ?? 0;

    internal void Invalidate() => _revision = -1;

    public void Draw(DashboardState state, DashboardView view, Action<byte[]> submit)
    {
        if (!state.Active)
        {
            Dispose();
            return;
        }

        if (_pixels is not null && _revision == state.Revision && _last == view)
            return;

        _pixels ??= new byte[DashboardLayout.Width * DashboardLayout.Height * 4];
        var canvas = new OverlaySurface(_pixels, DashboardLayout.Width, DashboardLayout.Height);
        Render(canvas, state, view);
        submit(_pixels);
        _revision = state.Revision;
        _last = view;
    }

    internal static byte[] CreateThumbnail()
    {
        var pixels = new byte[64 * 64 * 4];
        var canvas = new OverlaySurface(pixels, 64, 64);
        canvas.Fill(0, 0, 64, 64, 0xff30271c);
        canvas.Fill(5, 5, 54, 54, Accent);
        canvas.Text(10, 21, "PF", OnAccent, 4);
        return pixels;
    }

    public void Dispose()
    {
        _pixels = null;
        _last = null;
        _revision = -1;
    }

    private static void Render(OverlaySurface canvas, DashboardState state, DashboardView view)
    {
        var shell = Shade(18 + state.Brightness / 4);
        var panel = Shade(26 + state.Brightness / 4);
        var tile = Shade(38 + state.Brightness / 4);
        canvas.Fill(0, 0, DashboardLayout.Width, DashboardLayout.Height, shell);
        canvas.Fill(0, 0, DashboardLayout.Width, 5, Accent);
        canvas.Fill(24, 23, 45, 45, Accent);
        canvas.Text(30, 35, "PF", OnAccent, 3);
        canvas.Text(84, 25, "PUREFUSION VR", Ink, 4);
        canvas.Text(86, 62, "STEAMVR DASHBOARD", Muted);
        canvas.Fill(527, 33, 8, 8, view.Host is null ? Amber : Accent);
        canvas.Text(545, 30, view.Host is null ? "TRAY UNAVAILABLE" : "TRAY CONNECTED", view.Host is null ? Amber : Accent);
        canvas.Fill(24, 93, 720, 2, tile);
        canvas.Fill(216, 110, 528, 320, panel);

        var current = state.Page switch
        {
            DashboardPage.Home => DashboardControl.Home,
            DashboardPage.Performance => DashboardControl.Performance,
            DashboardPage.QuickSettings => DashboardControl.QuickSettings,
            DashboardPage.System => DashboardControl.System,
            DashboardPage.GameLibrary => DashboardControl.GameLibrary,
            DashboardPage.Desktop => DashboardControl.Desktop,
            _ => DashboardControl.None
        };
        foreach (var control in DashboardLayout.Navigation)
        {
            var label = control switch
            {
                DashboardControl.QuickSettings => "QUICK SETTINGS",
                DashboardControl.GameLibrary => "GAME LIBRARY",
                _ => control.ToString()
            };
            DrawButton(canvas, state, control, label, tile, control == current);
        }

        switch (state.Page)
        {
            case DashboardPage.Home:
                Row(canvas, 130, "SteamVR", "Connected", Accent);
                Row(canvas, 183, "Headset", view.HeadsetConnected ? view.Headset ?? "Connected" : "Disconnected", view.HeadsetConnected ? Accent : Amber);
                Row(canvas, 236, "Current runtime", "OpenVR / SteamVR");
                Row(canvas, 289, "VR session", view.Scene ?? "Unavailable");
                Row(canvas, 342, "Active profile", view.Host?.Profile ?? "Unavailable");
                break;
            case DashboardPage.Performance:
                DrawPerformance(canvas, state, view, tile);
                break;
            case DashboardPage.QuickSettings:
                DrawSettings(canvas, state, tile, panel);
                break;
            case DashboardPage.System:
                Row(canvas, 123, "Windows", view.Host?.Windows);
                Row(canvas, 165, "Graphics driver", view.Host?.GraphicsDriver);
                Row(canvas, 207, "SteamVR", view.RuntimeVersion ?? "OpenVR connected", Accent);
                var headset = view.Headset is { } model && view.HeadsetDriver is { } driver
                    ? model + " / " + driver : view.Headset ?? view.HeadsetDriver;
                Row(canvas, 249, "Headset / driver", headset);
                Row(canvas, 291, "Transport", view.Host?.Transport);
                Row(canvas, 333, "Controllers", view.ControllerStatus);
                Row(canvas, 375, "Module status", view.Host?.Modules);
                break;
            case DashboardPage.GameLibrary:
                DrawLibrary(canvas, state, view, tile);
                break;
            case DashboardPage.Desktop:
                if (state.Workspace.Enabled) DrawWorkspace(canvas, state, tile);
                else DrawDesktop(canvas, state, tile);
                break;
        }

        var footer = !view.InputAvailable ? "STEAMVR POINTER INPUT UNAVAILABLE"
            : state.Page == DashboardPage.Desktop ? state.DesktopActionRefused ? "ACTION UNAVAILABLE / CHECK WINDOWS FOCUS"
                : state.DesktopInteractive ? "INTERACTIVE / SELECTED WINDOW ONLY" : "VIEW ONLY / LEAVING DESKTOP STOPS CAPTURE"
            : state.Page == DashboardPage.GameLibrary && state.Library.Snapshot?.Session?.CanReturn == true
                ? "RETURN TO GAME WITH THE STEAMVR DASHBOARD BUTTON" : "CLOSE WITH THE STEAMVR DASHBOARD BUTTON";
        canvas.Text(24, 450, footer, Muted);
    }

    private static void DrawDesktop(OverlaySurface canvas, DashboardState state, uint tile)
    {
        var status = state.DesktopStatus switch
        {
            DesktopCaptureState.Viewing => $"LIVE  {state.DesktopWidth} X {state.DesktopHeight}",
            DesktopCaptureState.Waiting or DesktopCaptureState.Starting => "WAITING FOR WINDOW",
            DesktopCaptureState.Closed => "SOURCE CLOSED",
            DesktopCaptureState.Minimized => "SOURCE MINIMIZED",
            DesktopCaptureState.Restricted => "SOURCE RESTRICTED",
            DesktopCaptureState.GraphicsChanged => "GRAPHICS CHANGED",
            DesktopCaptureState.Unsupported => "CAPTURE UNAVAILABLE",
            DesktopCaptureState.TooLarge => "SOURCE TOO LARGE",
            DesktopCaptureState.Failed => "CAPTURE FAILED",
            DesktopCaptureState.Disconnected => "TRAY DISCONNECTED",
            DesktopCaptureState.Stopped => "VIEWING STOPPED",
            _ => "READY FOR A WINDOW"
        };
        canvas.Text(232, 124, "DESKTOP", Ink, 2);
        canvas.Text(429, 124, status, state.DesktopStatus == DesktopCaptureState.Viewing ? Accent : Muted, 2, 299);
        canvas.Fill(228, 155, 504, 232, 0xff14100e);
        if (state.DesktopStatus == DesktopCaptureState.Viewing)
        {
            if (state.DesktopFloatAvailable)
                DrawButton(canvas, state, DashboardControl.DesktopFloat, state.DesktopFloating ? "DOCK" : "FLOAT", tile);
            if (state.DesktopFloating)
                canvas.Text(247, 251, "WINDOW IN FLOATING PANEL", Muted);
        }
        else
        {
            canvas.Text(247, 251, state.DesktopStatus == DesktopCaptureState.Waiting ? "WAITING FOR A FRESH FRAME"
                : state.DesktopReady ? "SELECT A WINDOW IN THE TRAY APP" : "WAITING FOR THE TRAY APP", Muted, 2, 465);
            canvas.Text(247, 277, "USE VR DESKTOP / START VIEWING", Muted, 1);
        }
        DrawButton(canvas, state, DashboardControl.DesktopSmaller, "SMALLER", tile);
        DrawButton(canvas, state, DashboardControl.DesktopLarger, "LARGER", tile);
        canvas.Text(425, 404, state.DesktopScale.ToString(CultureInfo.InvariantCulture) + "%", Muted, 2);
        if (state.CanStopDesktop)
            DrawButton(canvas, state, DashboardControl.DesktopStop, "STOP VIEW", tile);
        if (state.DesktopInteractive && !state.DesktopFloating)
            DrawButton(canvas, state, DashboardControl.DesktopKeyboard, "KEYBOARD", tile);
    }

    private static void DrawPerformance(OverlaySurface canvas, DashboardState state, DashboardView view, uint tile)
    {
        var host = view.Host;
        if (state.ShowFrameDetails)
        {
            Row(canvas, 130, "App frame interval", Measure(view.FrameInterval, " MS"));
            Row(canvas, 183, "Compositor GPU", Measure(view.CompositorGpu, " MS"));
            Row(canvas, 236, "Dropped frames", Measure(view.Dropped, "", "0"));
            Row(canvas, 289, "Reprojected frames", Measure(view.Reprojected, "", "0"));
            canvas.Text(234, 345, "COUNTS FOR THE CURRENT SCENE APP", Muted);
        }
        else
        {
            Row(canvas, 124, "CPU usage / temp", Pair(host?.CpuPercent, "%", host?.CpuTemperature, " C", state.LivePcMetrics));
            Row(canvas, 175, "GPU usage / temp", Pair(host?.GpuPercent, "%", host?.GpuTemperature, " C", state.LivePcMetrics));
            Row(canvas, 226, "VRAM used / total", Capacity(host?.VramUsedMiB, host?.VramTotalMiB, state.LivePcMetrics));
            Row(canvas, 277, "RAM used / total", Capacity(host?.MemoryUsedMiB, host?.MemoryTotalMiB, state.LivePcMetrics));
            Row(canvas, 328, "App frame interval", Measure(view.FrameInterval, " MS"));
        }

        DrawButton(canvas, state, DashboardControl.More, state.ShowFrameDetails ? "PC METRICS" : "VR FRAME DETAILS", tile);
    }

    private static void DrawSettings(OverlaySurface canvas, DashboardState state, uint tile, uint panel)
    {
        DrawButton(canvas, state, DashboardControl.PcMetrics, "LIVE PC METRICS", tile, on: state.LivePcMetrics);
        DrawButton(canvas, state, DashboardControl.PointerHighlights, "POINTER HIGHLIGHTS", tile, on: state.PointerHighlights);
        DrawButton(canvas, state, DashboardControl.Brightness,
            "PANEL BRIGHTNESS " + state.Brightness.ToString(CultureInfo.InvariantCulture) + "%", tile);
        var slider = DashboardLayout.Bounds(DashboardControl.Brightness);
        canvas.Fill(slider.X + 10, slider.Y + 34, slider.Width - 20, 5, panel);
        canvas.Fill(slider.X + 10, slider.Y + 34, (slider.Width - 20) * state.Brightness / 100, 5, Accent);
        if (state.BenchmarkId is not null)
            DrawButton(canvas, state, DashboardControl.CancelBenchmark, "CANCEL PC BENCHMARK", tile);
        canvas.Text(234, 390, "DISPLAY SETTINGS APPLY UNTIL STOPPED", Muted);
    }

    private static void DrawButton(OverlaySurface canvas, DashboardState state, DashboardControl control, string label,
        uint color, bool selected = false, bool? on = null)
    {
        var rect = DashboardLayout.Bounds(control);
        var hovered = state.PointerHighlights && state.IsHovered(control);
        canvas.Fill(rect.X, rect.Y, rect.Width, rect.Height, selected ? Accent : color);
        if (hovered)
            canvas.Fill(rect.X, rect.Y, 4, rect.Height, selected ? OnAccent : Accent);
        canvas.Text(rect.X + 10, rect.Y + (rect.Height - 14) / 2, label, selected ? OnAccent : Ink, 2, rect.Width - 18);
        if (on is bool enabled)
            canvas.Text(rect.Right - 58, rect.Y + 15, enabled ? "ON" : "OFF", enabled ? Accent : Muted);
    }

    private static void Row(OverlaySurface canvas, int y, string label, string? value, uint valueColor = Ink)
    {
        canvas.Text(234, y, label, Muted, 2, 235);
        canvas.Text(234, y + 18, value ?? "Unavailable", valueColor, 2, 498);
    }

    private static uint Shade(int value) => 0xff000000 | (uint)((value + 15) << 16 | (value + 6) << 8 | value);

    private static string Measure(double? number, string unit, string format = "0.0") =>
        number is double value && double.IsFinite(value)
            ? value.ToString(format, CultureInfo.InvariantCulture) + unit : "Unavailable";

    private static string Pair(double? first, string firstUnit, double? second, string secondUnit, bool enabled) =>
        enabled ? Measure(first, firstUnit) + " / " + Measure(second, secondUnit) : "Paused";

    private static string Capacity(double? used, double? total, bool enabled) =>
        Pair(used / 1024, " GIB", total / 1024, " GIB", enabled);
}
