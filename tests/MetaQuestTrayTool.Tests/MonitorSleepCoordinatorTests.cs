using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.DisplaySleep;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// PCVR Display Management state machine with a fake Windows layer and a fake clock: nothing here turns real monitors
/// off, changes power settings or reads real input.
/// </summary>
public class MonitorSleepCoordinatorTests
{
    private TimeSpan _now = TimeSpan.FromMinutes(1);
    private bool _allowed = true;
    private readonly List<MonitorSleepEvent> _events = [];
    private readonly FakePlatform _platform = new();

    private MonitorSleepCoordinator Create(DisplaySleepSettings? settings = null)
    {
        var coordinator = new MonitorSleepCoordinator(_platform, () => _now, _ => _allowed, _events.Add);
        coordinator.ApplySettings(settings ?? Enabled());
        return coordinator;
    }

    private static DisplaySleepSettings Enabled(int delay = 30, bool returnToSleep = true, int inactivity = 120) => new()
    {
        Enabled = true,
        DelaySeconds = delay,
        ReturnToSleepAfterInactivity = returnToSleep,
        InactivitySeconds = inactivity
    };

    private static MonitorSleepSession AirLink(long generation = 1) =>
        new(generation, MonitorSleepTransport.MetaAirLink, "Meta Air Link");

    private void Advance(MonitorSleepCoordinator coordinator, TimeSpan by)
    {
        _now += by;
        coordinator.Tick();
    }

    /// <summary>Confirm Air Link, run out the delay and let Windows report the displays off.</summary>
    private MonitorSleepCoordinator Asleep(DisplaySleepSettings? settings = null)
    {
        var coordinator = Create(settings);
        coordinator.SessionConfirmed(AirLink());
        Advance(coordinator, TimeSpan.FromSeconds(30));
        coordinator.DisplayStateObserved(DisplayPowerState.Off);
        Assert.Equal(MonitorSleepState.DisplaysOff, coordinator.State);
        return coordinator;
    }

    // ---- Defaults and settings ----

    [Fact]
    public void DisabledByDefaultDoesNothingForAConfirmedSession()
    {
        var coordinator = Create(new DisplaySleepSettings());
        coordinator.SessionConfirmed(AirLink());
        Advance(coordinator, TimeSpan.FromMinutes(30));

        Assert.Equal(MonitorSleepState.Disabled, coordinator.State);
        Assert.Null(coordinator.NextDeadline);
        Assert.Equal(0, _platform.OffRequests);
        Assert.Equal(0, _platform.Acquires);
        Assert.False(new AppSettings().DisplaySleep.Enabled);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    [InlineData(300)]
    [InlineData(600)]
    public void TheConfiguredDelayIsHonoured(int delay)
    {
        var coordinator = Create(Enabled(delay));
        coordinator.SessionConfirmed(AirLink());

        Assert.Equal(MonitorSleepState.DelayPending, coordinator.State);
        Assert.Equal(_now + TimeSpan.FromSeconds(delay), coordinator.NextDeadline);
        Advance(coordinator, TimeSpan.FromSeconds(delay) - TimeSpan.FromMilliseconds(1));
        Assert.Equal(0, _platform.OffRequests);
        Advance(coordinator, TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, _platform.OffRequests);
        Assert.Equal(MonitorSleepState.SleepRequested, coordinator.State);
    }

    [Fact]
    public void ImmediatelyRequestsOnConfirmationEvenWithRecentInput()
    {
        _platform.Idle = TimeSpan.FromSeconds(1);
        var coordinator = Create(Enabled(delay: 0));
        coordinator.SessionConfirmed(AirLink());
        Assert.Equal(1, _platform.OffRequests);
    }

    [Fact]
    public void ChangingTheDelayWhilePendingRestartsItFromNow()
    {
        var coordinator = Create(Enabled(delay: 300));
        coordinator.SessionConfirmed(AirLink());
        _now += TimeSpan.FromSeconds(100);
        coordinator.ApplySettings(Enabled(delay: 15));
        Assert.Equal(_now + TimeSpan.FromSeconds(15), coordinator.NextDeadline);
    }

    [Fact]
    public void TurningTheFeatureOffCancelsAndReleasesEverything()
    {
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        Assert.True(_platform.KeepAwakeHeld);

        coordinator.ApplySettings(new DisplaySleepSettings());
        Advance(coordinator, TimeSpan.FromMinutes(5));

        Assert.Equal(MonitorSleepState.Disabled, coordinator.State);
        Assert.Equal(0, _platform.OffRequests);
        Assert.False(_platform.KeepAwakeHeld);
    }

    // ---- Confirmed sessions and transports ----

    [Theory]
    [InlineData(MonitorSleepTransport.MetaAirLink, true)]
    [InlineData(MonitorSleepTransport.MetaWiredLink, true)]
    [InlineData(MonitorSleepTransport.SteamLink, true)]
    [InlineData(MonitorSleepTransport.MetaLinkUnknownTransport, true)]
    [InlineData(MonitorSleepTransport.VirtualDesktop, false)]
    [InlineData(MonitorSleepTransport.Unconfirmed, false)]
    [InlineData(MonitorSleepTransport.None, false)]
    public void OnlyTransportsWithAConfirmedStreamAreEligible(MonitorSleepTransport transport, bool eligible)
    {
        Assert.Equal(eligible, MonitorSleepCoordinator.IsEligible(transport, Enabled()));
    }

    [Fact]
    public void UnknownMetaTransportNeedsBothMetaOptions()
    {
        var settings = Enabled();
        settings.MetaWiredLink = false;
        Assert.False(MonitorSleepCoordinator.IsEligible(MonitorSleepTransport.MetaLinkUnknownTransport, settings));
        Assert.True(MonitorSleepCoordinator.IsEligible(MonitorSleepTransport.MetaAirLink, settings));
    }

    [Fact]
    public void DeselectedTransportLeavesTheMonitorsOn()
    {
        var settings = Enabled();
        settings.SteamLink = false;
        var coordinator = Create(settings);
        coordinator.SessionConfirmed(new MonitorSleepSession(1, MonitorSleepTransport.SteamLink, "Steam Link"));
        Advance(coordinator, TimeSpan.FromMinutes(5));

        Assert.Equal(MonitorSleepState.SessionNotSelected, coordinator.State);
        Assert.Equal(0, _platform.OffRequests);
        Assert.False(_platform.KeepAwakeHeld);
    }

    [Fact]
    public void AdbOrUsbAloneIsNotASession()
    {
        var status = new VrConnectionStatus
        {
            Kind = VrConnectionKind.MetaWiredLink,
            Summary = "USB headset present",
            SessionActive = false,
            UsbHeadsetPresent = true
        };
        var session = MonitorSleepSession.From(PcvrSessionState.From(status), 1);
        Assert.Equal(MonitorSleepTransport.None, session.Transport);
        Assert.False(MonitorSleepCoordinator.IsEligible(session.Transport, Enabled()));
    }

    [Fact]
    public void SteamVrRunningAloneIsNotASteamLinkSession()
    {
        var status = new VrConnectionStatus
        {
            Kind = VrConnectionKind.SteamLinkOrSteamVr,
            Summary = "SteamVR session",
            SessionActive = true,
            SteamVrRunning = true
        };
        Assert.Equal(MonitorSleepTransport.Unconfirmed,
            MonitorSleepSession.From(PcvrSessionState.From(status, steamLinkEvidence: false), 1).Transport);
        Assert.Equal(MonitorSleepTransport.SteamLink,
            MonitorSleepSession.From(PcvrSessionState.From(status, steamLinkEvidence: true), 1).Transport);
    }

    [Fact]
    public void MetaDeviceCacheAutoConnectWithoutAStreamIsNotASession()
    {
        var status = new VrConnectionStatus
        {
            Kind = VrConnectionKind.MetaAirLink,
            Summary = "Meta Air Link — auto-connect / not streaming",
            SessionActive = true,
            MetaLinkStreaming = false
        };
        Assert.Equal(MonitorSleepTransport.None, MonitorSleepSession.From(PcvrSessionState.From(status), 1).Transport);
    }

    [Theory]
    [InlineData(VrConnectionKind.MetaAirLink, MonitorSleepTransport.MetaAirLink)]
    [InlineData(VrConnectionKind.MetaWiredLink, MonitorSleepTransport.MetaWiredLink)]
    [InlineData(VrConnectionKind.MetaLinkUnknownTransport, MonitorSleepTransport.MetaLinkUnknownTransport)]
    public void StreamingMetaLinkMapsToItsTransport(VrConnectionKind kind, MonitorSleepTransport expected)
    {
        var status = new VrConnectionStatus { Kind = kind, Summary = "Meta Link", SessionActive = true, MetaLinkStreaming = true };
        Assert.Equal(expected, MonitorSleepSession.From(PcvrSessionState.From(status), 1).Transport);
    }

    [Fact]
    public void VirtualDesktopStreamerProcessIsNeverEligible()
    {
        var status = new VrConnectionStatus
        {
            Kind = VrConnectionKind.VirtualDesktop,
            Summary = "Virtual Desktop (wireless)",
            SessionActive = true,
            VirtualDesktopRunning = true
        };
        var session = MonitorSleepSession.From(PcvrSessionState.From(status), 1);
        Assert.Equal(MonitorSleepTransport.VirtualDesktop, session.Transport);

        var coordinator = Create();
        coordinator.SessionConfirmed(session);
        Advance(coordinator, TimeSpan.FromMinutes(5));
        Assert.Equal(0, _platform.OffRequests);
        Assert.Contains(_events, e => e.Message.Contains("not a confirmed stream", StringComparison.Ordinal));
    }

    // ---- Cancellation, duplicates, transitions ----

    [Fact]
    public void SessionEndBeforeTheDelayCancelsTheRequest()
    {
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        Advance(coordinator, TimeSpan.FromSeconds(20));
        coordinator.SessionEnded("ended");
        Advance(coordinator, TimeSpan.FromMinutes(5));

        Assert.Equal(0, _platform.OffRequests);
        Assert.Equal(MonitorSleepState.WaitingForSession, coordinator.State);
        Assert.Null(coordinator.NextDeadline);
        Assert.False(_platform.KeepAwakeHeld);
    }

    [Fact]
    public void DuplicateSessionEventsDoNotRestartOrDoubleTheRequest()
    {
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        var deadline = coordinator.NextDeadline;
        _now += TimeSpan.FromSeconds(10);
        coordinator.SessionConfirmed(AirLink());
        coordinator.SessionConfirmed(AirLink());

        Assert.Equal(deadline, coordinator.NextDeadline);
        Advance(coordinator, TimeSpan.FromSeconds(20));
        coordinator.SessionConfirmed(AirLink());
        Advance(coordinator, TimeSpan.FromSeconds(60));
        Assert.Equal(1, _platform.OffRequests);
        Assert.Equal(1, _platform.Acquires);
    }

    [Fact]
    public void HandoffToADeselectedProviderCancelsThePendingRequest()
    {
        var settings = Enabled();
        settings.SteamLink = false;
        var coordinator = Create(settings);
        coordinator.SessionConfirmed(AirLink(1));
        coordinator.SessionConfirmed(new MonitorSleepSession(2, MonitorSleepTransport.SteamLink, "Steam Link"));
        Advance(coordinator, TimeSpan.FromMinutes(5));

        Assert.Equal(0, _platform.OffRequests);
        Assert.Equal(MonitorSleepState.SessionNotSelected, coordinator.State);
    }

    [Fact]
    public void HandoffToAnotherSelectedProviderReevaluatesTheDelay()
    {
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink(1));
        _now += TimeSpan.FromSeconds(20);
        coordinator.SessionConfirmed(new MonitorSleepSession(2, MonitorSleepTransport.SteamLink, "Steam Link"));

        Assert.Equal(_now + TimeSpan.FromSeconds(30), coordinator.NextDeadline);
        Advance(coordinator, TimeSpan.FromSeconds(30));
        Assert.Equal(1, _platform.OffRequests);
    }

    [Fact]
    public void HandoffWhileTheDisplaysAreOffKeepsThemAsleep()
    {
        var coordinator = Asleep();
        coordinator.SessionConfirmed(new MonitorSleepSession(2, MonitorSleepTransport.SteamLink, "Steam Link"));
        Advance(coordinator, TimeSpan.FromMinutes(5));

        Assert.Equal(MonitorSleepState.DisplaysOff, coordinator.State);
        Assert.Equal(1, _platform.OffRequests);
    }

    [Fact]
    public void HandoffToADeselectedProviderWhileAsleepWakesTheDisplays()
    {
        var settings = Enabled();
        settings.SteamLink = false;
        var coordinator = Asleep(settings);
        coordinator.SessionConfirmed(new MonitorSleepSession(2, MonitorSleepTransport.SteamLink, "Steam Link"));
        Assert.Equal(1, _platform.OnRequests);
    }

    // ---- Desktop input, return to sleep, no fighting ----

    [Fact]
    public void DesktopInputWakeIsRespectedAndNotImmediatelyUndone()
    {
        var coordinator = Asleep();
        _now += TimeSpan.FromMinutes(3);
        _platform.Idle = TimeSpan.FromMilliseconds(200); // a key was pressed just now
        coordinator.DisplayStateObserved(DisplayPowerState.On);

        Assert.Equal(MonitorSleepState.DesktopActive, coordinator.State);
        for (var i = 0; i < 10; i++)
        {
            _platform.Idle += TimeSpan.FromSeconds(10);
            Advance(coordinator, TimeSpan.FromSeconds(10));
        }

        Assert.Equal(1, _platform.OffRequests);
    }

    [Fact]
    public void ReturnToSleepWaitsForTheFullInactivityInterval()
    {
        var coordinator = Asleep(Enabled(inactivity: 120));
        _now += TimeSpan.FromMinutes(3);
        _platform.Idle = TimeSpan.Zero;
        coordinator.DisplayStateObserved(DisplayPowerState.On);
        Assert.Equal(_now + TimeSpan.FromSeconds(120), coordinator.NextDeadline);

        // More input during the wait pushes the deadline out instead of sleeping.
        _platform.Idle = TimeSpan.FromSeconds(30);
        Advance(coordinator, TimeSpan.FromSeconds(120));
        Assert.Equal(1, _platform.OffRequests);
        Assert.Equal(_now + TimeSpan.FromSeconds(90), coordinator.NextDeadline);

        _platform.Idle = TimeSpan.FromSeconds(120);
        Advance(coordinator, TimeSpan.FromSeconds(90));
        Assert.Equal(2, _platform.OffRequests);
        Assert.Equal(MonitorSleepState.SleepRequested, coordinator.State);
    }

    [Fact]
    public void WithReturnToSleepOffTheDisplaysStayOnForTheSession()
    {
        var coordinator = Asleep(Enabled(returnToSleep: false));
        _now += TimeSpan.FromMinutes(3);
        _platform.Idle = TimeSpan.Zero;
        coordinator.DisplayStateObserved(DisplayPowerState.On);
        _platform.Idle = TimeSpan.FromHours(1);
        Advance(coordinator, TimeSpan.FromHours(1));

        Assert.Equal(MonitorSleepState.DesktopActive, coordinator.State);
        Assert.Null(coordinator.NextDeadline);
        Assert.Equal(1, _platform.OffRequests);
        Assert.Contains("stay on for the rest of this session", coordinator.Describe());
    }

    [Fact]
    public void DisplaysWokenWithoutInputMeanAnotherProgramAndStopTheFeatureForTheSession()
    {
        var coordinator = Asleep();
        _now += TimeSpan.FromMinutes(3);
        _platform.Idle = TimeSpan.FromMinutes(4); // no input since before the power-off
        coordinator.DisplayStateObserved(DisplayPowerState.On);
        Advance(coordinator, TimeSpan.FromHours(1));

        Assert.Equal(MonitorSleepState.KeptOnByAnotherApp, coordinator.State);
        Assert.Equal(1, _platform.OffRequests);
        Assert.Contains(_events, e => e.Warning && e.Kind == "kept-on");
    }

    [Fact]
    public void DesktopInUseWhenTheDelayEndsPostponesUntilTenQuietSeconds()
    {
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        _platform.Idle = TimeSpan.FromSeconds(2);
        Advance(coordinator, TimeSpan.FromSeconds(30));
        Assert.Equal(0, _platform.OffRequests);
        Assert.Equal(_now + TimeSpan.FromSeconds(8), coordinator.NextDeadline);

        _platform.Idle = TimeSpan.FromSeconds(10);
        Advance(coordinator, TimeSpan.FromSeconds(8));
        Assert.Equal(1, _platform.OffRequests);
        Assert.Single(_events, e => e.Kind == "postponed");
    }

    [Fact]
    public void UnknownIdleTimeNeverTriggersAReturnToSleep()
    {
        var coordinator = Asleep();
        _now += TimeSpan.FromMinutes(3);
        _platform.Idle = null;
        coordinator.DisplayStateObserved(DisplayPowerState.On);
        Advance(coordinator, TimeSpan.FromHours(2));

        Assert.Equal(MonitorSleepState.DesktopActive, coordinator.State);
        Assert.Equal(1, _platform.OffRequests);
    }

    [Fact]
    public void RepeatedWakeSleepCyclesAreCappedPerSession()
    {
        var coordinator = Asleep(Enabled(inactivity: 60));
        for (var cycle = 0; cycle < MonitorSleepCoordinator.MaxRequestsPerSession + 10; cycle++)
        {
            _now += TimeSpan.FromMinutes(5);
            _platform.Idle = TimeSpan.Zero;
            coordinator.DisplayStateObserved(DisplayPowerState.On);
            _platform.Idle = TimeSpan.FromSeconds(60);
            Advance(coordinator, TimeSpan.FromSeconds(60));
            coordinator.DisplayStateObserved(DisplayPowerState.Off);
        }

        Assert.Equal(MonitorSleepCoordinator.MaxRequestsPerSession, _platform.OffRequests);
        Assert.Equal(MonitorSleepState.KeptOnByAnotherApp, coordinator.State);
    }

    // ---- Observation and verification ----

    [Fact]
    public void RequestIsReportedAsIssuedUntilWindowsReportsTheDisplaysOff()
    {
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        Advance(coordinator, TimeSpan.FromSeconds(30));

        Assert.Equal(MonitorSleepState.SleepRequested, coordinator.State);
        Assert.Contains("waiting for Windows to report", coordinator.Describe());
        coordinator.DisplayStateObserved(DisplayPowerState.Off);
        Assert.Equal(MonitorSleepState.DisplaysOff, coordinator.State);
        Assert.Contains("Windows reports the displays off", coordinator.Describe());
    }

    [Fact]
    public void NoOffReportWithinTheTimeoutIsNotClaimedAsDone()
    {
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        Advance(coordinator, TimeSpan.FromSeconds(30));
        Advance(coordinator, MonitorSleepCoordinator.VerifyTimeout);

        Assert.Equal(MonitorSleepState.KeptOnByAnotherApp, coordinator.State);
        Assert.Contains("did not report the displays off", coordinator.Describe());
        Advance(coordinator, TimeSpan.FromHours(1));
        Assert.Equal(1, _platform.OffRequests);
    }

    [Fact]
    public void WithoutDisplayStateReportsTheResultIsMarkedUnconfirmed()
    {
        _platform.CanObserveDisplayState = false;
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        Advance(coordinator, TimeSpan.FromSeconds(30));

        Assert.Equal(MonitorSleepState.DisplaysOff, coordinator.State);
        Assert.Contains("not confirmed", coordinator.Describe());
        Assert.Null(coordinator.NextDeadline);
    }

    [Fact]
    public void DisplaysAlreadyOffAreRecognisedWithoutAnotherReport()
    {
        var coordinator = Create();
        coordinator.DisplayStateObserved(DisplayPowerState.Off); // Windows' own display timeout
        coordinator.SessionConfirmed(AirLink());
        _platform.Idle = TimeSpan.FromMinutes(10);
        Advance(coordinator, TimeSpan.FromSeconds(30));

        Assert.Equal(MonitorSleepState.DisplaysOff, coordinator.State);
        Advance(coordinator, MonitorSleepCoordinator.VerifyTimeout);
        Assert.Equal(MonitorSleepState.DisplaysOff, coordinator.State);
    }

    [Fact]
    public void DimmedReportsAreIgnored()
    {
        var coordinator = Asleep();
        coordinator.DisplayStateObserved(DisplayPowerState.Dimmed);
        Assert.Equal(MonitorSleepState.DisplaysOff, coordinator.State);
    }

    // ---- Session end, exit, restart ----

    [Fact]
    public void SessionEndWakesDisplaysTheTrayTurnedOffAndVerifiesIt()
    {
        var coordinator = Asleep();
        coordinator.SessionEnded("Meta Air Link session ended");

        Assert.Equal(1, _platform.OnRequests);
        Assert.False(_platform.KeepAwakeHeld);
        Assert.Equal(MonitorSleepState.WaitingForSession, coordinator.State);
        Assert.NotNull(coordinator.NextDeadline);

        coordinator.DisplayStateObserved(DisplayPowerState.On);
        Assert.Contains(_events, e => e.Kind == "wake-observed");
        Assert.Null(coordinator.NextDeadline);
    }

    [Fact]
    public void UnconfirmedWakeIsReportedNotClaimed()
    {
        var coordinator = Asleep();
        coordinator.SessionEnded("ended");
        Advance(coordinator, MonitorSleepCoordinator.VerifyTimeout);

        Assert.Contains(_events, e => e.Kind == "wake-unconfirmed" && e.Warning);
        Assert.DoesNotContain(_events, e => e.Kind == "wake-observed");
    }

    [Fact]
    public void SessionEndDoesNotWakeDisplaysThatAreAlreadyOnOrWhenTheOptionIsOff()
    {
        var awake = Asleep();
        _now += TimeSpan.FromMinutes(1);
        _platform.Idle = TimeSpan.Zero;
        awake.DisplayStateObserved(DisplayPowerState.On);
        awake.SessionEnded("ended");
        Assert.Equal(0, _platform.OnRequests);

        var settings = Enabled();
        settings.WakeWhenSessionEnds = false;
        _platform.Idle = TimeSpan.FromMinutes(10); // nobody at the desk for the second scenario
        var noWake = Asleep(settings);
        noWake.SessionEnded("ended");
        Assert.Equal(0, _platform.OnRequests);
    }

    [Fact]
    public void ExitCancelsReleasesAndWakesOnlyWhatTheTrayOwns()
    {
        var coordinator = Asleep();
        var summary = coordinator.Shutdown();

        Assert.False(_platform.KeepAwakeHeld);
        Assert.Equal(1, _platform.Releases);
        Assert.Equal(1, _platform.OnRequests);
        Assert.Contains("keep-awake request released", summary);
        Assert.Contains("display wake requested", summary);
        Assert.Equal(MonitorSleepState.Disabled, coordinator.State);
        Assert.Null(coordinator.NextDeadline);
    }

    [Fact]
    public void ExitWithNothingPendingChangesNothing()
    {
        var coordinator = Create(new DisplaySleepSettings());
        Assert.Equal("Monitor sleep: nothing to restore.", coordinator.Shutdown());
        Assert.Equal(0, _platform.OnRequests + _platform.OffRequests + _platform.Releases);
    }

    [Fact]
    public void ExitWhilePendingCancelsWithoutTurningAnythingOff()
    {
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        var summary = coordinator.Shutdown();
        Advance(coordinator, TimeSpan.FromMinutes(5));

        Assert.Contains("pending monitor sleep cancelled", summary);
        Assert.Equal(0, _platform.OffRequests);
        Assert.Equal(0, _platform.OnRequests);
    }

    [Fact]
    public void RestartDuringAnActiveSessionStartsAFreshDelay()
    {
        // A new tray process gets the live session from the watcher's first confirmed observation.
        var restarted = Create();
        restarted.SessionConfirmed(AirLink(7));
        Assert.Equal(MonitorSleepState.DelayPending, restarted.State);
        Assert.Equal(0, _platform.OffRequests);
    }

    // ---- Suspend, resume, lock, unlock ----

    [Fact]
    public void SuspendCancelsAndReleasesThenResumeIsTreatedAsDesktopUse()
    {
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        coordinator.SystemSuspending();
        Assert.False(_platform.KeepAwakeHeld);
        Assert.Equal(MonitorSleepState.Suspended, coordinator.State);
        Advance(coordinator, TimeSpan.FromMinutes(5));
        Assert.Equal(0, _platform.OffRequests);

        _platform.Idle = TimeSpan.Zero;
        coordinator.SystemResumed();
        Assert.True(_platform.KeepAwakeHeld);
        Assert.Equal(MonitorSleepState.DesktopActive, coordinator.State);
        Assert.Equal(0, _platform.OffRequests);
    }

    [Fact]
    public void LockCancelsPendingSleepAndUnlockDoesNotSleepImmediately()
    {
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        coordinator.WorkstationLocked();
        Advance(coordinator, TimeSpan.FromMinutes(5));
        Assert.Equal(0, _platform.OffRequests);
        Assert.Equal(MonitorSleepState.Suspended, coordinator.State);

        _platform.Idle = TimeSpan.Zero;
        coordinator.WorkstationUnlocked();
        Assert.Equal(MonitorSleepState.DesktopActive, coordinator.State);
        Assert.Equal(0, _platform.OffRequests);
        Assert.Equal(_now + TimeSpan.FromSeconds(120), coordinator.NextDeadline);
    }

    [Fact]
    public void ASessionConfirmedWhileLockedWaitsForUnlock()
    {
        var coordinator = Create();
        coordinator.WorkstationLocked();
        coordinator.SessionConfirmed(AirLink());
        Advance(coordinator, TimeSpan.FromMinutes(5));
        Assert.Equal(MonitorSleepState.Suspended, coordinator.State);
        Assert.Equal(0, _platform.OffRequests);
    }

    // ---- Native failures ----

    [Fact]
    public void FailedPowerOffIsReportedAndNotRetried()
    {
        _platform.FailOff = true;
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        Advance(coordinator, TimeSpan.FromSeconds(30));
        Advance(coordinator, TimeSpan.FromHours(1));

        Assert.Equal(MonitorSleepState.Failed, coordinator.State);
        Assert.Equal(1, _platform.OffAttempts);
        Assert.Contains(_events, e => e.Kind == "failed" && e.Warning);
    }

    [Fact]
    public void FailedKeepAwakeIsReportedWithoutBlockingMonitorSleep()
    {
        _platform.FailAcquire = true;
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        Advance(coordinator, TimeSpan.FromSeconds(30));

        Assert.Contains(_events, e => e.Kind == "awake-failed" && e.Warning);
        Assert.False(_platform.KeepAwakeHeld);
        Assert.Equal(1, _platform.OffRequests);
    }

    [Fact]
    public void FailedWakeIsReportedWithTheManualWayOut()
    {
        var coordinator = Asleep();
        _platform.FailOn = true;
        coordinator.SessionEnded("ended");
        Assert.Contains(_events, e => e.Kind == "wake-failed" && e.Message.Contains("Move the mouse", StringComparison.Ordinal));
    }

    // ---- Keep-awake ownership ----

    [Fact]
    public void KeepAwakeIsAcquiredOncePerSessionAndReleasedAtTheEnd()
    {
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink(1));
        coordinator.SessionConfirmed(AirLink(1));
        coordinator.Reevaluate("test");
        Assert.Equal(1, _platform.Acquires);

        coordinator.SessionEnded("ended");
        Assert.Equal(1, _platform.Releases);
        coordinator.SessionEnded("ended again");
        Assert.Equal(1, _platform.Releases);
        Assert.Equal("Meta Quest Tray Tool: PCVR session active", _platform.LastReason);
    }

    [Fact]
    public void KeepAwakeOptionOffNeverAcquires()
    {
        var settings = Enabled();
        settings.KeepComputerAwake = false;
        var coordinator = Create(settings);
        coordinator.SessionConfirmed(AirLink());
        Advance(coordinator, TimeSpan.FromSeconds(30));
        Assert.Equal(0, _platform.Acquires);
        Assert.Equal(1, _platform.OffRequests);
    }

    // ---- Observe Only ----

    [Fact]
    public void ObserveOnlyRequestsNothingButStillRestores()
    {
        _allowed = false;
        var coordinator = Create();
        coordinator.SessionConfirmed(AirLink());
        Advance(coordinator, TimeSpan.FromSeconds(30));

        Assert.Equal(MonitorSleepState.ObserveOnly, coordinator.State);
        Assert.Equal(0, _platform.OffRequests);
        Assert.Equal(0, _platform.Acquires);

        _allowed = true;
        coordinator.Reevaluate("Observe Only changed");
        Assert.Equal(MonitorSleepState.DelayPending, coordinator.State);
        Advance(coordinator, TimeSpan.FromSeconds(30));
        coordinator.DisplayStateObserved(DisplayPowerState.Off);

        // Observe Only switched on again: restoring what the tray changed is never suspended.
        _allowed = false;
        coordinator.SessionEnded("ended");
        Assert.Equal(1, _platform.OnRequests);
        Assert.Equal(1, _platform.Releases);
    }

    [Fact]
    public void ObserveOnlyIsAnAutomaticActionTheTrayCanSuppress()
    {
        Assert.Contains(AutomaticAction.DisplayPowerManagement, Enum.GetValues<AutomaticAction>());
        var policy = new AutomationPolicy();
        policy.SetObserveOnly(true, "test");
        Assert.False(policy.Allows(AutomaticAction.DisplayPowerManagement, "turn the PC monitors off"));
    }

    private sealed class FakePlatform : IMonitorSleepPlatform
    {
        public bool CanObserveDisplayState { get; set; } = true;
        public TimeSpan? Idle { get; set; } = TimeSpan.FromMinutes(10);
        public bool FailOff { get; set; }
        public bool FailOn { get; set; }
        public bool FailAcquire { get; set; }
        public int OffAttempts { get; private set; }
        public int OffRequests { get; private set; }
        public int OnRequests { get; private set; }
        public int Acquires { get; private set; }
        public int Releases { get; private set; }
        public string? LastReason { get; private set; }
        public bool KeepAwakeHeld { get; private set; }

        public PlatformResult RequestDisplaysOff()
        {
            OffAttempts++;
            if (FailOff)
            {
                return PlatformResult.Fail("PostMessage error 1400");
            }

            OffRequests++;
            return PlatformResult.Ok();
        }

        public PlatformResult RequestDisplaysOn()
        {
            if (FailOn)
            {
                return PlatformResult.Fail("SetThreadExecutionState failed");
            }

            OnRequests++;
            return PlatformResult.Ok();
        }

        public TimeSpan? GetUserIdleTime() => Idle;

        public PlatformResult AcquireKeepAwake(string reason)
        {
            LastReason = reason;
            if (FailAcquire)
            {
                return PlatformResult.Fail("PowerCreateRequest error 5");
            }

            Acquires++;
            KeepAwakeHeld = true;
            return PlatformResult.Ok();
        }

        public void ReleaseKeepAwake()
        {
            if (!KeepAwakeHeld)
            {
                return;
            }

            Releases++;
            KeepAwakeHeld = false;
        }
    }
}
