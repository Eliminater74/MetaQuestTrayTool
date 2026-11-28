using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Phase 4 SteamVR startup reliability (LIFE-005): what a SteamVR start request may do with SteamVR processes that
/// already exist. Pure decisions; no processes.
/// </summary>
public class SteamVrStartupReliabilityTests
{
    private static SteamVrLaunchState State(
        bool healthy = false,
        bool startup = false,
        bool server = false,
        double? serverAgeSeconds = null,
        bool any = false,
        bool steamLink = false) =>
        new(healthy, startup, server || healthy, serverAgeSeconds is { } s ? TimeSpan.FromSeconds(s) : null,
            any || server || healthy || startup, steamLink);

    [Fact]
    public void NothingRunning_Launches()
    {
        Assert.Equal(SteamVrLaunchAction.Launch, SteamVrLaunchPolicy.Decide(State(), restartIfRunning: false).Action);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SteamVrStillStarting_IsNeverStoppedOrStartedAgain(bool restartIfRunning)
    {
        // Scenario A / E: Steam Link or the user launched SteamVR a few seconds ago.
        var viaStartup = SteamVrLaunchPolicy.Decide(State(startup: true), restartIfRunning);
        var youngServer = SteamVrLaunchPolicy.Decide(State(server: true, serverAgeSeconds: 12), restartIfRunning);

        Assert.Equal(SteamVrLaunchAction.AlreadyStarting, viaStartup.Action);
        Assert.Equal(SteamVrLaunchAction.AlreadyStarting, youngServer.Action);
    }

    [Fact]
    public void ServerOfUnknownAge_IsTreatedAsStarting()
    {
        var decision = SteamVrLaunchPolicy.Decide(State(server: true, serverAgeSeconds: null), restartIfRunning: false);

        Assert.Equal(SteamVrLaunchAction.AlreadyStarting, decision.Action);
        Assert.Contains("could not be read", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void OldServerWithoutCompositor_IsALeftoverToClean()
    {
        var decision = SteamVrLaunchPolicy.Decide(State(server: true, serverAgeSeconds: 600), restartIfRunning: false);

        Assert.Equal(SteamVrLaunchAction.StopLeftoverThenLaunch, decision.Action);
    }

    [Fact]
    public void HelperProcessesWithoutServer_AreALeftoverToClean()
    {
        Assert.Equal(SteamVrLaunchAction.StopLeftoverThenLaunch,
            SteamVrLaunchPolicy.Decide(State(any: true), restartIfRunning: false).Action);
    }

    [Fact]
    public void HealthySteamVr_IsLeftRunningUnlessARestartIsRequested()
    {
        Assert.Equal(SteamVrLaunchAction.AlreadyRunning, SteamVrLaunchPolicy.Decide(State(healthy: true), false).Action);
        Assert.Equal(SteamVrLaunchAction.RestartThenLaunch, SteamVrLaunchPolicy.Decide(State(healthy: true), true).Action);
    }

    /// <summary>Scenario A: a Meta connect (true or a stale DeviceCache) must not restart or clean Steam Link's SteamVR.</summary>
    [Fact]
    public void SteamLinkOwnedSteamVr_IsNeitherRestartedNorCleaned()
    {
        var healthy = SteamVrLaunchPolicy.Decide(State(healthy: true, steamLink: true), restartIfRunning: true);
        var leftover = SteamVrLaunchPolicy.Decide(State(server: true, serverAgeSeconds: 600, steamLink: true), restartIfRunning: true);

        Assert.Equal(SteamVrLaunchAction.AlreadyRunning, healthy.Action);
        Assert.Contains("Steam Link", healthy.Reason, StringComparison.Ordinal);
        Assert.Equal(SteamVrLaunchAction.LeaveSteamLinkRuntime, leftover.Action);
    }

    [Fact]
    public void StartupGrace_IsOneMinute()
    {
        Assert.Equal(SteamVrLaunchAction.AlreadyStarting,
            SteamVrLaunchPolicy.Decide(State(server: true, serverAgeSeconds: 59), false).Action);
        Assert.Equal(SteamVrLaunchAction.StopLeftoverThenLaunch,
            SteamVrLaunchPolicy.Decide(State(server: true, serverAgeSeconds: 61), false).Action);
    }
}
