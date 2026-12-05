using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Overlay;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Modules;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// SEC-012: the overlay companion verifies the tray before sending its token, and the tray's overlay pipe is one
/// persistent, network-denied, Medium-labelled instance that checks each client's Windows token. Real pipes on
/// test-only names; the "tray" and the "companion" are both this test process.
/// </summary>
public class OverlayEndpointTests
{
    private static readonly TimeSpan Connect = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Io = TimeSpan.FromSeconds(2);
    private static string TestHost => Environment.ProcessPath!;
    private static string UniquePipe() => "MetaQuestTrayTool.PerformanceOverlay.test-" + Guid.NewGuid().ToString("N");

    private static OverlayIpcServer StartServer(string pipe, Func<string?, bool>? imageAllowed = null, Action<string>? command = null)
    {
        var server = new OverlayIpcServer(pipe, imageAllowed ?? (_ => true));
        server.Start(() => "fps 90", command);
        return server;
    }

    private static OverlayPipeResult Send(string pipe, string token, string command = "snapshot", string? expected = null) =>
        OverlayPipeClient.Send(pipe, token, command, expected ?? TestHost, Connect, Io);

    private static OverlayPipeResult SendWhenReady(string pipe, string token, string command = "snapshot")
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var result = Send(pipe, token, command);
            if (result.Outcome != OverlayPipeOutcome.Unavailable || clock.Elapsed > TimeSpan.FromSeconds(10))
            {
                return result;
            }

            Thread.Sleep(50);
        }
    }

    [Fact]
    public void AVerifiedTrayReceivesTheTokenAndAnswers()
    {
        var pipe = UniquePipe();
        using var server = StartServer(pipe);

        var result = SendWhenReady(pipe, server.Token);

        Assert.Equal(OverlayPipeOutcome.Ok, result.Outcome);
        Assert.Equal("OK fps 90", result.Reply);
        Assert.Contains("verified tray", result.Detail);
    }

    [Fact]
    public void TheTrayAnswersEveryConnectionNotJustTheFirst()
    {
        // Before SEC-012 the server set ReadTimeout on an asynchronous pipe, which throws, and dropped every client.
        var pipe = UniquePipe();
        using var server = StartServer(pipe);

        Assert.Equal(OverlayPipeOutcome.Ok, SendWhenReady(pipe, server.Token).Outcome);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal("OK fps 90", SendWhenReady(pipe, server.Token).Reply);
        }

        Assert.Equal(0, server.RejectedClients);
    }

    [Fact]
    public async Task AnUnverifiedEndpointReceivesNothingAtAll()
    {
        var pipe = UniquePipe();
        var received = new MemoryStream();
        using var squatter = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var serve = Task.Run(async () =>
        {
            try
            {
                await squatter.WaitForConnectionAsync();
                await squatter.CopyToAsync(received);
            }
            catch (IOException)
            {
                // The companion hung up before this accept completed: it sent nothing.
            }
        });

        // The companion expects the tray's own executable; this endpoint is served by another program (the test host).
        var result = Send(pipe, "0123456789abcdef0123456789abcdef", expected: @"C:\Program Files\Meta Quest Tray Tool\MetaQuestTrayTool.exe");
        await serve.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(OverlayPipeOutcome.Untrusted, result.Outcome);
        Assert.Contains("nothing was sent", result.Detail);
        Assert.Equal(0, received.Length);
    }

    [Fact]
    public void AMissingTrayIsUnavailableQuickly()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = OverlayPipeClient.Send(UniquePipe(), "0123456789abcdef", "snapshot", TestHost, TimeSpan.FromMilliseconds(300), Io);
        Assert.Equal(OverlayPipeOutcome.Unavailable, result.Outcome);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task ATrayThatNeverAnswersTimesOut()
    {
        var pipe = UniquePipe();
        using var silent = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var accept = silent.WaitForConnectionAsync();

        var result = OverlayPipeClient.Send(pipe, "0123456789abcdef", "snapshot", TestHost, Connect, TimeSpan.FromMilliseconds(500));
        await accept;

        Assert.Equal(OverlayPipeOutcome.Failed, result.Outcome);
    }

    [Fact]
    public void TheTrayRefusesAClientItsChecksReject()
    {
        var pipe = UniquePipe();
        var commands = new List<string>();
        using var server = StartServer(pipe, imageAllowed: _ => false, command: commands.Add);

        var result = SendWhenReady(pipe, server.Token, "benchmark-stop");

        Assert.Equal("ERR client rejected", result.Reply);
        Assert.Empty(commands);
        Assert.Equal(1, server.RejectedClients);
        Assert.Equal(nameof(BridgeClientRejection.ImageNotAllowed), server.LastRejection);
    }

    [Fact]
    public void AWrongTokenIsRefusedAndAnAllowedCommandStillWorks()
    {
        var pipe = UniquePipe();
        var commands = new List<string>();
        using var server = StartServer(pipe, command: commands.Add);

        Assert.Equal("ERR auth rejected", SendWhenReady(pipe, "ffffffffffffffffffffffffffffffff").Reply);
        Assert.StartsWith("OK benchmark-stop", SendWhenReady(pipe, server.Token, "benchmark-stop").Reply);
        Assert.Equal(["benchmark-stop"], commands);
    }

    [Fact]
    public void NoOtherProcessCanTakeTheNameWhileTheTrayServesIt()
    {
        var pipe = UniquePipe();
        using var server = StartServer(pipe);
        Assert.Equal(OverlayPipeOutcome.Ok, SendWhenReady(pipe, server.Token).Outcome);

        // The single instance is kept between clients, so a second server for the name cannot be created at any time.
        for (var i = 0; i < 3; i++)
        {
            var squat = Record.Exception(() => new NamedPipeServerStream(pipe, PipeDirection.InOut, 1).Dispose());
            Assert.True(squat is IOException or UnauthorizedAccessException, "a second server was created: " + squat);
            Assert.Equal(OverlayPipeOutcome.Ok, SendWhenReady(pipe, server.Token).Outcome);
        }
    }

    [Fact]
    public void ATrayFindingItsNameTakenDoesNotServeTheSquatter()
    {
        var pipe = UniquePipe();
        using var squatter = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1);
        using var server = StartServer(pipe);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (server.LastError is null && clock.Elapsed < TimeSpan.FromSeconds(5))
        {
            Thread.Sleep(25);
        }

        Assert.NotNull(server.LastError);
    }

    [Fact]
    public void TheEndpointDeniesTheNetworkAndCarriesTheMediumLabel()
    {
        var security = OverlayIpcServer.CreatePipeSecurity();
        var rules = security.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        var user = WindowsIdentity.GetCurrent().User!;
        Assert.All(rules.Where(r => r.AccessControlType == System.Security.AccessControl.AccessControlType.Allow),
            r => Assert.Equal(user, r.IdentityReference));
        Assert.Contains(rules, r => r.AccessControlType == System.Security.AccessControl.AccessControlType.Deny
                                    && (SecurityIdentifier)r.IdentityReference == new SecurityIdentifier(WellKnownSidType.NetworkSid, null));
        Assert.Equal("S:(ML;;NWNR;;;ME)", OverlayIpcServer.MediumIntegrityLabel);
    }

    [Theory]
    [InlineData("admin-owner", true)]
    [InlineData("own-user", true)]
    [InlineData("other-user", false)]
    [InlineData("other-session", false)]
    [InlineData("other-image", false)]
    [InlineData("no-owner", false)]
    public void TheCompanionTrustsOnlyThisSessionsTray(string variant, bool trusted)
    {
        var self = BridgeTestSupport.Identity(session: 3);
        var tray = @"C:\Program Files\Meta Quest Tray Tool\MetaQuestTrayTool.exe";
        var facts = new BridgeEndpointFacts
        {
            ServerProcessId = 100,
            ServerSessionId = variant == "other-session" ? 4 : 3,
            ServerImagePath = variant == "other-image" ? @"C:\Users\Public\squatter.exe" : tray,
            Owner = variant switch
            {
                "admin-owner" => new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                "own-user" => self.User,
                "other-user" => new SecurityIdentifier("S-1-5-21-1000000000-2000000000-3000000000-1002"),
                _ => null
            }
        };

        Assert.Equal(trusted, OverlayPipeClient.Verify(facts, self, tray).Trusted);
    }

    [Theory]
    [InlineData(@"C:\Program Files\Meta Quest Tray Tool\overlay", @"C:\Program Files\Meta Quest Tray Tool\MetaQuestTrayTool.exe")]
    [InlineData(@"C:\Program Files\Meta Quest Tray Tool\overlay\", @"C:\Program Files\Meta Quest Tray Tool\MetaQuestTrayTool.exe")]
    [InlineData(@"C:\Program Files\Meta Quest Tray Tool", @"C:\Program Files\Meta Quest Tray Tool\MetaQuestTrayTool.exe")]
    public void TheCompanionExpectsTheTrayBesideItsFolder(string companionDirectory, string expected) =>
        Assert.Equal(expected, OverlayPipeClient.ExpectedTrayPath(companionDirectory));

    [Fact]
    public void NoOutcomeEverDescribesTheTokenOrTheCommand()
    {
        const string token = "c0ffee0123456789abcdef0123456789";
        var pipe = UniquePipe();
        var outcomes = new List<OverlayPipeResult>
        {
            OverlayPipeClient.Send(UniquePipe(), token, "snapshot-secret", TestHost, TimeSpan.FromMilliseconds(200), Io),
            Send(pipe, token, "snapshot-secret", expected: @"C:\elsewhere\MetaQuestTrayTool.exe")
        };
        using (var server = StartServer(pipe))
        {
            outcomes.Add(SendWhenReady(pipe, token, "snapshot-secret"));
        }

        Assert.All(outcomes, o =>
        {
            Assert.DoesNotContain(token, o.Detail, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("snapshot-secret", o.Detail, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void FailuresBackOffAndASuccessResets()
    {
        var now = DateTime.UtcNow;
        var backoff = new OverlayPipeBackoff(() => now);
        Assert.True(backoff.MayTry);

        var delays = new List<TimeSpan>();
        for (var i = 0; i < 8; i++)
        {
            backoff.Record(OverlayPipeOutcome.Untrusted);
            delays.Add(backoff.CurrentDelay);
            Assert.False(backoff.MayTry);
            now += backoff.CurrentDelay;
            Assert.True(backoff.MayTry);
        }

        Assert.Equal(OverlayPipeBackoff.First, delays[0]);
        Assert.Equal(OverlayPipeBackoff.Maximum, delays[^1]);
        backoff.Record(OverlayPipeOutcome.Ok);
        Assert.Equal(TimeSpan.Zero, backoff.CurrentDelay);
        Assert.True(backoff.MayTry);
    }

    [Fact]
    public void TheCompanionUsesTheVerifiedClientOnly()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MetaQuestTrayTool.sln")))
        {
            dir = dir.Parent;
        }

        var project = Path.Combine(dir!.FullName, "src", "MetaQuestTrayTool.Overlay");
        var pump = File.ReadAllText(Path.Combine(project, "DashboardPipePump.cs"));
        Assert.Contains("OverlayPipeClient.Send(", pump);
        foreach (var file in Directory.EnumerateFiles(project, "*.cs"))
        {
            if (Path.GetFileName(file) == "OverlayPipeClient.cs")
                continue;
            var source = File.ReadAllText(file);
            Assert.DoesNotContain("new NamedPipeClientStream", source);
            Assert.DoesNotContain("Console.Error.WriteLine(\"overlay: \" + token", source);
        }
    }

    [Fact]
    public void DashboardDemandRequiresBothWindowsIdentityAndSessionToken()
    {
        var demands = new List<DashboardDemand>();
        var pipe = UniquePipe();
        using (var rejected = new OverlayIpcServer(pipe, _ => false))
        {
            rejected.Start(() => "", dashboard: demand =>
            {
                demands.Add(demand);
                return new();
            });
            Assert.Equal("ERR client rejected", SendWhenReady(pipe, rejected.Token, "dashboard v1 performance").Reply);
        }

        using var server = new OverlayIpcServer(pipe, _ => true);
        server.Start(() => "", dashboard: demand =>
        {
            demands.Add(demand);
            return new(Profile: "Fixture profile");
        });
        Assert.Equal("ERR auth rejected", SendWhenReady(pipe, "wrong-token", "dashboard v1 performance").Reply);
        Assert.Empty(demands);
        var accepted = SendWhenReady(pipe, server.Token, "dashboard v1 performance");
        Assert.Equal("Fixture profile", DashboardWire.ReadReply(accepted.Reply)?.Profile);
        Assert.Equal(new[] { DashboardDemand.Performance }, demands);
    }

    [Fact]
    public void DashboardCancellationDeliversOnlyTheAuthenticatedRunIdentifier()
    {
        var pipe = UniquePipe();
        using var server = new OverlayIpcServer(pipe, _ => true);
        var requested = new List<Guid>();
        var run = Guid.NewGuid();
        server.Start(() => "", dashboard: _ => new(BenchmarkId: run), cancelDashboardBenchmark: requested.Add);
        var reply = SendWhenReady(pipe, server.Token, "dashboard v1 settings");
        var displayedRun = Assert.IsType<DashboardSnapshot>(DashboardWire.ReadReply(reply.Reply)).BenchmarkId;
        Assert.Equal(run, displayedRun);
        var command = "dashboard v1 cancel-benchmark " + run.ToString("N");
        Assert.Equal("ERR auth rejected", SendWhenReady(pipe, "wrong-token", command).Reply);
        Assert.StartsWith("ERR", SendWhenReady(pipe, server.Token, command + " extra").Reply);
        Assert.Empty(requested);
        Assert.Equal("OK dashboard cancellation requested", SendWhenReady(pipe, server.Token, command).Reply);
        Assert.Equal(new[] { run }, requested);
    }

    [Fact]
    public async Task CompanionLossLeavesNoPermanentTelemetryConsumer()
    {
        var pipe = UniquePipe();
        using var server = new OverlayIpcServer(pipe, _ => true);
        using var hub = new SharedTelemetryHub("fixture", () => new([], null));
        using var telemetry = new DashboardTelemetry(hub);
        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Start(() => "", dashboard: demand =>
        {
            telemetry.Update(demand, DateTimeOffset.UtcNow);
            if (demand == DashboardDemand.Performance)
                activated.TrySetResult();
            return new();
        });

        using (var pump = new DashboardPipePump((command, cancellation) =>
            OverlayPipeClient.Send(pipe, server.Token, command, TestHost, Connect, Io, cancellation)))
        {
            pump.SetDemand(DashboardDemand.Performance);
            await activated.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, hub.Subscribers);
        }

        // Loss of the companion provides no final Hidden message. The existing lease expires independently.
        telemetry.Expire(DateTimeOffset.UtcNow.AddSeconds(9));
        Assert.Equal(0, hub.Subscribers);
        Assert.Null(hub.EffectiveInterval);
        Assert.Equal(ModuleState.Inactive, hub.Host.State);
    }

    [Fact]
    public async Task TimingRelayReportsRuntimeRestartWithoutMarkingTheFirstCaptureAsAReset()
    {
        var pipe = UniquePipe();
        using var server = new OverlayIpcServer(pipe, _ => true);
        var received = System.Threading.Channels.Channel.CreateUnbounded<SteamVrFrameBatch>();
        server.Start(() => "", frames: batch => received.Writer.TryWrite(batch),
            dashboard: _ => new(CaptureDesktopFrames: true));
        using var pump = new DashboardPipePump((command, cancellation) =>
            OverlayPipeClient.Send(pipe, server.Token, command, TestHost, Connect, Io, cancellation));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (pump.Latest?.CaptureDesktopFrames != true)
            await Task.Delay(10, timeout.Token);

        var first = new CompositorFrame(70, 16, 1, 0, 0, 0, 2, 2, 2, 11.1f);
        Assert.True(pump.Forward(new([first], 0, false), 90, newRuntime: true));
        var start = await received.Reader.ReadAsync(timeout.Token);
        Assert.Equal(0, start.Sequence);
        Assert.False(start.Reset);

        Assert.True(pump.Forward(new([first with { FrameIndex = 2 }], 0, false), 90, newRuntime: true));
        var restart = await received.Reader.ReadAsync(timeout.Token);
        Assert.Equal(1, restart.Sequence);
        Assert.True(restart.Reset);
    }
}
