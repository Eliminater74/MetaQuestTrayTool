using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Security.Principal;
using MetaQuestTrayTool.Bridge.Recovery;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Recovery;
using MetaQuestTrayTool.Services.Modules;

namespace MetaQuestTrayTool.Tests;

public sealed class RecoveryLaunchTests
{
    [Fact]
    public void CompanionPreflightRequiresMatchingWindowsBuildMetadata()
    {
        var executable = Environment.ProcessPath!;
        var productVersion = FileVersionInfo.GetVersionInfo(executable).ProductVersion!;
        Assert.False(string.IsNullOrWhiteSpace(productVersion));
        Assert.Null(RecoveryCenterModule.CheckCompanion(executable, productVersion));
        Assert.Contains("different or unrecognized build", RecoveryCenterModule.CheckCompanion(executable, productVersion + ".incompatible"));
    }

    [Fact]
    public void OnlyTheExpectedProcessInThisWindowsSessionCanRedeemATicketOnce()
    {
        var self = BridgeTokenInspector.CurrentProcess();
        var medium = self with { Elevated = false, IntegrityRid = IntegrityLevels.Medium };
        const string path = @"C:\Program Files\MetaQuestTrayTool\recovery\MetaQuestTrayTool.Recovery.exe";
        var now = DateTimeOffset.UtcNow;
        var ticket = RecoveryLaunchTicket.Issue("1.2.3", 400, self.SessionId, now);
        var authorization = new RecoveryLaunchAuthorization(ticket, 401, path, self);
        var peer = new BridgeClientFacts { ProcessId = 401, ImagePath = path, Token = medium };

        Assert.False(authorization.TryAccept(peer with { ProcessId = 402 }, ticket, now));
        Assert.False(authorization.TryAccept(peer with { ImagePath = @"C:\Other.exe" }, ticket, now));
        Assert.False(authorization.TryAccept(peer with { Token = medium with { SessionId = self.SessionId + 1 } }, ticket, now));
        Assert.False(authorization.TryAccept(peer with { Token = medium with { Elevated = true } }, ticket, now));
        Assert.False(authorization.TryAccept(peer, ticket with { Build = "1.2.4" }, now));
        Assert.False(authorization.TryAccept(peer, ticket with { Secret = new string('0', 64) }, now));
        Assert.False(authorization.TryAccept(peer, ticket, now.AddSeconds(30)));
        Assert.True(authorization.TryAccept(peer, ticket, now));
        Assert.False(authorization.TryAccept(peer, ticket, now));
    }

    [Fact]
    public async Task AnEmptyOrInvalidBootstrapCannotStartADiagnosticSession()
    {
        using var empty = new MemoryStream();
        Assert.Null(await RecoveryLaunchWire.ReadAsync(empty, TimeSpan.FromMilliseconds(100), default));
        using var invalid = new MemoryStream();
        await RecoveryLaunchWire.WriteAsync(invalid, RecoveryLaunchTicket.Issue("old", 401, 1, DateTimeOffset.UtcNow), default);
        invalid.Position = 0;
        var ticket = Assert.IsType<RecoveryLaunchTicket>(await RecoveryLaunchWire.ReadAsync(invalid, TimeSpan.FromSeconds(1), default));

        Assert.False(ticket.IsUsable("current", 1, DateTimeOffset.UtcNow));
        Assert.False(ticket.IsUsable("old", 2, DateTimeOffset.UtcNow));
        Assert.True(ticket.IsUsable("old", 1, DateTimeOffset.UtcNow));
    }

    [UnelevatedFact]
    public async Task MatchingHostAuthenticatesAndClosingTheHostEndsTheModuleSession()
    {
        var self = BridgeTokenInspector.CurrentProcess();
        var image = Environment.ProcessPath!;
        var ticket = RecoveryLaunchTicket.Issue("test-build", Environment.ProcessId, self.SessionId, DateTimeOffset.UtcNow);
        using var boot = await BootstrapAsync(ticket);
        using var server = BridgePipeSecurity.CreateServerInstances(ticket.PipeName,
            BridgePipeSecurity.BuildSddl(BridgePipeSecurity.LayoutFor(self), self.User), 1).Single();
        using var hostLifetime = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var focus = new SemaphoreSlim(0, 1);
        var host = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync(hostLifetime.Token);
            var offered = await RecoveryLaunchWire.ReadAsync(server, TimeSpan.FromSeconds(2), hostLifetime.Token);
            var auth = new RecoveryLaunchAuthorization(ticket, Environment.ProcessId, image, self);
            Assert.True(auth.TryAccept(BridgeClientAuthorization.CaptureClient(server.SafePipeHandle), offered, DateTimeOffset.UtcNow));
            await server.WriteAsync(RecoveryLaunchWire.ServerProof(ticket.Secret), hostLifetime.Token);
            await RecoveryCenterModule.RunSessionAsync(server, focus, hostLifetime.Token);
        });

        using var client = await RecoverySession.ConnectAsync(boot, self, ticket.Build, image, hostLifetime.Token);
        Assert.NotNull(client);
        focus.Release();
        var message = new byte[1];
        Assert.Equal(1, await client.ReadAsync(message, hostLifetime.Token));
        Assert.Equal(RecoveryLaunchWire.Focus, message[0]);
        hostLifetime.Cancel();
        await host;
        server.Dispose();
        Assert.Equal(0, await client.ReadAsync(message));
    }

    [UnelevatedFact]
    public async Task RejectsWrongServerBeforeSendingTheSecret()
    {
        var self = BridgeTokenInspector.CurrentProcess();
        var ticket = RecoveryLaunchTicket.Issue("test-build", Environment.ProcessId, self.SessionId, DateTimeOffset.UtcNow);
        using var boot = await BootstrapAsync(ticket);
        using var token = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var server = BridgePipeSecurity.CreateServerInstances(ticket.PipeName,
            BridgePipeSecurity.BuildSddl(BridgePipeSecurity.LayoutFor(self), self.User), 1).Single();
        var listener = ReadUnexpectedDataAsync();
        Assert.Null(await RecoverySession.ConnectAsync(boot, self, ticket.Build, @"C:\UnrelatedHost.exe", token.Token));
        Assert.Equal(0, await listener);

        async Task<int> ReadUnexpectedDataAsync()
        {
            try
            {
                await server.WaitForConnectionAsync(token.Token);
                return await server.ReadAsync(new byte[1], token.Token);
            }
            catch (IOException ex) when (BridgePipeSecurity.ClientDisconnected(ex)) { return 0; }
        }
    }

    [UnelevatedFact]
    public async Task CompanionDisconnectDoesNotKeepTheHostSessionAlive()
    {
        var self = BridgeTokenInspector.CurrentProcess();
        var ticket = RecoveryLaunchTicket.Issue("test-build", Environment.ProcessId, self.SessionId, DateTimeOffset.UtcNow);
        using var boot = await BootstrapAsync(ticket);
        using var token = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var focus = new SemaphoreSlim(0, 1);
        using var server = BridgePipeSecurity.CreateServerInstances(ticket.PipeName,
            BridgePipeSecurity.BuildSddl(BridgePipeSecurity.LayoutFor(self), self.User), 1).Single();
        var listener = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync(token.Token);
            var offered = await RecoveryLaunchWire.ReadAsync(server, TimeSpan.FromSeconds(2), token.Token);
            Assert.NotNull(offered);
            Assert.True(CryptographicOperations.FixedTimeEquals(Convert.FromHexString(ticket.Secret), Convert.FromHexString(offered.Secret)));
            await server.WriteAsync(RecoveryLaunchWire.ServerProof(ticket.Secret), token.Token);
            await RecoveryCenterModule.RunSessionAsync(server, focus, token.Token);
        });
        var client = await RecoverySession.ConnectAsync(boot, self, ticket.Build, Environment.ProcessPath!, token.Token);
        Assert.NotNull(client);
        client.Dispose();
        await listener;
        Assert.False(token.IsCancellationRequested);
    }

    [UnelevatedFact]
    public async Task MissingHostCannotOpenASession()
    {
        var self = BridgeTokenInspector.CurrentProcess();
        var ticket = RecoveryLaunchTicket.Issue("test-build", Environment.ProcessId, self.SessionId,
            DateTimeOffset.UtcNow - RecoveryLaunchWire.Timeout + TimeSpan.FromMilliseconds(300));
        using var boot = await BootstrapAsync(ticket);
        Assert.Null(await RecoverySession.ConnectAsync(boot, self, ticket.Build, Environment.ProcessPath!, default));
    }

    [UnelevatedFact]
    public async Task AuthenticatesASeparateHostProcessAndObservesItsUnexpectedExit()
    {
        var testDirectory = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = testDirectory.Parent!.Name;
        var repository = testDirectory;
        while (!File.Exists(Path.Combine(repository.FullName, "MetaQuestTrayTool.sln")))
            repository = repository.Parent ?? throw new DirectoryNotFoundException("Test repository not found.");
        var executable = Path.Combine(repository.FullName, "tests", "MetaQuestTrayTool.BridgeProbe", "bin",
            configuration, "net8.0-windows", "MetaQuestTrayTool.BridgeProbe.exe");
        using var fixture = Process.Start(new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "--mode", "recovery-host", "--expected", Environment.ProcessPath!, "--client", Environment.ProcessId.ToString() }
        })!;
        using var token = new CancellationTokenSource(TimeSpan.FromSeconds(9));
        try
        {
            var self = BridgeTokenInspector.CurrentProcess();
            var ticket = RecoveryLaunchTicket.Issue("test-build", fixture.Id, self.SessionId, DateTimeOffset.UtcNow);
            await RecoveryLaunchWire.WriteAsync(fixture.StandardInput.BaseStream, ticket, token.Token);
            Assert.Equal("listening", await fixture.StandardOutput.ReadLineAsync(token.Token));
            using var boot = await BootstrapAsync(ticket);
            using var session = await RecoverySession.ConnectAsync(boot, self, ticket.Build, executable, token.Token);
            Assert.NotNull(session);
            fixture.Kill();
            await fixture.WaitForExitAsync(token.Token);
            Assert.Equal(0, await session.ReadAsync(new byte[1], token.Token));
        }
        finally
        {
            if (!fixture.HasExited)
                fixture.Kill();
        }
    }

    private static async Task<MemoryStream> BootstrapAsync(RecoveryLaunchTicket ticket)
    {
        var stream = new MemoryStream();
        await RecoveryLaunchWire.WriteAsync(stream, ticket, default);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void WindowOwnershipRejectsDuplicatesAndIsReleasedOnClose()
    {
        // Use a throwaway name derived from a synthetic SID to avoid claiming the user's actual window slot.
        var self = BridgeTokenInspector.CurrentProcess() with
        {
            User = new SecurityIdentifier($"S-1-5-21-{Random.Shared.Next()}-{Random.Shared.Next()}-{Random.Shared.Next()}-812")
        };
        using (var first = RecoverySession.TryOwnWindow(self))
        {
            Assert.NotNull(first);
            Assert.Null(RecoverySession.TryOwnWindow(self));
        }
        using var next = RecoverySession.TryOwnWindow(self);
        Assert.NotNull(next);
    }
}
