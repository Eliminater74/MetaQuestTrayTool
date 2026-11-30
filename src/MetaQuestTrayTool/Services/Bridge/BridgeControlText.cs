using MetaQuestTrayTool.Bridge.Client;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Security;

namespace MetaQuestTrayTool.Services.Bridge;

/// <summary>One line in Bridge Control's operation list.</summary>
public sealed record BridgeCapabilityRow(string Title, string Detail, string Reason);

/// <summary>Text for Bridge Control, kept out of the window so it can be tested without WPF.</summary>
public static class BridgeControlText
{
    public const string OpenXrMeta = "openxr-meta";
    public const string OpenXrSteamVr = "openxr-steamvr";
    public const string ServiceStart = "service-start";
    public const string ServiceStop = "service-stop";
    public const string ServiceRestart = "service-restart";
    public const string StartupAutomatic = "startup-automatic";
    public const string StartupManual = "startup-manual";
    public const string PreventDashOn = "preventdash-on";
    public const string PreventDashOff = "preventdash-off";

    private static readonly (string Key, string Label)[] ControlLabels =
    [
        (OpenXrMeta, "OpenXR → Meta"), (OpenXrSteamVr, "OpenXR → SteamVR"), (ServiceStart, "Start OVRService"),
        (ServiceStop, "Stop OVRService"), (ServiceRestart, "Restart OVRService"), (StartupAutomatic, "Startup: Automatic"),
        (StartupManual, "Startup: Manual"), (PreventDashOn, "PreventDashLaunch: On"), (PreventDashOff, "PreventDashLaunch: Off")
    ];

    /// <summary>Whether each Bridge Control button may be offered now and the tray's reason (from the snapshot only).</summary>
    public static Dictionary<string, (bool Allowed, string Reason)> Availability(BridgeSnapshot snapshot)
    {
        var current = snapshot.Runtime;
        var service = snapshot.Service;
        (bool, string) Unless((bool Allowed, string Reason) state, bool already, string alreadyText) =>
            state.Allowed && already ? (false, alreadyText) : state;

        return new Dictionary<string, (bool, string)>(StringComparer.Ordinal)
        {
            [OpenXrMeta] = Unless(snapshot.CanChange(ApprovedSetting.OpenXrActiveRuntime, ApprovedSettingCatalog.OpenXrMeta),
                current?.OpenXrActiveRuntime == ApprovedSettingCatalog.OpenXrMeta, "Meta is already the active OpenXR runtime."),
            [OpenXrSteamVr] = Unless(snapshot.CanChange(ApprovedSetting.OpenXrActiveRuntime, ApprovedSettingCatalog.OpenXrSteamVr),
                current?.OpenXrActiveRuntime == ApprovedSettingCatalog.OpenXrSteamVr, "SteamVR is already the active OpenXR runtime."),
            [ServiceStart] = Unless(snapshot.CanRequest(BridgeOperation.StartRuntimeService),
                service?.Status.Equals("Running", StringComparison.OrdinalIgnoreCase) == true, "OVRService is already running."),
            [ServiceStop] = Unless(snapshot.CanRequest(BridgeOperation.StopRuntimeService),
                service is not null && !service.Status.Equals("Running", StringComparison.OrdinalIgnoreCase), "OVRService is not running."),
            [ServiceRestart] = snapshot.CanRequest(BridgeOperation.RestartRuntimeService),
            [StartupAutomatic] = snapshot.CanChange(ApprovedSetting.OvrServiceStartup, ApprovedSettingCatalog.StartupAutomatic),
            [StartupManual] = snapshot.CanChange(ApprovedSetting.OvrServiceStartup, ApprovedSettingCatalog.StartupManual),
            [PreventDashOn] = snapshot.CanChange(ApprovedSetting.PreventDashLaunch, ApprovedSettingCatalog.On),
            [PreventDashOff] = snapshot.CanChange(ApprovedSetting.PreventDashLaunch, ApprovedSettingCatalog.Off)
        };
    }

    /// <summary>One line per unavailable control, grouped by reason, so a person sees why buttons are disabled.</summary>
    public static string DescribeRestrictions(IReadOnlyDictionary<string, (bool Allowed, string Reason)> availability)
    {
        if (availability.Count == 0)
        {
            return "Changes are unavailable until the tray is connected.";
        }

        var lines = ControlLabels
            .Where(c => availability.TryGetValue(c.Key, out var state) && !state.Allowed)
            .GroupBy(c => availability[c.Key].Reason, StringComparer.Ordinal)
            .Select(group => $"{string.Join(", ", group.Select(c => c.Label))}: {group.Key}")
            .ToList();
        return lines.Count == 0 ? "All approved changes are available now." : "Unavailable now — " + string.Join(Environment.NewLine + "Unavailable now — ", lines);
    }

    public static string DescribeClient(BridgeTokenIdentity self, int processId) =>
        $"Process {processId}, {self.IntegrityLevel} integrity, {(self.Elevated ? "ELEVATED (this demonstration is meant to run unelevated)" : "not elevated")}, "
        + $"Windows session {self.SessionId}.";

    public static string DescribeState(BridgeConnectionState state, string trustReason, BridgeStatus status, string message) => state switch
    {
        BridgeConnectionState.Connected => "Connected — " + trustReason + ".",
        BridgeConnectionState.AuthorizationRequired => "Connected, but the tray is not elevated — " + trustReason + ". Privileged operations need the tray to run as Administrator.",
        BridgeConnectionState.Starting => "Tray starting or bridge turned off — " + message,
        BridgeConnectionState.Unavailable => "Backend unavailable — " + message,
        BridgeConnectionState.Incompatible => "Incompatible backend — " + message,
        BridgeConnectionState.Disconnected => "Disconnected — " + message,
        BridgeConnectionState.Untrusted => "Untrusted endpoint — " + message,
        BridgeConnectionState.Refused => "Refused by the tray — " + message,
        _ => $"{status} — {message}"
    };

    public static string DescribeBackend(BackendStatusResponse status) =>
        $"Meta Quest Tray Tool {status.ProductVersion}, protocol {status.MinimumProtocolVersion}-{status.ProtocolVersion}, process {status.ProcessId}, "
        + $"session {status.SessionId}, {status.IntegrityLevel} integrity, {(status.Elevated ? "elevated" : "not elevated")}.\n"
        + $"Changes from unelevated clients: {(status.ChangesAllowed ? "allowed" : "off")}. Observe Only: {(status.ObserveOnly ? "on" : "off")}. "
        + $"Game profile: {(status.PersonalProfileActive ? status.PersonalProfileName ?? "active" : "none")}. "
        + $"PCVR session: {(status.PcvrSessionActive ? status.PcvrSessionKind : "none")}. Up {TimeSpan.FromSeconds(status.UptimeSeconds):hh\\:mm\\:ss}.";

    public static IReadOnlyList<BridgeCapabilityRow> Rows(CapabilitiesResponse capabilities)
    {
        var rows = capabilities.Operations.Select(op => new BridgeCapabilityRow(
            op.Operation.ToString(),
            $"  {op.Kind} · needs {Describe(op.Privilege)} · {Describe(op.Availability)}{(op.RequiresConfirmation ? " · asks for confirmation" : string.Empty)}",
            string.IsNullOrWhiteSpace(op.Reason) ? op.Description : op.Reason)).ToList();
        rows.AddRange(capabilities.Settings.Select(setting => new BridgeCapabilityRow(
            "Setting " + setting.Setting,
            $"  {(setting.Writable ? "writable: " + string.Join(" / ", setting.AllowedValues) : "read-only")} · needs {Describe(setting.Privilege)} · {Describe(setting.Availability)}",
            setting.Reason)));
        return rows;
    }

    public static string DescribeService(ServiceStatusResponse service) =>
        $"{service.ServiceName}: {(service.Exists ? service.Status : "not installed")}. {service.BootStartMode}. "
        + $"{(service.MutationInProgress ? "A service operation is running. " : string.Empty)}Restart: {Describe(service.RestartAvailability)} — {service.RestartMessage}";

    public static string DescribeRuntime(RuntimeConfigurationResponse runtime) =>
        $"OpenXR active runtime: {runtime.OpenXrActiveRuntime} (32-bit: {runtime.OpenXrActiveRuntime32}); saved preference: {runtime.OpenXrPreferredRuntime}; "
        + $"installed: Meta {(runtime.MetaOpenXrAvailable ? "yes" : "no")}, SteamVR {(runtime.SteamVrOpenXrAvailable ? "yes" : "no")}.\n"
        + $"Stored Link values (HKCU): {runtime.LinkStoredSettings}. PCVR session: {(runtime.PcvrSessionActive ? runtime.PcvrSessionKind : "none")}.";

    public static string DescribeResult<T>(BridgeCallResult<T> result, string? detail) where T : class
    {
        var verdict = result.Status == BridgeStatus.Success
            ? "verified by the tray"
            : result.Executed ? "started, NOT verified" : "not changed";
        return $"  {result.Status} ({verdict}) in {result.RoundTripMilliseconds} ms. {result.Message}"
               + (detail is null ? string.Empty : $" [{detail}]");
    }

    public static string Describe(BridgePrivilege privilege) => privilege switch
    {
        BridgePrivilege.Administrator => "Administrator",
        BridgePrivilege.InteractiveUser => "this user",
        _ => "no special rights"
    };

    public static string Describe(BridgeAvailability availability) => availability switch
    {
        BridgeAvailability.Available => "available",
        BridgeAvailability.AdministratorRequired => "needs an elevated tray",
        BridgeAvailability.ChangesNotAllowed => "changes turned off",
        BridgeAvailability.BlockedObserveOnly => "blocked by Observe Only",
        BridgeAvailability.BlockedActivePcvr => "blocked by the PCVR session",
        BridgeAvailability.BlockedProfileActive => "blocked by a game profile",
        BridgeAvailability.Busy => "busy",
        _ => "not available"
    };
}
