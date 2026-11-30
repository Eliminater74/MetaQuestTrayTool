using System.Security.Principal;
using MetaQuestTrayTool.Bridge.Client;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Bridge.Server;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Bridge;

namespace MetaQuestTrayTool.Tests;

/// <summary>Runs only when the test process is not elevated (local developer runs); skipped, visibly, when elevated (CI).</summary>
public sealed class UnelevatedFactAttribute : FactAttribute
{
    public UnelevatedFactAttribute()
    {
        if (BridgeTestSupport.ProcessElevated)
        {
            Skip = "Needs an unelevated test process: an elevated one is granted access through BUILTIN\\Administrators.";
        }
    }
}

/// <summary>Runs only when the test process is elevated (CI runners); skipped, visibly, otherwise.</summary>
public sealed class ElevatedFactAttribute : FactAttribute
{
    public ElevatedFactAttribute()
    {
        if (!BridgeTestSupport.ProcessElevated)
        {
            Skip = "Needs an elevated test process (the elevated endpoint layout owns the pipe as Administrators).";
        }
    }
}

internal static class BridgeTestSupport
{
    public static bool ProcessElevated { get; } = BridgeTokenInspector.CurrentProcess().Elevated;

    public static string UniquePipeName() => "MetaQuestTrayTool.PrivilegedBridge.test-" + Guid.NewGuid().ToString("N");

    public static string TestHostPath => Environment.ProcessPath!;

    public static BridgeClient Client(string pipeName, string? expectedImage = null, Func<bool>? running = null, TimeSpan? connect = null, bool requireElevated = false) => new(new BridgeClientOptions
    {
        PipeName = pipeName,
        ExpectedBackendImagePath = expectedImage ?? TestHostPath,
        ClientName = "tests",
        BackendProcessRunning = running,
        ConnectTimeout = connect ?? TimeSpan.FromSeconds(2),
        ReplyMargin = TimeSpan.FromSeconds(2),
        RequireElevatedBackendForChanges = requireElevated
    });

    /// <summary>A real server on a unique pipe with the real backend handlers over a fake tray.</summary>
    public static (BridgeServer Server, FakeBridgeBackendServices Tray, string PipeName) StartServer(
        FakeBridgeBackendServices? tray = null,
        Func<string?, bool>? imageAllowed = null,
        Func<BridgeOperationDescriptor, TimeSpan>? budget = null,
        List<BridgeLogEntry>? log = null,
        int instances = 4)
    {
        tray ??= new FakeBridgeBackendServices();
        var pipe = UniquePipeName();
        var backend = new PrivilegedBridgeBackend(tray);
        var server = new BridgeServer(new BridgeServerOptions
        {
            PipeName = pipe,
            Instances = instances,
            ClientImageAllowed = imageAllowed ?? BridgeClientAuthorization.UnderDirectory(Path.GetDirectoryName(TestHostPath)!),
            Policy = backend.Policy,
            ExecutionBudget = budget,
            Log = log is null ? null : entry =>
            {
                lock (log)
                {
                    log.Add(entry);
                }
            }
        });
        backend.Register(server);
        server.Start();
        return (server, tray, pipe);
    }

    public static BridgeTokenIdentity Identity(
        SecurityIdentifier? user = null,
        int session = 1,
        int integrity = IntegrityLevels.Medium,
        bool elevated = false,
        bool appContainer = false,
        bool restricted = false,
        bool network = false,
        bool anonymous = false) => new()
    {
        User = user ?? new SecurityIdentifier("S-1-5-21-1000000000-2000000000-3000000000-1001"),
        SessionId = session,
        IntegrityRid = integrity,
        Elevated = elevated,
        AppContainer = appContainer,
        Restricted = restricted,
        NetworkLogon = network,
        Anonymous = anonymous
    };
}

/// <summary>
/// The tray as the bridge backend sees it, with no registry, service or session behind it. Every mutation is
/// counted so tests can prove a refused request did nothing.
/// </summary>
internal sealed class FakeBridgeBackendServices : IBridgeBackendServices
{
    private readonly object _sync = new();

    public string ProductVersion { get; set; } = "1.3.0-experimental.1+tests";
    public bool BackendElevated { get; set; } = true;
    public string BackendIntegrityLevel { get; set; } = "High";
    public int BackendSessionId { get; set; } = 1;
    public int BackendProcessId { get; set; } = 4242;
    public bool ChangesAllowed { get; set; } = true;
    public bool ObserveOnly { get; set; }
    public bool PersonalProfileActive { get; set; }
    public string? PersonalProfileName { get; set; }
    public string UpdateChannel { get; set; } = "Experimental";
    public BridgeSessionFacts Session { get; set; } = new(false, "none");
    public BridgeServiceFacts Service { get; set; } = new(true, "Running", "Boot policy: Manual", false);
    public OvrServiceRestartAssessment Assessment { get; set; } = new(OvrServiceRestartAvailability.Allowed, "No VR session is active.");

    /// <summary>Assessment returned from the second call on (state that changes between the check and the act).</summary>
    public OvrServiceRestartAssessment? AssessmentAfterFirstCheck { get; set; }

    public OvrServiceRestartOutcome RestartOutcome { get; set; } = new(true, true, "OVRService restarted.");
    /// <summary>
    /// When set, the fake restart blocks until the test sets it (at most 30 s). Tests use this instead of sleeps, so
    /// "the restart is still running" is a fact, not a timing assumption that a busy CI runner can break.
    /// </summary>
    public ManualResetEventSlim? RestartGate { get; set; }
    public OpenXrRuntimeKind? Active64 { get; set; } = OpenXrRuntimeKind.Meta;
    public OpenXrRuntimeKind? Active32 { get; set; } = OpenXrRuntimeKind.Meta;
    public bool MetaAvailable { get; set; } = true;
    public bool SteamVrAvailable { get; set; } = true;
    public OpenXrRuntimeKind Preferred { get; set; } = OpenXrRuntimeKind.Meta;
    public bool OpenXrSessionAllows { get; set; } = true;
    public string OpenXrSessionReason { get; set; } = "OpenXR left unchanged: Meta Air Link is live with the Meta runtime.";

    /// <summary>When set, the switch "writes" but the read-back shows this instead of the target.</summary>
    public OpenXrRuntimeKind? ReadBackOverride { get; set; }

    public bool LinkReadable { get; set; } = true;
    public string LinkDescription { get; set; } = "H.264, 200 Mbps, sliced encoding off";

    public int RestartCalls;
    public int SwitchCalls;
    public int AssessCalls;
    public Func<Exception>? ThrowOnStatus { get; set; }

    public BridgeSessionFacts ReadSession()
    {
        if (ThrowOnStatus is { } fail)
        {
            throw fail();
        }

        return Session;
    }

    public BridgeServiceFacts ReadService() => Service;

    public OvrServiceRestartAssessment AssessRestart()
    {
        var calls = Interlocked.Increment(ref AssessCalls);
        return calls > 1 && AssessmentAfterFirstCheck is { } later ? later : Assessment;
    }

    public OvrServiceRestartOutcome RestartRuntimeService(string reason)
    {
        Interlocked.Increment(ref RestartCalls);
        RestartGate?.Wait(TimeSpan.FromSeconds(30));

        return RestartOutcome;
    }

    public BridgeOpenXrFacts ReadOpenXr()
    {
        lock (_sync)
        {
            return new BridgeOpenXrFacts(Active64, Active32, Active32 is not null, MetaAvailable, SteamVrAvailable, Preferred);
        }
    }

    public bool OpenXrSwitchAllowedNow(OpenXrRuntimeKind target, out string reason)
    {
        reason = OpenXrSessionAllows ? string.Empty : OpenXrSessionReason;
        return OpenXrSessionAllows;
    }

    public OpenXrSetOutcome SwitchOpenXr(OpenXrRuntimeKind target, string source) => new(SwitchStep(target), true);

    private ProfileStepResult SwitchStep(OpenXrRuntimeKind target)
    {
        Interlocked.Increment(ref SwitchCalls);
        lock (_sync)
        {
            Preferred = target;
            Active64 = ReadBackOverride ?? target;
            Active32 = Active64;
        }

        return ReadBackOverride is null
            ? new ProfileStepResult("OpenXR", ProfileStepStatus.Succeeded, $"OpenXR runtime set to {target}.")
            : new ProfileStepResult("OpenXR", ProfileStepStatus.Failed, "Tried to set OpenXR; live values differ.");
    }

    public bool TryDescribeStoredLink(out string description)
    {
        description = LinkReadable ? LinkDescription : string.Empty;
        return LinkReadable;
    }

    public string ServiceStartup { get; set; } = "Manual";
    public bool PreventDash { get; set; }
    public string? CoreChannelValue { get; set; } = "LIVE";
    public bool StartFails { get; set; }
    public bool StopFails { get; set; }
    public bool StartupWriteFails { get; set; }
    public bool PreventDashWriteFails { get; set; }
    public int StartCalls;
    public int StopCalls;
    public int StartupCalls;
    public int PreventDashCalls;

    public string StartRuntimeService()
    {
        Interlocked.Increment(ref StartCalls);
        if (!StartFails)
        {
            Service = Service with { Status = "Running" };
        }

        return StartFails ? "Could not start OVRService: access denied." : "OVRService started.";
    }

    public string StopRuntimeService()
    {
        Interlocked.Increment(ref StopCalls);
        RestartGate?.Wait(TimeSpan.FromSeconds(30));
        if (!StopFails)
        {
            Service = Service with { Status = "Stopped" };
        }

        return StopFails ? "Could not stop OVRService." : "OVRService stopped.";
    }

    public string ReadServiceStartup() => ServiceStartup;

    public string SetServiceStartup(bool automatic)
    {
        Interlocked.Increment(ref StartupCalls);
        if (!StartupWriteFails)
        {
            ServiceStartup = automatic ? "Automatic" : "Manual";
        }

        return StartupWriteFails ? "Access denied." : "OVRService startup changed.";
    }

    public bool ReadPreventDashLaunch() => PreventDash;

    public string SetPreventDashLaunch(bool enabled)
    {
        Interlocked.Increment(ref PreventDashCalls);
        if (!PreventDashWriteFails)
        {
            PreventDash = enabled;
        }

        return PreventDashWriteFails ? "PreventDashLaunch needs Administrator rights." : "PreventDashLaunch changed.";
    }

    public string? ReadCoreChannel() => CoreChannelValue;
}
