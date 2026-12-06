#nullable enable
using System.Runtime.InteropServices;

namespace MetaQuestTrayTool.Overlay;

internal readonly record struct DesktopDisplayKey(string InterfaceName, string DeviceName)
{
    public bool HasDeviceIdentity => !string.IsNullOrEmpty(InterfaceName);
}

internal readonly record struct DesktopDisplayBounds(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

internal sealed record DesktopDisplay(DesktopDisplayKey Key, DesktopDisplayBounds Bounds, int? ScalePercent,
    bool Primary, nint NativeMonitor)
{
    public double? EffectiveDpi => ScalePercent * 96.0 / 100;
}

/// <summary>A snapshot of connected desktop displays, refreshed only by an explicit consumer.</summary>
internal sealed class DesktopDisplayTopology(Func<IReadOnlyList<DesktopDisplay>> enumerate)
{
    public Guid Revision { get; private set; } = Guid.NewGuid();
    public IReadOnlyList<DesktopDisplay> Displays { get; private set; } = [];

    public bool Refresh()
    {
        var next = enumerate().OrderBy(display => display.Key.InterfaceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(display => display.Key.DeviceName, StringComparer.OrdinalIgnoreCase).ToArray();
        if (Displays.SequenceEqual(next))
            return false;

        Revision = Guid.NewGuid();
        Displays = Array.AsReadOnly(next);
        return true;
    }
}

/// <summary>The shape of a future session-only display grant. Phase 3 provides no issuer or capture path.</summary>
internal readonly record struct DesktopDisplayAuthorization(Guid Grant, Guid Runtime, Guid Topology, DesktopDisplayKey Target)
{
    public bool IsCurrent(Guid runtime, DesktopDisplayTopology topology)
    {
        var target = Target;
        return Grant != Guid.Empty && Runtime != Guid.Empty && Runtime == runtime && Topology != Guid.Empty
            && topology.Revision == Topology && target.HasDeviceIdentity
            && topology.Displays.Count(display => display.Key == target) == 1;
    }
}

internal static class DesktopDisplayCatalog
{
    private const uint DeviceInterfaceName = 1;
    private const uint ActiveDisplayDevice = 1;
    private const int MaximumDisplays = 64;

    public static IReadOnlyList<DesktopDisplay> Enumerate()
    {
        var displays = new List<DesktopDisplay>();
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063))
            return displays;
        var previous = SetThreadDpiAwarenessContext(-4); // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
        if (previous == 0)
            return displays;
        try
        {
            _ = EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
            {
                var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>(), DeviceName = "" };
                if (!GetMonitorInfo(monitor, ref info))
                    return true;
                var bounds = new DesktopDisplayBounds(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
                if (bounds.Width <= 0 || bounds.Height <= 0)
                    return true;
                int? scale = GetScaleFactorForMonitor(monitor, out var value) == 0 && value is >= 100 and <= 500 ? value : null;
                displays.Add(new(new(ReadDeviceIdentity(info.DeviceName), info.DeviceName), bounds, scale, (info.Flags & 1) != 0, monitor));
                return displays.Count < MaximumDisplays;
            }, 0);
        }
        finally { _ = SetThreadDpiAwarenessContext(previous); }
        return displays.ToArray();
    }

    private static string ReadDeviceIdentity(string adapter)
    {
        var identity = "";
        for (var index = 0u; index < MaximumDisplays; index++)
        {
            var monitor = new DisplayDevice { Size = (uint)Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(adapter, index, ref monitor, DeviceInterfaceName))
                break;
            if ((monitor.State & ActiveDisplayDevice) == 0 || string.IsNullOrEmpty(monitor.DeviceId))
                continue;
            if (identity.Length != 0)
                return ""; // Cloned displays do not identify a unique physical target.
            identity = monitor.DeviceId;
        }
        return identity;
    }

    private delegate bool MonitorCallback(nint monitor, nint hdc, nint rectangle, nint data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public uint Size;
        public Rect Monitor, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint State;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorCallback callback, nint data);

    [DllImport("user32.dll", ExactSpelling = true, EntryPoint = "GetMonitorInfoW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll", ExactSpelling = true, EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice info, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("shcore.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetScaleFactorForMonitor(nint monitor, out int scale);
}
