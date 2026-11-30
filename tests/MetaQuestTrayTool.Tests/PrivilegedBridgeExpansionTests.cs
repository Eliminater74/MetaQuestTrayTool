using System.Text;
using MetaQuestTrayTool.Bridge.Client;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Bridge;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Bridge phase 2: OVRService start / stop, OVRService startup type, PreventDashLaunch, read-only CoreChannel,
/// protocol 2 gating, the shared client snapshot and monitor, and Bridge Control's availability. Real pipes, fake tray.
/// </summary>
public class PrivilegedBridgeExpansionTests
{
    private static async Task<T> With<T>(FakeBridgeBackendServices tray, Func<BridgeClient, Task<T>> call)
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        return await call(BridgeTestSupport.Client(pipe));
    }

    [Fact]
    public async Task StartingAStoppedServiceIsReadBackAsRunning()
    {
        var tray = new FakeBridgeBackendServices { Service = new(true, "Stopped", "Manual", false) };
        var result = await With(tray, c => c.StartRuntimeServiceAsync());

        Assert.Equal(BridgeStatus.Success, result.Status);
        Assert.True(result.Executed);
        Assert.Equal("Stopped", result.Payload!.StatusBefore);
        Assert.Equal("Running", result.Payload.StatusAfter);
        Assert.True(result.Payload.Changed);
        Assert.Equal(1, tray.StartCalls);
    }

    [Fact]
    public async Task StartingARunningServiceChangesNothing()
    {
        var tray = new FakeBridgeBackendServices();
        var result = await With(tray, c => c.StartRuntimeServiceAsync());

        Assert.Equal(BridgeStatus.Success, result.Status);
        Assert.False(result.Executed);
        Assert.False(result.Payload!.Changed);
        Assert.Equal(0, tray.StartCalls);
    }

    [Theory]
    [InlineData("missing", BridgeStatus.NotAvailable)]
    [InlineData("busy", BridgeStatus.Busy)]
    [InlineData("fails", BridgeStatus.VerificationFailed)]
    [InlineData("changes-off", BridgeStatus.ChangesNotAllowed)]
    [InlineData("observe-only", BridgeStatus.BlockedObserveOnly)]
    [InlineData("not-elevated", BridgeStatus.AdministratorRequired)]
    public async Task StartIsRefusedOrReportedHonestly(string variant, BridgeStatus expected)
    {
        var tray = new FakeBridgeBackendServices
        {
            Service = new(variant != "missing", "Stopped", "Manual", variant == "busy"),
            StartFails = variant == "fails",
            ChangesAllowed = variant != "changes-off",
            ObserveOnly = variant == "observe-only",
            BackendElevated = variant != "not-elevated"
        };

        var result = await With(tray, c => c.StartRuntimeServiceAsync());

        Assert.Equal(expected, result.Status);
        Assert.Equal(variant == "fails" ? 1 : 0, tray.StartCalls);
    }

    [Fact]
    public async Task AConfirmedStopWithNoSessionIsReadBackAsStopped()
    {
        var tray = new FakeBridgeBackendServices();
        var result = await With(tray, c => c.StopRuntimeServiceAsync(confirmed: true));

        Assert.Equal(BridgeStatus.Success, result.Status);
        Assert.True(result.Executed);
        Assert.Equal("Stopped", result.Payload!.StatusAfter);
        Assert.Equal(1, tray.StopCalls);
        Assert.True(tray.AssessCalls >= 1, "the session guard is checked right before the stop");
    }

    [Theory]
    [InlineData("unconfirmed", BridgeStatus.ConfirmationRequired)]
    [InlineData("session", BridgeStatus.BlockedActivePcvr)]
    [InlineData("profile", BridgeStatus.BlockedProfileActive)]
    [InlineData("busy", BridgeStatus.Busy)]
    [InlineData("observe-only", BridgeStatus.BlockedObserveOnly)]
    public async Task StopsAreRefusedBeforeTheyRun(string variant, BridgeStatus expected)
    {
        var tray = new FakeBridgeBackendServices
        {
            ObserveOnly = variant == "observe-only",
            Assessment = variant switch
            {
                "session" => new(OvrServiceRestartAvailability.BlockedActiveSession, "A VR session is active (Meta Air Link), so OVRService was not restarted."),
                "profile" => new(OvrServiceRestartAvailability.BlockedProfileActive, "A profile is active."),
                "busy" => new(OvrServiceRestartAvailability.BlockedServiceBusy, "Another operation is running."),
                _ => new(OvrServiceRestartAvailability.Allowed, "ok")
            }
        };

        var result = await With(tray, c => c.StopRuntimeServiceAsync(confirmed: variant != "unconfirmed"));

        Assert.Equal(expected, result.Status);
        Assert.False(result.Executed);
        Assert.Equal(0, tray.StopCalls);
        if (variant == "session")
        {
            Assert.Contains("not stopped", result.Message);
        }
    }

    [Fact]
    public async Task AStopThatDoesNotTakeIsAVerificationFailure()
    {
        var tray = new FakeBridgeBackendServices { StopFails = true };
        var result = await With(tray, c => c.StopRuntimeServiceAsync(confirmed: true));

        Assert.Equal(BridgeStatus.VerificationFailed, result.Status);
        Assert.True(result.Executed);
    }

    [Fact]
    public async Task StopAndRestartShareOneCooldown()
    {
        var tray = new FakeBridgeBackendServices();
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);

        Assert.Equal(BridgeStatus.Success, (await client.StopRuntimeServiceAsync(confirmed: true)).Status);
        tray.Service = tray.Service with { Status = "Running" };
        var restart = await client.RestartRuntimeServiceAsync(confirmed: true);
        var stopAgain = await client.StopRuntimeServiceAsync(confirmed: true);

        Assert.Equal(BridgeStatus.Busy, restart.Status);
        Assert.Contains("wait", restart.Message);
        Assert.Equal(BridgeStatus.Busy, stopAgain.Status);
        Assert.Equal(0, tray.RestartCalls);
        Assert.Equal(1, tray.StopCalls);

        var capabilities = await client.QueryCapabilitiesAsync();
        Assert.Equal(BridgeAvailability.Busy, capabilities.Payload!.Operations.Single(o => o.Operation == BridgeOperation.StopRuntimeService).Availability);
    }

    [Fact]
    public async Task SimultaneousDisruptiveRequestsCannotBothRun()
    {
        using var gate = new ManualResetEventSlim();
        var tray = new FakeBridgeBackendServices { RestartGate = gate };
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;

        var first = BridgeTestSupport.Client(pipe).StopRuntimeServiceAsync(confirmed: true);
        await PrivilegedBridgeTransportTests.WaitFor(() => tray.StopCalls == 1);
        var during = await Task.WhenAll(
            BridgeTestSupport.Client(pipe).RestartRuntimeServiceAsync(confirmed: true),
            BridgeTestSupport.Client(pipe).RestartRuntimeServiceAsync(confirmed: true));
        gate.Set();

        Assert.All(during, r => Assert.Equal(BridgeStatus.Busy, r.Status));
        Assert.Equal(BridgeStatus.Success, (await first).Status);
        Assert.Equal(0, tray.RestartCalls);
    }

    [Fact]
    public async Task AReplayedStopIdentifierIsNeverRunTwice()
    {
        var tray = new FakeBridgeBackendServices();
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);
        var id = Guid.NewGuid();

        await client.StopRuntimeServiceAsync(confirmed: true, requestId: id);
        tray.Service = tray.Service with { Status = "Running" };
        var replay = await client.StopRuntimeServiceAsync(confirmed: true, requestId: id);

        Assert.Equal(BridgeStatus.DuplicateRequest, replay.Status);
        Assert.Equal(1, tray.StopCalls);
    }

    [Theory]
    [InlineData("Automatic", "Manual", "Automatic")]
    [InlineData("Manual", "Automatic", "Manual")]
    public async Task TheStartupTypeIsChangedAndReadBack(string value, string before, string expected)
    {
        var tray = new FakeBridgeBackendServices { ServiceStartup = before };
        var result = await With(tray, c => c.ApplySettingAsync(ApprovedSetting.OvrServiceStartup, value, confirmed: true));

        Assert.Equal(BridgeStatus.Success, result.Status);
        Assert.True(result.Payload!.Verified);
        Assert.Equal(expected, result.Payload.ReadBackValue);
        Assert.Equal(1, tray.StartupCalls);
    }

    [Fact]
    public async Task TheStartupTypeNeedsConfirmation()
    {
        var tray = new FakeBridgeBackendServices();
        var result = await With(tray, c => c.ApplySettingAsync(ApprovedSetting.OvrServiceStartup, "Automatic", confirmed: false));

        Assert.Equal(BridgeStatus.ConfirmationRequired, result.Status);
        Assert.Equal(0, tray.StartupCalls);
    }

    [Theory]
    [InlineData("Disabled")]
    [InlineData("automatic")]
    [InlineData("Boot")]
    public async Task OnlyAutomaticAndManualAreAccepted(string value)
    {
        var tray = new FakeBridgeBackendServices();
        var result = await With(tray, c => c.ApplySettingAsync(ApprovedSetting.OvrServiceStartup, value, confirmed: true));

        Assert.Equal(BridgeStatus.InvalidRequest, result.Status);
        Assert.Equal(0, tray.StartupCalls);
    }

    [Fact]
    public async Task AStartupChangeThatDoesNotTakeIsReportedAsSuch()
    {
        var tray = new FakeBridgeBackendServices { StartupWriteFails = true };
        var result = await With(tray, c => c.ApplySettingAsync(ApprovedSetting.OvrServiceStartup, "Automatic", confirmed: true));

        Assert.Equal(BridgeStatus.VerificationFailed, result.Status);
        Assert.False(result.Executed);
        Assert.Equal("Manual", result.Payload!.ReadBackValue);
    }

    [Fact]
    public async Task TheStartupTypeIsNotChangedForAMissingOrBusyService()
    {
        var missing = new FakeBridgeBackendServices { Service = new(false, "NotFound", "unknown", false) };
        var busy = new FakeBridgeBackendServices { Service = new(true, "Running", "Manual", true) };

        Assert.Equal(BridgeStatus.NotAvailable, (await With(missing, c => c.ApplySettingAsync(ApprovedSetting.OvrServiceStartup, "Automatic", confirmed: true))).Status);
        Assert.Equal(BridgeStatus.Busy, (await With(busy, c => c.ApplySettingAsync(ApprovedSetting.OvrServiceStartup, "Automatic", confirmed: true))).Status);
        Assert.Equal(0, missing.StartupCalls + busy.StartupCalls);
    }

    [Theory]
    [InlineData("On", false, true)]
    [InlineData("Off", true, false)]
    public async Task PreventDashLaunchIsChangedAndReadBack(string value, bool before, bool after)
    {
        var tray = new FakeBridgeBackendServices { PreventDash = before };
        var result = await With(tray, c => c.ApplySettingAsync(ApprovedSetting.PreventDashLaunch, value, confirmed: true));

        Assert.Equal(BridgeStatus.Success, result.Status);
        Assert.True(result.Executed);
        Assert.Equal(after, tray.PreventDash);
        Assert.Equal(value, result.Payload!.ReadBackValue);
    }

    [Fact]
    public async Task PreventDashLaunchNeedsConfirmationAndExactValues()
    {
        var tray = new FakeBridgeBackendServices();
        Assert.Equal(BridgeStatus.ConfirmationRequired, (await With(tray, c => c.ApplySettingAsync(ApprovedSetting.PreventDashLaunch, "On", confirmed: false))).Status);
        Assert.Equal(BridgeStatus.InvalidRequest, (await With(tray, c => c.ApplySettingAsync(ApprovedSetting.PreventDashLaunch, "1", confirmed: true))).Status);
        Assert.Equal(0, tray.PreventDashCalls);
    }

    [Fact]
    public async Task APreventDashLaunchWriteThatFailsIsAVerificationFailure()
    {
        var tray = new FakeBridgeBackendServices { PreventDashWriteFails = true };
        var result = await With(tray, c => c.ApplySettingAsync(ApprovedSetting.PreventDashLaunch, "On", confirmed: true));

        Assert.Equal(BridgeStatus.VerificationFailed, result.Status);
        Assert.Contains("Administrator", result.Message);
    }

    [Fact]
    public async Task CoreChannelCanBeReadButNotChanged()
    {
        var tray = new FakeBridgeBackendServices { CoreChannelValue = "NO_UPDATES" };
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);

        var read = await client.ReadSettingAsync(ApprovedSetting.CoreChannel);
        var write = await client.ApplySettingAsync(ApprovedSetting.CoreChannel, "LIVE", confirmed: true);

        Assert.Equal("NO_UPDATES", read.Payload!.Value);
        Assert.False(read.Payload.Writable);
        Assert.Equal(BridgeStatus.InvalidRequest, write.Status);
    }

    [Theory]
    [InlineData(ApprovedSetting.OvrServiceStartup, "Manual")]
    [InlineData(ApprovedSetting.PreventDashLaunch, "Off")]
    public async Task TheNewSettingsCanBeRead(ApprovedSetting setting, string expected)
    {
        var read = await With(new FakeBridgeBackendServices(), c => c.ReadSettingAsync(setting));
        Assert.Equal(expected, read.Payload!.Value);
        Assert.True(read.Payload.Writable);
    }

    private static byte[] Request(int version, string operation, string? payload = null) => Encoding.UTF8.GetBytes(
        $"{{\"ProtocolVersion\":{version},\"RequestId\":\"{Guid.NewGuid()}\",\"Operation\":\"{operation}\"{(payload is null ? string.Empty : ",\"Payload\":" + payload)}}}");

    [Fact]
    public async Task AProtocol1ConnectionCannotUseProtocol2Operations()
    {
        var tray = new FakeBridgeBackendServices { Service = new(true, "Stopped", "Manual", false) };
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);

        var start = await client.ExchangeAsync(BridgeProtocol.BuildPreamble(1), Request(1, "StartRuntimeService"), TimeSpan.FromSeconds(10), CancellationToken.None);
        var read = await client.ExchangeAsync(BridgeProtocol.BuildPreamble(1), Request(1, "ReadApprovedSetting", "{\"Setting\":\"CoreChannel\"}"), TimeSpan.FromSeconds(10), CancellationToken.None);
        var old = await client.ExchangeAsync(BridgeProtocol.BuildPreamble(1), Request(1, "QueryBackendStatus"), TimeSpan.FromSeconds(10), CancellationToken.None);

        Assert.Equal(BridgeStatus.UnsupportedOperation, start.Status);
        Assert.Contains("protocol 2", start.Message);
        Assert.Equal(BridgeStatus.UnsupportedOperation, read.Status);
        Assert.Equal(BridgeStatus.Success, old.Status);
        Assert.Equal(0, tray.StartCalls);
    }

    [Fact]
    public async Task AProtocol1ClientSeesOnlyWhatItKnows()
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer();
        await using var _s = server;
        var exchange = await BridgeTestSupport.Client(pipe).ExchangeAsync(BridgeProtocol.BuildPreamble(1), Request(1, "QueryCapabilities"), TimeSpan.FromSeconds(10), CancellationToken.None);

        Assert.Equal(BridgeStatus.Success, exchange.Status);
        var capabilities = MetaQuestTrayTool.Bridge.Serialization.BridgeJson.TryDeserializePayload(exchange.Response!.Payload, typeof(CapabilitiesResponse), out var parsed, out _)
            ? (CapabilitiesResponse)parsed! : null;
        Assert.NotNull(capabilities);
        Assert.DoesNotContain(capabilities!.Operations, o => o.Operation is BridgeOperation.StartRuntimeService or BridgeOperation.StopRuntimeService);
        Assert.DoesNotContain(capabilities.Settings, s => s.Setting is ApprovedSetting.CoreChannel or ApprovedSetting.PreventDashLaunch or ApprovedSetting.OvrServiceStartup);
        Assert.Equal(8, capabilities.Operations.Count);
    }

    [Fact]
    public async Task AProtocol2ClientSeesEverything()
    {
        var capabilities = await With(new FakeBridgeBackendServices(), c => c.QueryCapabilitiesAsync());
        Assert.Equal(Enum.GetValues<BridgeOperation>().Length, capabilities.Payload!.Operations.Count);
        Assert.Equal(Enum.GetValues<ApprovedSetting>().Length, capabilities.Payload.Settings.Count);
    }

    [Fact]
    public void EveryProtocol2AdditionIsMarked()
    {
        Assert.All(new[] { BridgeOperation.StartRuntimeService, BridgeOperation.StopRuntimeService },
            op => Assert.Equal(2, BridgeOperationCatalog.All[op].IntroducedIn));
        Assert.All(BridgeOperationCatalog.All.Values.Where(d => d.Operation < BridgeOperation.StartRuntimeService), d => Assert.Equal(1, d.IntroducedIn));
        Assert.All(new[] { ApprovedSetting.OvrServiceStartup, ApprovedSetting.PreventDashLaunch, ApprovedSetting.CoreChannel },
            s => Assert.Equal(2, ApprovedSettingCatalog.IntroducedIn(s)));
        Assert.True(ApprovedSettingCatalog.RequiresConfirmation(ApprovedSetting.OvrServiceStartup));
        Assert.True(ApprovedSettingCatalog.RequiresConfirmation(ApprovedSetting.PreventDashLaunch));
        Assert.False(ApprovedSettingCatalog.RequiresConfirmation(ApprovedSetting.OpenXrActiveRuntime));
        Assert.False(ApprovedSettingCatalog.IsWritable(ApprovedSetting.CoreChannel));
    }

    [Fact]
    public async Task TheRejectionSelfTestStillPassesAtProtocol2()
    {
        var tray = new FakeBridgeBackendServices();
        var results = await With(tray, c => BridgeSelfTest.RunAsync(c));
        Assert.All(results, r => Assert.True(r.Passed, r.Name + ": " + r.Actual));
        Assert.Equal(0, tray.RestartCalls + tray.StopCalls + tray.StartupCalls + tray.PreventDashCalls + tray.SwitchCalls);
    }

    private static BridgeSnapshot Snapshot(CapabilitiesResponse? capabilities, BridgeEndpointTrust trust = BridgeEndpointTrust.ElevatedBackend, ServiceStatusResponse? service = null, RuntimeConfigurationResponse? runtime = null) => new()
    {
        TakenUtc = DateTimeOffset.UtcNow,
        State = trust == BridgeEndpointTrust.ElevatedBackend ? BridgeConnectionState.Connected : BridgeConnectionState.AuthorizationRequired,
        Trust = trust,
        Status = new PrivilegedBridgeBackend(new FakeBridgeBackendServices()).QueryBackendStatus().Payload,
        Capabilities = capabilities,
        Service = service,
        Runtime = runtime
    };

    [Fact]
    public void TheSnapshotExplainsWhyAChangeIsUnavailable()
    {
        var tray = new FakeBridgeBackendServices { ChangesAllowed = false };
        var snapshot = Snapshot(new PrivilegedBridgeBackend(tray).QueryCapabilities().Payload);

        var (allowed, reason) = snapshot.CanRequest(BridgeOperation.StopRuntimeService);
        var (settingAllowed, settingReason) = snapshot.CanChange(ApprovedSetting.PreventDashLaunch, "On");

        Assert.False(allowed);
        Assert.Contains("turned off", reason);
        Assert.False(settingAllowed);
        Assert.Contains("turned off", settingReason);
        Assert.True(snapshot.CanRequest(BridgeOperation.QueryServiceStatus).Allowed);
    }

    [Fact]
    public void TheSnapshotNeverOffersChangesToAnUnprovenEndpoint()
    {
        var snapshot = Snapshot(new PrivilegedBridgeBackend(new FakeBridgeBackendServices()).QueryCapabilities().Payload, BridgeEndpointTrust.UnelevatedBackend);
        Assert.False(snapshot.CanRequest(BridgeOperation.StartRuntimeService).Allowed);
        Assert.Contains("Administrator", snapshot.CanChange(ApprovedSetting.OpenXrActiveRuntime, "Meta").Reason);
        Assert.True(snapshot.CanRequest(BridgeOperation.QueryCapabilities).Allowed);
    }

    [Fact]
    public void TheSnapshotRejectsValuesOutsideTheAllowlistAndUnknownOperations()
    {
        var full = Snapshot(new PrivilegedBridgeBackend(new FakeBridgeBackendServices()).QueryCapabilities().Payload);
        Assert.False(full.CanChange(ApprovedSetting.OvrServiceStartup, "Disabled").Allowed);
        Assert.False(full.CanChange(ApprovedSetting.CoreChannel, "LIVE").Allowed);
        Assert.True(full.CanChange(ApprovedSetting.OvrServiceStartup, "Manual").Allowed);

        var older = Snapshot(new PrivilegedBridgeBackend(new FakeBridgeBackendServices()).QueryCapabilities(protocolVersion: 1).Payload);
        Assert.Contains("older protocol", older.CanRequest(BridgeOperation.StartRuntimeService).Reason);
        Assert.True(BridgeSnapshot.NeedsConfirmation(BridgeOperation.ApplyApprovedSetting, ApprovedSetting.PreventDashLaunch));
        Assert.False(BridgeSnapshot.NeedsConfirmation(BridgeOperation.StartRuntimeService));
    }

    [Fact]
    public async Task TheMonitorTakesFullSnapshotsAndBacksOffWhileTheTrayIsAway()
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer();
        var monitor = new BridgeStatusMonitor(BridgeTestSupport.Client(pipe));
        var seen = new List<BridgeSnapshot>();
        monitor.SnapshotChanged += (_, s) => { lock (seen) { seen.Add(s); } };

        var connected = await monitor.RefreshAsync();
        Assert.True(connected.Connected);
        Assert.NotNull(connected.Capabilities);
        Assert.NotNull(connected.Service);
        Assert.NotNull(connected.Runtime);
        Assert.Equal(BridgeReconnectPolicy.ConnectedInterval, monitor.Interval);

        await server.StopAsync(TimeSpan.FromSeconds(5));
        var away = await monitor.RefreshAsync();
        var stillAway = await monitor.RefreshAsync();

        Assert.False(away.Connected);
        Assert.False(string.IsNullOrWhiteSpace(away.Problem));
        Assert.True(monitor.Interval > BridgeReconnectPolicy.ConnectedInterval);
        Assert.False(stillAway.CanRequest(BridgeOperation.QueryBackendStatus).Allowed);
        Assert.Equal(3, seen.Count);
        Assert.Same(stillAway, monitor.Current);
    }

    [Fact]
    public async Task TheMonitorPollsInTheBackgroundAndStopsCleanly()
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer();
        await using var _s = server;
        var monitor = new BridgeStatusMonitor(BridgeTestSupport.Client(pipe));
        var first = new TaskCompletionSource<BridgeSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.SnapshotChanged += (_, s) => first.TrySetResult(s);

        monitor.Start();
        monitor.Start();
        var snapshot = await first.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await monitor.StopAsync();

        Assert.True(snapshot.Connected);
        await monitor.DisposeAsync();
    }

    [Fact]
    public void BridgeControlOffersOnlyWhatTheTrayWouldAccept()
    {
        var tray = new FakeBridgeBackendServices { PreventDash = false };
        var backend = new PrivilegedBridgeBackend(tray);
        var snapshot = Snapshot(backend.QueryCapabilities().Payload, service: backend.QueryServiceStatus().Payload, runtime: backend.QueryRuntimeConfiguration().Payload);

        var availability = BridgeControlText.Availability(snapshot);

        Assert.False(availability[BridgeControlText.OpenXrMeta].Allowed);
        Assert.Contains("already", availability[BridgeControlText.OpenXrMeta].Reason);
        Assert.True(availability[BridgeControlText.OpenXrSteamVr].Allowed);
        Assert.False(availability[BridgeControlText.ServiceStart].Allowed);
        Assert.True(availability[BridgeControlText.ServiceStop].Allowed);
        Assert.True(availability[BridgeControlText.PreventDashOn].Allowed);
        Assert.Contains("All approved changes are available now", BridgeControlText.DescribeRestrictions(availability.Where(a => a.Value.Allowed).ToDictionary()));
        Assert.Contains("Start OVRService: OVRService is already running.", BridgeControlText.DescribeRestrictions(availability));
    }

    [Fact]
    public void BridgeControlExplainsEveryDisabledButtonDuringASession()
    {
        var tray = new FakeBridgeBackendServices
        {
            Session = new(true, "Meta Air Link"),
            Assessment = new(OvrServiceRestartAvailability.BlockedActiveSession, "A VR session is active (Meta Air Link).")
        };
        var backend = new PrivilegedBridgeBackend(tray);
        var snapshot = Snapshot(backend.QueryCapabilities().Payload, service: backend.QueryServiceStatus().Payload, runtime: backend.QueryRuntimeConfiguration().Payload);

        var availability = BridgeControlText.Availability(snapshot);
        var text = BridgeControlText.DescribeRestrictions(availability);

        Assert.False(availability[BridgeControlText.ServiceStop].Allowed);
        Assert.False(availability[BridgeControlText.ServiceRestart].Allowed);
        Assert.Contains("Air Link", text);
        Assert.Equal("Changes are unavailable until the tray is connected.", BridgeControlText.DescribeRestrictions(new Dictionary<string, (bool, string)>()));
    }
}
