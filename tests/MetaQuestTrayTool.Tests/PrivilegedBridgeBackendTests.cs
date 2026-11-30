using System.Text.Json;
using MetaQuestTrayTool.Bridge.Client;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Server;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Bridge;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// SEC-010: the tray's bridge operations and the server's generic policy gate, over a fake tray, through the real
/// pipe where the order of checks matters. Every refused request is proven to have changed nothing.
/// </summary>
public class PrivilegedBridgeBackendTests
{
    private static async Task<(BridgeCallResult<RestartRuntimeServiceResponse> Result, FakeBridgeBackendServices Tray)> Restart(FakeBridgeBackendServices tray, bool confirmed = true)
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        return (await BridgeTestSupport.Client(pipe).RestartRuntimeServiceAsync(confirmed), tray);
    }

    private static async Task<BridgeCallResult<ApplySettingResponse>> SwitchOpenXr(FakeBridgeBackendServices tray, string value = "SteamVR")
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        return await BridgeTestSupport.Client(pipe).ApplySettingAsync(ApprovedSetting.OpenXrActiveRuntime, value, confirmed: true);
    }

    [Fact]
    public async Task AConfirmedRestartWithNoSessionRunsOnceAndIsVerified()
    {
        var (result, tray) = await Restart(new FakeBridgeBackendServices());

        Assert.Equal(BridgeStatus.Success, result.Status);
        Assert.True(result.Executed);
        Assert.True(result.Payload!.Restarted);
        Assert.True(result.Payload.LinkRegistryVerified);
        Assert.Equal(1, tray.RestartCalls);
        Assert.True(tray.AssessCalls >= 1, "the guard must be checked right before the restart");
    }

    [Theory]
    [InlineData("changes-off", BridgeStatus.ChangesNotAllowed)]
    [InlineData("observe-only", BridgeStatus.BlockedObserveOnly)]
    [InlineData("not-elevated", BridgeStatus.AdministratorRequired)]
    [InlineData("unconfirmed", BridgeStatus.ConfirmationRequired)]
    public async Task TheGenericGateRefusesRestartsBeforeTheyRun(string variant, BridgeStatus expected)
    {
        var tray = new FakeBridgeBackendServices
        {
            ChangesAllowed = variant != "changes-off",
            ObserveOnly = variant == "observe-only",
            BackendElevated = variant != "not-elevated"
        };

        var (result, _) = await Restart(tray, confirmed: variant != "unconfirmed");

        Assert.Equal(expected, result.Status);
        Assert.False(result.Executed);
        Assert.Equal(0, tray.RestartCalls);
        Assert.Contains("othing was changed", result.Message);
    }

    [Fact]
    public async Task ChangesOffIsReportedBeforeObserveOnlyAndElevation()
    {
        var (result, _) = await Restart(new FakeBridgeBackendServices { ChangesAllowed = false, ObserveOnly = true, BackendElevated = false }, confirmed: false);
        Assert.Equal(BridgeStatus.ChangesNotAllowed, result.Status);
    }

    [Theory]
    [InlineData(OvrServiceRestartAvailability.BlockedActiveSession, BridgeStatus.BlockedActivePcvr)]
    [InlineData(OvrServiceRestartAvailability.BlockedProfileActive, BridgeStatus.BlockedProfileActive)]
    [InlineData(OvrServiceRestartAvailability.BlockedServiceBusy, BridgeStatus.Busy)]
    [InlineData(OvrServiceRestartAvailability.BlockedNotElevated, BridgeStatus.AdministratorRequired)]
    [InlineData(OvrServiceRestartAvailability.Unavailable, BridgeStatus.NotAvailable)]
    public async Task TheTraysRestartGuardDecides(OvrServiceRestartAvailability availability, BridgeStatus expected)
    {
        var tray = new FakeBridgeBackendServices { Assessment = new(availability, "guard says no.") };

        var (result, _) = await Restart(tray);

        Assert.Equal(expected, result.Status);
        Assert.Equal(0, tray.RestartCalls);
        Assert.False(result.Executed);
    }

    [Fact]
    public async Task ASessionThatStartsBetweenTheCheckAndTheRestartIsHonoured()
    {
        // The tray's own restart re-checks and refuses (Attempted = false): reported as blocked, not as a failure.
        var tray = new FakeBridgeBackendServices
        {
            RestartOutcome = new OvrServiceRestartOutcome(false, false, "A VR session is active.", Attempted: false),
            AssessmentAfterFirstCheck = new(OvrServiceRestartAvailability.BlockedActiveSession, "A VR session is active.")
        };

        var (result, _) = await Restart(tray);

        Assert.Equal(BridgeStatus.BlockedActivePcvr, result.Status);
        Assert.False(result.Executed);
    }

    [Fact]
    public async Task ARestartWhoseReadBackFailsIsNotReportedAsSuccess()
    {
        var tray = new FakeBridgeBackendServices { RestartOutcome = new OvrServiceRestartOutcome(true, false, "Link registry changed.") };

        var (result, _) = await Restart(tray);

        Assert.Equal(BridgeStatus.VerificationFailed, result.Status);
        Assert.True(result.Executed);
        Assert.False(result.Payload!.LinkRegistryVerified);
    }

    [Fact]
    public async Task AFailedRestartIsNotReportedAsSuccess()
    {
        var tray = new FakeBridgeBackendServices { RestartOutcome = new OvrServiceRestartOutcome(false, true, "Stop was denied.") };

        var (result, _) = await Restart(tray);

        Assert.Equal(BridgeStatus.VerificationFailed, result.Status);
        Assert.True(result.Executed);
    }

    [Fact]
    public async Task AnOpenXrSwitchIsWrittenAndReadBack()
    {
        var tray = new FakeBridgeBackendServices();

        var result = await SwitchOpenXr(tray);

        Assert.Equal(BridgeStatus.Success, result.Status);
        Assert.True(result.Payload!.Verified);
        Assert.Equal("SteamVR", result.Payload.ReadBackValue);
        Assert.Equal(OpenXrRuntimeKind.SteamVr, tray.Preferred);
        Assert.Equal(1, tray.SwitchCalls);
    }

    [Fact]
    public async Task AReadBackMismatchIsAVerificationFailure()
    {
        var tray = new FakeBridgeBackendServices { ReadBackOverride = OpenXrRuntimeKind.Meta };

        var result = await SwitchOpenXr(tray);

        Assert.Equal(BridgeStatus.VerificationFailed, result.Status);
        Assert.True(result.Executed);
        Assert.False(result.Payload!.Verified);
        Assert.Equal("Meta", result.Payload.ReadBackValue);
    }

    [Theory]
    [InlineData("profile", BridgeStatus.BlockedProfileActive)]
    [InlineData("session", BridgeStatus.BlockedActivePcvr)]
    [InlineData("missing", BridgeStatus.NotAvailable)]
    [InlineData("observe-only", BridgeStatus.BlockedObserveOnly)]
    [InlineData("not-elevated", BridgeStatus.AdministratorRequired)]
    [InlineData("changes-off", BridgeStatus.ChangesNotAllowed)]
    public async Task OpenXrSwitchesAreRefusedWhenUnsafe(string variant, BridgeStatus expected)
    {
        var tray = new FakeBridgeBackendServices
        {
            PersonalProfileActive = variant == "profile",
            PersonalProfileName = "Beat Saber",
            OpenXrSessionAllows = variant != "session",
            SteamVrAvailable = variant != "missing",
            ObserveOnly = variant == "observe-only",
            BackendElevated = variant != "not-elevated",
            ChangesAllowed = variant != "changes-off"
        };

        var result = await SwitchOpenXr(tray);

        Assert.Equal(expected, result.Status);
        Assert.False(result.Executed);
        Assert.Equal(0, tray.SwitchCalls);
        Assert.Equal(OpenXrRuntimeKind.Meta, tray.Active64);
    }

    [Fact]
    public async Task AnInvalidValueIsAnInvalidRequestEvenWhenChangesAreOff()
    {
        var tray = new FakeBridgeBackendServices { ChangesAllowed = false };
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;

        var result = await BridgeTestSupport.Client(pipe).ApplySettingAsync(ApprovedSetting.OpenXrActiveRuntime, @"C:\evil\runtime.json", confirmed: true);

        Assert.Equal(BridgeStatus.InvalidRequest, result.Status);
        Assert.DoesNotContain("evil", result.Message);
        Assert.Equal(0, tray.SwitchCalls);
    }

    [Fact]
    public async Task AReplayedRestartIdentifierIsNeverRunTwice()
    {
        var tray = new FakeBridgeBackendServices();
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);
        var id = Guid.NewGuid();

        var first = await client.RestartRuntimeServiceAsync(confirmed: true, requestId: id);
        var second = await client.RestartRuntimeServiceAsync(confirmed: true, requestId: id);

        Assert.Equal(BridgeStatus.Success, first.Status);
        Assert.Equal(BridgeStatus.DuplicateRequest, second.Status);
        Assert.True(second.Executed, "the duplicate reports that the first one executed");
        Assert.Contains("not run again", second.Message);
        Assert.Equal(1, tray.RestartCalls);
    }

    [Fact]
    public async Task ARefusedChangeCanBeRetriedWithTheSameIdentifier()
    {
        var tray = new FakeBridgeBackendServices { ChangesAllowed = false };
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);
        var id = Guid.NewGuid();

        var refused = await client.RestartRuntimeServiceAsync(confirmed: true, requestId: id);
        Assert.True(server.Journal.TryGet(id, out var recorded));
        Assert.False(recorded.Executed);
        tray.ChangesAllowed = true;
        var retried = await client.RestartRuntimeServiceAsync(confirmed: true, requestId: id);
        var replayed = await client.RestartRuntimeServiceAsync(confirmed: true, requestId: id);

        Assert.Equal(BridgeStatus.ChangesNotAllowed, refused.Status);
        Assert.Equal(BridgeStatus.Success, retried.Status);
        Assert.Equal(BridgeStatus.DuplicateRequest, replayed.Status);
        Assert.Equal(1, tray.RestartCalls);
    }

    [Fact]
    public async Task ADuplicateOfARunningRestartIsNotStarted()
    {
        using var gate = new ManualResetEventSlim();
        var tray = new FakeBridgeBackendServices { RestartGate = gate };
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        var id = Guid.NewGuid();

        var first = BridgeTestSupport.Client(pipe).RestartRuntimeServiceAsync(confirmed: true, requestId: id);
        await PrivilegedBridgeTransportTests.WaitFor(() => tray.RestartCalls == 1);
        var second = await BridgeTestSupport.Client(pipe).RestartRuntimeServiceAsync(confirmed: true, requestId: id);
        gate.Set();

        Assert.Equal(BridgeStatus.DuplicateRequest, second.Status);
        Assert.Contains("still running", second.Message);
        Assert.Equal(BridgeStatus.Success, (await first).Status);
        Assert.Equal(1, tray.RestartCalls);
    }

    [Fact]
    public async Task AConcurrentSecondChangeIsBusyNotQueued()
    {
        using var gate = new ManualResetEventSlim();
        var tray = new FakeBridgeBackendServices { RestartGate = gate };
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;

        var first = BridgeTestSupport.Client(pipe).RestartRuntimeServiceAsync(confirmed: true);
        await PrivilegedBridgeTransportTests.WaitFor(() => tray.RestartCalls == 1);
        var switchWhileRestarting = await BridgeTestSupport.Client(pipe).ApplySettingAsync(ApprovedSetting.OpenXrActiveRuntime, "SteamVR", confirmed: true);
        var readWhileRestarting = await BridgeTestSupport.Client(pipe).QueryBackendStatusAsync();
        gate.Set();

        Assert.Equal(BridgeStatus.Busy, switchWhileRestarting.Status);
        Assert.Equal(0, tray.SwitchCalls);
        Assert.True(readWhileRestarting.IsSuccess, "reads are not blocked by a running change");
        Assert.Equal(BridgeStatus.Success, (await first).Status);
    }

    [Fact]
    public async Task ATimedOutChangeIsReportedAsStartedAndItsOutcomeCanBeRecalled()
    {
        using var gate = new ManualResetEventSlim();
        var tray = new FakeBridgeBackendServices { RestartGate = gate };
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray, budget: d => d.Mutates ? TimeSpan.FromMilliseconds(300) : d.ExecutionBudget);
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);

        // The restart cannot finish until the gate opens, so the budget must run out first however slow the runner is.
        var result = await client.RestartRuntimeServiceAsync(confirmed: true);

        Assert.Equal(BridgeStatus.Timeout, result.Status);
        Assert.True(result.Executed);
        Assert.Contains("not rolled back", result.Message);

        var pending = await client.QueryOperationResultAsync(result.RequestId);
        Assert.True(pending.Payload!.Known);
        Assert.True(pending.Payload.Pending);

        gate.Set();
        await PrivilegedBridgeTransportTests.WaitFor(() => server.Journal.TryGet(result.RequestId, out var entry) && !entry.Pending);
        var recalled = await client.QueryOperationResultAsync(result.RequestId);
        Assert.False(recalled.Payload!.Pending);
        Assert.Equal(BridgeStatus.Success, recalled.Payload.Status);
        Assert.True(recalled.Payload.Executed);
        Assert.Equal(1, tray.RestartCalls);
    }

    [Fact]
    public async Task AClientThatStopsWaitingIsToldTheChangeMayStillComplete()
    {
        using var gate = new ManualResetEventSlim();
        var tray = new FakeBridgeBackendServices { RestartGate = gate };
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);
        using var cancel = new CancellationTokenSource();

        var call = client.RestartRuntimeServiceAsync(confirmed: true, cancellationToken: cancel.Token);
        await PrivilegedBridgeTransportTests.WaitFor(() => tray.RestartCalls == 1);
        cancel.Cancel();
        var result = await call;
        gate.Set();

        Assert.Equal(BridgeStatus.Cancelled, result.Status);
        Assert.Contains("may still complete", result.Message);
        await PrivilegedBridgeTransportTests.WaitFor(() => server.Journal.TryGet(result.RequestId, out var entry) && !entry.Pending);
        Assert.Equal(BridgeStatus.Success, (await client.QueryOperationResultAsync(result.RequestId)).Payload!.Status);
    }

    [Fact]
    public async Task AnUnknownResultIdentifierIsReportedAsUnknown()
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer();
        await using var _s = server;

        var result = await BridgeTestSupport.Client(pipe).QueryOperationResultAsync(Guid.NewGuid());

        Assert.True(result.IsSuccess);
        Assert.False(result.Payload!.Known);
    }

    [Fact]
    public async Task AHandlerFailureIsAGenericInternalError()
    {
        var tray = new FakeBridgeBackendServices { ThrowOnStatus = () => new InvalidOperationException("secret detail C:\\Users\\someone") };
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;

        var result = await BridgeTestSupport.Client(pipe).QueryBackendStatusAsync();

        Assert.Equal(BridgeStatus.InternalError, result.Status);
        Assert.DoesNotContain("secret", result.Message);
        Assert.DoesNotContain("Users", result.Message);
    }

    [Fact]
    public void StatusReflectsTheTray()
    {
        var tray = new FakeBridgeBackendServices
        {
            ObserveOnly = true,
            PersonalProfileActive = true,
            PersonalProfileName = "Half-Life: Alyx",
            Session = new BridgeSessionFacts(true, "Meta Air Link")
        };
        var status = new PrivilegedBridgeBackend(tray).QueryBackendStatus().Payload!;

        Assert.True(status.ObserveOnly);
        Assert.True(status.PersonalProfileActive);
        Assert.Equal("Half-Life: Alyx", status.PersonalProfileName);
        Assert.True(status.PcvrSessionActive);
        Assert.Equal("Meta Air Link", status.PcvrSessionKind);
        Assert.True(status.Elevated);
    }

    [Fact]
    public void CapabilitiesExplainWhyChangesAreUnavailable()
    {
        var tray = new FakeBridgeBackendServices { BackendElevated = false };
        var capabilities = new PrivilegedBridgeBackend(tray).QueryCapabilities().Payload!;

        var restart = capabilities.Operations.Single(op => op.Operation == BridgeOperation.RestartRuntimeService);
        Assert.Equal(BridgeAvailability.AdministratorRequired, restart.Availability);
        Assert.True(restart.RequiresConfirmation);
        Assert.Equal(BridgePrivilege.Administrator, restart.Privilege);
        Assert.All(capabilities.Operations.Where(op => op.Kind == BridgeOperationKind.Read), op => Assert.Equal(BridgeAvailability.Available, op.Availability));

        var openXr = capabilities.Settings.Single(s => s.Setting == ApprovedSetting.OpenXrActiveRuntime);
        Assert.True(openXr.Writable);
        Assert.Equal(["Meta", "SteamVR"], openXr.AllowedValues);
        var writable = new[] { ApprovedSetting.OpenXrActiveRuntime, ApprovedSetting.OvrServiceStartup, ApprovedSetting.PreventDashLaunch };
        Assert.Equal(writable, capabilities.Settings.Where(s => s.Writable).Select(s => s.Setting).ToArray());
        Assert.All(capabilities.Settings.Where(s => s.Writable), s => Assert.Equal(BridgeAvailability.AdministratorRequired, s.Availability));
    }

    [Fact]
    public void ServiceStatusMapsTheRestartGuard()
    {
        var tray = new FakeBridgeBackendServices { Assessment = new(OvrServiceRestartAvailability.BlockedActiveSession, "A VR session is active (Meta Air Link).") };
        var service = new PrivilegedBridgeBackend(tray).QueryServiceStatus().Payload!;

        Assert.Equal(BridgeAvailability.BlockedActivePcvr, service.RestartAvailability);
        Assert.Contains("Air Link", service.RestartMessage);
        Assert.Equal(OculusRuntimeService.ServiceName, service.ServiceName);
    }

    [Fact]
    public void RuntimeConfigurationReportsAnUnreadableLinkKeyHonestly()
    {
        var tray = new FakeBridgeBackendServices { LinkReadable = false, Active32 = null };
        var runtime = new PrivilegedBridgeBackend(tray).QueryRuntimeConfiguration().Payload!;

        Assert.False(runtime.LinkStoredReadable);
        Assert.Equal("unreadable", runtime.LinkStoredSettings);
        Assert.Equal("not set", runtime.OpenXrActiveRuntime32);
    }

    [Theory]
    [InlineData(ApprovedSetting.OpenXrActiveRuntime, "Meta")]
    [InlineData(ApprovedSetting.OpenXrPreferredRuntime, "Meta")]
    [InlineData(ApprovedSetting.ObserveOnly, "Off")]
    [InlineData(ApprovedSetting.UpdateChannel, "Experimental")]
    [InlineData(ApprovedSetting.LinkStoredSettings, "H.264, 200 Mbps, sliced encoding off")]
    public void EveryApprovedSettingReads(ApprovedSetting setting, string expected)
    {
        var read = new PrivilegedBridgeBackend(new FakeBridgeBackendServices()).ReadSetting(new ReadSettingRequest { Setting = setting });
        Assert.Equal(BridgeStatus.Success, read.Status);
        Assert.Equal(expected, read.Payload!.Value);
        Assert.Equal(setting == ApprovedSetting.OpenXrActiveRuntime, read.Payload.Writable);
    }

    [Fact]
    public void ThePolicyIsReadLive()
    {
        var tray = new FakeBridgeBackendServices();
        var backend = new PrivilegedBridgeBackend(tray);
        Assert.True(backend.Policy().ChangesAllowed);
        tray.ChangesAllowed = false;
        tray.ObserveOnly = true;
        Assert.False(backend.Policy().ChangesAllowed);
        Assert.True(backend.Policy().ObserveOnly);
    }

    [Fact]
    public void HandlersCanOnlyBeRegisteredWithTheCatalogTypes()
    {
        var server = new BridgeServer(new BridgeServerOptions { ClientImageAllowed = _ => true, Policy = () => new BridgePolicyState { ChangesAllowed = false, ObserveOnly = false, BackendElevated = false } });
        Assert.Throws<ArgumentException>(() => server.Register<ApplySettingRequest, ApplySettingResponse>(BridgeOperation.RestartRuntimeService, (_, _, _) => Task.FromResult(BridgeResult<ApplySettingResponse>.Fail(BridgeStatus.InternalError, "no"))));
        Assert.Throws<ArgumentException>(() => server.Register<EmptyRequest, BackendStatusResponse>((BridgeOperation)99, (_, _, _) => Task.FromResult(BridgeResult<BackendStatusResponse>.Fail(BridgeStatus.InternalError, "no"))));
    }

    [Fact]
    public void TheJournalIsBoundedAndForgetsOldEntries()
    {
        var now = DateTimeOffset.UtcNow;
        var journal = new BridgeRequestJournal(() => now);
        var first = Guid.NewGuid();
        Assert.True(journal.TryBegin(first, BridgeOperation.RestartRuntimeService, out _));
        journal.Complete(first, BridgeStatus.Success, true, "done", null);
        for (var i = 0; i < BridgeRequestJournal.Capacity + 10; i++)
        {
            var id = Guid.NewGuid();
            journal.TryBegin(id, BridgeOperation.ApplyApprovedSetting, out _);
            journal.Complete(id, BridgeStatus.Success, true, "done", null);
        }

        Assert.True(journal.Count <= BridgeRequestJournal.Capacity);
        Assert.False(journal.TryGet(first, out _));

        var recent = Guid.NewGuid();
        journal.TryBegin(recent, BridgeOperation.RestartRuntimeService, out _);
        journal.Complete(recent, BridgeStatus.Success, true, "done", JsonSerializer.SerializeToElement(new { a = 1 }));
        now += BridgeRequestJournal.Retention + TimeSpan.FromMinutes(1);
        Assert.False(journal.TryGet(recent, out _));
    }

    [Fact]
    public void RestartGuardMappingsAreComplete()
    {
        foreach (var availability in Enum.GetValues<OvrServiceRestartAvailability>())
        {
            Assert.True(Enum.IsDefined(PrivilegedBridgeBackend.Map(availability)));
            Assert.True(Enum.IsDefined(PrivilegedBridgeBackend.StatusFor(availability)));
        }
    }

    [Fact]
    public void BridgeControlTextNeverClaimsAnUnverifiedSuccess()
    {
        var executed = BridgeControlText.DescribeResult(new BridgeCallResult<ApplySettingResponse> { Status = BridgeStatus.Timeout, Executed = true, Message = "m" }, null);
        var refused = BridgeControlText.DescribeResult(new BridgeCallResult<ApplySettingResponse> { Status = BridgeStatus.ChangesNotAllowed, Message = "m" }, null);
        var ok = BridgeControlText.DescribeResult(new BridgeCallResult<ApplySettingResponse> { Status = BridgeStatus.Success, Message = "m" }, "read back: SteamVR");

        Assert.Contains("NOT verified", executed);
        Assert.Contains("not changed", refused);
        Assert.Contains("verified by the tray", ok);
        Assert.Contains("read back: SteamVR", ok);
    }

    [Theory]
    [InlineData(BridgeConnectionState.Connected, "Connected")]
    [InlineData(BridgeConnectionState.AuthorizationRequired, "not elevated")]
    [InlineData(BridgeConnectionState.Unavailable, "unavailable")]
    [InlineData(BridgeConnectionState.Starting, "starting")]
    [InlineData(BridgeConnectionState.Untrusted, "Untrusted")]
    [InlineData(BridgeConnectionState.Incompatible, "Incompatible")]
    [InlineData(BridgeConnectionState.Disconnected, "Disconnected")]
    [InlineData(BridgeConnectionState.Refused, "Refused")]
    public void EveryClientStateIsExplained(BridgeConnectionState state, string expected) =>
        Assert.Contains(expected, BridgeControlText.DescribeState(state, "reason", BridgeStatus.BackendUnavailable, "message"), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void CapabilityRowsCoverEveryOperationAndSetting()
    {
        var capabilities = new PrivilegedBridgeBackend(new FakeBridgeBackendServices()).QueryCapabilities().Payload!;
        var rows = BridgeControlText.Rows(capabilities);
        Assert.Equal(Enum.GetValues<BridgeOperation>().Length + Enum.GetValues<ApprovedSetting>().Length, rows.Count);
    }

    [Fact]
    public void ReconnectBacksOffAndNeverSpins()
    {
        var interval = TimeSpan.Zero;
        var waits = new List<TimeSpan>();
        for (var i = 0; i < 10; i++)
        {
            interval = BridgeReconnectPolicy.Next(interval, succeeded: false);
            waits.Add(interval);
        }

        Assert.All(waits, wait => Assert.True(wait >= BridgeReconnectPolicy.FirstRetryInterval));
        Assert.Equal(BridgeReconnectPolicy.MaximumInterval, waits[^1]);
        Assert.True(waits.Zip(waits.Skip(1)).All(pair => pair.Second >= pair.First));
        Assert.Equal(BridgeReconnectPolicy.ConnectedInterval, BridgeReconnectPolicy.Next(BridgeReconnectPolicy.MaximumInterval, succeeded: true));
        Assert.True(BridgeReconnectPolicy.IsHealthy(BridgeConnectionState.AuthorizationRequired));
        Assert.False(BridgeReconnectPolicy.IsHealthy(BridgeConnectionState.Untrusted));
    }
}
