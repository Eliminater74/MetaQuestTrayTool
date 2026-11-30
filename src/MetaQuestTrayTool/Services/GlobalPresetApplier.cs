using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

public enum GlobalPresetLinkStatus
{
    /// <summary>The preset carries no Link settings.</summary>
    NotIncluded,

    /// <summary>Written and every registry write/deletion matched a fresh read-back.</summary>
    Verified,

    /// <summary>The write threw (for example access denied) or the read-back did not match.</summary>
    Failed,

    /// <summary>Steam Link / SteamVR or Virtual Desktop owns the session: no Meta registry write.</summary>
    SkippedNonMetaSession,

    /// <summary>A personal profile is active; its Link overrides stay until its game exits.</summary>
    DeferredProfileActive
}

public sealed record GlobalPresetLinkOutcome(GlobalPresetLinkStatus Status, string Summary, LinkApplyResult? Result)
{
    public bool Verified => Status == GlobalPresetLinkStatus.Verified;
}

public enum OvrServiceRestartAvailability
{
    Allowed,
    BlockedActiveSession,
    BlockedProfileActive,
    BlockedNotElevated,
    BlockedServiceBusy,
    Unavailable
}

public sealed record OvrServiceRestartAssessment(OvrServiceRestartAvailability Availability, string Message)
{
    public bool Allowed => Availability == OvrServiceRestartAvailability.Allowed;
}

/// <param name="Restarted">OVRService was restarted (or started) and reported Running.</param>
/// <param name="RegistryVerified">After the restart, the Link registry still matched the saved globals.</param>
/// <param name="Attempted">False when the restart guard refused, so nothing was done (SEC-010 reports this distinctly).</param>
public sealed record OvrServiceRestartOutcome(bool Restarted, bool RegistryVerified, string Summary, bool Attempted = true);

/// <summary>
/// Inputs for the OVRService restart guard. Gathered by the app; kept as plain values so the guard is testable.
/// </summary>
public sealed record OvrServiceRestartInputs
{
    public required VrSessionCapabilities Session { get; init; }
    public bool ServiceExists { get; init; }
    public bool ServiceRunning { get; init; }
    public bool MutationInProgress { get; init; }
    public bool ProcessElevated { get; init; }
    public bool PersonalProfileActive { get; init; }
    public string? PersonalProfileName { get; init; }
}

/// <summary>
/// Persistent half of a global preset apply (Meta Link registry) and the guard for the optional OVRService
/// restart that follows a troubleshooting preset. The Global defaults window owns the dialogs; this class
/// owns the decisions so they can be tested without WPF, Meta software, or the real registry.
/// </summary>
public static class GlobalPresetApplier
{
    /// <summary>
    /// Writes the saved global Link settings with global-defaults semantics (unset overrides deleted) and
    /// reports the registry read-back. Respects the existing precedence and streamer rules:
    /// an active personal profile keeps its overrides until its game exits (the game-exit restore then writes
    /// these globals), and Steam Link / Virtual Desktop sessions never receive Meta registry writes.
    /// </summary>
    public static GlobalPresetLinkOutcome ApplyLink(
        LinkSettings? savedGlobalLink,
        VrSessionCapabilities session,
        bool personalProfileActive,
        string? personalProfileName,
        Func<LinkSettings, LinkApplyResult> applyGlobalLink)
    {
        if (savedGlobalLink is null)
        {
            return new(GlobalPresetLinkStatus.NotIncluded, string.Empty, null);
        }

        if (!session.AllowsMetaLinkRegistry)
        {
            return new(
                GlobalPresetLinkStatus.SkippedNonMetaSession,
                "Saved the Link encoding settings for the next Meta Link / Air Link session. " + session.MetaLinkSkipMessage,
                null);
        }

        if (personalProfileActive)
        {
            return new(
                GlobalPresetLinkStatus.DeferredProfileActive,
                $"Saved the Link encoding settings. The personal profile '{personalProfileName ?? "active profile"}' keeps its Link "
                + "settings until its game exits; the new global settings are written to the registry then.",
                null);
        }

        LinkApplyResult result;
        try
        {
            result = applyGlobalLink(savedGlobalLink);
        }
        catch (Exception ex)
        {
            // LinkSettingsService.Apply reports its own failures; this covers any other seam.
            return new(GlobalPresetLinkStatus.Failed, "Could not write the Link encoding settings: " + ex.Message, null);
        }

        return result.Succeeded
            ? new(GlobalPresetLinkStatus.Verified, result.Summary, result)
            : new(GlobalPresetLinkStatus.Failed, result.Summary, result);
    }

    /// <summary>
    /// Whether an explicit, user-confirmed OVRService restart may run now. Never true during a live VR
    /// session of any kind (Meta Link, Air Link, Steam Link, Virtual Desktop) or while a personal profile is
    /// active, so an apply can never interrupt a running PCVR session.
    /// </summary>
    public static OvrServiceRestartAssessment AssessRestart(OvrServiceRestartInputs inputs)
    {
        if (!inputs.ServiceExists)
        {
            return new(OvrServiceRestartAvailability.Unavailable,
                $"{OculusRuntimeService.ServiceName} was not found, so it was not restarted. Is the Meta Horizon Link PC software installed?");
        }

        if (inputs.Session.SessionActive)
        {
            return new(OvrServiceRestartAvailability.BlockedActiveSession,
                $"A VR session is active ({DescribeSession(inputs.Session.Kind)}), so {OculusRuntimeService.ServiceName} was not restarted. "
                + "Restarting it would disconnect the headset and close VR apps. End the session, then use "
                + "Restart OVRService… in Global defaults and reconnect Air Link.");
        }

        if (inputs.PersonalProfileActive)
        {
            return new(OvrServiceRestartAvailability.BlockedProfileActive,
                $"The personal profile '{inputs.PersonalProfileName ?? "active profile"}' is active, so {OculusRuntimeService.ServiceName} "
                + "was not restarted. Restart it after that game exits.");
        }

        if (inputs.MutationInProgress)
        {
            return new(OvrServiceRestartAvailability.BlockedServiceBusy,
                $"Another {OculusRuntimeService.ServiceName} operation is still running. Try again in a few seconds.");
        }

        if (!inputs.ProcessElevated)
        {
            return new(OvrServiceRestartAvailability.BlockedNotElevated,
                $"Restarting {OculusRuntimeService.ServiceName} needs the tray to run as Administrator (tray menu → Restart as Administrator…). "
                + "The Link registry settings are saved either way; they are per-user values and do not need elevation.");
        }

        return new(OvrServiceRestartAvailability.Allowed,
            inputs.ServiceRunning
                ? $"No VR session is active. {OculusRuntimeService.ServiceName} can be restarted now."
                : $"No VR session is active. {OculusRuntimeService.ServiceName} is stopped and can be started now.");
    }

    /// <summary>
    /// A restart counts only when <see cref="OculusRuntimeService.Restart"/> reported no failure, cancellation or
    /// skip and the service is running afterwards. "Running afterwards" alone is not enough: a denied stop
    /// leaves the old service running.
    /// </summary>
    public static bool RestartSucceeded(string? restartSummary, bool runningAfterwards) =>
        runningAfterwards
        && !string.IsNullOrWhiteSpace(restartSummary)
        && !OculusRuntimeService.IsServiceActionFailure(restartSummary)
        && !restartSummary.Contains("restart cancelled", StringComparison.OrdinalIgnoreCase)
        && !restartSummary.Contains("skipped", StringComparison.OrdinalIgnoreCase)
        && !restartSummary.Contains("timed out", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Which parts of a global preset persist and which do not, for the apply confirmation and the docs.
    /// Reconnect/restart needs are operational guidance; no per-setting requirement has been verified.
    /// </summary>
    public static string DescribePersistence(ProfilePreset preset)
    {
        var lines = new List<string>();
        if (preset.GlobalLink is not null)
        {
            lines.Add("Persistent — Meta Link registry (HKCU\\" + LinkSettingsService.RegistryPath + "): "
                      + preset.GlobalLink.Describe() + ". Survives tray, OVRService and Windows restarts. "
                      + "Meta reads these when a stream starts: reconnect Air Link, and restart OVRService if they do not take effect.");
        }

        lines.Add("Runtime only — Oculus Debug Tool: " + preset.Settings.Describe()
                  + ". Lost when OVRService restarts; the tray applies them again after its restart, at tray start, and when a profiled game exits.");

        if (preset.OpenXrRuntime is OpenXrRuntimeKind.Meta or OpenXrRuntimeKind.SteamVr)
        {
            lines.Add("Persistent — OpenXR runtime preference: "
                      + (preset.OpenXrRuntime == OpenXrRuntimeKind.Meta ? "Meta / Oculus" : "SteamVR")
                      + " (saved preference; the tray switches the HKLM active runtime to it at tray start when enabled "
                      + "and after a profiled game exits, which needs Administrator).");
        }

        lines.Add("Saved — tray settings.json: the tray re-applies these saved globals at start, on headset connect "
                  + "(when enabled) and after a profiled game exits, so the previous preset does not come back.");
        return string.Join(Environment.NewLine, lines);
    }

    internal static string DescribeSession(VrConnectionKind kind) => kind switch
    {
        VrConnectionKind.MetaAirLink => "Meta Air Link",
        VrConnectionKind.MetaWiredLink => "Meta Quest Link (cable)",
        VrConnectionKind.MetaLinkUnknownTransport => "Meta Link",
        VrConnectionKind.VirtualDesktop => "Virtual Desktop",
        VrConnectionKind.SteamLinkOrSteamVr => "Steam Link / SteamVR",
        _ => kind.ToString()
    };
}
