using MetaQuestTrayTool.Bridge.Client;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Security;

namespace MetaQuestTrayTool.Services.Bridge;

/// <summary>One line in Bridge Control's operation list.</summary>
public sealed record BridgeCapabilityRow(string Title, string Detail, string Reason);

/// <summary>Text for Bridge Control, kept out of the window so it can be tested without WPF.</summary>
public static class BridgeControlText
{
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
