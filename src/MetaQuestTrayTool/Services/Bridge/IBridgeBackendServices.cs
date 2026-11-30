using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.Bridge;

/// <summary>Live PCVR session facts at the moment of the call.</summary>
public sealed record BridgeSessionFacts(bool Active, string Kind);

/// <summary>OVRService facts read fresh for the call.</summary>
public sealed record BridgeServiceFacts(bool Exists, string Status, string BootStartMode, bool MutationInProgress);

/// <summary>
/// OpenXR runtime facts read from HKLM for the call. Availability means the OpenXR trust policy (SEC-011) would
/// register that runtime now.
/// </summary>
public sealed record BridgeOpenXrFacts(
    OpenXrRuntimeKind? Active64,
    OpenXrRuntimeKind? Active32,
    bool HasActive32,
    bool MetaAvailable,
    bool SteamVrAvailable,
    OpenXrRuntimeKind Preferred);

/// <summary>
/// What the bridge backend may read and do in the tray, and nothing else. The real implementation delegates to the
/// tray's existing services, guards and read-back (one configuration owner); tests supply a fake, so no test touches
/// the registry, OVRService or the PCVR session.
/// </summary>
public interface IBridgeBackendServices
{
    string ProductVersion { get; }
    bool BackendElevated { get; }
    string BackendIntegrityLevel { get; }
    int BackendSessionId { get; }
    int BackendProcessId { get; }
    bool ChangesAllowed { get; }
    bool ObserveOnly { get; }
    bool PersonalProfileActive { get; }
    string? PersonalProfileName { get; }
    string UpdateChannel { get; }

    BridgeSessionFacts ReadSession();

    BridgeServiceFacts ReadService();

    /// <summary>The tray's OVRService restart guard (no restart is performed).</summary>
    OvrServiceRestartAssessment AssessRestart();

    /// <summary>The tray's guarded restart with Link registry read-back. Blocking.</summary>
    OvrServiceRestartOutcome RestartRuntimeService(string reason);

    BridgeOpenXrFacts ReadOpenXr();

    /// <summary>Whether switching the active runtime to <paramref name="target"/> is safe for the live PCVR session now.</summary>
    bool OpenXrSwitchAllowedNow(OpenXrRuntimeKind target, out string reason);

    /// <summary>The tray's explicit OpenXR switch: saved preference, trust policy, HKLM write, read-back. Blocking.</summary>
    OpenXrSetOutcome SwitchOpenXr(OpenXrRuntimeKind target, string source);

    /// <summary>Link encoding values as stored in this user's HKCU, described; false when unreadable.</summary>
    bool TryDescribeStoredLink(out string description);

    /// <summary>The tray's own OVRService start (mutation gate, 30 s). Blocking.</summary>
    string StartRuntimeService();

    /// <summary>The tray's own OVRService stop (mutation gate, 30 s). Blocking.</summary>
    string StopRuntimeService();

    /// <summary>OVRService startup type as "Automatic", "Manual", "Disabled", "Other" or "Unknown".</summary>
    string ReadServiceStartup();

    /// <summary>The Service &amp; Startup page's change: startup type plus the saved Manual-at-boot preference. Blocking.</summary>
    string SetServiceStartup(bool automatic);

    bool ReadPreventDashLaunch();

    /// <summary>The Service &amp; Startup checkbox's change (registry, saved preference, session watch), on the UI thread.</summary>
    string SetPreventDashLaunch(bool enabled);

    string? ReadCoreChannel();
}
