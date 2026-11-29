namespace MetaQuestTrayTool.Services.Updates;

/// <summary>Plain inputs for <see cref="UpdateInstallGuard"/>, gathered by the app so the rule is testable.</summary>
public sealed record UpdateInstallContext
{
    /// <summary>A confirmed PCVR session of any kind (Meta Link, Air Link, Steam Link, Virtual Desktop).</summary>
    public bool PcvrSessionActive { get; init; }
    public string? SessionDescription { get; init; }
    public bool GameProfileActive { get; init; }
    public string? GameProfileName { get; init; }
}

/// <summary>
/// Installing an update closes the tray (it restores session overrides on the way out) and runs Setup, which
/// closes every adb.exe. That must never happen in the middle of a PCVR session or a profiled game, whether the
/// check was scheduled or the user clicked Check now. A blocked update is offered again once the session ends.
/// The guard never stops or restarts OVRService or SteamVR.
/// </summary>
public static class UpdateInstallGuard
{
    public static bool CanInstallNow(UpdateInstallContext context, out string reason)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.PcvrSessionActive)
        {
            var session = string.IsNullOrWhiteSpace(context.SessionDescription) ? "a PCVR session" : context.SessionDescription;
            reason = $"A PCVR session is active ({session}). Installing now would close Meta Quest Tray Tool and every "
                     + "adb.exe in the middle of it, so the update was not installed. Check for updates again after the session ends.";
            return false;
        }

        if (context.GameProfileActive)
        {
            var profile = string.IsNullOrWhiteSpace(context.GameProfileName) ? "a game profile" : $"the game profile '{context.GameProfileName}'";
            reason = $"{char.ToUpperInvariant(profile[0])}{profile[1..]} is active. Installing now would close Meta Quest Tray Tool "
                     + "while the game runs, so the update was not installed. Check for updates again after the game exits.";
            return false;
        }

        reason = string.Empty;
        return true;
    }
}
