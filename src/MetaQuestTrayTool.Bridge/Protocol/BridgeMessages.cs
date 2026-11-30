using System.Text.Json;

namespace MetaQuestTrayTool.Bridge.Protocol;

/// <summary>
/// One request. The backend deserializes <see cref="Payload"/> into the request type its own catalog lists for
/// <see cref="Operation"/>; the client never names a type. <see cref="ClientName"/> is shown in logs only and never
/// affects authorization: identity comes from the Windows token of the connection.
/// </summary>
public sealed record BridgeRequest
{
    public required int ProtocolVersion { get; init; }
    public required Guid RequestId { get; init; }
    public required BridgeOperation Operation { get; init; }
    public JsonElement? Payload { get; init; }
    public string? ClientName { get; init; }
}

/// <summary>
/// One response. <see cref="Executed"/> is true only when the backend performed (or began) a change; a delivered or
/// accepted request is not a completed one, and only <see cref="BridgeStatus.Success"/> means the change was verified.
/// </summary>
public sealed record BridgeResponse
{
    public required int ProtocolVersion { get; init; }
    public required Guid RequestId { get; init; }
    public BridgeOperation? Operation { get; init; }
    public required BridgeStatus Status { get; init; }
    public string Message { get; init; } = string.Empty;
    public bool Executed { get; init; }
    public JsonElement? Payload { get; init; }
    public long DurationMilliseconds { get; init; }
}

/// <summary>Payload for operations that take no parameters.</summary>
public sealed record EmptyRequest;

public sealed record BackendStatusResponse
{
    public required string ProductVersion { get; init; }
    public required int ProtocolVersion { get; init; }
    public required int MinimumProtocolVersion { get; init; }
    public required int ProcessId { get; init; }
    public required int SessionId { get; init; }
    public required bool Elevated { get; init; }
    public required string IntegrityLevel { get; init; }
    public required bool ChangesAllowed { get; init; }
    public required bool ObserveOnly { get; init; }
    public required bool PersonalProfileActive { get; init; }
    public string? PersonalProfileName { get; init; }
    public required bool PcvrSessionActive { get; init; }
    public required string PcvrSessionKind { get; init; }
    public required long UptimeSeconds { get; init; }
    public required DateTimeOffset ServerTimeUtc { get; init; }
}

public sealed record OperationCapability
{
    public required BridgeOperation Operation { get; init; }
    public required BridgeOperationKind Kind { get; init; }
    public required BridgePrivilege Privilege { get; init; }
    public required BridgeAvailability Availability { get; init; }
    public required bool RequiresConfirmation { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
}

public sealed record SettingCapability
{
    public required ApprovedSetting Setting { get; init; }
    public required bool Writable { get; init; }
    public required BridgePrivilege Privilege { get; init; }
    public required BridgeAvailability Availability { get; init; }
    public List<string> AllowedValues { get; init; } = [];
    public string Reason { get; init; } = string.Empty;
}

public sealed record CapabilitiesResponse
{
    public required List<OperationCapability> Operations { get; init; }
    public required List<SettingCapability> Settings { get; init; }
}

public sealed record ServiceStatusResponse
{
    public required string ServiceName { get; init; }
    public required bool Exists { get; init; }
    public required string Status { get; init; }
    public required string BootStartMode { get; init; }
    public required bool MutationInProgress { get; init; }
    public required BridgeAvailability RestartAvailability { get; init; }
    public string RestartMessage { get; init; } = string.Empty;
}

public sealed record RuntimeConfigurationResponse
{
    public required string OpenXrActiveRuntime { get; init; }
    public required string OpenXrActiveRuntime32 { get; init; }
    public required bool MetaOpenXrAvailable { get; init; }
    public required bool SteamVrOpenXrAvailable { get; init; }
    public required string OpenXrPreferredRuntime { get; init; }
    public required string LinkStoredSettings { get; init; }
    public required bool LinkStoredReadable { get; init; }
    public required bool PcvrSessionActive { get; init; }
    public required string PcvrSessionKind { get; init; }
}

public sealed record ReadSettingRequest
{
    public required ApprovedSetting Setting { get; init; }
}

public sealed record ReadSettingResponse
{
    public required ApprovedSetting Setting { get; init; }
    public required string Value { get; init; }
    public required string Source { get; init; }
    public required bool Writable { get; init; }
}

public sealed record ApplySettingRequest
{
    public required ApprovedSetting Setting { get; init; }
    public required string Value { get; init; }

    /// <summary>The person confirmed this change in the client's own UI. Required for disruptive changes.</summary>
    public bool Confirmed { get; init; }
}

public sealed record ApplySettingResponse
{
    public required ApprovedSetting Setting { get; init; }
    public required string RequestedValue { get; init; }
    public required string ReadBackValue { get; init; }
    public required bool Verified { get; init; }
}

public sealed record RestartRuntimeServiceRequest
{
    /// <summary>The person confirmed the restart (it disconnects the headset and closes VR apps).</summary>
    public required bool Confirmed { get; init; }
}

public sealed record RestartRuntimeServiceResponse
{
    public required bool Restarted { get; init; }
    public required bool LinkRegistryVerified { get; init; }
    public required string ServiceStatusAfter { get; init; }
}

public sealed record StopRuntimeServiceRequest
{
    /// <summary>The person confirmed the stop (it disconnects the headset and closes VR apps).</summary>
    public required bool Confirmed { get; init; }
}

/// <summary>Result of starting or stopping OVRService, read back after the change.</summary>
public sealed record RuntimeServiceControlResponse
{
    public required string StatusBefore { get; init; }
    public required string StatusAfter { get; init; }

    /// <summary>The service state changed as requested (false when it already was in that state).</summary>
    public required bool Changed { get; init; }
}

public sealed record OperationResultRequest
{
    public required Guid RequestId { get; init; }
}

public sealed record OperationResultResponse
{
    public required bool Known { get; init; }
    public required bool Pending { get; init; }
    public BridgeOperation? Operation { get; init; }
    public BridgeStatus? Status { get; init; }
    public bool Executed { get; init; }
    public string Message { get; init; } = string.Empty;
    public DateTimeOffset? CompletedUtc { get; init; }
}
