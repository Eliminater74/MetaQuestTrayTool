using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Server;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.Bridge;

/// <summary>
/// The tray's bridge operations. The server already enforced client identity, the allowlist, parameter values,
/// "changes allowed", Observe Only, privilege and confirmation; these handlers add the operation-specific safeguards
/// (PCVR session, personal profile, service state), re-read immediately before acting, and report the read-back,
/// never the mere delivery of a request.
/// </summary>
public sealed class PrivilegedBridgeBackend
{
    /// <summary>
    /// Minimum time between OVRService restarts requested through the bridge. Every restart drops the headset, so a
    /// misbehaving or hostile same-user client must not be able to restart the service over and over.
    /// </summary>
    public static readonly TimeSpan RestartCooldown = TimeSpan.FromSeconds(60);

    private readonly IBridgeBackendServices _services;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly DateTimeOffset _startedUtc;
    private readonly object _restartSync = new();
    private DateTimeOffset? _lastRestartUtc;

    public PrivilegedBridgeBackend(IBridgeBackendServices services, Func<DateTimeOffset>? utcNow = null)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _startedUtc = _utcNow();
    }

    /// <summary>The live policy state the server reads before every mutating request.</summary>
    public BridgePolicyState Policy() => new()
    {
        ChangesAllowed = _services.ChangesAllowed,
        ObserveOnly = _services.ObserveOnly,
        BackendElevated = _services.BackendElevated
    };

    public void Register(BridgeServer server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.Register<EmptyRequest, BackendStatusResponse>(BridgeOperation.QueryBackendStatus, (_, _, _) => Task.FromResult(QueryBackendStatus()));
        server.Register<EmptyRequest, CapabilitiesResponse>(BridgeOperation.QueryCapabilities, (_, _, _) => Task.FromResult(QueryCapabilities()));
        server.Register<EmptyRequest, ServiceStatusResponse>(BridgeOperation.QueryServiceStatus, (_, _, _) => Task.FromResult(QueryServiceStatus()));
        server.Register<EmptyRequest, RuntimeConfigurationResponse>(BridgeOperation.QueryRuntimeConfiguration, (_, _, _) => Task.FromResult(QueryRuntimeConfiguration()));
        server.Register<ReadSettingRequest, ReadSettingResponse>(BridgeOperation.ReadApprovedSetting, (request, _, _) => Task.FromResult(ReadSetting(request)));
        server.Register<ApplySettingRequest, ApplySettingResponse>(BridgeOperation.ApplyApprovedSetting, (request, _, _) => Task.FromResult(ApplySetting(request)));
        server.Register<RestartRuntimeServiceRequest, RestartRuntimeServiceResponse>(BridgeOperation.RestartRuntimeService, (request, _, _) => Task.FromResult(RestartRuntimeService(request)));
    }

    internal BridgeResult<BackendStatusResponse> QueryBackendStatus()
    {
        var session = _services.ReadSession();
        var now = _utcNow();
        return BridgeResult<BackendStatusResponse>.Ok(new BackendStatusResponse
        {
            ProductVersion = _services.ProductVersion,
            ProtocolVersion = BridgeProtocol.CurrentVersion,
            MinimumProtocolVersion = BridgeProtocol.MinimumSupportedVersion,
            ProcessId = _services.BackendProcessId,
            SessionId = _services.BackendSessionId,
            Elevated = _services.BackendElevated,
            IntegrityLevel = _services.BackendIntegrityLevel,
            ChangesAllowed = _services.ChangesAllowed,
            ObserveOnly = _services.ObserveOnly,
            PersonalProfileActive = _services.PersonalProfileActive,
            PersonalProfileName = _services.PersonalProfileActive ? _services.PersonalProfileName : null,
            PcvrSessionActive = session.Active,
            PcvrSessionKind = session.Kind,
            UptimeSeconds = (long)Math.Max(0, (now - _startedUtc).TotalSeconds),
            ServerTimeUtc = now
        });
    }

    internal BridgeResult<CapabilitiesResponse> QueryCapabilities()
    {
        var operations = new List<OperationCapability>();
        foreach (var descriptor in BridgeOperationCatalog.All.Values.OrderBy(d => d.Operation))
        {
            var (availability, reason) = descriptor.Operation switch
            {
                BridgeOperation.ApplyApprovedSetting => SettingChangeAvailability(),
                BridgeOperation.RestartRuntimeService => RestartAvailability(),
                _ => (BridgeAvailability.Available, string.Empty)
            };
            operations.Add(new OperationCapability
            {
                Operation = descriptor.Operation,
                Kind = descriptor.Kind,
                Privilege = descriptor.Privilege,
                Availability = availability,
                RequiresConfirmation = descriptor.RequiresConfirmation,
                Reason = reason,
                Description = descriptor.Description
            });
        }

        var settings = new List<SettingCapability>();
        foreach (var setting in Enum.GetValues<ApprovedSetting>())
        {
            var writable = ApprovedSettingCatalog.IsWritable(setting);
            var (availability, reason) = writable
                ? SettingChangeAvailability()
                : (BridgeAvailability.Available, "Read-only through the bridge.");
            settings.Add(new SettingCapability
            {
                Setting = setting,
                Writable = writable,
                Privilege = ApprovedSettingCatalog.Privilege(setting),
                Availability = availability,
                AllowedValues = [.. ApprovedSettingCatalog.AllowedValues(setting)],
                Reason = reason
            });
        }

        return BridgeResult<CapabilitiesResponse>.Ok(new CapabilitiesResponse { Operations = operations, Settings = settings });
    }

    internal BridgeResult<ServiceStatusResponse> QueryServiceStatus()
    {
        var service = _services.ReadService();
        var assessment = _services.AssessRestart();
        var (availability, reason) = GenericChangeAvailability() is { } blocked
            ? blocked
            : (Map(assessment.Availability), assessment.Message);
        return BridgeResult<ServiceStatusResponse>.Ok(new ServiceStatusResponse
        {
            ServiceName = OculusRuntimeService.ServiceName,
            Exists = service.Exists,
            Status = service.Status,
            BootStartMode = service.BootStartMode,
            MutationInProgress = service.MutationInProgress,
            RestartAvailability = availability,
            RestartMessage = reason
        });
    }

    internal BridgeResult<RuntimeConfigurationResponse> QueryRuntimeConfiguration()
    {
        var openXr = _services.ReadOpenXr();
        var session = _services.ReadSession();
        var linkReadable = _services.TryDescribeStoredLink(out var link);
        return BridgeResult<RuntimeConfigurationResponse>.Ok(new RuntimeConfigurationResponse
        {
            OpenXrActiveRuntime = Describe(openXr.Active64),
            OpenXrActiveRuntime32 = openXr.HasActive32 ? Describe(openXr.Active32) : "not set",
            MetaOpenXrAvailable = openXr.MetaAvailable,
            SteamVrOpenXrAvailable = openXr.SteamVrAvailable,
            OpenXrPreferredRuntime = openXr.Preferred.ToString(),
            LinkStoredSettings = linkReadable ? link : "unreadable",
            LinkStoredReadable = linkReadable,
            PcvrSessionActive = session.Active,
            PcvrSessionKind = session.Kind
        });
    }

    internal BridgeResult<ReadSettingResponse> ReadSetting(ReadSettingRequest request)
    {
        string value;
        string source;
        switch (request.Setting)
        {
            case ApprovedSetting.OpenXrActiveRuntime:
                value = Describe(_services.ReadOpenXr().Active64);
                source = "HKLM Khronos OpenXR ActiveRuntime (64-bit view)";
                break;
            case ApprovedSetting.OpenXrPreferredRuntime:
                value = _services.ReadOpenXr().Preferred.ToString();
                source = "tray settings";
                break;
            case ApprovedSetting.ObserveOnly:
                value = _services.ObserveOnly ? "On" : "Off";
                source = "tray runtime state";
                break;
            case ApprovedSetting.UpdateChannel:
                value = _services.UpdateChannel;
                source = "tray settings";
                break;
            case ApprovedSetting.LinkStoredSettings:
                value = _services.TryDescribeStoredLink(out var link) ? link : "unreadable";
                source = "HKCU Meta Link registry (this user)";
                break;
            default:
                return BridgeResult<ReadSettingResponse>.Fail(BridgeStatus.InvalidRequest, "Unknown setting.");
        }

        return BridgeResult<ReadSettingResponse>.Ok(new ReadSettingResponse
        {
            Setting = request.Setting,
            Value = value,
            Source = source,
            Writable = ApprovedSettingCatalog.IsWritable(request.Setting)
        });
    }

    /// <summary>
    /// The only writable setting in this stage: the OpenXR active runtime, by kind. Refused while a personal profile
    /// is active (its game-exit restore owns the runtime) and, during a live PCVR session, unless the target is the
    /// runtime that is rendering. Success means the HKLM read-back shows the requested runtime.
    /// </summary>
    internal BridgeResult<ApplySettingResponse> ApplySetting(ApplySettingRequest request)
    {
        if (request.Setting != ApprovedSetting.OpenXrActiveRuntime || !ApprovedSettingCatalog.IsAllowedValue(request.Setting, request.Value))
        {
            return BridgeResult<ApplySettingResponse>.Fail(BridgeStatus.InvalidRequest, "That setting or value is not accepted.");
        }

        var target = request.Value == ApprovedSettingCatalog.OpenXrMeta ? OpenXrRuntimeKind.Meta : OpenXrRuntimeKind.SteamVr;
        var before = _services.ReadOpenXr();
        Response Make(string readBack, bool verified) => new(request.Setting, request.Value, readBack, verified);

        if (target == OpenXrRuntimeKind.Meta ? !before.MetaAvailable : !before.SteamVrAvailable)
        {
            return Fail(BridgeStatus.NotAvailable,
                $"The {OpenXrRuntimeService.Label(target)} OpenXR runtime is not installed, so nothing was changed.",
                Make(Describe(before.Active64), false));
        }

        if (_services.PersonalProfileActive)
        {
            return Fail(BridgeStatus.BlockedProfileActive,
                $"The personal profile '{_services.PersonalProfileName ?? "active profile"}' is active and restores the OpenXR runtime when its game exits. Nothing was changed.",
                Make(Describe(before.Active64), false));
        }

        // Session state now, not when the client drew its button.
        if (!_services.OpenXrSwitchAllowedNow(target, out var sessionReason))
        {
            return Fail(BridgeStatus.BlockedActivePcvr, sessionReason + " Nothing was changed.", Make(Describe(before.Active64), false));
        }

        var result = _services.SwitchOpenXr(target, "bridge");
        var after = _services.ReadOpenXr();
        var verified = result.Status == ProfileStepStatus.Succeeded && after.Active64 == target;
        return verified
            ? BridgeResult<ApplySettingResponse>.Ok(Make(Describe(after.Active64), true).ToPayload(), result.Summary, executed: true)
            : Fail(BridgeStatus.VerificationFailed,
                "The OpenXR runtime was written but the read-back does not show " + OpenXrRuntimeService.Label(target) + ". " + result.Summary,
                Make(Describe(after.Active64), false), executed: true);
    }

    /// <summary>
    /// Confirmed OVRService restart. Re-runs the tray's restart guard immediately before acting (no live VR session of
    /// any kind, no personal profile, no other service operation, elevated), then uses the tray's own restart, which
    /// checks again and verifies the Link registry afterwards.
    /// </summary>
    internal BridgeResult<RestartRuntimeServiceResponse> RestartRuntimeService(RestartRuntimeServiceRequest request)
    {
        if (!request.Confirmed)
        {
            return BridgeResult<RestartRuntimeServiceResponse>.Fail(BridgeStatus.ConfirmationRequired, "The restart was not confirmed. Nothing was changed.");
        }

        var now = _utcNow();
        lock (_restartSync)
        {
            if (_lastRestartUtc is { } last && now - last < RestartCooldown)
            {
                var wait = RestartCooldown - (now - last);
                return BridgeResult<RestartRuntimeServiceResponse>.Fail(BridgeStatus.Busy,
                    $"OVRService was restarted through the bridge {Math.Max(1, (int)(now - last).TotalSeconds)} s ago; wait {Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))} s before another. Nothing was changed.");
            }
        }

        var assessment = _services.AssessRestart();
        if (!assessment.Allowed)
        {
            return BridgeResult<RestartRuntimeServiceResponse>.Fail(StatusFor(assessment.Availability), assessment.Message + " Nothing was changed.");
        }

        var outcome = _services.RestartRuntimeService("bridge");
        if (outcome.Attempted)
        {
            lock (_restartSync)
            {
                _lastRestartUtc = _utcNow();
            }
        }

        var after = _services.ReadService();
        var payload = new RestartRuntimeServiceResponse
        {
            Restarted = outcome.Restarted,
            LinkRegistryVerified = outcome.RegistryVerified,
            ServiceStatusAfter = after.Status
        };
        if (!outcome.Attempted)
        {
            // The tray's own guard refused at its re-check (the state changed in between).
            var recheck = _services.AssessRestart();
            return BridgeResult<RestartRuntimeServiceResponse>.Fail(
                recheck.Allowed ? BridgeStatus.Busy : StatusFor(recheck.Availability), outcome.Summary + " Nothing was changed.", executed: false, payload);
        }

        if (outcome.Restarted && outcome.RegistryVerified)
        {
            return BridgeResult<RestartRuntimeServiceResponse>.Ok(payload, outcome.Summary, executed: true);
        }

        return BridgeResult<RestartRuntimeServiceResponse>.Fail(
            BridgeStatus.VerificationFailed,
            (outcome.Restarted
                ? "OVRService restarted, but the Link registry read-back did not match the saved settings. "
                : "The restart was attempted but OVRService is not confirmed running with a fresh start. ") + outcome.Summary,
            executed: true,
            payload);
    }

    private (BridgeAvailability, string)? GenericChangeAvailability()
    {
        if (!_services.ChangesAllowed)
        {
            return (BridgeAvailability.ChangesNotAllowed, "Changes from unelevated clients are turned off in the tray (Service & Startup → Unelevated control).");
        }

        if (_services.ObserveOnly)
        {
            return (BridgeAvailability.BlockedObserveOnly, "Troubleshooting Mode — Observe Only is on; the tray makes no changes requested through the bridge.");
        }

        if (!_services.BackendElevated)
        {
            return (BridgeAvailability.AdministratorRequired, "The tray is not running as Administrator.");
        }

        return null;
    }

    private (BridgeAvailability, string) SettingChangeAvailability()
    {
        if (GenericChangeAvailability() is { } blocked)
        {
            return blocked;
        }

        if (_services.PersonalProfileActive)
        {
            return (BridgeAvailability.BlockedProfileActive, $"The personal profile '{_services.PersonalProfileName ?? "active profile"}' is active.");
        }

        var session = _services.ReadSession();
        return session.Active
            ? (BridgeAvailability.Available, $"A {session.Kind} session is live: only the runtime that is rendering can be selected now.")
            : (BridgeAvailability.Available, string.Empty);
    }

    private (BridgeAvailability, string) RestartAvailability()
    {
        if (GenericChangeAvailability() is { } blocked)
        {
            return blocked;
        }

        var assessment = _services.AssessRestart();
        return (Map(assessment.Availability), assessment.Message);
    }

    internal static BridgeAvailability Map(OvrServiceRestartAvailability availability) => availability switch
    {
        OvrServiceRestartAvailability.Allowed => BridgeAvailability.Available,
        OvrServiceRestartAvailability.BlockedActiveSession => BridgeAvailability.BlockedActivePcvr,
        OvrServiceRestartAvailability.BlockedProfileActive => BridgeAvailability.BlockedProfileActive,
        OvrServiceRestartAvailability.BlockedNotElevated => BridgeAvailability.AdministratorRequired,
        OvrServiceRestartAvailability.BlockedServiceBusy => BridgeAvailability.Busy,
        _ => BridgeAvailability.NotAvailable
    };

    internal static BridgeStatus StatusFor(OvrServiceRestartAvailability availability) => availability switch
    {
        OvrServiceRestartAvailability.BlockedActiveSession => BridgeStatus.BlockedActivePcvr,
        OvrServiceRestartAvailability.BlockedProfileActive => BridgeStatus.BlockedProfileActive,
        OvrServiceRestartAvailability.BlockedNotElevated => BridgeStatus.AdministratorRequired,
        OvrServiceRestartAvailability.BlockedServiceBusy => BridgeStatus.Busy,
        OvrServiceRestartAvailability.Allowed => BridgeStatus.Success,
        _ => BridgeStatus.NotAvailable
    };

    internal static string Describe(OpenXrRuntimeKind? kind) => kind switch
    {
        OpenXrRuntimeKind.Meta => ApprovedSettingCatalog.OpenXrMeta,
        OpenXrRuntimeKind.SteamVr => ApprovedSettingCatalog.OpenXrSteamVr,
        null => "not set",
        _ => "other"
    };

    private static BridgeResult<ApplySettingResponse> Fail(BridgeStatus status, string message, Response payload, bool executed = false) =>
        BridgeResult<ApplySettingResponse>.Fail(status, message, executed, payload.ToPayload());

    private sealed record Response(ApprovedSetting Setting, string Requested, string ReadBack, bool Verified)
    {
        public ApplySettingResponse ToPayload() => new()
        {
            Setting = Setting,
            RequestedValue = Requested,
            ReadBackValue = ReadBack,
            Verified = Verified
        };
    }
}
