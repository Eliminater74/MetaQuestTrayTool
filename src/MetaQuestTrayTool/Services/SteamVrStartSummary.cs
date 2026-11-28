namespace MetaQuestTrayTool.Services;

/// <summary>How the OpenXR runtime was prepared for a SteamVR start.</summary>
public enum OpenXrPreparation
{
    /// <summary>"Switch OpenXR to SteamVR" is off.</summary>
    NotManaged,
    AlreadySteamVr,
    SwitchedToSteamVr,

    /// <summary>The switch was attempted and did not take effect (message supplied separately).</summary>
    Problem
}

/// <summary>
/// Wording of the Dash → SteamVR / Start SteamVR result (Phase 4, NOTE-001). The tray's notifications are classified by
/// keywords (<see cref="DesktopNotificationCenter.Classify"/>), and the old text — "Started SteamVR. helper send failed
/// (The operation has timed out.); started unelevated. started via Explorer token (unelevated)." — was shown as an
/// error although SteamVR started. A start that needed the fallback is now a success with a fixed "Warning:" phrase;
/// raw helper diagnostics go to the log only. Repeated phrases are gone, and the OVRService sentence appears only when
/// it applies (Meta Link streaming, Dash blocked, not Steam Link).
/// </summary>
public static class SteamVrStartSummary
{
    public static string StartLine(HelperLaunchResult launch)
    {
        if (!launch.Started)
        {
            return "Could not start SteamVR: " + launch.Detail;
        }

        if (!launch.Confirmed)
        {
            return $"SteamVR start requested. Warning: {launch.Warning}.";
        }

        return launch.Warning is null
            ? "Started SteamVR as the normal user."
            : $"Started SteamVR as the normal user. Warning: {launch.Warning}.";
    }

    public static string Compose(
        string startLine,
        bool preventDashBlocked,
        OpenXrPreparation openXr,
        string? openXrProblem,
        bool ovrRestartApplies)
    {
        var parts = new List<string> { startLine.Trim() };
        var setup = new List<string>();
        if (preventDashBlocked)
        {
            setup.Add("Dash is blocked (PreventDashLaunch)");
        }

        switch (openXr)
        {
            case OpenXrPreparation.AlreadySteamVr:
                setup.Add("OpenXR is SteamVR");
                break;
            case OpenXrPreparation.SwitchedToSteamVr:
                setup.Add("OpenXR switched to SteamVR");
                break;
        }

        if (setup.Count > 0)
        {
            parts.Add(string.Join("; ", setup) + ".");
        }

        if (openXr == OpenXrPreparation.Problem && !string.IsNullOrWhiteSpace(openXrProblem))
        {
            parts.Add(openXrProblem.Trim());
        }

        if (ovrRestartApplies)
        {
            parts.Add("Quitting SteamVR while Meta Link is still streaming restarts OVRService so the headset returns to Quest Home.");
        }

        return string.Join(" ", parts.Where(part => part.Length > 0));
    }
}
