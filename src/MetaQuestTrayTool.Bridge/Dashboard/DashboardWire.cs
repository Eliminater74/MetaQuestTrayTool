using System.Text.Json;

namespace MetaQuestTrayTool.Bridge.Dashboard;

public enum DashboardDemand
{
    Hidden,
    Home,
    Performance,
    PerformancePaused,
    QuickSettings,
    System,
    Library,
    Desktop
}

public sealed record DashboardSnapshot(
    bool CaptureDesktopFrames = false,
    Guid? BenchmarkId = null,
    string? Profile = null,
    string? Windows = null,
    string? GraphicsDriver = null,
    string? Transport = null,
    string? Modules = null,
    double? CpuPercent = null,
    double? CpuTemperature = null,
    double? GpuPercent = null,
    double? GpuTemperature = null,
    double? VramUsedMiB = null,
    double? VramTotalMiB = null,
    double? MemoryUsedMiB = null,
    double? MemoryTotalMiB = null,
    DashboardLibrarySnapshot? Library = null,
    DesktopGrant? Desktop = null,
    DesktopWorkspaceSnapshot? Workspace = null);

/// <summary>Dashboard demand, snapshots and explicitly allowlisted actions on the authenticated overlay pipe.</summary>
public static partial class DashboardWire
{
    private const string Request = "dashboard v1 ";
    private const string Reply = "OK dashboard v1 ";
    private const string Cancel = Request + "cancel-benchmark ";

    public static string WriteRequest(DashboardDemand demand) => Request + (demand switch
    {
        DashboardDemand.Hidden => "hidden",
        DashboardDemand.Home => "home",
        DashboardDemand.Performance => "performance",
        DashboardDemand.PerformancePaused => "performance-paused",
        DashboardDemand.QuickSettings => "settings",
        DashboardDemand.System => "system",
        DashboardDemand.Library => "library",
        _ => throw new ArgumentOutOfRangeException(nameof(demand))
    });

    public static DashboardDemand? ReadRequest(string command) => command switch
    {
        Request + "hidden" => DashboardDemand.Hidden,
        Request + "home" => DashboardDemand.Home,
        Request + "performance" => DashboardDemand.Performance,
        Request + "performance-paused" => DashboardDemand.PerformancePaused,
        Request + "settings" => DashboardDemand.QuickSettings,
        Request + "system" => DashboardDemand.System,
        Request + "library" => DashboardDemand.Library,
        _ => null
    };

    public static string WriteBenchmarkCancellation(Guid run) => Cancel + run.ToString("N");

    public static Guid? ReadBenchmarkCancellation(string command) =>
        command.Length == Cancel.Length + 32 && command.StartsWith(Cancel, StringComparison.Ordinal)
        && Guid.TryParseExact(command.AsSpan(Cancel.Length), "N", out var run) && run != Guid.Empty ? run : null;

    public static string WriteReply(DashboardSnapshot snapshot) => Reply + JsonSerializer.Serialize(snapshot);

    public static DashboardSnapshot? ReadReply(string reply)
    {
        if (!reply.StartsWith(Reply, StringComparison.Ordinal))
            return null;

        try
        {
            var snapshot = JsonSerializer.Deserialize<DashboardSnapshot>(reply[Reply.Length..]);
            return snapshot?.Desktop is { IsValid: false } || snapshot?.Workspace is { IsValid: false } ? null : snapshot;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
