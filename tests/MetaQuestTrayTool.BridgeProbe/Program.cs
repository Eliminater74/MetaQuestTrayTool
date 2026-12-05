using System.Runtime.InteropServices;
using System.Text.Json;
using MetaQuestTrayTool.Bridge.Client;
using MetaQuestTrayTool.Bridge.Recovery;
using MetaQuestTrayTool.Bridge.Security;
using Microsoft.Win32.SafeHandles;

// Test-only bridge client: prints one JSON object per line and exits. Never shipped.
//   --pipe <name> --expected <backend image> --mode <connect|privileged|selftest|open-bridge|open-generic>
var options = new Dictionary<string, string>(StringComparer.Ordinal);
for (var i = 0; i + 1 < args.Length; i += 2)
{
    options[args[i]] = args[i + 1];
}

var pipe = options.GetValueOrDefault("--pipe") ?? string.Empty;
var expected = options.GetValueOrDefault("--expected") ?? string.Empty;
var mode = options.GetValueOrDefault("--mode") ?? "connect";

void Print(string kind, object value) =>
    Console.WriteLine(JsonSerializer.Serialize(new { kind, value }));

var self = BridgeTokenInspector.CurrentProcess();
if (mode == "recovery-host")
{
    // An independent, disposable host for Recovery Center IPC tests. Bootstrap bytes go through
    // inherited stdin, and only readiness is reported on stdout.
    using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    using var bootstrap = Console.OpenStandardInput();
    var launch = await RecoveryLaunchWire.ReadAsync(bootstrap, TimeSpan.FromSeconds(4), lifetime.Token);
    if (launch is null || launch.HostPid != Environment.ProcessId
        || !int.TryParse(options.GetValueOrDefault("--client"), out var expectedClient))
        return 1;

    using var server = BridgePipeSecurity.CreateServerInstances(launch.PipeName,
        BridgePipeSecurity.BuildSddl(BridgePipeSecurity.LayoutFor(self), self.User), 1).Single();
    Console.WriteLine("listening");
    await server.WaitForConnectionAsync(lifetime.Token);
    var offered = await RecoveryLaunchWire.ReadAsync(server, TimeSpan.FromSeconds(3), lifetime.Token);
    var authorization = new RecoveryLaunchAuthorization(launch, expectedClient, expected, self);
    if (!authorization.TryAccept(BridgeClientAuthorization.CaptureClient(server.SafePipeHandle), offered, DateTimeOffset.UtcNow))
        return 2;
    await server.WriteAsync(RecoveryLaunchWire.ServerProof(launch.Secret), lifetime.Token);
    return await server.ReadAsync(new byte[1], lifetime.Token) == 0 ? 0 : 3;
}
Print("self", new { integrity = self.IntegrityLevel, rid = self.IntegrityRid, elevated = self.Elevated, session = self.SessionId, restricted = self.Restricted, pid = Environment.ProcessId });

var client = new BridgeClient(new BridgeClientOptions
{
    PipeName = pipe,
    ExpectedBackendImagePath = expected,
    ClientName = "probe",
    ConnectTimeout = TimeSpan.FromSeconds(5)
});

switch (mode)
{
    case "connect":
        var status = await client.QueryBackendStatusAsync();
        Print("status", new
        {
            status = status.Status.ToString(),
            trust = client.LastTrust?.ToString(),
            backendIntegrity = status.Payload?.IntegrityLevel,
            backendElevated = status.Payload?.Elevated,
            protocol = status.Payload?.ProtocolVersion
        });
        var capabilities = await client.QueryCapabilitiesAsync();
        Print("capabilities", new { status = capabilities.Status.ToString(), count = capabilities.Payload?.Operations.Count ?? 0 });
        break;
    case "privileged":
        var start = await client.StartRuntimeServiceAsync();
        Print("privileged", new { status = start.Status.ToString(), executed = start.Executed, trust = client.LastTrust?.ToString() });
        break;
    case "selftest":
        foreach (var probe in await BridgeSelfTest.RunAsync(client))
        {
            Print("probe", new { name = probe.Name, expected = probe.Expected.ToString(), actual = probe.Actual.ToString(), passed = probe.Passed });
        }

        break;
    case "open-bridge":
    case "open-generic":
        // Bridge client rights (0x120083) or what an ordinary .NET client asks for (GENERIC_READ | GENERIC_WRITE).
        var access = mode == "open-bridge" ? 0x120083u : 0xC0000000u;
        using (var handle = Native.CreateFile(@"\\.\pipe\" + pipe, access, 0, IntPtr.Zero, 3, 0x40000000 | 0x00100000 | 0x00010000, IntPtr.Zero))
        {
            Print("open", new { access = mode, opened = !handle.IsInvalid, error = handle.IsInvalid ? Marshal.GetLastWin32Error() : 0 });
        }

        break;
}

return 0;

internal static class Native
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
}
