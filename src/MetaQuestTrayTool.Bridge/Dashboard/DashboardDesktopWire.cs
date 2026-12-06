namespace MetaQuestTrayTool.Bridge.Dashboard;

public enum DesktopQuality { Low, Balanced, High }

public enum DesktopCaptureState
{
    Idle, Starting, Waiting, Viewing, Stopped, Closed, Minimized, Restricted,
    Unsupported, GraphicsChanged, TooLarge, Failed, Disconnected, ResourceLimited, TopologyChanged, Unavailable
}

public readonly record struct DesktopWindowKey(long Handle, uint ProcessId, uint ThreadId, long Created)
{
    public bool IsValid => Handle > 0 && ProcessId is > 0 and <= int.MaxValue && ThreadId != 0 && Created > 0;
}

public sealed record DesktopGrant(Guid Id, DesktopWindowKey Window, DesktopQuality Quality, Guid? Interaction = null,
    DesktopMonitorKey? Monitor = null)
{
    public bool IsValid => Id != Guid.Empty && Enum.IsDefined(Quality) && (Monitor is { } monitor
        ? Window == default && Interaction is null && monitor.IsValid : Window.IsValid && Interaction != Guid.Empty);
}

public readonly record struct DesktopReport(Guid Grant, DesktopCaptureState State,
    int SourceWidth = 0, int SourceHeight = 0, int FpsTenths = 0, int TextureMiB = 0)
{
    public const int MaximumDimension = 8192;
    public const long MaximumPixels = 7680L * 4320;

    public static bool FitsSource(int width, int height) =>
        width is > 0 and <= MaximumDimension && height is > 0 and <= MaximumDimension
        && (long)width * height <= MaximumPixels;

    public static bool FitsWindowSource(int width, int height) =>
        width is > 0 and <= 4096 && height is > 0 and <= 4096 && (long)width * height <= 4096L * 2160;

    public bool IsTerminal => State is >= DesktopCaptureState.Stopped and <= DesktopCaptureState.Unavailable;

    public bool IsValid => Enum.IsDefined(State)
        && (State == DesktopCaptureState.Idle ? Grant == Guid.Empty : Grant != Guid.Empty)
        && (State == DesktopCaptureState.Viewing
            ? FitsSource(SourceWidth, SourceHeight) && FpsTenths is >= 0 and <= 300 && TextureMiB is >= 0 and <= 384
            : SourceWidth == 0 && SourceHeight == 0 && FpsTenths == 0 && TextureMiB == 0);
}

public sealed record DesktopRequest(Guid Runtime, DesktopReport Report);

public static partial class DashboardWire
{
    public const int DesktopLeaseMilliseconds = 1800;
    private const string Desktop = Request + "desktop ";

    public static string WriteDesktopRequest(DesktopRequest value)
    {
        if (value.Runtime == Guid.Empty || !value.Report.IsValid)
            throw new ArgumentException("Invalid Desktop heartbeat.", nameof(value));
        var report = value.Report;
        return FormattableString.Invariant(
            $"{Desktop}{value.Runtime:N} {report.Grant:N} {(int)report.State} {report.SourceWidth} {report.SourceHeight} {report.FpsTenths} {report.TextureMiB}");
    }

    public static DesktopRequest? ReadDesktopRequest(string command)
    {
        if (command.Length > 130 || !command.StartsWith(Desktop, StringComparison.Ordinal))
            return null;

        var fields = command[Desktop.Length..].Split(' ');
        if (fields.Length != 7 || !ReadId(fields[0], out var runtime) || fields[1].Length != 32
            || !Guid.TryParseExact(fields[1], "N", out var grant)
            || !ReadNumber(fields[2], out var state) || !ReadNumber(fields[3], out var width)
            || !ReadNumber(fields[4], out var height) || !ReadNumber(fields[5], out var fps)
            || !ReadNumber(fields[6], out var memory))
            return null;

        var report = new DesktopReport(grant, (DesktopCaptureState)state, width, height, fps, memory);
        return report.IsValid ? new(runtime, report) : null;
    }

    private static bool ReadNumber(string input, out int number)
    {
        number = 0;
        if (input.Length > 4 || !ReadUnsigned(input, out var value))
            return false;
        number = (int)value;
        return true;
    }
}
