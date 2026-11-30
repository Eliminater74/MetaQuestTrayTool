namespace MetaQuestTrayTool.Bridge.Protocol;

/// <summary>Everything the backend needs to know about an operation before it runs, fixed at compile time.</summary>
public sealed record BridgeOperationDescriptor
{
    public required BridgeOperation Operation { get; init; }
    public required BridgeOperationKind Kind { get; init; }
    public required BridgePrivilege Privilege { get; init; }
    public required Type RequestType { get; init; }
    public required Type ResponseType { get; init; }

    /// <summary>The request must carry the person's confirmation.</summary>
    public bool RequiresConfirmation { get; init; }

    /// <summary>Refused unless the owner turned on "Allow changes from unelevated clients".</summary>
    public bool RequiresChangesAllowed { get; init; }

    /// <summary>
    /// Refused while Troubleshooting Mode — Observe Only is on. The backend cannot tell whether a bridge request came
    /// from a person or from another program of the same user, so the bridge never makes changes in that mode.
    /// </summary>
    public bool BlockedByObserveOnly { get; init; }

    /// <summary>Safe to repeat. A non-idempotent request is never executed twice for the same request identifier.</summary>
    public bool Idempotent { get; init; }

    /// <summary>How long the backend waits for the operation before it answers <see cref="BridgeStatus.Timeout"/>.</summary>
    public required TimeSpan ExecutionBudget { get; init; }

    public string Description { get; init; } = string.Empty;

    /// <summary>Protocol version that added the operation; older connections neither see nor may use it.</summary>
    public int IntroducedIn { get; init; } = 1;

    public bool Mutates => Kind != BridgeOperationKind.Read;
}

/// <summary>
/// The operation allowlist with request/response types, privileges and policies. The backend refuses any operation
/// that is not here or that has no registered handler, and a handler can only be registered with exactly these types.
/// </summary>
public static class BridgeOperationCatalog
{
    private static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(10);

    public static IReadOnlyDictionary<BridgeOperation, BridgeOperationDescriptor> All { get; } =
        new Dictionary<BridgeOperation, BridgeOperationDescriptor>
        {
            [BridgeOperation.QueryBackendStatus] = Read(BridgeOperation.QueryBackendStatus, typeof(EmptyRequest), typeof(BackendStatusResponse),
                "Backend version, privilege, protocol and safety state."),
            [BridgeOperation.QueryCapabilities] = Read(BridgeOperation.QueryCapabilities, typeof(EmptyRequest), typeof(CapabilitiesResponse),
                "Every operation and approved setting with its availability now."),
            [BridgeOperation.QueryServiceStatus] = Read(BridgeOperation.QueryServiceStatus, typeof(EmptyRequest), typeof(ServiceStatusResponse),
                "OVRService status, boot policy and whether a restart is allowed now."),
            [BridgeOperation.QueryRuntimeConfiguration] = Read(BridgeOperation.QueryRuntimeConfiguration, typeof(EmptyRequest), typeof(RuntimeConfigurationResponse),
                "OpenXR active runtime, stored Link values and the PCVR session state."),
            [BridgeOperation.ReadApprovedSetting] = Read(BridgeOperation.ReadApprovedSetting, typeof(ReadSettingRequest), typeof(ReadSettingResponse),
                "Reads one approved setting."),
            [BridgeOperation.QueryOperationResult] = Read(BridgeOperation.QueryOperationResult, typeof(OperationResultRequest), typeof(OperationResultResponse),
                "Recalls the outcome of an earlier request."),
            [BridgeOperation.ApplyApprovedSetting] = new()
            {
                Operation = BridgeOperation.ApplyApprovedSetting,
                Kind = BridgeOperationKind.Configuration,
                Privilege = BridgePrivilege.Administrator,
                RequestType = typeof(ApplySettingRequest),
                ResponseType = typeof(ApplySettingResponse),
                RequiresChangesAllowed = true,
                BlockedByObserveOnly = true,
                Idempotent = true,
                ExecutionBudget = TimeSpan.FromSeconds(20),
                Description = "Sets one approved machine-wide setting (OpenXR runtime, OVRService startup type, PreventDashLaunch) and reads it back."
            },
            [BridgeOperation.RestartRuntimeService] = new()
            {
                Operation = BridgeOperation.RestartRuntimeService,
                Kind = BridgeOperationKind.Disruptive,
                Privilege = BridgePrivilege.Administrator,
                RequestType = typeof(RestartRuntimeServiceRequest),
                ResponseType = typeof(RestartRuntimeServiceResponse),
                RequiresConfirmation = true,
                RequiresChangesAllowed = true,
                BlockedByObserveOnly = true,
                Idempotent = false,
                ExecutionBudget = TimeSpan.FromSeconds(120),
                Description = "Restarts OVRService when no VR session or game profile is active, then verifies the Link registry."
            },
            [BridgeOperation.StartRuntimeService] = new()
            {
                Operation = BridgeOperation.StartRuntimeService,
                IntroducedIn = 2,
                Kind = BridgeOperationKind.Configuration,
                Privilege = BridgePrivilege.Administrator,
                RequestType = typeof(EmptyRequest),
                ResponseType = typeof(RuntimeServiceControlResponse),
                RequiresChangesAllowed = true,
                BlockedByObserveOnly = true,
                Idempotent = true,
                ExecutionBudget = TimeSpan.FromSeconds(45),
                Description = "Starts OVRService when it is stopped and reads its status back."
            },
            [BridgeOperation.StopRuntimeService] = new()
            {
                Operation = BridgeOperation.StopRuntimeService,
                IntroducedIn = 2,
                Kind = BridgeOperationKind.Disruptive,
                Privilege = BridgePrivilege.Administrator,
                RequestType = typeof(StopRuntimeServiceRequest),
                ResponseType = typeof(RuntimeServiceControlResponse),
                RequiresConfirmation = true,
                RequiresChangesAllowed = true,
                BlockedByObserveOnly = true,
                Idempotent = false,
                ExecutionBudget = TimeSpan.FromSeconds(45),
                Description = "Stops OVRService when no VR session or game profile is active and reads its status back."
            }
        };

    public static bool TryGet(BridgeOperation operation, out BridgeOperationDescriptor descriptor) =>
        All.TryGetValue(operation, out descriptor!);

    private static BridgeOperationDescriptor Read(BridgeOperation operation, Type request, Type response, string description) => new()
    {
        Operation = operation,
        Kind = BridgeOperationKind.Read,
        Privilege = BridgePrivilege.None,
        RequestType = request,
        ResponseType = response,
        Idempotent = true,
        ExecutionBudget = ReadBudget,
        Description = description
    };
}

/// <summary>The approved settings and the exact values each writable one accepts.</summary>
public static class ApprovedSettingCatalog
{
    public const string OpenXrMeta = "Meta";
    public const string OpenXrSteamVr = "SteamVR";
    public const string StartupAutomatic = "Automatic";
    public const string StartupManual = "Manual";
    public const string On = "On";
    public const string Off = "Off";

    public static IReadOnlyList<string> AllowedValues(ApprovedSetting setting) => setting switch
    {
        ApprovedSetting.OpenXrActiveRuntime => [OpenXrMeta, OpenXrSteamVr],
        ApprovedSetting.OvrServiceStartup => [StartupAutomatic, StartupManual],
        ApprovedSetting.PreventDashLaunch => [On, Off],
        _ => []
    };

    /// <summary>Protocol version that added the setting.</summary>
    public static int IntroducedIn(ApprovedSetting setting) =>
        setting is ApprovedSetting.OvrServiceStartup or ApprovedSetting.PreventDashLaunch or ApprovedSetting.CoreChannel ? 2 : 1;

    public static bool IsWritable(ApprovedSetting setting) =>
        setting is ApprovedSetting.OpenXrActiveRuntime or ApprovedSetting.OvrServiceStartup or ApprovedSetting.PreventDashLaunch;

    /// <summary>
    /// Writable settings whose change needs the person's confirmation in the client: the OVRService startup type
    /// (Manual means OVRService no longer starts with Windows) and PreventDashLaunch (enabling it during Meta Link
    /// starts SteamVR, and may set CoreChannel to NO_UPDATES when the owner chose that on the desktop).
    /// </summary>
    public static bool RequiresConfirmation(ApprovedSetting setting) =>
        setting is ApprovedSetting.OvrServiceStartup or ApprovedSetting.PreventDashLaunch;

    public static BridgePrivilege Privilege(ApprovedSetting setting) => setting switch
    {
        ApprovedSetting.OpenXrActiveRuntime or ApprovedSetting.OvrServiceStartup or ApprovedSetting.PreventDashLaunch => BridgePrivilege.Administrator,
        ApprovedSetting.LinkStoredSettings => BridgePrivilege.InteractiveUser,
        _ => BridgePrivilege.None
    };

    /// <summary>Exact, case-sensitive match against the allowlist: no trimming, no parsing, no paths.</summary>
    public static bool IsAllowedValue(ApprovedSetting setting, string? value) =>
        value is not null && AllowedValues(setting).Contains(value, StringComparer.Ordinal);
}
