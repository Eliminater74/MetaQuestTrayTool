using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// OVRService link-drop recovery ownership (Phase 3, SVC-001 / SVC-002). A fake service and a fake clock replace the
/// Windows service controller; the hold "waits" by advancing fake time, so no test sleeps.
/// </summary>
public class OvrLinkDropSequenceTests
{
    private sealed class FakeService : IOvrServiceControl
    {
        private readonly FakeClock _clock;

        public FakeService(FakeClock clock, bool running = true)
        {
            _clock = clock;
            Running = running;
        }

        public bool Running { get; set; }
        public bool StopTakesEffect { get; init; } = true;
        public bool StartTakesEffect { get; init; } = true;
        public TimeSpan StopCost { get; init; } = TimeSpan.FromSeconds(9);
        public TimeSpan StartCost { get; init; } = TimeSpan.FromSeconds(11);
        public List<string> Calls { get; } = [];
        public List<TimeSpan> StartWaits { get; } = [];

        public bool IsRunning() => Running;

        public string Stop(TimeSpan wait)
        {
            Calls.Add("stop");
            _clock.Now += StopCost;
            if (StopTakesEffect)
            {
                Running = false;
                return "OVRService is now Stopped.";
            }

            return "Could not change OVRService: the wait timed out.";
        }

        public string Start(TimeSpan wait)
        {
            Calls.Add("start");
            StartWaits.Add(wait);
            _clock.Now += StartCost;
            if (StartTakesEffect)
            {
                Running = true;
                return "OVRService is now Running.";
            }

            return "Could not change OVRService: the wait timed out.";
        }
    }

    private sealed class FakeClock
    {
        public TimeSpan Now { get; set; }
    }

    private static OvrLinkDropResult Run(
        FakeService service,
        FakeClock clock,
        CancellationToken token = default,
        Action? duringHold = null,
        TimeSpan? cancelAfter = null)
    {
        return OvrLinkDropSequence.Run(
            service,
            TimeSpan.FromSeconds(10),
            token,
            () => clock.Now,
            (duration, ct) =>
            {
                duringHold?.Invoke();
                clock.Now += ct.IsCancellationRequested && cancelAfter is { } early ? early : duration;
            });
    }

    [Fact]
    public void NormalRecovery_StopsHoldsAndStartsWithMeasuredDurations()
    {
        var clock = new FakeClock();
        var service = new FakeService(clock);

        var result = Run(service, clock);

        Assert.Equal(OvrLinkDropOutcome.Completed, result.Outcome);
        Assert.Equal(["stop", "start"], service.Calls);
        Assert.True(service.Running);
        Assert.Equal(TimeSpan.FromSeconds(9), result.StopDuration);
        Assert.Equal(TimeSpan.FromSeconds(10), result.HoldDuration);
        Assert.Equal(TimeSpan.FromSeconds(11), result.StartDuration);
        // The ~30 s total the incident log showed is stop + hold + start, not a 30 s hold.
        Assert.Equal(TimeSpan.FromSeconds(30), clock.Now);
        Assert.False(result.LeftServiceStopped);
    }

    [Fact]
    public void AlreadyStoppedService_IsLeftStopped()
    {
        var clock = new FakeClock();
        var service = new FakeService(clock, running: false);

        var result = Run(service, clock);

        Assert.Equal(OvrLinkDropOutcome.AlreadyStopped, result.Outcome);
        Assert.Empty(service.Calls);
        Assert.False(service.Running);
    }

    [Fact]
    public void StopTimeout_LeavesTheServiceRunningAndDoesNotStartIt()
    {
        var clock = new FakeClock();
        var service = new FakeService(clock) { StopTakesEffect = false };

        var result = Run(service, clock);

        Assert.Equal(OvrLinkDropOutcome.StopFailed, result.Outcome);
        Assert.Equal(["stop"], service.Calls);
        Assert.True(service.Running);
        Assert.False(result.LeftServiceStopped);
    }

    [Fact]
    public void StartTimeout_IsReportedAsLeftStopped()
    {
        var clock = new FakeClock();
        var service = new FakeService(clock) { StartTakesEffect = false };

        var result = Run(service, clock);

        Assert.Equal(OvrLinkDropOutcome.StartFailed, result.Outcome);
        Assert.True(result.LeftServiceStopped);
        Assert.Contains("Oculus Service → Start", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void CancelledBeforeTheStop_ChangesNothing()
    {
        var clock = new FakeClock();
        var service = new FakeService(clock);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = Run(service, clock, cts.Token);

        Assert.Equal(OvrLinkDropOutcome.CancelledBeforeStop, result.Outcome);
        Assert.Empty(service.Calls);
        Assert.True(service.Running);
    }

    [Fact]
    public void ExitDuringTheHold_RestoresTheServiceWithABoundedWait()
    {
        var clock = new FakeClock();
        var service = new FakeService(clock);
        using var cts = new CancellationTokenSource();

        var result = Run(service, clock, cts.Token, duringHold: cts.Cancel, cancelAfter: TimeSpan.FromSeconds(3));

        Assert.Equal(OvrLinkDropOutcome.CancelledDuringHoldRestored, result.Outcome);
        Assert.Equal(["stop", "start"], service.Calls);
        Assert.True(service.Running);
        Assert.Equal(TimeSpan.FromSeconds(3), result.HoldDuration);
        Assert.Equal([OvrLinkDropSequence.RestoreWait], service.StartWaits);
        Assert.False(result.LeftServiceStopped);
    }

    [Fact]
    public void ExitDuringTheHold_WhenTheRestartFails_SaysTheServiceIsStopped()
    {
        var clock = new FakeClock();
        var service = new FakeService(clock) { StartTakesEffect = false };
        using var cts = new CancellationTokenSource();

        var result = Run(service, clock, cts.Token, duringHold: cts.Cancel, cancelAfter: TimeSpan.Zero);

        Assert.Equal(OvrLinkDropOutcome.CancelledDuringHoldRestoreFailed, result.Outcome);
        Assert.True(result.LeftServiceStopped);
        Assert.Contains("It is stopped", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void ShortHoldRequests_AreRaisedToTheMinimum()
    {
        var clock = new FakeClock();
        var service = new FakeService(clock);
        var waited = TimeSpan.Zero;

        OvrLinkDropSequence.Run(service, TimeSpan.FromSeconds(2), default, () => clock.Now, (d, _) => waited = d);

        Assert.Equal(OvrLinkDropSequence.MinimumHold, waited);
    }

    [Fact]
    public void UserStartingTheServiceDuringTheHold_IsNotStartedTwice()
    {
        var clock = new FakeClock();
        var service = new FakeService(clock);

        // The user starts OVRService from Windows Services while the recovery holds it down.
        var result = Run(service, clock, duringHold: () => service.Running = true);

        Assert.Equal(OvrLinkDropOutcome.Completed, result.Outcome);
        Assert.Equal(["stop"], service.Calls);
        Assert.True(service.Running);
    }
}

/// <summary>One OVRService mutation at a time (SVC-001): overlapping stop/start cycles are refused, not queued forever.</summary>
public class ServiceMutationGateTests
{
    [Fact]
    public void SecondMutationWhileOneRuns_IsRefused()
    {
        var gate = new ServiceMutationGate();
        var inner = false;
        string? innerResult = null;

        var ran = gate.TryRun(() =>
        {
            Assert.True(gate.IsBusy);
            inner = gate.TryRun(() => "second", TimeSpan.Zero, out innerResult);
            return "first";
        }, TimeSpan.Zero, out var result);

        Assert.True(ran);
        Assert.Equal("first", result);
        Assert.False(inner);
        Assert.Null(innerResult);
        Assert.False(gate.IsBusy);
    }

    [Fact]
    public async Task ConcurrentMutation_FromAnotherThread_IsRefusedWithinItsWait()
    {
        var gate = new ServiceMutationGate();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var first = Task.Run(() => gate.TryRun(() =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return 1;
        }, TimeSpan.Zero, out _));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));

        var second = gate.TryRun(() => 2, TimeSpan.Zero, out _);
        release.Set();

        Assert.False(second);
        Assert.True(await first);
        Assert.True(gate.TryRun(() => 3, TimeSpan.Zero, out var third));
        Assert.Equal(3, third);
    }

    [Fact]
    public void FailedMutation_ReleasesTheGate()
    {
        var gate = new ServiceMutationGate();

        Assert.Throws<InvalidOperationException>(() =>
            gate.TryRun<int>(() => throw new InvalidOperationException("boom"), TimeSpan.Zero, out _));

        Assert.False(gate.IsBusy);
    }
}
