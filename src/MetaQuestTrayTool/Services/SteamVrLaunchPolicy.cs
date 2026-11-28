namespace MetaQuestTrayTool.Services;

public enum SteamVrLaunchAction
{
    /// <summary>A healthy SteamVR is running; nothing to do.</summary>
    AlreadyRunning,

    /// <summary>SteamVR is starting (vrstartup, or a young vrserver without its compositor yet); leave it alone.</summary>
    AlreadyStarting,

    /// <summary>SteamVR processes belong to a Steam Link session; leave them alone.</summary>
    LeaveSteamLinkRuntime,

    /// <summary>Nothing is running; start SteamVR.</summary>
    Launch,

    /// <summary>Only leftovers of an exited SteamVR remain; stop them, then start SteamVR.</summary>
    StopLeftoverThenLaunch,

    /// <summary>A healthy SteamVR must be restarted so it attaches to a new Meta Link session.</summary>
    RestartThenLaunch
}

/// <param name="Healthy">vrserver plus vrcompositor or vrdashboard.</param>
/// <param name="StartupRunning">vrstartup is running.</param>
/// <param name="ServerRunning">vrserver is running.</param>
/// <param name="ServerAge">How long vrserver has been running, when readable.</param>
/// <param name="AnyRuntimeProcess">Any SteamVR runtime process name is running.</param>
/// <param name="SteamLinkEvidence">Steam Link streams (a Steam Streaming playback device is the Windows default).</param>
public readonly record struct SteamVrLaunchState(
    bool Healthy,
    bool StartupRunning,
    bool ServerRunning,
    TimeSpan? ServerAge,
    bool AnyRuntimeProcess,
    bool SteamLinkEvidence);

/// <summary>
/// What a SteamVR start request (tray, hotkey, voice, Status page, auto-launch on a Meta Link connect) may do with
/// SteamVR processes that already exist (Phase 4, LIFE-005). The released and Phase 3 code stopped every SteamVR
/// process that was not fully healthy before launching, so a SteamVR that was still starting — launched by Steam
/// Link, by the user from the headset, or by a deliberate relaunch — was killed as a "zombie".
/// <list type="bullet">
/// <item>A starting SteamVR (vrstartup, or vrserver younger than <see cref="StartupGrace"/>) is never stopped.</item>
/// <item>A vrserver of unknown age without a compositor is treated as starting (not stopped) — conservative.</item>
/// <item>Steam Link evidence protects SteamVR from both restarts and leftover cleanup.</item>
/// <item>A healthy SteamVR is restarted only when the caller asks (Meta connect re-attach) and Steam Link does not
///   own it.</item>
/// </list>
/// </summary>
public static class SteamVrLaunchPolicy
{
    public static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(60);

    public static (SteamVrLaunchAction Action, string Reason) Decide(SteamVrLaunchState state, bool restartIfRunning)
    {
        if (state.Healthy)
        {
            if (restartIfRunning && !state.SteamLinkEvidence)
            {
                return (SteamVrLaunchAction.RestartThenLaunch, "restart so SteamVR attaches to this Link session");
            }

            return (SteamVrLaunchAction.AlreadyRunning,
                restartIfRunning
                    ? "SteamVR is running for Steam Link (Steam Streaming is the default audio device) — not restarting it."
                    : "SteamVR already running (vrserver + compositor).");
        }

        if (state.StartupRunning)
        {
            return (SteamVrLaunchAction.AlreadyStarting, "SteamVR is already starting (vrstartup) — not starting or stopping it again.");
        }

        if (state.ServerRunning)
        {
            if (state.ServerAge is not { } age)
            {
                return (SteamVrLaunchAction.AlreadyStarting,
                    "vrserver is running without its compositor and its start time could not be read — treating it as "
                    + "starting and not stopping it.");
            }

            if (age < StartupGrace)
            {
                return (SteamVrLaunchAction.AlreadyStarting,
                    $"vrserver started {age.TotalSeconds:0}s ago and its compositor is not up yet — SteamVR is still starting.");
            }
        }

        if (state.AnyRuntimeProcess)
        {
            return state.SteamLinkEvidence
                ? (SteamVrLaunchAction.LeaveSteamLinkRuntime, "SteamVR processes belong to the Steam Link session — left alone.")
                : (SteamVrLaunchAction.StopLeftoverThenLaunch,
                    "leftover SteamVR (vrserver without its compositor for over a minute, or helper processes without vrserver)");
        }

        return (SteamVrLaunchAction.Launch, string.Empty);
    }
}
