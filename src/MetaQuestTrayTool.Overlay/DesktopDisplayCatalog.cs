#nullable enable
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MetaQuestTrayTool.Bridge.Dashboard;

#if OVERLAY_DESKTOP
namespace MetaQuestTrayTool.Overlay;
#else
namespace MetaQuestTrayTool.Services.VrDesktop;
#endif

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

/// <summary>Session-only consent for a display in a particular topology.</summary>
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
    private const int MaximumPaths = 256;
    private const int MaximumModes = 1024;
    private const uint ActivePaths = 2;
    private const int InsufficientBuffer = 122;
    private const uint ForcedOrHeadset = 0x3c;
    private static readonly uint BasicMonitorInfoSize = (uint)Marshal.SizeOf<BasicMonitorInfo>();

    internal sealed record ActivePath(string Source, string Identity, string Name, uint Connector, bool Available,
        uint TargetFlags, uint Rotation, uint RefreshNumerator, uint RefreshDenominator,
        string Route, string Mode);

    /// <summary>
    /// Identifies a desktop monitor only when one GDI monitor and one active physical CCD target agree on a source.
    /// Paths and device names remain process-local, while the grant uses opaque stable and topology hashes.
    /// </summary>
    public static IReadOnlyList<(DesktopMonitorKey Key, DesktopMonitorInfo Info, bool Eligible)> CaptureTargets() =>
        ResolveCaptureTargets(Enumerate(), QueryPaths());

    public static DesktopCaptureState ValidateCapture(DesktopMonitorKey target) =>
        target.IsValid ? ValidateCapture(target, CaptureTargets()) : DesktopCaptureState.Restricted;

    // Fast physical-bounds check between full CCD checks. Capture grants require a full CCD check.
    public static bool HasSameBounds(DesktopMonitorKey target)
    {
        if (!target.IsValid || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063))
            return false;
        var previous = SetThreadDpiAwarenessContext(-4);
        if (previous == 0)
            return false;
        try
        {
            var info = new BasicMonitorInfo { Size = BasicMonitorInfoSize };
            return GetBasicMonitorInfo((nint)target.Handle, ref info)
                && info.Monitor.Left == target.X && info.Monitor.Top == target.Y
                && (long)info.Monitor.Right - info.Monitor.Left == target.Width
                && (long)info.Monitor.Bottom - info.Monitor.Top == target.Height;
        }
        finally { _ = SetThreadDpiAwarenessContext(previous); }
    }

    public static DesktopCaptureState ValidateCapture(DesktopMonitorKey target,
        IReadOnlyList<(DesktopMonitorKey Key, DesktopMonitorInfo Info, bool Eligible)> current)
    {
        if (!target.IsValid)
            return DesktopCaptureState.Restricted;
        var eligible = false;
        var matches = 0;
        foreach (var candidate in current)
        {
            if (candidate.Key != target)
                continue;
            eligible = candidate.Eligible;
            matches++;
        }
        if (matches != 1)
            return DesktopCaptureState.TopologyChanged;
        return eligible ? DesktopCaptureState.Waiting : DesktopCaptureState.Restricted;
    }

    internal static IReadOnlyList<(DesktopMonitorKey Key, DesktopMonitorInfo Info, bool Eligible)> ResolveCaptureTargets(
        IReadOnlyList<DesktopDisplay> displays, IReadOnlyList<ActivePath>? paths)
    {
        var sorted = displays.OrderByDescending(display => display.Primary)
            .ThenBy(display => display.Bounds.Left)
            .ThenBy(display => display.Bounds.Top)
            .ThenBy(display => display.Key.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var topology = paths is { Count: > 0 } ? TopologyId(sorted, paths) : Guid.Empty;
        var sources = paths?.ToLookup(path => path.Source, StringComparer.OrdinalIgnoreCase);
        var identities = paths?.ToLookup(path => path.Identity, StringComparer.OrdinalIgnoreCase);
        var displaySources = sorted.ToLookup(display => display.Key.DeviceName, StringComparer.OrdinalIgnoreCase);
        var monitors = new List<(DesktopMonitorKey, DesktopMonitorInfo, bool)>(sorted.Length);

        foreach (var display in sorted)
        {
            var source = display.Key.DeviceName;
            var matches = sources?[source].Take(2).ToArray();
            var path = matches is { Length: 1 } ? matches[0] : null;
            var rotation = path?.Rotation is >= 1 and <= 4 ? ((int)path.Rotation - 1) * 90 : 0;
            var metadata = new DesktopMonitorInfo(FormatName(path?.Name, source), display.Bounds.Left, display.Bounds.Top,
                display.Bounds.Width, display.Bounds.Height, MilliHertz(path), rotation, display.ScalePercent, display.Primary);
            if (!metadata.IsValid)
                continue;
            var id = path is not null && !string.IsNullOrWhiteSpace(path.Identity) ? HashId(path.Identity.ToUpperInvariant()) : Guid.Empty;
            var key = new DesktopMonitorKey(display.NativeMonitor.ToInt64(), id, topology, metadata.X, metadata.Y,
                metadata.Width, metadata.Height, rotation);
            var eligible = path is not null && path.Available && (path.TargetFlags & ForcedOrHeadset) == 0
                && path.Rotation is >= 1 and <= 4 && IsPhysicalConnector(path.Connector)
                && displaySources[source].Count() == 1 && identities![path.Identity].Count() == 1
                && key.IsValid;
            monitors.Add((key, metadata, eligible));
        }
        return monitors;
    }

    // Verified physical connectors only. Unknown, wireless, indirect and virtual connectors are excluded.
    internal static bool IsPhysicalConnector(uint connector) =>
        connector is <= 6 or >= 8 and <= 14 or 18 or 0x80000000;

    private static int MilliHertz(ActivePath? path)
    {
        if (path is not { RefreshDenominator: > 0 })
            return 0;
        var value = ((ulong)path.RefreshNumerator * 1000 + path.RefreshDenominator / 2) / path.RefreshDenominator;
        return value <= 1_000_000 ? (int)value : 0;
    }

    private static string FormatName(string? friendly, string source)
    {
        var value = string.IsNullOrWhiteSpace(friendly) ? source : friendly.Trim();
        var filtered = new string(value.Where(c => !char.IsControl(c)
            && c is not (>= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069')).Take(48).ToArray()).Trim();
        if (filtered.Length > 0 && char.IsHighSurrogate(filtered[^1]))
            filtered = filtered[..^1];
        return filtered.Length == 0 ? "Monitor" : filtered;
    }

    private static Guid TopologyId(DesktopDisplay[] displays, IReadOnlyList<ActivePath> paths)
    {
        // Length-prefix the native fields so device strings cannot alias a different arrangement.
        using var bytes = new System.IO.MemoryStream();
        using var data = new System.IO.BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true);
        data.Write(displays.Length);
        foreach (var display in displays.OrderBy(item => item.Key.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.NativeMonitor.ToInt64()))
        {
            data.Write(display.Key.DeviceName.ToUpperInvariant());
            data.Write(display.Key.InterfaceName.ToUpperInvariant());
            data.Write(display.NativeMonitor.ToInt64());
            data.Write(display.Bounds.Left);
            data.Write(display.Bounds.Top);
            data.Write(display.Bounds.Right);
            data.Write(display.Bounds.Bottom);
            data.Write(display.ScalePercent ?? 0);
            data.Write(display.Primary);
        }
        data.Write(paths.Count);
        foreach (var path in paths.OrderBy(item => item.Route, StringComparer.Ordinal))
        {
            data.Write(path.Route);
            data.Write(path.Source.ToUpperInvariant());
            data.Write(path.Identity.ToUpperInvariant());
            data.Write(path.Connector);
            data.Write(path.Available);
            data.Write(path.TargetFlags);
            data.Write(path.Rotation);
            data.Write(path.RefreshNumerator);
            data.Write(path.RefreshDenominator);
            data.Write(path.Mode);
        }
        data.Flush();
        return new Guid(SHA256.HashData(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)).AsSpan(0, 16));
    }

    private static Guid HashId(string input) => new(SHA256.HashData(Encoding.UTF8.GetBytes(input)).AsSpan(0, 16));

    private static ActivePath[]? QueryPaths()
    {
        // CCD buffer sizes can change between calls during a hotplug. Bound the retry and allocations.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (GetDisplayConfigBufferSizes(ActivePaths, out var pathCount, out var modeCount) != 0
                || pathCount is 0 or > MaximumPaths || modeCount is 0 or > MaximumModes)
                return null;
            var paths = new CcdPath[pathCount];
            var modes = new CcdMode[modeCount];
            var status = QueryDisplayConfig(ActivePaths, ref pathCount, paths, ref modeCount, modes, 0);
            if (status == InsufficientBuffer)
                continue;
            if (status != 0 || pathCount > paths.Length || modeCount > modes.Length)
                return null;

            var result = new ActivePath[pathCount];
            for (var index = 0; index < pathCount; index++)
            {
                var path = paths[index];
                var source = new CcdSourceName { Header = Header<CcdSourceName>(1, path.Source.Adapter, path.Source.Id), Device = "" };
                if (DisplayConfigGetDeviceInfo(ref source) != 0 || string.IsNullOrWhiteSpace(source.Device))
                    return null;
                var target = new CcdTargetName { Header = Header<CcdTargetName>(2, path.Target.Adapter, path.Target.Id), Name = "", DevicePath = "" };
                var named = DisplayConfigGetDeviceInfo(ref target) == 0;
                var route = FormattableString.Invariant(
                    $"{path.Source.Adapter.High}:{path.Source.Adapter.Low}:{path.Source.Id}/{path.Target.Adapter.High}:{path.Target.Adapter.Low}:{path.Target.Id}");
                var sourceMode = path.Source.ModeIndex < modeCount ? modes[path.Source.ModeIndex].Signature : "";
                var targetMode = path.Target.ModeIndex < modeCount ? modes[path.Target.ModeIndex].Signature : "";
                var mode = FormattableString.Invariant(
                    $"{sourceMode}/{targetMode}/{path.Flags}:{path.Source.StatusFlags}:{path.Target.Scaling}:{path.Target.ScanLineOrdering}");
                result[index] = new(source.Device, named ? target.DevicePath ?? "" : "", named ? target.Name ?? "" : "",
                    path.Target.Connector, path.Target.Available != 0, path.Target.StatusFlags, path.Target.Rotation,
                    path.Target.RefreshNumerator, path.Target.RefreshDenominator, route, mode);
            }
            return result;
        }
        return null;
    }

    private static CcdHeader Header<T>(uint type, CcdLuid adapter, uint id) where T : struct =>
        new() { Type = type, Size = (uint)Marshal.SizeOf<T>(), Adapter = adapter, Id = id };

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
            var enumerated = EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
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
            if (!enumerated)
                return [];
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

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicMonitorInfo
    {
        public uint Size;
        public Rect Monitor, Work;
        public uint Flags;
    }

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

    [StructLayout(LayoutKind.Sequential)]
    private struct CcdLuid { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CcdHeader
    {
        public uint Type, Size;
        public CcdLuid Adapter;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CcdSourceName
    {
        public CcdHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CcdTargetName
    {
        public CcdHeader Header;
        public uint Flags, Connector;
        public ushort Vendor, Product;
        public uint ConnectorIndex;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CcdSource
    {
        public CcdLuid Adapter;
        public uint Id, ModeIndex, StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CcdTarget
    {
        public CcdLuid Adapter;
        public uint Id, ModeIndex, Connector, Rotation, Scaling, RefreshNumerator, RefreshDenominator, ScanLineOrdering;
        public int Available;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CcdPath
    {
        public CcdSource Source;
        public CcdTarget Target;
        public uint Flags;
    }

    // DISPLAYCONFIG_MODE_INFO carries a DISPLAYCONFIG_SOURCE_MODE or DISPLAYCONFIG_TARGET_MODE in a 48-byte union.
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct CcdMode
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(16)] public uint Width;
        [FieldOffset(20)] public uint Height;
        [FieldOffset(24)] public uint PixelFormat;
        [FieldOffset(28)] public int X;
        [FieldOffset(32)] public int Y;
        [FieldOffset(16)] public ulong PixelRate;
        [FieldOffset(24)] public uint HorizontalSyncNumerator;
        [FieldOffset(28)] public uint HorizontalSyncDenominator;
        [FieldOffset(32)] public uint VerticalSyncNumerator;
        [FieldOffset(36)] public uint VerticalSyncDenominator;
        [FieldOffset(40)] public uint ActiveWidth;
        [FieldOffset(44)] public uint ActiveHeight;
        [FieldOffset(48)] public uint TotalWidth;
        [FieldOffset(52)] public uint TotalHeight;
        [FieldOffset(56)] public uint VideoStandard;
        [FieldOffset(60)] public uint ScanLineOrdering;

        public readonly string Signature => Type switch
        {
            1 => FormattableString.Invariant($"{Width}:{Height}:{PixelFormat}:{X}:{Y}"),
            2 => FormattableString.Invariant(
                $"{PixelRate}:{HorizontalSyncNumerator}:{HorizontalSyncDenominator}:{VerticalSyncNumerator}:{VerticalSyncDenominator}:{ActiveWidth}:{ActiveHeight}:{TotalWidth}:{TotalHeight}:{VideoStandard}:{ScanLineOrdering}"),
            _ => ""
        };
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] CcdPath[] paths,
        ref uint modeCount, [Out] CcdMode[] modes, nint topology);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DisplayConfigGetDeviceInfo(ref CcdSourceName request);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DisplayConfigGetDeviceInfo(ref CcdTargetName request);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorCallback callback, nint data);

    [DllImport("user32.dll", ExactSpelling = true, EntryPoint = "GetMonitorInfoW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll", ExactSpelling = true, EntryPoint = "GetMonitorInfoW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetBasicMonitorInfo(nint monitor, ref BasicMonitorInfo info);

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
