using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Security;

namespace MetaQuestTrayTool.Bridge.Server;

public enum BridgeLogLevel
{
    Info,
    Warning,
    Error
}

/// <summary>
/// One diagnostic event. Never contains payloads, tokens or account names. Request events carry the operation,
/// status and whether a change was executed, so the host can log every change but summarize routine reads.
/// </summary>
public sealed record BridgeLogEntry(BridgeLogLevel Level, string Category, string Message)
{
    public BridgeOperation? Operation { get; init; }
    public BridgeStatus? Status { get; init; }
    public bool Executed { get; init; }
    public bool Mutating { get; init; }
}

/// <summary>
/// The backend's live safety state, read by the server for every mutating request immediately before it runs, never
/// from the state a client saw when it rendered a button.
/// </summary>
public sealed record BridgePolicyState
{
    /// <summary>The owner allowed unelevated clients to make changes.</summary>
    public required bool ChangesAllowed { get; init; }

    /// <summary>Troubleshooting Mode — Observe Only is on.</summary>
    public required bool ObserveOnly { get; init; }

    /// <summary>The backend process is elevated.</summary>
    public required bool BackendElevated { get; init; }
}

/// <summary>Who sent the request and what it is, for handlers and the audit log.</summary>
public sealed record BridgeCallContext
{
    public required Guid RequestId { get; init; }
    public required BridgeOperationDescriptor Descriptor { get; init; }
    public required BridgeTokenIdentity Client { get; init; }
    public int ClientProcessId { get; init; }
    public string ClientName { get; init; } = string.Empty;

    /// <summary>Protocol version of this connection; replies must not use anything newer.</summary>
    public int ProtocolVersion { get; init; } = BridgeProtocol.CurrentVersion;
}

/// <summary>A handler's outcome. Success requires a payload of the catalog's response type.</summary>
public sealed record BridgeResult<T> where T : class
{
    public required BridgeStatus Status { get; init; }
    public string Message { get; init; } = string.Empty;
    public bool Executed { get; init; }
    public T? Payload { get; init; }

    public static BridgeResult<T> Ok(T payload, string message = "", bool executed = false) =>
        new() { Status = BridgeStatus.Success, Payload = payload, Message = message, Executed = executed };

    public static BridgeResult<T> Fail(BridgeStatus status, string message, bool executed = false, T? payload = null) =>
        new() { Status = status, Message = message, Executed = executed, Payload = payload };
}

/// <summary>Requests that carry the person's confirmation.</summary>
internal static class BridgeConfirmation
{
    public static bool IsConfirmed(object request) => request switch
    {
        RestartRuntimeServiceRequest restart => restart.Confirmed,
        StopRuntimeServiceRequest stop => stop.Confirmed,
        ApplySettingRequest apply => apply.Confirmed,
        _ => false
    };

    /// <summary>The operation itself or, for a setting change, that setting needs confirmation.</summary>
    public static bool IsRequired(BridgeOperationDescriptor descriptor, object request) =>
        descriptor.RequiresConfirmation
        || (request is ApplySettingRequest apply && ApprovedSettingCatalog.RequiresConfirmation(apply.Setting));
}

public sealed class BridgeServerOptions
{
    public string PipeName { get; init; } = BridgeProtocol.PipeName;
    public int Instances { get; init; } = BridgeProtocol.ServerInstances;

    /// <summary>Advisory filter on the client's executable (see <see cref="BridgeClientRejection.ImageNotAllowed"/>).</summary>
    public required Func<string?, bool> ClientImageAllowed { get; init; }

    /// <summary>Read for every mutating request.</summary>
    public required Func<BridgePolicyState> Policy { get; init; }

    public Action<BridgeLogEntry>? Log { get; init; }
    public TimeSpan RequestReadTimeout { get; init; } = BridgeProtocol.RequestReadTimeout;
    public TimeSpan ResponseWriteTimeout { get; init; } = BridgeProtocol.ResponseWriteTimeout;

    /// <summary>Overrides the catalog budgets (tests).</summary>
    public Func<BridgeOperationDescriptor, TimeSpan>? ExecutionBudget { get; init; }

    /// <summary>The backend identity (tests may supply one; production reads the process token).</summary>
    public BridgeTokenIdentity? BackendIdentity { get; init; }

    public Func<DateTimeOffset>? UtcNow { get; init; }
}

/// <summary>Counters for the support report.</summary>
public sealed record BridgeServerSnapshot
{
    public required bool Listening { get; init; }
    public required string Layout { get; init; }
    public required int Instances { get; init; }
    public required long ConnectionsAccepted { get; init; }
    public required long ConnectionsRejected { get; init; }
    public required IReadOnlyDictionary<string, long> Rejections { get; init; }
    public required IReadOnlyDictionary<string, long> Outcomes { get; init; }
    public string? LastError { get; init; }
    public DateTimeOffset? StartedUtc { get; init; }
}
