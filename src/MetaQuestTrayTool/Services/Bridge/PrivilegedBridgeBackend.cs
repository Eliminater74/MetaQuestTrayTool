using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Server;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.Bridge;

/// <summary>
/// The tray's bridge operations. The server already enforced client identity, the allowlist, parameter values,
/// protocol version, "changes allowed", Observe Only, privilege, confirmation and one change at a time; these
/// handlers add the operation-specific safeguards (PCVR session, personal profile, service state, cooldown), re-read
/// immediately before acting, and report the read-back, never the mere delivery of a request.
/// </summary>
public sealed class PrivilegedBridgeBackend
{
    /// <summary>
    /// Minimum time between disruptive OVRService operations (restart, stop) requested through the bridge. Each one
    /// drops the headset, so a misbehaving or hostile same-user client must not be able to repeat them. Shared by both
    /// operations, and the server runs one change at a time, so parallel requests cannot get around it.
    /// </summary>
    public static readonly TimeSpan RestartCooldown = TimeSpan.FromSeconds(60);

    private readonly IBridgeBackendServices _services;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly DateTimeOffset _startedUtc;
    private readonly object _cooldownSync = new();
    private DateTimeOffset? _lastDisruptiveServiceUtc;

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
        server.Register<EmptyRequest, CapabilitiesResponse>(BridgeOperation.QueryCapabilities, (_, context, _) => Task.FromResult(QueryCapabilities(context.ProtocolVersion)));
        server.Register<EmptyRequest, ServiceStatusResponse>(BridgeOperation.QueryServiceStatus, (_, _, _) => Task.FromResult(QueryServiceStatus()));
        server.Register<EmptyRequest, RuntimeConfigurationResponse>(BridgeOperation.QueryRuntimeConfiguration, (_, _, _) => Task.FromResult(QueryRuntimeConfiguration()));
        server.Register<ReadSettingRequest, ReadSettingResponse>(BridgeOperation.ReadApprovedSetting, (request, _, _) => Task.FromResult(ReadSetting(request)));
        server.Register<ApplySettingRequest, ApplySettingResponse>(BridgeOperation.ApplyApprovedSetting, (request, _, _) => Task.FromResult(ApplySetting(request)));
        server.Register<RestartRuntimeServiceRequest, RestartRuntimeServiceResponse>(BridgeOperation.RestartRuntimeService, (request, _, _) => Task.FromResult(RestartRuntimeService(request)));
        server.Register<EmptyRequest, RuntimeServiceControlResponse>(BridgeOperation.StartRuntimeService, (_, _, _) => Task.FromResult(StartRuntimeService()));
        server.Register<StopRuntimeServiceRequest, RuntimeServiceControlResponse>(BridgeOperation.StopRuntimeService, (request, _, _) => Task.FromResult(StopRuntimeService(request)));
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

    /// <summary>Operations and settings this connection's protocol knows, each with its availability now and the reason.</summary>
    internal BridgeResult<CapabilitiesResponse> QueryCapabilities(int protocolVersion = BridgeProtocol.CurrentVersion)
    {
        var operations = new List<OperationCapability>();
        foreach (var descriptor in BridgeOperationCatalog.All.Values.Where(d => d.IntroducedIn <= protocolVersion).OrderBy(d => d.Operation))
        {
            var (availability, reason) = descriptor.Operation switch
            {
                BridgeOperation.ApplyApprovedSetting => GenericChangeAvailability() ?? (BridgeAvailability.Available, "Each setting lists its own availability."),
                BridgeOperation.RestartRuntimeService or BridgeOperation.StopRuntimeService => DisruptiveServiceAvailability(),
                BridgeOperation.StartRuntimeService => StartAvailability(),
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
        foreach (var setting in Enum.GetValues<ApprovedSetting>().Where(s => ApprovedSettingCatalog.IntroducedIn(s) <= protocolVersion))
        {
            var writable = ApprovedSettingCatalog.IsWritable(setting);
            var (availability, reason) = writable
                ? SettingChangeAvailability(setting)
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
        var (availability, reason) = DisruptiveServiceAvailability();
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
                value = _services.ObserveOnly ? ApprovedSettingCatalog.On : ApprovedSettingCatalog.Off;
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
            case ApprovedSetting.OvrServiceStartup:
                value = _services.ReadServiceStartup();
                source = "OVRService startup type (Windows service configuration)";
                break;
            case ApprovedSetting.PreventDashLaunch:
                value = _services.ReadPreventDashLaunch() ? ApprovedSettingCatalog.On : ApprovedSettingCatalog.Off;
                source = "HKLM Oculus Config PreventDashLaunch";
                break;
            case ApprovedSetting.CoreChannel:
                value = _services.ReadCoreChannel() ?? "not set";
                source = "HKLM Oculus Config CoreChannel";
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

    internal BridgeResult<ApplySettingResponse> ApplySetting(ApplySettingRequest request)
    {
        if (!ApprovedSettingCatalog.IsWritable(request.Setting) || !ApprovedSettingCatalog.IsAllowedValue(request.Setting, request.Value))
        {
            return BridgeResult<ApplySettingResponse>.Fail(BridgeStatus.InvalidRequest, "That setting or value is not accepted.");
        }

        return request.Setting switch
        {
            ApprovedSetting.OpenXrActiveRuntime => ApplyOpenXr(request),
            ApprovedSetting.OvrServiceStartup => ApplyServiceStartup(request),
            ApprovedSetting.PreventDashLaunch => ApplyPreventDashLaunch(request),
            _ => BridgeResult<ApplySettingResponse>.Fail(BridgeStatus.InvalidRequest, "That setting cannot be changed.")
        };
    }

    /// <summary>
    /// The OpenXR active runtime, by kind. Refused while a personal profile is active (its game-exit restore owns the
    /// runtime) and, during a live PCVR session, unless the target is the runtime that is rendering. The manifest
    /// passes the SEC-011 trust policy inside the switch. Success means the HKLM read-back shows the runtime.
    /// </summary>
    private BridgeResult<ApplySettingResponse> ApplyOpenXr(ApplySettingRequest request)
    {
        var target = request.Value == ApprovedSettingCatalog.OpenXrMeta ? OpenXrRuntimeKind.Meta : OpenXrRuntimeKind.SteamVr;
        var before = _services.ReadOpenXr();
        Response Make(string readBack, bool verified) => new(request.Setting, request.Value, readBack, verified);

        if (target == OpenXrRuntimeKind.Meta ? !before.MetaAvailable : !before.SteamVrAvailable)
        {
            return Fail(BridgeStatus.NotAvailable,
                $"No {OpenXrRuntimeService.Label(target)} OpenXR runtime that passes the tray's checks is installed, so nothing was changed.",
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

        var outcome = _services.SwitchOpenXr(target, "bridge");
        var after = _services.ReadOpenXr();
        var verified = outcome.Step.Status == ProfileStepStatus.Succeeded && after.Active64 == target;
        if (verified)
        {
            return BridgeResult<ApplySettingResponse>.Ok(Make(Describe(after.Active64), true).ToPayload(), outcome.Step.Summary, executed: true);
        }

        // Refused by the SEC-011 trust policy (nothing written) is not the same as a write whose read-back differs.
        return outcome.Wrote
            ? Fail(BridgeStatus.VerificationFailed,
                "The OpenXR runtime was written but the read-back does not show " + OpenXrRuntimeService.Label(target) + ". " + outcome.Step.Summary,
                Make(Describe(after.Active64), false), executed: true)
            : Fail(BridgeStatus.NotAvailable, outcome.Step.Summary, Make(Describe(after.Active64), false));
    }

    /// <summary>
    /// OVRService startup type, as Service &amp; Startup sets it (startup type plus the saved Manual-at-boot preference
    /// the tray re-applies when Meta resets it). Does not start or stop the running service, so a session is not
    /// affected; success means the service configuration reads back as requested.
    /// </summary>
    private BridgeResult<ApplySettingResponse> ApplyServiceStartup(ApplySettingRequest request)
    {
        var service = _services.ReadService();
        var before = _services.ReadServiceStartup();
        if (!service.Exists)
        {
            return Fail(BridgeStatus.NotAvailable, $"{OculusRuntimeService.ServiceName} was not found. Nothing was changed.", new(request.Setting, request.Value, before, false));
        }

        if (service.MutationInProgress)
        {
            return Fail(BridgeStatus.Busy, $"Another {OculusRuntimeService.ServiceName} operation is running. Nothing was changed.", new(request.Setting, request.Value, before, false));
        }

        var automatic = request.Value == ApprovedSettingCatalog.StartupAutomatic;
        var summary = _services.SetServiceStartup(automatic);
        var after = _services.ReadServiceStartup();
        var verified = string.Equals(after, request.Value, StringComparison.Ordinal);
        return verified
            ? BridgeResult<ApplySettingResponse>.Ok(new Response(request.Setting, request.Value, after, true).ToPayload(), summary, executed: true)
            : Fail(BridgeStatus.VerificationFailed, $"{OculusRuntimeService.ServiceName} startup reads back as {after}. {summary}",
                new(request.Setting, request.Value, after, false), executed: !string.Equals(before, after, StringComparison.Ordinal));
    }

    /// <summary>
    /// Meta's PreventDashLaunch, through the same call as the Service &amp; Startup checkbox: it also updates the saved
    /// preference and the Dash → SteamVR watch, may start SteamVR when Meta Link is already connected, and sets
    /// CoreChannel to NO_UPDATES only when the owner chose that on the desktop. It does not restart OVRService.
    /// </summary>
    private BridgeResult<ApplySettingResponse> ApplyPreventDashLaunch(ApplySettingRequest request)
    {
        var enabled = request.Value == ApprovedSettingCatalog.On;
        var before = _services.ReadPreventDashLaunch();
        var summary = _services.SetPreventDashLaunch(enabled);
        var after = _services.ReadPreventDashLaunch();
        var readBack = after ? ApprovedSettingCatalog.On : ApprovedSettingCatalog.Off;
        return after == enabled
            ? BridgeResult<ApplySettingResponse>.Ok(new Response(request.Setting, request.Value, readBack, true).ToPayload(), summary, executed: before != after)
            : Fail(BridgeStatus.VerificationFailed, "PreventDashLaunch reads back as " + readBack + ". " + summary,
                new(request.Setting, request.Value, readBack, false));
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

        if (CooldownRefusal("restarted") is { } cooling)
        {
            return BridgeResult<RestartRuntimeServiceResponse>.Fail(BridgeStatus.Busy, cooling);
        }

        var assessment = _services.AssessRestart();
        if (!assessment.Allowed)
        {
            return BridgeResult<RestartRuntimeServiceResponse>.Fail(StatusFor(assessment.Availability), assessment.Message + " Nothing was changed.");
        }

        var outcome = _services.RestartRuntimeService("bridge");
        if (outcome.Attempted)
        {
            StartCooldown();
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

    /// <summary>Starts OVRService when it is stopped. Starting cannot interrupt a session (none can run without it).</summary>
    internal BridgeResult<RuntimeServiceControlResponse> StartRuntimeService()
    {
        var before = _services.ReadService();
        if (!before.Exists)
        {
            return BridgeResult<RuntimeServiceControlResponse>.Fail(BridgeStatus.NotAvailable,
                $"{OculusRuntimeService.ServiceName} was not found. Is the Meta Horizon Link PC software installed? Nothing was changed.");
        }

        if (IsRunning(before.Status))
        {
            return BridgeResult<RuntimeServiceControlResponse>.Ok(Control(before, before, changed: false), $"{OculusRuntimeService.ServiceName} is already running.");
        }

        if (before.MutationInProgress)
        {
            return BridgeResult<RuntimeServiceControlResponse>.Fail(BridgeStatus.Busy, $"Another {OculusRuntimeService.ServiceName} operation is running. Nothing was changed.");
        }

        var summary = _services.StartRuntimeService();
        var after = _services.ReadService();
        return IsRunning(after.Status)
            ? BridgeResult<RuntimeServiceControlResponse>.Ok(Control(before, after, changed: true), summary, executed: true)
            : BridgeResult<RuntimeServiceControlResponse>.Fail(BridgeStatus.VerificationFailed,
                $"{OculusRuntimeService.ServiceName} reads back as {after.Status}. {summary}", executed: true, Control(before, after, changed: false));
    }

    /// <summary>
    /// Confirmed OVRService stop, under the same guard as a restart (no live VR session, no game profile, no other
    /// service operation, elevated), re-checked immediately before acting, and the same cooldown.
    /// </summary>
    internal BridgeResult<RuntimeServiceControlResponse> StopRuntimeService(StopRuntimeServiceRequest request)
    {
        if (!request.Confirmed)
        {
            return BridgeResult<RuntimeServiceControlResponse>.Fail(BridgeStatus.ConfirmationRequired, "The stop was not confirmed. Nothing was changed.");
        }

        var before = _services.ReadService();
        if (before.Exists && !IsRunning(before.Status))
        {
            return BridgeResult<RuntimeServiceControlResponse>.Ok(Control(before, before, changed: false), $"{OculusRuntimeService.ServiceName} is already stopped.");
        }

        if (CooldownRefusal("restarted or stopped") is { } cooling)
        {
            return BridgeResult<RuntimeServiceControlResponse>.Fail(BridgeStatus.Busy, cooling);
        }

        var assessment = _services.AssessRestart();
        if (!assessment.Allowed)
        {
            return BridgeResult<RuntimeServiceControlResponse>.Fail(StatusFor(assessment.Availability),
                assessment.Message.Replace("restarted", "stopped", StringComparison.Ordinal) + " Nothing was changed.");
        }

        StartCooldown();
        var summary = _services.StopRuntimeService();
        var after = _services.ReadService();
        return !IsRunning(after.Status)
            ? BridgeResult<RuntimeServiceControlResponse>.Ok(Control(before, after, changed: true), summary, executed: true)
            : BridgeResult<RuntimeServiceControlResponse>.Fail(BridgeStatus.VerificationFailed,
                $"{OculusRuntimeService.ServiceName} still reads as {after.Status}. {summary}", executed: true, Control(before, after, changed: false));
    }

    private string? CooldownRefusal(string verb)
    {
        var now = _utcNow();
        lock (_cooldownSync)
        {
            if (_lastDisruptiveServiceUtc is not { } last || now - last >= RestartCooldown)
            {
                return null;
            }

            var wait = RestartCooldown - (now - last);
            return $"OVRService was {verb} through the bridge {Math.Max(1, (int)(now - last).TotalSeconds)} s ago; "
                   + $"wait {Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))} s before another. Nothing was changed.";
        }
    }

    private void StartCooldown()
    {
        lock (_cooldownSync)
        {
            _lastDisruptiveServiceUtc = _utcNow();
        }
    }

    private static bool IsRunning(string status) => status.Equals("Running", StringComparison.OrdinalIgnoreCase);

    private static RuntimeServiceControlResponse Control(BridgeServiceFacts before, BridgeServiceFacts after, bool changed) => new()
    {
        StatusBefore = before.Status,
        StatusAfter = after.Status,
        Changed = changed
    };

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

    private (BridgeAvailability, string) SettingChangeAvailability(ApprovedSetting setting)
    {
        if (GenericChangeAvailability() is { } blocked)
        {
            return blocked;
        }

        switch (setting)
        {
            case ApprovedSetting.OpenXrActiveRuntime:
                if (_services.PersonalProfileActive)
                {
                    return (BridgeAvailability.BlockedProfileActive, $"The personal profile '{_services.PersonalProfileName ?? "active profile"}' is active.");
                }

                var session = _services.ReadSession();
                return session.Active
                    ? (BridgeAvailability.Available, $"A {session.Kind} session is live: only the runtime that is rendering can be selected now.")
                    : (BridgeAvailability.Available, string.Empty);
            case ApprovedSetting.OvrServiceStartup:
                var service = _services.ReadService();
                return !service.Exists
                    ? (BridgeAvailability.NotAvailable, $"{OculusRuntimeService.ServiceName} was not found.")
                    : service.MutationInProgress
                        ? (BridgeAvailability.Busy, $"Another {OculusRuntimeService.ServiceName} operation is running.")
                        : (BridgeAvailability.Available, "Asks for confirmation. Applies at the next Windows start; the running service is not touched.");
            case ApprovedSetting.PreventDashLaunch:
                return (BridgeAvailability.Available, "Asks for confirmation. Turning it on during Meta Link starts SteamVR, as on the desktop.");
            default:
                return (BridgeAvailability.NotAvailable, "Read-only through the bridge.");
        }
    }

    private (BridgeAvailability, string) DisruptiveServiceAvailability()
    {
        if (GenericChangeAvailability() is { } blocked)
        {
            return blocked;
        }

        var now = _utcNow();
        lock (_cooldownSync)
        {
            if (_lastDisruptiveServiceUtc is { } last && now - last < RestartCooldown)
            {
                return (BridgeAvailability.Busy, $"Cooling down: another restart or stop is possible in {Math.Ceiling((RestartCooldown - (now - last)).TotalSeconds)} s.");
            }
        }

        var assessment = _services.AssessRestart();
        return (Map(assessment.Availability), assessment.Message);
    }

    private (BridgeAvailability, string) StartAvailability()
    {
        if (GenericChangeAvailability() is { } blocked)
        {
            return blocked;
        }

        var service = _services.ReadService();
        return !service.Exists
            ? (BridgeAvailability.NotAvailable, $"{OculusRuntimeService.ServiceName} was not found.")
            : IsRunning(service.Status)
                ? (BridgeAvailability.Available, $"{OculusRuntimeService.ServiceName} is already running.")
                : service.MutationInProgress
                    ? (BridgeAvailability.Busy, $"Another {OculusRuntimeService.ServiceName} operation is running.")
                    : (BridgeAvailability.Available, string.Empty);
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
