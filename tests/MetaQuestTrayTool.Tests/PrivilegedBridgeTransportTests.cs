using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using MetaQuestTrayTool.Bridge.Client;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Bridge.Server;
using MetaQuestTrayTool.Bridge.Serialization;
using MetaQuestTrayTool.Services;
using Microsoft.Win32.SafeHandles;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// SEC-010: the bridge over real Windows named pipes on unique, test-only names. Windows really creates the endpoint
/// with the bridge's security descriptor, really captures the client token, and the client really verifies the
/// endpoint. Nothing here touches the registry, OVRService, OpenXR or a PCVR session (the tray is a fake).
/// What these tests cannot do is connect as another user, from another session or from another machine; those
/// checks are hardware/Windows acceptance HW-034.
/// </summary>
public class PrivilegedBridgeTransportTests
{
    [Fact]
    public async Task AnUnelevatedStyleClientGetsTheBackendStatusEndToEnd()
    {
        var (server, tray, pipe) = BridgeTestSupport.StartServer();
        await using var _ = server;
        tray.ProductVersion = "9.9.9-tests";
        var client = BridgeTestSupport.Client(pipe);

        var status = await client.QueryBackendStatusAsync();

        Assert.True(status.IsSuccess, status.Message);
        Assert.Equal("9.9.9-tests", status.Payload!.ProductVersion);
        Assert.Equal(BridgeProtocol.CurrentVersion, status.Payload.ProtocolVersion);
        Assert.False(status.Executed);
        var expectedTrust = BridgeTestSupport.ProcessElevated ? BridgeEndpointTrust.ElevatedBackend : BridgeEndpointTrust.UnelevatedBackend;
        Assert.Equal(expectedTrust, status.Trust);
        Assert.Equal(BridgeTestSupport.ProcessElevated ? BridgeConnectionState.Connected : BridgeConnectionState.AuthorizationRequired, client.State);
    }

    [Fact]
    public async Task CapabilitiesServiceAndRuntimeQueriesAnswer()
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer();
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);

        var capabilities = await client.QueryCapabilitiesAsync();
        var service = await client.QueryServiceStatusAsync();
        var runtime = await client.QueryRuntimeConfigurationAsync();
        var setting = await client.ReadSettingAsync(ApprovedSetting.ObserveOnly);

        Assert.True(capabilities.IsSuccess);
        Assert.Equal(Enum.GetValues<BridgeOperation>().Length, capabilities.Payload!.Operations.Count);
        Assert.True(service.IsSuccess);
        Assert.Equal("OVRService", service.Payload!.ServiceName);
        Assert.True(runtime.IsSuccess);
        Assert.Equal("Meta", runtime.Payload!.OpenXrActiveRuntime);
        Assert.True(setting.IsSuccess);
        Assert.Equal("Off", setting.Payload!.Value);
    }

    [Fact]
    public async Task TheBackendSeesOnlyAnIdentificationLevelToken()
    {
        var pipe = BridgeTestSupport.UniquePipeName();
        var level = -1;
        using var listener = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var serve = Task.Run(async () =>
        {
            await listener.WaitForConnectionAsync();
            var buffer = new byte[BridgeProtocol.PreambleLength];
            await MetaQuestTrayTool.Bridge.Transport.BridgeFraming.ReadExactlyAsync(listener, buffer, CancellationToken.None);
            level = ImpersonationLevelOf(listener.SafePipeHandle);
            listener.Disconnect();
        });

        // The client checks the endpoint first: this test server runs in the test host, which is what it expects.
        var client = BridgeTestSupport.Client(pipe);
        _ = await client.QueryBackendStatusAsync();
        await serve.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(SecurityIdentification, level);
    }

    [Fact]
    public async Task TheSessionHelperClientAlsoGrantsOnlyIdentification()
    {
        var pipe = "MetaQuestTrayTool.SessionHelper.test-" + Guid.NewGuid().ToString("N");
        var level = -1;
        using var listener = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var serve = Task.Run(async () =>
        {
            await listener.WaitForConnectionAsync();
            using var reader = new StreamReader(listener, Encoding.UTF8, false, 1024, leaveOpen: true);
            _ = await reader.ReadLineAsync();
            level = ImpersonationLevelOf(listener.SafePipeHandle);
            var reply = Encoding.UTF8.GetBytes("OK test\n");
            await listener.WriteAsync(reply);
            await listener.FlushAsync();
        });

        var result = SessionHelperClient.Send(pipe, "PING", TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
        await serve.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HelperSendOutcome.Ok, result.Outcome);
        Assert.Equal(SecurityIdentification, level);
    }

    [Fact]
    public async Task TheEndpointCarriesTheBridgeSecurityDescriptor()
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer();
        await using var _s = server;
        using var handle = OpenAsBridgeClient(pipe);
        Assert.False(handle.IsInvalid, "the bridge client access mask must be enough to open the pipe");

        // Read the ACEs themselves, not SDDL text: Windows writes some account SIDs as aliases (the built-in
        // Administrator account, which CI runners use, appears as "LA").
        var descriptor = BridgePipeSecurity.ReadDescriptor(handle);
        var user = WindowsIdentity.GetCurrent().User!;
        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var aces = descriptor.DiscretionaryAcl!.Cast<GenericAce>().Cast<CommonAce>().ToList();

        Assert.Equal(AceQualifier.AccessDenied, aces[0].AceQualifier);
        Assert.Equal(network, aces[0].SecurityIdentifier);
        Assert.DoesNotContain(aces, ace => ace.SecurityIdentifier == new SecurityIdentifier(WellKnownSidType.WorldSid, null));
        Assert.DoesNotContain(aces, ace => ace.SecurityIdentifier == new SecurityIdentifier(WellKnownSidType.AnonymousSid, null));
        var userAce = Assert.Single(aces, ace => ace.SecurityIdentifier == user && ace.AceQualifier == AceQualifier.AccessAllowed);
        if (BridgeTestSupport.ProcessElevated)
        {
            // Elevated layout: owner Administrators; the user may only read/write data, read attributes and the descriptor.
            Assert.Equal(administrators, descriptor.Owner);
            Assert.Equal(0x120083, userAce.AccessMask);
            Assert.Contains(aces, ace => ace.SecurityIdentifier == administrators && ace.AceQualifier == AceQualifier.AccessAllowed);
        }
        else
        {
            Assert.Equal(user, descriptor.Owner);
            Assert.DoesNotContain(aces, ace => ace.SecurityIdentifier == administrators);
        }

        // The mandatory label as Windows stored it: Medium (S-1-16-8192), no-write-up and no-read-up (mask 0x3).
        // Read from the ACE itself: the managed SDDL conversion omits label ACEs.
        var label = Assert.IsType<CustomAce>(Assert.Single(descriptor.SystemAcl!.Cast<GenericAce>()));
        Assert.Equal((AceType)0x11, label.AceType);
        var opaque = label.GetOpaque()!;
        Assert.Equal(0x3, BitConverter.ToInt32(opaque, 0));
        Assert.Equal(new SecurityIdentifier("S-1-16-8192"), new SecurityIdentifier(opaque, 4));
    }

    [UnelevatedFact]
    public void WindowsRefusesAClientThatAsksForGenericWriteInTheElevatedLayout()
    {
        // The elevated layout's user ACE has no FILE_CREATE_PIPE_INSTANCE, which GENERIC_WRITE includes, so the
        // ordinary .NET client (GENERIC_READ | GENERIC_WRITE) is denied by the operating system itself.
        var pipe = BridgeTestSupport.UniquePipeName();
        var user = WindowsIdentity.GetCurrent().User!;
        var instances = BridgePipeSecurity.CreateServerInstances(pipe, BridgePipeSecurity.BuildSddl(BridgeEndpointLayout.ElevatedBackend, user).Replace("O:BA", string.Empty), 1);
        try
        {
            using var generic = new NamedPipeClientStream(".", pipe, PipeDirection.InOut);
            Assert.Throws<UnauthorizedAccessException>(() => generic.Connect(1000));
            using var minimal = OpenAsBridgeClient(pipe);
            Assert.False(minimal.IsInvalid);
        }
        finally
        {
            instances.ForEach(instance => instance.Dispose());
        }
    }

    [Fact]
    public async Task NoProcessCanAddAnInstanceToARunningEndpoint()
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer();
        await using var _s = server;
        var user = WindowsIdentity.GetCurrent().User!;

        // All instances already exist, so even this process (which owns the pipe) cannot create one more: a squatter
        // cannot slip an instance in for clients to connect to.
        var squat = Assert.Throws<BridgeEndpointException>(() => BridgePipeSecurity.CreateServerInstances(pipe, BridgePipeSecurity.BuildSddl(BridgeEndpointLayout.UnelevatedBackend, user), 1));
        Assert.Contains("already held", squat.Message);
        var extra = Record.Exception(() => new NamedPipeServerStream(pipe, PipeDirection.InOut, BridgeProtocol.ServerInstances).Dispose());
        Assert.True(extra is IOException or UnauthorizedAccessException, "an extra instance was created: " + extra);
    }

    [Fact]
    public void ABackendCannotStartOnANameSomeoneElseHolds()
    {
        var pipe = BridgeTestSupport.UniquePipeName();
        using var squatter = new NamedPipeServerStream(pipe, PipeDirection.InOut, 4);
        var tray = new FakeBridgeBackendServices();
        var backend = new MetaQuestTrayTool.Services.Bridge.PrivilegedBridgeBackend(tray);
        var server = new BridgeServer(new BridgeServerOptions { PipeName = pipe, ClientImageAllowed = _ => true, Policy = backend.Policy });

        var error = Assert.Throws<BridgeEndpointException>(server.Start);
        Assert.Contains("already held", error.Message);
        Assert.False(server.IsListening);
    }

    [Fact]
    public async Task AClientRefusesAnEndpointRunByAnotherProgramAndSendsItNothing()
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer();
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe, expectedImage: @"C:\Program Files\Meta Quest Tray Tool\MetaQuestTrayTool.exe");

        var result = await client.QueryBackendStatusAsync();

        Assert.Equal(BridgeStatus.EndpointUntrusted, result.Status);
        Assert.Equal(BridgeConnectionState.Untrusted, client.State);
        Assert.Contains("Nothing was sent", result.Message);
        await WaitFor(() => server.Snapshot().ConnectionsRejected >= 1);
        var snapshot = server.Snapshot();
        Assert.Equal(0, snapshot.ConnectionsAccepted);
        Assert.True(snapshot.Rejections.ContainsKey("closed-before-preamble"));
    }

    /// <summary>
    /// The race behind an intermittent failure of the test above under load: a client can open a newly created
    /// instance before the server waits on it. If it then refuses the endpoint and closes, the wait fails with
    /// ERROR_NO_DATA instead of completing, and the server must still see it as a client that closed before its
    /// preamble (counted, never accepted).
    /// </summary>
    [Fact]
    public async Task AClientThatLeavesBeforeTheServerWaitsIsRecognized()
    {
        var pipe = BridgeTestSupport.UniquePipeName();
        var user = WindowsIdentity.GetCurrent().User!;
        var instances = BridgePipeSecurity.CreateServerInstances(pipe, BridgePipeSecurity.BuildSddl(BridgeEndpointLayout.UnelevatedBackend, user), 1);
        try
        {
            using (var early = OpenAsBridgeClient(pipe))
            {
                Assert.False(early.IsInvalid);
            }

            var failure = await Record.ExceptionAsync(() => instances[0].WaitForConnectionAsync());

            Assert.True(BridgeServer.IsClosedBeforeAccept(failure!), failure?.ToString() ?? "the wait completed");
            Assert.False(BridgeServer.IsClosedBeforeAccept(new IOException("broken pipe", unchecked((int)0x8007006D))));
            Assert.False(BridgeServer.IsClosedBeforeAccept(new InvalidOperationException()));
        }
        finally
        {
            instances.ForEach(instance => instance.Dispose());
        }
    }

    [Fact]
    public async Task TheBackendRefusesAClientItsImageFilterRejects()
    {
        var (server, tray, pipe) = BridgeTestSupport.StartServer(imageAllowed: _ => false);
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);

        var result = await client.RestartRuntimeServiceAsync(confirmed: true);

        Assert.Equal(BridgeStatus.Unauthorized, result.Status);
        Assert.Equal(BridgeConnectionState.Refused, client.State);
        Assert.Equal(0, tray.RestartCalls);
        Assert.Equal(1, server.Snapshot().Rejections[nameof(BridgeClientRejection.ImageNotAllowed)]);
    }

    [Fact]
    public async Task NoBackendMeansUnavailableOrStartingWithoutRetryingForever()
    {
        var pipe = BridgeTestSupport.UniquePipeName();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var none = await BridgeTestSupport.Client(pipe).QueryBackendStatusAsync();
        var starting = BridgeTestSupport.Client(pipe, running: () => true);
        var startingResult = await starting.QueryBackendStatusAsync();

        Assert.Equal(BridgeStatus.BackendUnavailable, none.Status);
        Assert.Equal(BridgeStatus.BackendUnavailable, startingResult.Status);
        Assert.Equal(BridgeConnectionState.Starting, starting.State);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), "a missing endpoint must fail fast, not loop");
    }

    [Fact]
    public async Task AWrongProtocolVersionIsRefused()
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer();
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);

        var exchange = await client.ExchangeAsync(BridgeProtocol.BuildPreamble(BridgeProtocol.CurrentVersion + 1), null, TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.Equal(BridgeStatus.IncompatibleProtocol, exchange.Status);
        Assert.Contains($"{BridgeProtocol.MinimumSupportedVersion}-{BridgeProtocol.CurrentVersion}", exchange.Message);
    }

    [Fact]
    public async Task AMismatchBetweenPreambleAndEnvelopeVersionIsRefused()
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer();
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);
        var frame = Encoding.UTF8.GetBytes($"{{\"ProtocolVersion\":7,\"RequestId\":\"{Guid.NewGuid()}\",\"Operation\":\"QueryBackendStatus\"}}");

        var exchange = await client.ExchangeAsync(BridgeProtocol.BuildPreamble(1), frame, TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.Equal(BridgeStatus.IncompatibleProtocol, exchange.Status);
    }

    [Fact]
    public async Task TheRejectionSelfTestPassesAndChangesNothing()
    {
        var (server, tray, pipe) = BridgeTestSupport.StartServer();
        await using var _s = server;

        var results = await BridgeSelfTest.RunAsync(BridgeTestSupport.Client(pipe));

        Assert.All(results, probe => Assert.True(probe.Passed, $"{probe.Name}: {probe.Actual} — {probe.Message}"));
        Assert.Equal(BridgeStatus.ConfirmationRequired, results.Last().Actual);
        Assert.Equal(0, tray.RestartCalls);
        Assert.Equal(0, tray.SwitchCalls);
    }

    [Fact]
    public async Task TheSelfTestStillPassesWhenChangesAreOff()
    {
        var (server, tray, pipe) = BridgeTestSupport.StartServer(new FakeBridgeBackendServices { ChangesAllowed = false });
        await using var _s = server;

        var results = await BridgeSelfTest.RunAsync(BridgeTestSupport.Client(pipe));

        Assert.All(results, probe => Assert.True(probe.Passed, $"{probe.Name}: {probe.Actual}"));
        Assert.Equal(BridgeStatus.ChangesNotAllowed, results.Last().Actual);
        Assert.Equal(0, tray.RestartCalls);
    }

    [Fact]
    public async Task AClientThatConnectsAndVanishesDoesNotStopTheBackend()
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer(instances: 1);
        await using var _s = server;

        for (var i = 0; i < 3; i++)
        {
            using var handle = await OpenWhenFree(pipe);
            Assert.False(handle.IsInvalid);
        }

        // A client that sends half a preamble and then closes.
        using (var half = await OpenWhenFree(pipe))
        using (var stream = new NamedPipeClientStream(PipeDirection.InOut, isAsync: true, isConnected: true, half))
        {
            await stream.WriteAsync("MQ"u8.ToArray());
        }

        var status = await BridgeTestSupport.Client(pipe, connect: TimeSpan.FromSeconds(5)).QueryBackendStatusAsync();
        Assert.True(status.IsSuccess, status.Message);
    }

    [Fact]
    public async Task ASilentClientIsDroppedAfterTheReadTimeout()
    {
        var tray = new FakeBridgeBackendServices();
        var pipe = BridgeTestSupport.UniquePipeName();
        var backend = new MetaQuestTrayTool.Services.Bridge.PrivilegedBridgeBackend(tray);
        await using var server = new BridgeServer(new BridgeServerOptions
        {
            PipeName = pipe,
            Instances = 1,
            ClientImageAllowed = _ => true,
            Policy = backend.Policy,
            RequestReadTimeout = TimeSpan.FromMilliseconds(300)
        });
        backend.Register(server);
        server.Start();

        using (await OpenWhenFree(pipe))
        {
            await WaitFor(() => server.Snapshot().Rejections.ContainsKey("timeout-before-preamble"));
        }

        Assert.True((await BridgeTestSupport.Client(pipe, connect: TimeSpan.FromSeconds(5)).QueryBackendStatusAsync()).IsSuccess);
    }

    [Fact]
    public async Task ConcurrentClientsAreAllServed()
    {
        var (server, _, pipe) = BridgeTestSupport.StartServer();
        await using var _s = server;

        var calls = Enumerable.Range(0, 16)
            .Select(_ => BridgeTestSupport.Client(pipe, connect: TimeSpan.FromSeconds(10)).QueryCapabilitiesAsync())
            .ToArray();
        var results = await Task.WhenAll(calls);

        Assert.All(results, result => Assert.True(result.IsSuccess, result.Status + " " + result.Message));
    }

    [Fact]
    public async Task TheBackendCanStopAndStartAgainAndClientsRecover()
    {
        var tray = new FakeBridgeBackendServices();
        var pipe = BridgeTestSupport.UniquePipeName();
        BridgeServer Make()
        {
            var backend = new MetaQuestTrayTool.Services.Bridge.PrivilegedBridgeBackend(tray);
            var server = new BridgeServer(new BridgeServerOptions { PipeName = pipe, ClientImageAllowed = _ => true, Policy = backend.Policy });
            backend.Register(server);
            server.Start();
            return server;
        }

        var client = BridgeTestSupport.Client(pipe);
        var first = Make();
        Assert.True((await client.QueryBackendStatusAsync()).IsSuccess);
        await first.StopAsync(TimeSpan.FromSeconds(5));
        Assert.False(first.IsListening);

        var down = await client.QueryBackendStatusAsync();
        Assert.Equal(BridgeStatus.BackendUnavailable, down.Status);
        Assert.Equal(BridgeConnectionState.Unavailable, client.State);

        await using var second = Make();
        Assert.True((await client.QueryBackendStatusAsync()).IsSuccess);
    }

    [Fact]
    public async Task StoppingTheBackendDuringARequestEndsWithinItsBudget()
    {
        using var gate = new ManualResetEventSlim();
        var tray = new FakeBridgeBackendServices { RestartGate = gate };
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        var restart = BridgeTestSupport.Client(pipe).RestartRuntimeServiceAsync(confirmed: true);
        await WaitFor(() => tray.RestartCalls == 1);

        // The restart is still blocked: stopping must not wait for it beyond its own bounded timeout.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await server.StopAsync(TimeSpan.FromSeconds(5));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(6));
        var result = await restart.WaitAsync(TimeSpan.FromSeconds(15));
        gate.Set();

        // The client is told nothing was verified; the backend did not run the restart a second time.
        Assert.NotEqual(BridgeStatus.Success, result.Status);
        Assert.Equal(1, tray.RestartCalls);
    }

    [Fact]
    public async Task LogsCarryNoPayloadOrAccountDetails()
    {
        var log = new List<BridgeLogEntry>();
        var (server, _, pipe) = BridgeTestSupport.StartServer(log: log);
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe);

        await client.ApplySettingAsync(ApprovedSetting.OpenXrActiveRuntime, "SteamVR", confirmed: true);
        await client.ReadSettingAsync(ApprovedSetting.LinkStoredSettings);

        lock (log)
        {
            Assert.Contains(log, entry => entry.Category == "request" && entry.Mutating && entry.Executed);
            foreach (var entry in log)
            {
                if (Environment.UserName.Length >= 4)
                {
                    Assert.DoesNotContain(Environment.UserName, entry.Message, StringComparison.OrdinalIgnoreCase);
                }

                Assert.DoesNotContain("S-1-5-21", entry.Message);
                Assert.DoesNotContain("200 Mbps", entry.Message);
            }
        }
    }

    [Theory]
    [InlineData("bridge-control", "bridge-control")]
    [InlineData("evil\r\nINFO fake line", "evilINFO fake line")]
    [InlineData("<script>", "script")]
    public void ClientNamesAreSanitizedForLogs(string name, string expected) => Assert.Equal(expected, BridgeServer.Sanitize(name));

    internal const int SecurityIdentification = 1;

    internal static SafePipeHandle OpenAsBridgeClient(string pipe) => CreateFile(
        @"\\.\pipe\" + pipe,
        0x120083,
        0,
        IntPtr.Zero,
        3,
        0x40000000 | 0x00100000 | 0x00010000,
        IntPtr.Zero);

    /// <summary>Opens the pipe, waiting while its only instance is still being reset for the previous client.</summary>
    internal static async Task<SafePipeHandle> OpenWhenFree(string pipe)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var handle = OpenAsBridgeClient(pipe);
            if (!handle.IsInvalid || clock.ElapsedMilliseconds > 5000)
            {
                return handle;
            }

            handle.Dispose();
            await Task.Delay(25);
        }
    }

    internal static async Task WaitFor(Func<bool> condition, int timeoutMilliseconds = 5000)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > timeoutMilliseconds)
            {
                Assert.Fail("condition not reached in time");
            }

            await Task.Delay(25);
        }
    }

    private static int ImpersonationLevelOf(SafePipeHandle pipe)
    {
        if (!ImpersonateNamedPipeClient(pipe))
        {
            return -Marshal.GetLastWin32Error();
        }

        try
        {
            if (!OpenThreadToken(GetCurrentThread(), 0x0008, true, out var token))
            {
                return -Marshal.GetLastWin32Error();
            }

            using (token)
            {
                var buffer = Marshal.AllocHGlobal(4);
                try
                {
                    return GetTokenInformation(token, 9, buffer, 4, out _) ? Marshal.ReadInt32(buffer) : -Marshal.GetLastWin32Error();
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }
        finally
        {
            RevertToSelf();
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafePipeHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool ImpersonateNamedPipeClient(SafePipeHandle pipe);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool RevertToSelf();

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenThreadToken(IntPtr thread, uint access, bool openAsSelf, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass, IntPtr information, int length, out int returnLength);
}
