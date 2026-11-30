using System.Runtime.InteropServices;
using System.Text.Json;
using MetaQuestTrayTool.Bridge.Security;
using Microsoft.Win32.SafeHandles;
using Xunit.Abstractions;

namespace MetaQuestTrayTool.Tests;

/// <summary>Runs only when the Windows Server service is running, so \\localhost\pipe really goes through SMB.</summary>
public sealed class SmbLoopbackFactAttribute : FactAttribute
{
    public SmbLoopbackFactAttribute()
    {
        try
        {
            using var server = new System.ServiceProcess.ServiceController("LanmanServer");
            if (server.Status != System.ServiceProcess.ServiceControllerStatus.Running)
            {
                Skip = "The Windows Server service (LanmanServer) is not running, so no SMB loopback connection can be attempted.";
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Skip = "The Windows Server service (LanmanServer) is not available.";
        }
    }
}

/// <summary>
/// SEC-010 mixed-integrity harness: the bridge client runs in a separate process (MetaQuestTrayTool.BridgeProbe) with
/// a reduced copy of this test process's token — no UAC, no other account. When the test process is elevated (CI
/// runners), the server here is a real High-integrity backend with the elevated endpoint layout and the probe a real
/// Medium-integrity client with Administrators deny-only: the unelevated-client-to-elevated-backend case. When the
/// test process is not elevated, the same tests still check cross-process authorization, the Low-integrity and
/// restricted-token refusals, and the real client-image filter. The fake tray behind the server changes nothing on
/// this PC.
/// </summary>
public class PrivilegedBridgeMixedIntegrityTests
{
    private readonly ITestOutputHelper _output;

    public PrivilegedBridgeMixedIntegrityTests(ITestOutputHelper output) => _output = output;

    private static string ProbePath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MetaQuestTrayTool.sln")))
        {
            dir = dir.Parent;
        }

        var configuration = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ? "Release" : "Debug";
        var probe = Path.Combine(dir!.FullName, "tests", "MetaQuestTrayTool.BridgeProbe", "bin", configuration, "net8.0-windows", "MetaQuestTrayTool.BridgeProbe.exe");
        Assert.True(File.Exists(probe), "probe not built: " + probe);
        return probe;
    }

    private sealed record ProbeRun(int ExitCode, Dictionary<string, List<JsonElement>> Lines)
    {
        public JsonElement One(string kind) => Assert.Single(Lines[kind]);

        public string Text(string kind, string property) => One(kind).GetProperty(property).ToString();
    }

    private ProbeRun Run(ProbeToken token, string pipe, string mode, string? expected = null)
    {
        var (code, output) = RestrictedProcessLauncher.Run(token, ProbePath(),
            $"--pipe {pipe} --expected \"{expected ?? Environment.ProcessPath}\" --mode {mode}", TimeSpan.FromSeconds(60));
        _output.WriteLine($"[{token} {mode}] exit {code}: {output}");
        var lines = new Dictionary<string, List<JsonElement>>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            using var document = JsonDocument.Parse(line);
            var kind = document.RootElement.GetProperty("kind").GetString()!;
            (lines.TryGetValue(kind, out var list) ? list : lines[kind] = []).Add(document.RootElement.GetProperty("value").Clone());
        }

        return new ProbeRun(code, lines);
    }

    private static (MetaQuestTrayTool.Bridge.Server.BridgeServer Server, FakeBridgeBackendServices Tray, string Pipe) Server(FakeBridgeBackendServices? tray = null, Func<string?, bool>? image = null) =>
        BridgeTestSupport.StartServer(tray, imageAllowed: image ?? BridgeClientAuthorization.UnderDirectory(Path.GetDirectoryName(ProbePath())!));

    [Fact]
    public async Task AFilteredMediumClientInAnotherProcessIsAuthorizedAndVerifiesTheBackend()
    {
        var (server, _, pipe) = Server();
        await using var _s = server;

        var run = Run(ProbeToken.FilteredMedium, pipe, "connect");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("Medium", run.Text("self", "integrity"));
        Assert.Equal("False", run.Text("self", "restricted"));
        Assert.NotEqual(Environment.ProcessId.ToString(), run.Text("self", "pid"));
        Assert.Equal("Success", run.Text("status", "status"));
        Assert.Equal(BridgeTestSupport.ProcessElevated ? "ElevatedBackend" : "UnelevatedBackend", run.Text("status", "trust"));
        Assert.Equal("Success", run.Text("capabilities", "status"));
        Assert.Equal(Enum.GetValues<MetaQuestTrayTool.Bridge.Protocol.BridgeOperation>().Length.ToString(), run.Text("capabilities", "count"));
        Assert.True(server.Snapshot().ConnectionsAccepted >= 2);
    }

    /// <summary>The case the automated tests could not cover before: a Medium client process and a High backend process.</summary>
    [ElevatedFact]
    public async Task AMediumIntegrityClientDrivesAnElevatedBackendAcrossProcesses()
    {
        var tray = new FakeBridgeBackendServices { Service = new(true, "Stopped", "Manual", false) };
        var (server, _, pipe) = Server(tray);
        await using var _s = server;

        var connect = Run(ProbeToken.FilteredMedium, pipe, "connect");
        var privileged = Run(ProbeToken.FilteredMedium, pipe, "privileged");

        Assert.Equal("Medium", connect.Text("self", "integrity"));
        Assert.Equal("High", BridgeTokenInspector.CurrentProcess().IntegrityLevel);
        Assert.Equal("ElevatedBackend", connect.Text("status", "trust"));
        Assert.Equal("High", connect.Text("status", "backendIntegrity"));
        Assert.Equal("Success", privileged.Text("privileged", "status"));
        Assert.Equal(1, tray.StartCalls);
    }

    [Fact]
    public async Task AMockedPrivilegedOperationRunsOnlyForAnElevatedBackend()
    {
        var tray = new FakeBridgeBackendServices { Service = new(true, "Stopped", "Manual", false) };
        var (server, _, pipe) = Server(tray);
        await using var _s = server;

        var run = Run(ProbeToken.FilteredMedium, pipe, "privileged");

        if (BridgeTestSupport.ProcessElevated)
        {
            Assert.Equal("Success", run.Text("privileged", "status"));
            Assert.Equal(1, tray.StartCalls);
        }
        else
        {
            // The client will not send a change to an endpoint it cannot prove elevated.
            Assert.Equal("AdministratorRequired", run.Text("privileged", "status"));
            Assert.Equal(0, tray.StartCalls);
        }
    }

    [Fact]
    public async Task AnotherProcessesUnsupportedAndMalformedRequestsAreRefused()
    {
        var tray = new FakeBridgeBackendServices();
        var (server, _, pipe) = Server(tray);
        await using var _s = server;

        var run = Run(ProbeToken.FilteredMedium, pipe, "selftest");

        var probes = run.Lines["probe"];
        Assert.NotEmpty(probes);
        Assert.All(probes, p => Assert.True(p.GetProperty("passed").GetBoolean(), p.ToString()));
        Assert.Equal(0, tray.RestartCalls + tray.StopCalls + tray.StartCalls + tray.SwitchCalls + tray.StartupCalls + tray.PreventDashCalls);
    }

    [Fact]
    public async Task TheBackendChecksTheRealClientProcessImage()
    {
        // Only the test host's folder is allowed here; the probe runs from its own folder.
        var (server, _, pipe) = Server(image: BridgeClientAuthorization.UnderDirectory(Path.GetDirectoryName(Environment.ProcessPath)!));
        await using var _s = server;

        var run = Run(ProbeToken.FilteredMedium, pipe, "connect");

        Assert.Equal("Unauthorized", run.Text("status", "status"));
        Assert.True(server.Snapshot().Rejections.ContainsKey(nameof(BridgeClientRejection.ImageNotAllowed)));
    }

    [Fact]
    public async Task WindowsRefusesALowIntegrityClient()
    {
        var (server, _, pipe) = Server();
        await using var _s = server;

        var open = Run(ProbeToken.LowIntegrity, pipe, "open-bridge");
        var connect = Run(ProbeToken.LowIntegrity, pipe, "connect");

        Assert.Equal("Low", open.Text("self", "integrity"));
        Assert.Equal("False", open.Text("open", "opened"));
        Assert.Equal("5", open.Text("open", "error"));
        Assert.NotEqual("Success", connect.Text("status", "status"));
        Assert.Equal(0, server.Snapshot().ConnectionsAccepted);
    }

    [Fact]
    public async Task ARestrictedTokenClientIsRefused()
    {
        var (server, _, pipe) = Server();
        await using var _s = server;

        var run = Run(ProbeToken.WriteRestricted, pipe, "connect");

        Assert.Equal("True", run.Text("self", "restricted"));
        Assert.NotEqual("Success", run.Text("status", "status"));
        Assert.Equal(0, server.Snapshot().ConnectionsAccepted);
    }

    [ElevatedFact]
    public async Task AFilteredClientOfAnElevatedBackendGetsOnlyTheBridgeRights()
    {
        var (server, _, pipe) = Server();
        await using var _s = server;

        var generic = Run(ProbeToken.FilteredMedium, pipe, "open-generic");
        var bridge = Run(ProbeToken.FilteredMedium, pipe, "open-bridge");

        Assert.Equal("False", generic.Text("open", "opened"));
        Assert.Equal("5", generic.Text("open", "error"));
        Assert.Equal("True", bridge.Text("open", "opened"));
    }

    [SmbLoopbackFact]
    public async Task ARemoteLoopbackConnectionNeverReachesTheBackend()
    {
        var (server, _, pipe) = Server();
        await using var _s = server;

        // \\localhost\pipe goes through the SMB server: a network logon, rejected by PIPE_REJECT_REMOTE_CLIENTS and
        // the NETWORK deny entry.
        using var handle = CreateFile(@"\\localhost\pipe\" + pipe, 0x120083, 0, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        var error = Marshal.GetLastWin32Error();
        _output.WriteLine("loopback open: " + (handle.IsInvalid ? "refused, Win32 " + error : "opened"));

        Assert.True(handle.IsInvalid, "a remote-style connection was opened");
        await Task.Delay(200);
        Assert.Equal(0, server.Snapshot().ConnectionsAccepted);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
}
