using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// SteamVR exit handling under PreventDashLaunch (Phase 3, LIFE-001 … LIFE-004). Pure state machine: observations and
/// a monotonic time go in, decisions come out; no processes, timers or sleeps.
/// </summary>
public class SteamVrExitCoordinatorTests
{
    private static readonly TimeSpan T0 = TimeSpan.FromMinutes(1);

    internal static SteamVrRuntimeObservation Obs(
        bool meta = false,
        bool healthy = false,
        bool server = false,
        bool startup = false,
        bool any = false,
        bool steamLink = false,
        bool dashBlocked = true,
        bool predates = false) =>
        new(meta, healthy, server || healthy, startup, any || server || healthy || startup, steamLink, dashBlocked, predates);

    private static SteamVrExitCoordinator ArmedOverMeta()
    {
        var exit = new SteamVrExitCoordinator();
        Assert.Equal(SteamVrExitActionKind.Armed, exit.Arm(SteamVrArmSource.Observed, Obs(meta: true, healthy: true)).Kind);
        return exit;
    }

    /// <summary>Drives a watched run to a confirmed exit while Meta Link still streams; returns the final decision.</summary>
    private static SteamVrExitDecision ExitOverMeta(SteamVrExitCoordinator exit, TimeSpan now)
    {
        Assert.Equal(SteamVrExitActionKind.None, exit.ObserveWatch(Obs(meta: true, healthy: true), now).Kind);
        Assert.Equal(SteamVrExitActionKind.None, exit.ObserveWatch(Obs(meta: true), now + TimeSpan.FromSeconds(5)).Kind);
        return exit.ObserveWatch(Obs(meta: true), now + TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void SteamLinkSession_NeverArmsTheExitWatch()
    {
        var exit = new SteamVrExitCoordinator();

        var decision = exit.Arm(SteamVrArmSource.Observed, Obs(healthy: true, steamLink: true));

        Assert.Equal(SteamVrExitActionKind.None, decision.Kind);
        Assert.Equal(SteamVrExitPhase.Disarmed, exit.Phase);
    }

    [Fact]
    public void SteamVrWithoutHeadsetOrStream_NeverArms()
    {
        var exit = new SteamVrExitCoordinator();

        Assert.Equal(SteamVrExitActionKind.None, exit.Arm(SteamVrArmSource.Baseline, Obs(server: true)).Kind);
        Assert.Equal(SteamVrExitActionKind.None, exit.OnLinkPoll(Obs(healthy: true), T0, exitHandlingEnabled: true).Arm.Kind);
        Assert.Equal(SteamVrExitPhase.Disarmed, exit.Phase);
    }

    [Fact]
    public void SteamVrOverMetaLink_NormalExit_RequestsExactlyOneRecovery()
    {
        var exit = ArmedOverMeta();

        var decision = ExitOverMeta(exit, T0);

        Assert.Equal(SteamVrExitActionKind.BeginOvrRecovery, decision.Kind);
        Assert.Equal(1, decision.OperationId);
        Assert.Equal(SteamVrExitPhase.Recovering, exit.Phase);
        Assert.True(exit.HoldsAutoLaunch);
        // Further ticks while recovering do nothing.
        Assert.Equal(SteamVrExitActionKind.None, exit.ObserveWatch(Obs(meta: true), T0 + TimeSpan.FromSeconds(15)).Kind);
    }

    [Fact]
    public void SteamVrExitAfterMetaStreamAlreadyDropped_LeavesOvrServiceAlone()
    {
        var exit = ArmedOverMeta();
        exit.ObserveWatch(Obs(meta: true, healthy: true), T0);
        exit.ObserveWatch(Obs(), T0 + TimeSpan.FromSeconds(5));

        var decision = exit.ObserveWatch(Obs(), T0 + TimeSpan.FromSeconds(10));

        Assert.Equal(SteamVrExitActionKind.RecoveryNotNeeded, decision.Kind);
        Assert.Equal(SteamVrExitPhase.Disarmed, exit.Phase);
    }

    [Fact]
    public void ManualStartWithoutMetaStream_ExitDoesNotStopOvrService()
    {
        var exit = new SteamVrExitCoordinator();
        Assert.Equal(SteamVrExitActionKind.Armed, exit.Arm(SteamVrArmSource.Manual, Obs(healthy: true)).Kind);
        exit.ObserveWatch(Obs(healthy: true), T0);
        exit.ObserveWatch(Obs(), T0 + TimeSpan.FromSeconds(5));

        // Meta started streaming only after SteamVR was gone: SteamVR never ran over it.
        var decision = exit.ObserveWatch(Obs(meta: true), T0 + TimeSpan.FromSeconds(10));

        Assert.Equal(SteamVrExitActionKind.RecoveryNotNeeded, decision.Kind);
    }

    [Fact]
    public void CompositorGoneAfterHealthySession_StopsLeftoverOnlyAfterThreePollsThenRecovers()
    {
        var exit = ArmedOverMeta();
        exit.ObserveWatch(Obs(meta: true, healthy: true), T0);

        var first = exit.ObserveWatch(Obs(meta: true, server: true), T0 + TimeSpan.FromSeconds(5));
        var second = exit.ObserveWatch(Obs(meta: true, server: true), T0 + TimeSpan.FromSeconds(10));
        var stop = exit.ObserveWatch(Obs(meta: true, server: true), T0 + TimeSpan.FromSeconds(15));
        var recover = exit.ObserveWatch(Obs(meta: true), T0 + TimeSpan.FromSeconds(20));

        Assert.Equal(SteamVrExitActionKind.None, first.Kind);
        Assert.Equal(SteamVrExitActionKind.None, second.Kind);
        Assert.Equal(SteamVrExitActionKind.StopCompositorlessRuntime, stop.Kind);
        Assert.Equal(SteamVrExitActionKind.BeginOvrRecovery, recover.Kind);
    }

    /// <summary>Phase 4: a compositor that crashes and is restarted by vrserver within two polls is not killed.</summary>
    [Fact]
    public void CompositorCrashRestart_IsNotStopped()
    {
        var exit = ArmedOverMeta();
        exit.ObserveWatch(Obs(meta: true, healthy: true), T0);

        var gone1 = exit.ObserveWatch(Obs(meta: true, server: true), T0 + TimeSpan.FromSeconds(5));
        var gone2 = exit.ObserveWatch(Obs(meta: true, server: true), T0 + TimeSpan.FromSeconds(10));
        var back = exit.ObserveWatch(Obs(meta: true, healthy: true), T0 + TimeSpan.FromSeconds(15));
        var gone3 = exit.ObserveWatch(Obs(meta: true, server: true), T0 + TimeSpan.FromSeconds(20));

        Assert.All(new[] { gone1, gone2, back, gone3 }, decision => Assert.Equal(SteamVrExitActionKind.None, decision.Kind));
        Assert.Equal(SteamVrExitPhase.Watching, exit.Phase);
    }

    /// <summary>
    /// Phase 4, scenario 10.1: Steam Link ended but its SteamVR is still closing when Air Link connects. That SteamVR
    /// started before the Meta stream, so it is not "SteamVR over Meta Link" and its exit must not stop OVRService.
    /// </summary>
    [Fact]
    public void SteamVrLeftFromAnEarlierSession_DoesNotArmOverANewMetaStream()
    {
        var exit = new SteamVrExitCoordinator();

        var poll = exit.OnLinkPoll(Obs(meta: true, server: true, predates: true), T0, exitHandlingEnabled: true);
        var gone = exit.ObserveWatch(Obs(meta: true), T0 + TimeSpan.FromSeconds(5));

        Assert.Equal(SteamVrExitActionKind.NotArmed, poll.Arm.Kind);
        Assert.Equal(SteamVrExitPhase.Disarmed, exit.Phase);
        Assert.Equal(SteamVrExitActionKind.None, gone.Kind);
        // An explicit start or the auto-launch on this stream still arms.
        Assert.Equal(SteamVrExitActionKind.Armed, exit.Arm(SteamVrArmSource.AutoLaunch, Obs(meta: true, startup: true, predates: true)).Kind);
    }

    [Fact]
    public void ExitWhileSteamLinkOwnsTheSession_LeavesOvrServiceAlone()
    {
        var exit = ArmedOverMeta();
        exit.ObserveWatch(Obs(meta: true, healthy: true), T0);
        exit.ObserveWatch(Obs(meta: true, steamLink: true), T0 + TimeSpan.FromSeconds(5));

        var decision = exit.ObserveWatch(Obs(meta: true, steamLink: true), T0 + TimeSpan.FromSeconds(10));

        Assert.Equal(SteamVrExitActionKind.RecoveryNotNeeded, decision.Kind);
        Assert.Contains("Steam Link owns", decision.Message, StringComparison.Ordinal);
    }

    /// <summary>Phase 4: PreventDash preferred but the registry value is off (for example Meta reset it): Dash returns on its own.</summary>
    [Fact]
    public void ExitWhenDashIsNotActuallyBlocked_LeavesOvrServiceAlone()
    {
        var exit = ArmedOverMeta();
        exit.ObserveWatch(Obs(meta: true, healthy: true, dashBlocked: false), T0);
        exit.ObserveWatch(Obs(meta: true, dashBlocked: false), T0 + TimeSpan.FromSeconds(5));

        var decision = exit.ObserveWatch(Obs(meta: true, dashBlocked: false), T0 + TimeSpan.FromSeconds(10));

        Assert.Equal(SteamVrExitActionKind.RecoveryNotNeeded, decision.Kind);
        Assert.Contains("PreventDashLaunch is not set", decision.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SteamVrRestartingQuickly_IsNotAnExit()
    {
        var exit = ArmedOverMeta();
        exit.ObserveWatch(Obs(meta: true, healthy: true), T0);
        exit.ObserveWatch(Obs(meta: true), T0 + TimeSpan.FromSeconds(5));

        // vrstartup back within one poll: SteamVR restarting itself.
        var decision = exit.ObserveWatch(Obs(meta: true, startup: true), T0 + TimeSpan.FromSeconds(10));
        var after = exit.ObserveWatch(Obs(meta: true), T0 + TimeSpan.FromSeconds(15));

        Assert.Equal(SteamVrExitActionKind.None, decision.Kind);
        Assert.Equal(SteamVrExitActionKind.None, after.Kind);
        Assert.Equal(SteamVrExitPhase.Watching, exit.Phase);
    }

    [Fact]
    public void VrServerThatNeverBecomesHealthy_IsStoppedOnceAfterTheWait()
    {
        var exit = new SteamVrExitCoordinator();
        exit.Arm(SteamVrArmSource.Manual, Obs(meta: true, server: true));
        SteamVrExitDecision last = default;
        for (var i = 0; i < SteamVrExitCoordinator.MaxWaitForSteamVrPolls; i++)
        {
            last = exit.ObserveWatch(Obs(meta: true, server: true), T0 + TimeSpan.FromSeconds(5 * i));
        }

        Assert.Equal(SteamVrExitActionKind.StopNeverHealthyRuntime, last.Kind);
    }

    [Fact]
    public void VrServerThatNeverAppears_Disarms()
    {
        var exit = new SteamVrExitCoordinator();
        exit.Arm(SteamVrArmSource.AutoLaunch, Obs(meta: true));
        SteamVrExitDecision last = default;
        for (var i = 0; i < SteamVrExitCoordinator.MaxWaitForSteamVrPolls; i++)
        {
            last = exit.ObserveWatch(Obs(meta: true), T0 + TimeSpan.FromSeconds(5 * i));
        }

        Assert.Equal(SteamVrExitActionKind.Disarmed, last.Kind);
        Assert.Equal(SteamVrExitPhase.Disarmed, exit.Phase);
    }

    [Theory]
    [InlineData(SteamVrArmSource.Observed)]
    [InlineData(SteamVrArmSource.Baseline)]
    [InlineData(SteamVrArmSource.AutoLaunch)]
    [InlineData(SteamVrArmSource.Manual)]
    public void NothingArmsWhileARecoveryRuns(SteamVrArmSource source)
    {
        var exit = ArmedOverMeta();
        ExitOverMeta(exit, T0);

        var decision = exit.Arm(source, Obs(meta: true, healthy: true));

        Assert.Equal(SteamVrExitActionKind.NotArmed, decision.Kind);
        Assert.Equal(SteamVrExitPhase.Recovering, exit.Phase);
    }

    [Fact]
    public void DuplicateExitObservations_DoNotStartASecondRecovery()
    {
        var exit = ArmedOverMeta();
        var first = ExitOverMeta(exit, T0);

        var again = exit.ObserveWatch(Obs(meta: true), T0 + TimeSpan.FromSeconds(11));
        var poll = exit.OnLinkPoll(Obs(meta: true, healthy: true), T0 + TimeSpan.FromSeconds(12), exitHandlingEnabled: true);

        Assert.Equal(SteamVrExitActionKind.BeginOvrRecovery, first.Kind);
        Assert.Equal(SteamVrExitActionKind.None, again.Kind);
        Assert.Equal(SteamVrExitActionKind.HoldAutoLaunch, poll.Latch.Kind);
        Assert.Equal(SteamVrExitActionKind.None, poll.Arm.Kind);
        Assert.Equal(SteamVrLinkSessionEffect.HoldThisStream, poll.Effect);
    }

    [Fact]
    public void StaleRecoveryCompletion_IsIgnored()
    {
        var exit = ArmedOverMeta();
        var decision = ExitOverMeta(exit, T0);

        exit.RecoveryCompleted(decision.OperationId + 7, T0 + TimeSpan.FromSeconds(30));

        Assert.Equal(SteamVrExitPhase.Recovering, exit.Phase);
        exit.RecoveryCompleted(decision.OperationId, T0 + TimeSpan.FromSeconds(31));
        Assert.Equal(SteamVrExitPhase.AwaitingLinkIdle, exit.Phase);
    }

    private static SteamVrExitCoordinator Latched(TimeSpan completedAt)
    {
        var exit = ArmedOverMeta();
        var decision = ExitOverMeta(exit, T0);
        exit.RecoveryCompleted(decision.OperationId, completedAt);
        return exit;
    }

    [Fact]
    public void LatchHoldsAutoLaunchWhileMetaStillStreams_WithoutStoppingAnything()
    {
        var exit = Latched(T0 + TimeSpan.FromSeconds(31));

        var poll = exit.OnLinkPoll(Obs(meta: true), T0 + TimeSpan.FromSeconds(40), exitHandlingEnabled: true);

        Assert.Equal(SteamVrExitActionKind.HoldAutoLaunch, poll.Latch.Kind);
        Assert.Equal(SteamVrLinkSessionEffect.HoldThisStream, poll.Effect);
    }

    [Fact]
    public void DeliberateRelaunchDuringALiveMetaStream_IsANewRunNotARespawn()
    {
        var exit = Latched(T0 + TimeSpan.FromSeconds(31));

        var poll = exit.OnLinkPoll(Obs(meta: true, healthy: true), T0 + TimeSpan.FromSeconds(45), exitHandlingEnabled: true);

        Assert.Equal(SteamVrExitActionKind.LatchClearedForNewSteamVrRun, poll.Latch.Kind);
        Assert.Equal(SteamVrExitActionKind.Armed, poll.Arm.Kind);
        Assert.Equal(SteamVrLinkSessionEffect.MarkStreamHandled, poll.Effect);
        Assert.Equal(SteamVrExitPhase.Watching, exit.Phase);
        Assert.Equal(2, exit.RunGeneration);
    }

    /// <summary>
    /// Phase 4, scenario E: SteamVR appearing while Link is down after a recovery is a deliberate relaunch (or Steam,
    /// Steam Link, a game). It is never stopped; the latch simply ends.
    /// </summary>
    [Fact]
    public void SteamVrAppearingAfterTheRecovery_IsNeverStopped()
    {
        var exit = Latched(T0 + TimeSpan.FromSeconds(31));

        var decision = exit.ObserveAuto(Obs(startup: true), T0 + TimeSpan.FromSeconds(35));
        var later = exit.ObserveAuto(Obs(healthy: true), T0 + TimeSpan.FromSeconds(41));

        Assert.Equal(SteamVrExitActionKind.LatchCleared, decision.Kind);
        Assert.Contains("does not stop it", decision.Message, StringComparison.Ordinal);
        Assert.Equal(SteamVrExitActionKind.None, later.Kind);
        Assert.Equal(SteamVrExitPhase.Disarmed, exit.Phase);
        Assert.False(exit.HoldsAutoLaunch);
    }

    private static SteamVrExitCoordinator WithOpenCircuit()
    {
        var exit = new SteamVrExitCoordinator();
        for (var i = 0; i < 3; i++)
        {
            var t = T0 + TimeSpan.FromMinutes(i * 2);
            exit.Arm(SteamVrArmSource.Manual, Obs(meta: true, healthy: true));
            var decision = ExitOverMeta(exit, t);
            if (decision.Kind == SteamVrExitActionKind.BeginOvrRecovery)
            {
                exit.RecoveryCompleted(decision.OperationId, t + TimeSpan.FromSeconds(31));
                exit.ObserveAuto(Obs(), t + SteamVrExitCoordinator.LatchLifetime + TimeSpan.FromSeconds(31));
            }
        }

        return exit;
    }

    [Fact]
    public void OpenCircuit_IgnoresObservedRunsButAnExplicitStartResumes()
    {
        var exit = WithOpenCircuit();

        Assert.Equal(SteamVrExitPhase.CircuitOpen, exit.Phase);
        Assert.Equal(SteamVrExitActionKind.NotArmed, exit.Arm(SteamVrArmSource.Observed, Obs(meta: true, healthy: true)).Kind);
        Assert.Equal(SteamVrExitActionKind.Armed, exit.Arm(SteamVrArmSource.Manual, Obs(meta: true, healthy: true)).Kind);
        Assert.Equal(SteamVrExitPhase.Watching, exit.Phase);
    }

    [Fact]
    public void SteamLinkStartingAfterTheRecovery_IsLeftAlone()
    {
        var exit = Latched(T0 + TimeSpan.FromSeconds(31));

        var decision = exit.ObserveAuto(Obs(healthy: true, steamLink: true), T0 + TimeSpan.FromSeconds(40));

        Assert.Equal(SteamVrExitActionKind.LatchCleared, decision.Kind);
        Assert.Equal(SteamVrExitPhase.Disarmed, exit.Phase);
    }

    [Fact]
    public void LatchClearsAfterThreeIdlePolls()
    {
        var exit = Latched(T0 + TimeSpan.FromSeconds(31));
        var t = T0 + TimeSpan.FromSeconds(35);

        var one = exit.ObserveAuto(Obs(), t);
        var two = exit.ObserveAuto(Obs(), t + TimeSpan.FromSeconds(6));
        var three = exit.ObserveAuto(Obs(), t + TimeSpan.FromSeconds(12));

        Assert.Equal(SteamVrExitActionKind.HoldAutoLaunch, one.Kind);
        Assert.Equal(SteamVrExitActionKind.HoldAutoLaunch, two.Kind);
        Assert.Equal(SteamVrExitActionKind.LatchCleared, three.Kind);
        Assert.Equal(SteamVrExitPhase.Disarmed, exit.Phase);
    }

    [Fact]
    public void LatchClearedThroughTheLinkPoll_ResetsTheStream()
    {
        var exit = Latched(T0 + TimeSpan.FromSeconds(31));
        var t = T0 + TimeSpan.FromSeconds(35);
        exit.OnLinkPoll(Obs(), t, true);
        exit.OnLinkPoll(Obs(), t + TimeSpan.FromSeconds(6), true);

        var poll = exit.OnLinkPoll(Obs(), t + TimeSpan.FromSeconds(12), true);

        Assert.Equal(SteamVrExitActionKind.LatchCleared, poll.Latch.Kind);
        Assert.Equal(SteamVrLinkSessionEffect.ResetStream, poll.Effect);
    }

    [Fact]
    public void LatchExpires_WhileMetaKeepsStreaming_WithoutAutoLaunchingOnThatStream()
    {
        var completed = T0 + TimeSpan.FromSeconds(31);
        var exit = Latched(completed);

        var held = exit.OnLinkPoll(Obs(meta: true), completed + TimeSpan.FromSeconds(60), exitHandlingEnabled: true);
        var expired = exit.OnLinkPoll(Obs(meta: true), completed + SteamVrExitCoordinator.LatchLifetime, exitHandlingEnabled: true);

        Assert.Equal(SteamVrExitActionKind.HoldAutoLaunch, held.Latch.Kind);
        Assert.Equal(SteamVrExitActionKind.LatchExpired, expired.Latch.Kind);
        Assert.Equal(SteamVrLinkSessionEffect.HoldThisStream, expired.Effect);
        Assert.Equal(SteamVrExitPhase.Disarmed, exit.Phase);
    }

    [Fact]
    public void LatchExpiry_WhenIdle_ResetsTheStream()
    {
        var completed = T0 + TimeSpan.FromSeconds(31);
        var exit = Latched(completed);

        var poll = exit.OnLinkPoll(Obs(), completed + SteamVrExitCoordinator.LatchLifetime + TimeSpan.FromSeconds(1), true);

        Assert.Equal(SteamVrExitActionKind.LatchExpired, poll.Latch.Kind);
        Assert.Equal(SteamVrLinkSessionEffect.ResetStream, poll.Effect);
    }

    [Fact]
    public void RecoveryCircuit_AllowsTwoPerWindowAndRefusesTheThird()
    {
        var exit = new SteamVrExitCoordinator();
        var times = new[] { T0, T0 + TimeSpan.FromMinutes(3), T0 + TimeSpan.FromMinutes(6) };
        var kinds = new List<SteamVrExitActionKind>();
        foreach (var t in times)
        {
            exit.Arm(SteamVrArmSource.Manual, Obs(meta: true, healthy: true));
            var decision = ExitOverMeta(exit, t);
            kinds.Add(decision.Kind);
            if (decision.Kind == SteamVrExitActionKind.BeginOvrRecovery)
            {
                exit.RecoveryCompleted(decision.OperationId, t + TimeSpan.FromSeconds(31));
                exit.ObserveAuto(Obs(), t + SteamVrExitCoordinator.LatchLifetime + TimeSpan.FromSeconds(31));
            }
        }

        Assert.Equal(
            [SteamVrExitActionKind.BeginOvrRecovery, SteamVrExitActionKind.BeginOvrRecovery, SteamVrExitActionKind.CircuitOpened],
            kinds);
        Assert.Equal(SteamVrExitPhase.CircuitOpen, exit.Phase);
    }

    [Fact]
    public void RecoveryCircuit_WindowSlides()
    {
        var exit = new SteamVrExitCoordinator();
        var times = new[] { T0, T0 + TimeSpan.FromMinutes(5), T0 + TimeSpan.FromMinutes(11) };
        foreach (var t in times)
        {
            exit.Arm(SteamVrArmSource.Manual, Obs(meta: true, healthy: true));
            var decision = ExitOverMeta(exit, t);
            Assert.Equal(SteamVrExitActionKind.BeginOvrRecovery, decision.Kind);
            exit.RecoveryCompleted(decision.OperationId, t + TimeSpan.FromSeconds(31));
            exit.ObserveAuto(Obs(), t + SteamVrExitCoordinator.LatchLifetime + TimeSpan.FromSeconds(31));
        }
    }

    [Fact]
    public void ObserveOnly_DecidesButSuppressesEveryMutation()
    {
        var exit = ArmedOverMeta();
        exit.ObserveOnly = true;
        exit.ObserveWatch(Obs(meta: true, healthy: true), T0);

        exit.ObserveWatch(Obs(meta: true, server: true), T0 + TimeSpan.FromSeconds(5));
        exit.ObserveWatch(Obs(meta: true, server: true), T0 + TimeSpan.FromSeconds(10));
        var stop = exit.ObserveWatch(Obs(meta: true, server: true), T0 + TimeSpan.FromSeconds(15));
        var recover = exit.ObserveWatch(Obs(meta: true), T0 + TimeSpan.FromSeconds(20));

        Assert.Equal(SteamVrExitActionKind.Suppressed, stop.Kind);
        Assert.Equal(SteamVrExitActionKind.Suppressed, recover.Kind);
        Assert.Contains("Nothing changed", recover.Message, StringComparison.Ordinal);
        Assert.Equal(SteamVrExitPhase.Disarmed, exit.Phase);
    }

    [Fact]
    public void ObserveOnly_LatchNeverStopsAnything()
    {
        var exit = Latched(T0 + TimeSpan.FromSeconds(31));
        exit.ObserveOnly = true;

        var decision = exit.ObserveAuto(Obs(startup: true), T0 + TimeSpan.FromSeconds(40));

        Assert.Equal(SteamVrExitActionKind.LatchCleared, decision.Kind);
    }

    [Fact]
    public void Shutdown_BlocksArmingWatchingAndLatchWork()
    {
        var exit = ArmedOverMeta();
        var recovery = ExitOverMeta(exit, T0);
        exit.BeginShutdown();

        Assert.Equal(SteamVrExitActionKind.NotArmed, exit.Arm(SteamVrArmSource.Manual, Obs(meta: true, healthy: true)).Kind);
        Assert.Equal(SteamVrExitActionKind.None, exit.ObserveWatch(Obs(meta: true), T0 + TimeSpan.FromSeconds(20)).Kind);
        Assert.Equal(SteamVrExitActionKind.None, exit.ObserveAuto(Obs(startup: true), T0 + TimeSpan.FromSeconds(21)).Kind);
        exit.RecoveryCompleted(recovery.OperationId, T0 + TimeSpan.FromSeconds(31));
        exit.Reset();
        Assert.Equal(SteamVrExitPhase.ShuttingDown, exit.Phase);
    }

    [Fact]
    public void Reset_DoesNotAbandonARunningRecovery()
    {
        var exit = ArmedOverMeta();
        ExitOverMeta(exit, T0);

        exit.Reset();

        Assert.Equal(SteamVrExitPhase.Recovering, exit.Phase);
    }

    [Fact]
    public void ExplicitStart_ClearsThePostRecoveryLatch()
    {
        var exit = Latched(T0 + TimeSpan.FromSeconds(31));

        exit.ClearLatchForExplicitStart();

        Assert.Equal(SteamVrExitPhase.Disarmed, exit.Phase);
        Assert.False(exit.HoldsAutoLaunch);
    }

    [Fact]
    public void ArmingTwice_LogsOnce()
    {
        var exit = ArmedOverMeta();

        var again = exit.Arm(SteamVrArmSource.Observed, Obs(meta: true, healthy: true));

        Assert.Equal(SteamVrExitActionKind.None, again.Kind);
        Assert.Equal(1, exit.RunGeneration);
    }

    [Fact]
    public void DisabledSetting_NeverArmsFromTheLinkPoll()
    {
        var exit = new SteamVrExitCoordinator();

        var poll = exit.OnLinkPoll(Obs(meta: true, healthy: true), T0, exitHandlingEnabled: false);

        Assert.Equal(SteamVrExitActionKind.None, poll.Arm.Kind);
        Assert.Equal(SteamVrExitPhase.Disarmed, exit.Phase);
    }
}
