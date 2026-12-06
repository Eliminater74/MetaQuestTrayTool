using System.Text.Json;
using System.Text.Json.Serialization;

namespace MetaQuestTrayTool.Bridge.Dashboard;

public enum DesktopWorkspacePreset { Gaming, Balanced, Productivity }
public enum DesktopPlacementMode { Headset, Standing }

public sealed record DesktopPlacement(int X = 0, int Y = 0, int Distance = 160, int Width = 80, int Height = 50,
    int Yaw = 0, int Pitch = 0, DesktopPlacementMode Mode = DesktopPlacementMode.Headset)
{
    [JsonIgnore]
    public bool IsValid => X is >= -350 and <= 350 && Y is >= -150 and <= 250 && Distance is >= 60 and <= 500
        && Width is >= 30 and <= 220 && Height is >= 20 and <= 160
        && Yaw is >= -90 and <= 90 && Pitch is >= -55 and <= 55 && Enum.IsDefined(Mode);
}

public sealed record DesktopWorkspaceOptions(int MaxPanels = 4,
    DesktopWorkspacePreset Preset = DesktopWorkspacePreset.Gaming, bool Adaptive = true)
{
    [JsonIgnore]
    public bool IsValid => MaxPanels is >= 1 and <= 4 && Enum.IsDefined(Preset);
}

public enum DesktopWorkspaceOperation
{
    RefreshWindows, NextWindows, PreviousWindows, Add, Select, Hide, Show, Close, CloseAll, HideAll, Quality,
    Place, ResetPlacement, Switch, Reset, Save, Create, Rename, Options, Authorize, ViewOnly,
    RefreshMonitors, NextMonitors, PreviousMonitors, RequestMonitor, ConfirmMonitor, CancelMonitor, Duplicate
}

public sealed record DesktopWorkspaceCommand(DesktopWorkspaceOperation Operation, Guid Target = default,
    int Value = 0, string? Name = null, DesktopPlacement? Placement = null, DesktopWorkspaceOptions? Options = null)
{
    [JsonIgnore]
    public bool LocalOnly => Operation is DesktopWorkspaceOperation.Authorize or DesktopWorkspaceOperation.ViewOnly
        or DesktopWorkspaceOperation.Create or DesktopWorkspaceOperation.Rename or DesktopWorkspaceOperation.Duplicate;

    [JsonIgnore]
    public bool IsValid
    {
        get
        {
            if (Operation != DesktopWorkspaceOperation.Place && Placement is not null
                || Operation != DesktopWorkspaceOperation.Options && Options is not null
                || Operation is not (DesktopWorkspaceOperation.Create or DesktopWorkspaceOperation.Rename
                    or DesktopWorkspaceOperation.Duplicate) && Name is not null
                || Operation is not (DesktopWorkspaceOperation.Create or DesktopWorkspaceOperation.Quality) && Value != 0)
                return false;

            return Operation switch
            {
                DesktopWorkspaceOperation.Quality => Target != Guid.Empty && Enum.IsDefined((DesktopQuality)Value),
                DesktopWorkspaceOperation.Place => Target != Guid.Empty && Placement?.IsValid == true,
                DesktopWorkspaceOperation.Options => Target == Guid.Empty && Options?.IsValid == true,
                DesktopWorkspaceOperation.Create => Target == Guid.Empty && Value is >= 1 and <= 4 && ValidName(Name),
                DesktopWorkspaceOperation.Rename or DesktopWorkspaceOperation.Duplicate => Target != Guid.Empty && ValidName(Name),
                DesktopWorkspaceOperation.Add or DesktopWorkspaceOperation.Select or DesktopWorkspaceOperation.Hide
                    or DesktopWorkspaceOperation.Show or DesktopWorkspaceOperation.Close or DesktopWorkspaceOperation.ResetPlacement
                    or DesktopWorkspaceOperation.Switch or DesktopWorkspaceOperation.Authorize or DesktopWorkspaceOperation.ViewOnly
                    or DesktopWorkspaceOperation.RequestMonitor or DesktopWorkspaceOperation.ConfirmMonitor
                    or DesktopWorkspaceOperation.CancelMonitor => Target != Guid.Empty,
                DesktopWorkspaceOperation.RefreshWindows or DesktopWorkspaceOperation.NextWindows or DesktopWorkspaceOperation.PreviousWindows
                    or DesktopWorkspaceOperation.CloseAll or DesktopWorkspaceOperation.HideAll or DesktopWorkspaceOperation.Reset
                    or DesktopWorkspaceOperation.Save or DesktopWorkspaceOperation.RefreshMonitors
                    or DesktopWorkspaceOperation.NextMonitors or DesktopWorkspaceOperation.PreviousMonitors => Target == Guid.Empty,
                _ => false
            };
        }
    }

    internal static bool ValidName(string? title) => IsLabel(title, 32) && !string.IsNullOrWhiteSpace(title);
    internal static bool IsLabel(string? value, int maximum) => value is not null && value.Length <= maximum
        && !value.Any(c => char.IsControl(c) || c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069');
}

public sealed record DesktopWorkspaceLayout(Guid Id, string Name, int Slots);

public sealed record DesktopWorkspaceCandidate(Guid Id, string Application, string Title, bool Eligible);

public sealed record DesktopWorkspacePanel(Guid Id, string Application, string Title, bool Visible,
    DesktopQuality Quality, DesktopPlacement Placement, DesktopGrant? Capture, DesktopReport Report,
    DesktopMonitorInfo? Monitor = null, DesktopSourceKind Source = DesktopSourceKind.Application);

public sealed record DesktopWorkspaceSnapshot(Guid Layout, Guid? Selected, DesktopWorkspaceOptions Options,
    DesktopWorkspaceLayout[] Layouts, DesktopWorkspaceCandidate[] Candidates, DesktopWorkspacePanel[] Panels,
    int CandidatePage = 0, int CandidatePages = 0, string? Notice = null, bool Pressure = false,
    DesktopMonitorCandidate[]? Monitors = null, int MonitorPage = 0, int MonitorPages = 0,
    DesktopMonitorConsent? MonitorConsent = null)
{
    [JsonIgnore]
    public bool IsValid => Layout != Guid.Empty && Options?.IsValid == true
        && Layouts is { Length: >= 1 and <= 16 }
        && Layouts.All(l => l is { Slots: >= 1 and <= 4 } && l.Id != Guid.Empty && DesktopWorkspaceCommand.ValidName(l.Name))
        && Layouts.Select(l => l.Id).Distinct().Count() == Layouts.Length && Layouts.Any(l => l.Id == Layout)
        && Candidates is { Length: <= 4 }
        && Candidates.All(c => c is not null && c.Id != Guid.Empty && LabelsValid(c.Application, c.Title))
        && Candidates.Select(c => c.Id).Distinct().Count() == Candidates.Length
        && CandidatePages is >= 0 and <= 32 && CandidatePage >= 0 && CandidatePage <= Math.Max(0, CandidatePages - 1)
        && (Monitors is null || Monitors.Length <= 4
            && Monitors.All(m => m is { Id: var id, Info.IsValid: true } && id != Guid.Empty)
            && Monitors.Select(m => m.Id).Distinct().Count() == Monitors.Length)
        && MonitorPages is >= 0 and <= 16 && MonitorPage >= 0 && MonitorPage <= Math.Max(0, MonitorPages - 1)
        && (MonitorConsent is null || MonitorConsent.Id != Guid.Empty && MonitorConsent.Info?.IsValid == true)
        && Panels is { Length: <= 4 } && Panels.Length <= Options!.MaxPanels
        && Panels.All(p => p is not null && p.Id != Guid.Empty && LabelsValid(p.Application, p.Title)
            && Enum.IsDefined(p.Quality) && p.Placement?.IsValid == true && p.Report.IsValid
            && ValidSource(p)
            && (p.Capture is null || p.Visible && p.Capture.IsValid && p.Capture.Quality == p.Quality
                && (p.Capture.Interaction is null || p.Id == Selected)))
        && Panels.Select(p => p.Id).Distinct().Count() == Panels.Length
        && Panels.Where(p => p.Capture is not null).Select(p => p.Capture!.Id).Distinct().Count() == Panels.Count(p => p.Capture is not null)
        && (Selected is null || Panels.Any(p => p.Id == Selected))
        && (Notice is null || DesktopWorkspaceCommand.IsLabel(Notice, 140));

    private static bool ValidSource(DesktopWorkspacePanel panel) => panel.Source switch
    {
        DesktopSourceKind.Application => panel.Monitor is null && panel.Capture?.Monitor is null
            && (panel.Report.State != DesktopCaptureState.Viewing || DesktopReport.FitsWindowSource(panel.Report.SourceWidth, panel.Report.SourceHeight)),
        DesktopSourceKind.Monitor => (panel.Monitor is null || panel.Monitor.IsValid)
            && (panel.Capture is null || panel.Capture.Monitor is { } key && panel.Monitor is { } description && key.Matches(description)),
        _ => false
    };

    private static bool LabelsValid(string? app, string? title) =>
        DesktopWorkspaceCommand.IsLabel(app, 48) && DesktopWorkspaceCommand.IsLabel(title, 96);
}

public sealed record DesktopWorkspaceRequest(Guid Runtime, DesktopReport[] Reports, DesktopWorkspaceCommand? Command = null,
    bool Pressure = false)
{
    [JsonIgnore]
    public bool IsValid => Runtime != Guid.Empty && Reports is { Length: <= 4 }
        && Reports.All(r => r.IsValid && r.Grant != Guid.Empty)
        && Reports.Select(r => r.Grant).Distinct().Count() == Reports.Length
        && (Command is null || Command.IsValid && !Command.LocalOnly);
}

public static partial class DashboardWire
{
    private const string Workspace = Request + "workspace ";
    private static readonly JsonSerializerOptions WorkspaceJson = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 6,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static string WriteWorkspaceRequest(DesktopWorkspaceRequest request)
    {
        if (!request.IsValid)
            throw new ArgumentException("Invalid Desktop workspace request.", nameof(request));
        var reports = string.Join(';', request.Reports.Select(r =>
            FormattableString.Invariant($"{r.Grant:N},{(int)r.State},{r.SourceWidth},{r.SourceHeight},{r.FpsTenths},{r.TextureMiB}")));
        var operation = request.Command is { } command ? Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(command, WorkspaceJson)) : "-";
        return $"{Workspace}{request.Runtime:N} {(reports.Length == 0 ? "-" : reports)} {operation} {(request.Pressure ? 1 : 0)}";
    }

    public static DesktopWorkspaceRequest? ReadWorkspaceRequest(string command)
    {
        if (!command.StartsWith(Workspace, StringComparison.Ordinal) || command.Length > 850)
            return null;
        var parts = command[Workspace.Length..].Split(' ');
        if (parts.Length != 4 || !ReadId(parts[0], out var runtime) || parts[3] is not ("0" or "1"))
            return null;

        var rows = parts[1] == "-" ? [] : parts[1].Split(';');
        if (rows.Length > 4)
            return null;
        var reports = new DesktopReport[rows.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            var fields = rows[i].Split(',');
            if (fields.Length != 6 || !ReadId(fields[0], out var grant) || !ReadNumber(fields[1], out var state)
                || !ReadNumber(fields[2], out var width) || !ReadNumber(fields[3], out var height)
                || !ReadNumber(fields[4], out var rate) || !ReadNumber(fields[5], out var memory))
                return null;
            reports[i] = new(grant, (DesktopCaptureState)state, width, height, rate, memory);
        }
        DesktopWorkspaceCommand? action = null;
        if (parts[2] != "-")
        {
            if (parts[2].Length is 0 or > 480 || parts[2].Any(char.IsWhiteSpace))
                return null;
            try { action = JsonSerializer.Deserialize<DesktopWorkspaceCommand>(Convert.FromBase64String(parts[2]), WorkspaceJson); }
            catch (Exception ex) when (ex is FormatException or JsonException) { return null; }
            if (action is null)
                return null;
        }
        var request = new DesktopWorkspaceRequest(runtime, reports, action, parts[3] == "1");
        return request.IsValid ? request : null;
    }
}
