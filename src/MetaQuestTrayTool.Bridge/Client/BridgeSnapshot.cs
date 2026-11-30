using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Security;

namespace MetaQuestTrayTool.Bridge.Client;

/// <summary>
/// Everything a menu needs to draw the tray's state at one moment: connection, trust, backend status, capabilities
/// (with the reason for every restriction), OVRService and runtime configuration. Runtime-independent: no WPF,
/// OpenVR, OpenXR or Meta types. A snapshot is advisory; the backend checks every request again when it runs.
/// </summary>
public sealed record BridgeSnapshot
{
    public required DateTimeOffset TakenUtc { get; init; }
    public required BridgeConnectionState State { get; init; }
    public BridgeEndpointTrust? Trust { get; init; }
    public string TrustReason { get; init; } = string.Empty;

    /// <summary>Why the snapshot is incomplete (backend unavailable, refused, incompatible), else empty.</summary>
    public string Problem { get; init; } = string.Empty;

    public BackendStatusResponse? Status { get; init; }
    public CapabilitiesResponse? Capabilities { get; init; }
    public ServiceStatusResponse? Service { get; init; }
    public RuntimeConfigurationResponse? Runtime { get; init; }

    public bool Connected => Status is not null && State is BridgeConnectionState.Connected or BridgeConnectionState.AuthorizationRequired;

    public OperationCapability? Capability(BridgeOperation operation) =>
        Capabilities?.Operations.FirstOrDefault(c => c.Operation == operation);

    public SettingCapability? Setting(ApprovedSetting setting) =>
        Capabilities?.Settings.FirstOrDefault(c => c.Setting == setting);

    /// <summary>
    /// Whether a client should offer <paramref name="operation"/> now, and if not, a sentence it can show. Changes also
    /// need an endpoint proven elevated (a default client will not send them to anything else).
    /// </summary>
    public (bool Allowed, string Reason) CanRequest(BridgeOperation operation)
    {
        if (!Connected)
        {
            return (false, string.IsNullOrWhiteSpace(Problem) ? "The tray is not connected." : Problem);
        }

        if (Capability(operation) is not { } capability)
        {
            return (false, "This tray does not offer that operation (it uses an older protocol).");
        }

        if (BridgeOperationCatalog.TryGet(operation, out var descriptor) && descriptor.Mutates && Trust != BridgeEndpointTrust.ElevatedBackend)
        {
            return (false, "The tray is not running as Administrator, so changes are not sent.");
        }

        return capability.Availability == BridgeAvailability.Available
            ? (true, capability.Reason)
            : (false, string.IsNullOrWhiteSpace(capability.Reason) ? capability.Availability.ToString() : capability.Reason);
    }

    /// <summary>Whether <paramref name="setting"/> can be set to <paramref name="value"/> now, and if not, why.</summary>
    public (bool Allowed, string Reason) CanChange(ApprovedSetting setting, string value)
    {
        var (operationAllowed, operationReason) = CanRequest(BridgeOperation.ApplyApprovedSetting);
        if (!operationAllowed)
        {
            return (false, operationReason);
        }

        if (Setting(setting) is not { } capability)
        {
            return (false, "This tray does not offer that setting (it uses an older protocol).");
        }

        if (!capability.Writable || !capability.AllowedValues.Contains(value, StringComparer.Ordinal))
        {
            return (false, "That value cannot be set through the bridge.");
        }

        return capability.Availability == BridgeAvailability.Available
            ? (true, capability.Reason)
            : (false, string.IsNullOrWhiteSpace(capability.Reason) ? capability.Availability.ToString() : capability.Reason);
    }

    /// <summary>Whether a change needs the person's confirmation before the client sends it.</summary>
    public static bool NeedsConfirmation(BridgeOperation operation, ApprovedSetting? setting = null) =>
        (BridgeOperationCatalog.TryGet(operation, out var descriptor) && descriptor.RequiresConfirmation)
        || (setting is { } named && ApprovedSettingCatalog.RequiresConfirmation(named));
}
