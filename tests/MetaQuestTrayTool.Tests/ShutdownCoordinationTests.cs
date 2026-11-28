using System.IO;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Shutdown and background lifetime (Phase 3, EXIT-001 … EXIT-003). Runs in the non-parallel collection because it
/// writes the isolated test app.log and the static process tag.
/// </summary>
[Collection(WpfTestCollection.Name)]
public class ShutdownCoordinationTests
{
    [Fact]
    public void ProcessTag_NamesTheHelperOnEveryLine()
    {
        Assert.True(AppPaths.IsDataDirectoryOverridden);
        var log = new LogService();
        var marker = Guid.NewGuid().ToString("N");
        try
        {
            LogService.ProcessTag = "session helper pid 4242";
            log.Info($"exiting {marker}");
        }
        finally
        {
            LogService.ProcessTag = null;
        }

        log.Info($"tray line {marker}");
        var lines = File.ReadAllLines(AppPaths.LogFile).Where(line => line.Contains(marker, StringComparison.Ordinal)).ToList();

        Assert.Equal(2, lines.Count);
        Assert.Contains("[session helper pid 4242] exiting", lines[0], StringComparison.Ordinal);
        Assert.DoesNotContain("session helper", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConcurrentWorkers_WriteWholeLinesWithoutBlockingEachOther()
    {
        var log = new LogService();
        var marker = Guid.NewGuid().ToString("N");

        await Task.WhenAll(Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 50; i++)
            {
                log.Info($"{marker} worker={worker} line={i}");
            }
        })));

        var lines = File.ReadAllLines(AppPaths.LogFile).Where(line => line.Contains(marker, StringComparison.Ordinal)).ToList();
        Assert.Equal(400, lines.Count);
        Assert.All(lines, line => Assert.Matches(@"\[INFO\] [0-9a-f]{32} worker=\d line=\d+$", line));
    }

    private sealed class SlowService : IOvrServiceControl
    {
        public bool Running { get; private set; } = true;
        public int Starts { get; private set; }

        public bool IsRunning() => Running;

        public string Stop(TimeSpan wait)
        {
            Running = false;
            return "stopped";
        }

        public string Start(TimeSpan wait)
        {
            Starts++;
            Running = true;
            return "started";
        }
    }

    /// <summary>
    /// The exit path cancels a running link-drop recovery and waits for it. With the production wait (the token's
    /// handle) the 10 s hold ends as soon as the token is cancelled, the service is started again, and the wait the
    /// exit path does (Task.Wait with a bound) completes long before its bound.
    /// </summary>
    [Fact]
    public async Task ExitDuringTheRecoveryHold_RestoresTheServiceAndFinishesPromptly()
    {
        var service = new SlowService();
        using var cts = new CancellationTokenSource();
        using var holding = new ManualResetEventSlim();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var recovery = Task.Run(() => OvrLinkDropSequence.Run(
            service,
            TimeSpan.FromSeconds(10),
            cts.Token,
            () => clock.Elapsed,
            (duration, token) =>
            {
                holding.Set();
                token.WaitHandle.WaitOne(duration);
            }));
        Assert.True(holding.Wait(TimeSpan.FromSeconds(10)));

        cts.Cancel();
        // Same bound the exit path uses; WaitAsync throws TimeoutException if the recovery does not finish.
        var result = await recovery.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(OvrLinkDropOutcome.CancelledDuringHoldRestored, result.Outcome);
        Assert.True(service.Running);
        Assert.Equal(1, service.Starts);
        Assert.True(result.HoldDuration < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void ShutdownBlocksTheSteamVrExitWatchBeforeAnythingIsRestored()
    {
        var exit = new SteamVrExitCoordinator();
        exit.Arm(SteamVrArmSource.Manual, new SteamVrRuntimeObservation(true, true, true, false, true));

        exit.BeginShutdown();
        var watch = exit.ObserveWatch(new SteamVrRuntimeObservation(true, false, false, false, false), TimeSpan.FromSeconds(5));
        var poll = exit.OnLinkPoll(new SteamVrRuntimeObservation(true, true, true, false, true), TimeSpan.FromSeconds(6), exitHandlingEnabled: true);

        Assert.Equal(SteamVrExitActionKind.None, watch.Kind);
        Assert.Equal(SteamVrExitActionKind.NotArmed, poll.Arm.Kind);
        Assert.Equal(SteamVrExitPhase.ShuttingDown, exit.Phase);
    }
}
