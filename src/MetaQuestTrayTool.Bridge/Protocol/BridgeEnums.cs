namespace MetaQuestTrayTool.Bridge.Protocol;

/// <summary>
/// The complete operation allowlist. Numeric values are part of the wire contract only through their names (the
/// serializer refuses integers for enums). There is no generic "execute", no path, key, service-name or command
/// parameter anywhere in the protocol, and an operation not listed here cannot be expressed.
/// </summary>
public enum BridgeOperation
{
    /// <summary>Backend identity, privilege, protocol and safety state. Read-only.</summary>
    QueryBackendStatus = 1,

    /// <summary>Every operation and approved setting with its current availability and reason. Read-only.</summary>
    QueryCapabilities = 2,

    /// <summary>OVRService (fixed name) status, boot policy and restart guard answer. Read-only.</summary>
    QueryServiceStatus = 3,

    /// <summary>OpenXR active runtime, Link registry read-back and PCVR session state. Read-only.</summary>
    QueryRuntimeConfiguration = 4,

    /// <summary>Reads one setting from <see cref="ApprovedSetting"/>. Read-only.</summary>
    ReadApprovedSetting = 5,

    /// <summary>Writes one writable setting from <see cref="ApprovedSetting"/> to one allowlisted value, then reads it back.</summary>
    ApplyApprovedSetting = 6,

    /// <summary>Explicit, confirmed restart of OVRService through the tray's existing restart guard.</summary>
    RestartRuntimeService = 7,

    /// <summary>Recalls the recorded outcome of an earlier request by its identifier (after a timeout or a lost reply).</summary>
    QueryOperationResult = 8,

    /// <summary>Starts OVRService (fixed name) when it is stopped. Protocol 2.</summary>
    StartRuntimeService = 9,

    /// <summary>Explicit, confirmed stop of OVRService through the tray's restart guard and cooldown. Protocol 2.</summary>
    StopRuntimeService = 10
}

/// <summary>Typed outcome of a request. Clients must never infer success from delivery; only <see cref="Success"/> is success.</summary>
public enum BridgeStatus
{
    Success = 1,
    UnsupportedOperation,
    InvalidRequest,
    Unauthorized,
    IncompatibleProtocol,
    BackendUnavailable,
    AdministratorRequired,
    ChangesNotAllowed,
    ConfirmationRequired,
    BlockedActivePcvr,
    BlockedObserveOnly,
    BlockedProfileActive,
    Busy,
    NotAvailable,
    Timeout,
    Cancelled,
    InternalError,
    VerificationFailed,
    DuplicateRequest,
    MessageTooLarge,
    EndpointUntrusted
}

/// <summary>What an operation does to the system, so a client can decide how to present it.</summary>
public enum BridgeOperationKind
{
    /// <summary>Changes nothing.</summary>
    Read = 1,

    /// <summary>Changes a persistent setting; not expected to interrupt a session (still refused during one when it could).</summary>
    Configuration,

    /// <summary>Can interrupt a running VR session or application; needs explicit confirmation.</summary>
    Disruptive
}

/// <summary>Privilege the backend itself needs to perform an operation.</summary>
public enum BridgePrivilege
{
    /// <summary>No special rights.</summary>
    None = 1,

    /// <summary>
    /// Must run as the interactive Windows user (HKCU, per-user files). The backend only serves clients of its own
    /// user, so these act on the right profile; they still go through the backend because it owns the configuration.
    /// </summary>
    InteractiveUser,

    /// <summary>Needs an elevated backend (HKLM, service control).</summary>
    Administrator
}

/// <summary>Settings a client may name. Anything else cannot be expressed.</summary>
public enum ApprovedSetting
{
    /// <summary>HKLM Khronos OpenXR ActiveRuntime, by runtime kind only ("Meta" or "SteamVR"; never a path). Writable.</summary>
    OpenXrActiveRuntime = 1,

    /// <summary>The tray's saved preferred OpenXR runtime. Read-only (changed together with the active runtime).</summary>
    OpenXrPreferredRuntime,

    /// <summary>Troubleshooting Mode — Observe Only. Read-only through the bridge.</summary>
    ObserveOnly,

    /// <summary>Selected update channel. Read-only through the bridge (a prerelease opt-in needs the desktop confirmation).</summary>
    UpdateChannel,

    /// <summary>Meta Link encoding values stored in HKCU, as a description. Read-only through the bridge in this stage.</summary>
    LinkStoredSettings,

    /// <summary>OVRService startup type: "Automatic" or "Manual". Writable, with confirmation. Protocol 2.</summary>
    OvrServiceStartup,

    /// <summary>Meta's PreventDashLaunch (Air Link → SteamVR): "On" or "Off". Writable, with confirmation. Protocol 2.</summary>
    PreventDashLaunch,

    /// <summary>Meta's CoreChannel (PC software update channel). Read-only: changing it can move Meta's software to another channel.</summary>
    CoreChannel
}

/// <summary>Why an operation is or is not available right now (advisory; every request is checked again when it runs).</summary>
public enum BridgeAvailability
{
    Available = 1,
    AdministratorRequired,
    ChangesNotAllowed,
    BlockedObserveOnly,
    BlockedActivePcvr,
    BlockedProfileActive,
    Busy,
    NotAvailable
}
