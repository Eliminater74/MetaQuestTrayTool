using System.Text.Json.Serialization;

namespace MetaQuestTrayTool.Bridge.Dashboard;

public enum DesktopSourceKind { Application, Monitor }

/// <summary>The session-local display handle and the exact topology in which it was authorized.</summary>
public readonly record struct DesktopMonitorKey(long Handle, Guid Identity, Guid Topology,
    int X, int Y, int Width, int Height, int Rotation)
{
    [JsonIgnore]
    public bool IsValid => Handle > 0 && Identity != Guid.Empty && Topology != Guid.Empty
        && DesktopReport.FitsSource(Width, Height) && IsValidOrigin(X, Y) && IsValidRotation(Rotation);

    public bool Matches(DesktopMonitorInfo info) => X == info.X && Y == info.Y
        && Width == info.Width && Height == info.Height && Rotation == info.Rotation;

    internal static bool IsValidOrigin(int x, int y) => x is >= -131072 and <= 131072 && y is >= -131072 and <= 131072;
    internal static bool IsValidRotation(int rotation) => rotation is 0 or 90 or 180 or 270;
}

public sealed record DesktopMonitorInfo(string Name, int X, int Y, int Width, int Height,
    int RefreshMilliHz, int Rotation, int? ScalePercent, bool Primary)
{
    [JsonIgnore]
    public bool IsValid => DesktopWorkspaceCommand.IsLabel(Name, 48) && !string.IsNullOrWhiteSpace(Name)
        && DesktopMonitorKey.IsValidOrigin(X, Y) && Width is > 0 and <= 32768 && Height is > 0 and <= 32768
        && RefreshMilliHz is >= 0 and <= 1000000 && DesktopMonitorKey.IsValidRotation(Rotation)
        && ScalePercent is null or (>= 100 and <= 500);
}

public sealed record DesktopMonitorCandidate(Guid Id, DesktopMonitorInfo Info, bool Eligible);
public sealed record DesktopMonitorConsent(Guid Id, DesktopMonitorInfo Info);
