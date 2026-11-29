using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Tray exit must always complete. The owner had to force-close a tray whose log stopped in the session-helper step
/// of shutdown: the helper pipe was opened synchronously, so the 1 s reply "timeout" could not cancel a blocking
/// read when a helper accepted the connection but did not answer. A watchdog now also bounds every exit step.
/// </summary>
public class ExitHangTests
{
    [Fact]
    public async Task HelperThatAcceptsButNeverAnswersDoesNotBlockTheCaller()
    {
        var pipeName = "MetaQuestTrayTool-test-" + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var accepted = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            using var reader = new StreamReader(server, Encoding.UTF8, false, leaveOpen: true);
            await reader.ReadLineAsync(); // read the request, then never reply
        });

        var clock = Stopwatch.StartNew();
        var send = Task.Run(() => SessionHelperClient.Send(
            pipeName, "PID", TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(500)));

        // A regression blocks forever; fail instead of hanging the suite.
        var finished = await Task.WhenAny(send, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(send, finished);

        var result = await send;
        Assert.Equal(HelperSendOutcome.Unconfirmed, result.Outcome);
        Assert.Contains("no answer from the session helper", result.Detail);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"Send took {clock.Elapsed.TotalSeconds:0.0}s");
        await accepted;
    }

    /// <summary>
    /// The real helper handler and the real client over an unbuffered pipe, as in production (buffer sizes 0).
    /// Before the fix both ends wrote a BOM before reading and this exchange never completed.
    /// </summary>
    [Theory]
    [InlineData("PID")]
    [InlineData("PING")]
    public async Task RealHelperHandlerAndClientCompleteAnExchange(string command)
    {
        var pipeName = "MetaQuestTrayTool-test-" + Guid.NewGuid().ToString("N");
        var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, inBufferSize: 0, outBufferSize: 0);
        var handled = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            SessionHelperHost.HandleClient(app: null, server, CancellationToken.None);
        });

        var send = Task.Run(() => SessionHelperClient.Send(
            pipeName, command, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)));
        Assert.Same(send, await Task.WhenAny(send, Task.Delay(TimeSpan.FromSeconds(10))));
        Assert.Same(handled, await Task.WhenAny(handled, Task.Delay(TimeSpan.FromSeconds(10))));

        var result = await send;
        if (command == "PID")
        {
            Assert.Equal(HelperSendOutcome.Ok, result.Outcome);
            Assert.Equal(Environment.ProcessId.ToString(), result.Detail);
        }
        else
        {
            // "OK ready" when not elevated; an elevated test run gets the helper's elevation refusal.
            Assert.True(result.Outcome is HelperSendOutcome.Ok or HelperSendOutcome.RejectedByHelper, result.Detail);
            Assert.False(string.IsNullOrWhiteSpace(result.Detail));
        }
    }

    [Fact]
    public async Task HelperRepliesWithoutAByteOrderMark()
    {
        var pipeName = "MetaQuestTrayTool-test-" + Guid.NewGuid().ToString("N");
        var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, inBufferSize: 0, outBufferSize: 0);
        var handled = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            SessionHelperHost.HandleClient(app: null, server, CancellationToken.None);
        });

        await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(2000);
        var request = Encoding.ASCII.GetBytes("PID\n");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await client.WriteAsync(request, timeout.Token);
        var buffer = new byte[64];
        var read = await client.ReadAsync(buffer, timeout.Token);

        Assert.True(read > 2);
        Assert.Equal((byte)'O', buffer[0]);
        Assert.Equal((byte)'K', buffer[1]);
        await handled.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task PeerThatWritesABomBeforeReadingCannotHangTheClient()
    {
        // The pre-fix helper behavior, for an old helper left running: it writes a BOM before reading.
        var pipeName = "MetaQuestTrayTool-test-" + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, inBufferSize: 0, outBufferSize: 0);
        _ = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try
            {
                await server.WriteAsync(Encoding.UTF8.Preamble.ToArray(), timeout.Token);
            }
            catch (OperationCanceledException)
            {
            }
        });

        var clock = Stopwatch.StartNew();
        var send = Task.Run(() => SessionHelperClient.Send(
            pipeName, "PID", TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(500)));
        Assert.Same(send, await Task.WhenAny(send, Task.Delay(TimeSpan.FromSeconds(10))));

        var result = await send;
        Assert.NotEqual(HelperSendOutcome.Ok, result.Outcome);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"Send took {clock.Elapsed.TotalSeconds:0.0}s");
    }

    [Fact]
    public void MissingHelperIsReportedAsNotDeliveredWithinTheConnectTimeout()
    {
        var clock = Stopwatch.StartNew();
        var result = SessionHelperClient.Send(
            "MetaQuestTrayTool-test-absent-" + Guid.NewGuid().ToString("N"), "QUIT",
            TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(300));

        Assert.Equal(HelperSendOutcome.NotDelivered, result.Outcome);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void WatchdogEndsTheProcessWhenAStepOverrunsAndNamesTheStep()
    {
        var log = new List<string>();
        using var terminated = new ManualResetEventSlim(false);
        using var watchdog = new ShutdownWatchdog(
            message => { lock (log) log.Add(message); },
            () => terminated.Set(),
            pollInterval: TimeSpan.FromMilliseconds(10));

        watchdog.Step("stop the session helper", TimeSpan.FromMilliseconds(150));

        Assert.True(terminated.Wait(TimeSpan.FromSeconds(5)), "watchdog did not fire");
        Assert.True(watchdog.Fired);
        lock (log)
        {
            var line = Assert.Single(log);
            Assert.Contains("'stop the session helper' did not finish", line);
            Assert.Contains("ending the tray process", line);
        }
    }

    [Fact]
    public void WatchdogStaysQuietWhileStepsFinishInTime()
    {
        var terminateCalls = 0;
        var log = new List<string>();
        using var watchdog = new ShutdownWatchdog(
            message => { lock (log) log.Add(message); },
            () => Interlocked.Increment(ref terminateCalls),
            pollInterval: TimeSpan.FromMilliseconds(10));

        for (var i = 0; i < 5; i++)
        {
            watchdog.Step("step " + i, TimeSpan.FromMilliseconds(400));
            Thread.Sleep(20);
        }

        watchdog.Step("last", TimeSpan.FromSeconds(30));
        Thread.Sleep(600);

        Assert.Equal(0, Volatile.Read(ref terminateCalls));
        Assert.False(watchdog.Fired);
        Assert.Equal("last", watchdog.CurrentStep);
        lock (log)
        {
            Assert.Empty(log);
        }
    }

    [Fact]
    public void WatchdogFiresOnlyOnce()
    {
        var terminateCalls = 0;
        using var watchdog = new ShutdownWatchdog(
            _ => { },
            () => Interlocked.Increment(ref terminateCalls),
            pollInterval: TimeSpan.FromMilliseconds(5));

        watchdog.Step("stuck", TimeSpan.FromMilliseconds(30));
        Thread.Sleep(400);
        watchdog.Step("another", TimeSpan.FromMilliseconds(30));
        Thread.Sleep(300);

        Assert.Equal(1, Volatile.Read(ref terminateCalls));
    }

    [Fact]
    public void SlowButFinishedStepsAreLoggedForDiagnosis()
    {
        var log = new List<string>();
        using var watchdog = new ShutdownWatchdog(
            message => { lock (log) log.Add(message); },
            () => { },
            pollInterval: TimeSpan.FromMilliseconds(10),
            slowStepThreshold: TimeSpan.FromMilliseconds(50));

        watchdog.Step("Meta exit", TimeSpan.FromSeconds(30));
        Thread.Sleep(120);
        watchdog.Step("restore the power plan", TimeSpan.FromSeconds(30));

        lock (log)
        {
            var line = Assert.Single(log);
            Assert.StartsWith("Shutdown step 'Meta exit' took", line);
        }

        Assert.False(watchdog.Fired);
    }

    [Fact]
    public void SlowStepsGoToTheInformationalLoggerAndOverrunsToTheWarningLogger()
    {
        var warnings = new List<string>();
        var info = new List<string>();
        using var terminated = new ManualResetEventSlim(false);
        using var watchdog = new ShutdownWatchdog(
            message => { lock (warnings) warnings.Add(message); },
            () => terminated.Set(),
            pollInterval: TimeSpan.FromMilliseconds(10),
            slowStepThreshold: TimeSpan.FromMilliseconds(50),
            logSlowStep: message => { lock (info) info.Add(message); });

        watchdog.Step("stop the session helper", TimeSpan.FromSeconds(30));
        Thread.Sleep(120);
        watchdog.Step("Meta exit", TimeSpan.FromMilliseconds(100));

        Assert.True(terminated.Wait(TimeSpan.FromSeconds(5)));
        lock (info)
        {
            Assert.StartsWith("Shutdown step 'stop the session helper' took", Assert.Single(info));
        }

        lock (warnings)
        {
            Assert.Contains("'Meta exit' did not finish", Assert.Single(warnings));
        }
    }

    [Fact]
    public void ExitPathAnnouncesEveryCleanupStepToTheWatchdog()
    {
        var source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "MetaQuestTrayTool", "App.xaml.cs"));
        var onExit = source[source.IndexOf("protected override void OnExit", StringComparison.Ordinal)..];
        onExit = onExit[..onExit.IndexOf("public static string GetVersion()", StringComparison.Ordinal)];

        Assert.Contains("new ShutdownWatchdog(", onExit);
        foreach (var step in new[]
                 {
                     "stop SteamVR exit recovery", "stop session watchers", "restore display management",
                     "restore PCVR profile settings",
                     "restore CPU/GPU levels", "restore Windows HDR", "stop the session helper",
                     "stop watchers, hotkeys, voice and announcer", "stop owned sessions and the overlay companion",
                     "Meta exit", "restore the power plan", "remove the tray icon and save settings",
                     "process exit after cleanup"
                 })
        {
            Assert.Contains($"watchdog.Step(\"{step}\"", onExit);
        }

        // The helper quit runs inside its own budget, after the restores that matter most.
        Assert.True(onExit.IndexOf("watchdog.Step(\"stop the session helper\"", StringComparison.Ordinal)
                    < onExit.IndexOf("SessionHelperClient.RequestQuit()", StringComparison.Ordinal));
        Assert.True(onExit.IndexOf("RestoreOwnedAndStop", StringComparison.Ordinal)
                    < onExit.IndexOf("SessionHelperClient.RequestQuit()", StringComparison.Ordinal));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MetaQuestTrayTool.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
