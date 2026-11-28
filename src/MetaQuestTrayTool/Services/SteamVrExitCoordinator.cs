namespace MetaQuestTrayTool.Services;

/// <summary>One poll's evidence for SteamVR exit handling. Plain values only: no process handles, no clock.</summary>
/// <param name="MetaLinkStreaming">A Meta Link / Air Link stream is live (not Virtual Desktop).</param>
/// <param name="SteamVrHealthy">vrserver plus vrcompositor or vrdashboard.</param>
/// <param name="VrServerRunning">vrserver is running.</param>
/// <param name="VrStartupRunning">vrstartup is running (SteamVR is starting).</param>
/// <param name="AnyRuntimeProcess">Any SteamVR runtime process name is running.</param>
/// <param name="SteamLinkEvidence">Steam Link is connecting or streaming (for example Steam Streaming audio endpoints are active).</param>
public readonly record struct SteamVrRuntimeObservation(
    bool MetaLinkStreaming,
    bool SteamVrHealthy,
    bool VrServerRunning,
    bool VrStartupRunning,
    bool AnyRuntimeProcess,
    bool SteamLinkEvidence = false)
{
    public bool SteamVrPresent => SteamVrHealthy || VrServerRunning || VrStartupRunning;
}

public enum SteamVrExitPhase
{
    /// <summary>Not watching SteamVR.</summary>
    Disarmed,

    /// <summary>Watching a SteamVR run for its exit.</summary>
    Watching,

    /// <summary>An OVRService link-drop recovery is running. Nothing re-arms until it completes.</summary>
    Recovering,

    /// <summary>After a recovery: waiting (bounded) for Meta Link to go idle so Quest Home can return.</summary>
    AwaitingLinkIdle,

    /// <summary>Automatic handling stopped after repeated interventions; only an explicit user action resets it.</summary>
    CircuitOpen,

    /// <summary>The application is exiting. No new work.</summary>
    ShuttingDown
}

public enum SteamVrArmSource
{
    /// <summary>A poll saw SteamVR running while Meta Link streamed.</summary>
    Observed,

    /// <summary>Tray start found Meta Link streaming with SteamVR already healthy.</summary>
    Baseline,

    /// <summary>The tray launched SteamVR automatically on a Meta Link connect.</summary>
    AutoLaunch,

    /// <summary>The user started SteamVR from the tray, a hotkey or a voice command.</summary>
    Manual
}

public enum SteamVrExitActionKind
{
    None,
    Armed,
    NotArmed,
    StopNeverHealthyRuntime,
    StopCompositorlessRuntime,
    Disarmed,
    RecoveryNotNeeded,
    BeginOvrRecovery,
    HoldAutoLaunch,
    StopRespawnedRuntime,
    LatchCleared,
    LatchClearedForNewSteamVrRun,
    LatchExpired,
    CircuitOpened,
    Suppressed
}

public readonly record struct SteamVrExitDecision(SteamVrExitActionKind Kind, string Message = "", long OperationId = 0)
{
    public static readonly SteamVrExitDecision None = new(SteamVrExitActionKind.None);
}

/// <summary>What the Meta Link poll does with its own auto-launch bookkeeping after the coordinator ran.</summary>
public enum SteamVrLinkSessionEffect
{
    /// <summary>Continue the normal auto-launch logic.</summary>
    Continue,

    /// <summary>Mark this Meta stream as handled (no auto-launch) and stop this poll.</summary>
    HoldThisStream,

    /// <summary>Mark this Meta stream as handled (SteamVR is already running for it) and continue.</summary>
    MarkStreamHandled,

    /// <summary>Forget the previous stream; the next Meta Link connect may auto-start SteamVR.</summary>
    ResetStream
}

/// <param name="Latch">Decision of the post-recovery latch (or None).</param>
/// <param name="Arm">Arm decision for SteamVR seen over a live Meta stream (or None).</param>
/// <param name="Effect">What the caller does with its auto-launch flags.</param>
public readonly record struct SteamVrLinkPollResult(
    SteamVrExitDecision Latch,
    SteamVrExitDecision Arm,
    SteamVrLinkSessionEffect Effect);

/// <summary>
/// Decides what the tray does when SteamVR exits under PreventDashLaunch. Pure state machine: the caller supplies
/// observations and a monotonic time, then performs the returned action (stop processes, run the OVRService
/// link drop, log). All calls come from one thread (the WPF dispatcher).
/// <para>
/// The OVRService link drop exists for one case: SteamVR ran over a Meta Link / Air Link stream with Dash blocked,
/// and the user left SteamVR. Without Dash the headset then shows a black void until Link drops, so the tray stops
/// OVRService for 10 s and starts it again so the headset falls back to Quest Home. Every other SteamVR exit
/// (Steam Link, SteamVR without a Meta stream, Virtual Desktop) is left alone.
/// </para>
/// Protections, after the November 26 incident:
/// - arms only for SteamVR over a live Meta stream, or an explicit tray start; never during a recovery;
/// - one recovery at a time (operation id), and at most <see cref="MaxRecoveriesPerWindow"/> per
///   <see cref="RecoveryWindow"/>; more opens the circuit;
/// - the post-recovery latch expires after <see cref="LatchLifetime"/>; SteamVR started while Meta Link streams is
///   treated as a deliberate new run, never as a respawn; at most <see cref="MaxRespawnStops"/> respawn stops per
///   recovery, then the circuit opens instead of killing again;
/// - Steam Link evidence means a new provider session: no stops at all.
/// </summary>
public sealed class SteamVrExitCoordinator
{
    public const int ExitConfirmPolls = 2;
    public const int MaxWaitForSteamVrPolls = 36;
    public const int LinkIdleConfirmPolls = 3;
    public const int MaxRespawnStops = 2;
    public const int MaxRecoveriesPerWindow = 2;
    public static readonly TimeSpan LatchLifetime = TimeSpan.FromSeconds(90);
    public static readonly TimeSpan RecoveryWindow = TimeSpan.FromMinutes(10);

    private readonly Queue<TimeSpan> _recentRecoveries = new();
    private bool _sawRunning;
    private bool _sawHealthy;
    private bool _metaStreamedWithSteamVr;
    private int _gonePolls;
    private int _waitingPolls;
    private int _idlePolls;
    private int _respawnStops;
    private TimeSpan _latchUntil;
    private long _operationId;
    private long _activeOperationId;

    public SteamVrExitPhase Phase { get; private set; } = SteamVrExitPhase.Disarmed;

    /// <summary>Counts armed SteamVR runs; logged so one run's messages can be correlated.</summary>
    public long RunGeneration { get; private set; }

    /// <summary>Observe-only troubleshooting: decide as usual, but return <see cref="SteamVrExitActionKind.Suppressed"/> for mutations.</summary>
    public bool ObserveOnly { get; set; }

    /// <summary>While true the caller must not auto-start SteamVR on a Meta Link connect.</summary>
    public bool HoldsAutoLaunch => Phase is SteamVrExitPhase.Recovering or SteamVrExitPhase.AwaitingLinkIdle;

    public long ActiveOperationId => Phase == SteamVrExitPhase.Recovering ? _activeOperationId : 0;

    public SteamVrExitDecision Arm(SteamVrArmSource source, SteamVrRuntimeObservation observation)
    {
        switch (Phase)
        {
            case SteamVrExitPhase.ShuttingDown:
                return new(SteamVrExitActionKind.NotArmed, "Not arming the SteamVR exit watch: the tray is exiting.");
            case SteamVrExitPhase.Recovering:
                return new(SteamVrExitActionKind.NotArmed,
                    $"Not arming the SteamVR exit watch: OVRService recovery #{_activeOperationId} is still running.");
            case SteamVrExitPhase.Watching:
                if (observation.MetaLinkStreaming && observation.SteamVrPresent)
                {
                    _metaStreamedWithSteamVr = true;
                }

                return SteamVrExitDecision.None;
        }

        var explicitStart = source is SteamVrArmSource.Manual or SteamVrArmSource.AutoLaunch;
        if (Phase == SteamVrExitPhase.CircuitOpen && !explicitStart)
        {
            return new(SteamVrExitActionKind.NotArmed,
                "SteamVR exit handling is paused after repeated interventions. Start SteamVR from the tray to resume it.");
        }

        if (!explicitStart && !(observation.MetaLinkStreaming && observation.SteamVrPresent))
        {
            // Steam Link, SteamVR without a headset, or Virtual Desktop: no Meta stream to drop when SteamVR exits.
            return SteamVrExitDecision.None;
        }

        if (Phase == SteamVrExitPhase.CircuitOpen)
        {
            _recentRecoveries.Clear();
        }

        Phase = SteamVrExitPhase.Watching;
        RunGeneration++;
        _sawRunning = observation.VrServerRunning || observation.SteamVrHealthy;
        _sawHealthy = observation.SteamVrHealthy;
        _metaStreamedWithSteamVr = observation.MetaLinkStreaming && observation.SteamVrPresent;
        _gonePolls = 0;
        _waitingPolls = 0;
        return new(SteamVrExitActionKind.Armed,
            $"SteamVR exit watch armed (run #{RunGeneration}, {Describe(source)}) — if SteamVR ends while Meta Link is "
            + "still streaming, OVRService is stopped for 10s so the headset can return to Quest Home.");
    }

    /// <summary>One exit-watch tick while <see cref="Phase"/> is <see cref="SteamVrExitPhase.Watching"/>.</summary>
    public SteamVrExitDecision ObserveWatch(SteamVrRuntimeObservation observation, TimeSpan now)
    {
        if (Phase != SteamVrExitPhase.Watching)
        {
            return SteamVrExitDecision.None;
        }

        if (observation.MetaLinkStreaming && observation.SteamVrPresent)
        {
            _metaStreamedWithSteamVr = true;
        }

        if (observation.SteamVrHealthy || observation.VrStartupRunning)
        {
            _sawRunning = true;
            _sawHealthy |= observation.SteamVrHealthy;
            _gonePolls = 0;
            _waitingPolls = 0;
            return SteamVrExitDecision.None;
        }

        var stop = SteamVrExitDecision.None;
        if (observation.VrServerRunning)
        {
            if (!_sawHealthy)
            {
                _waitingPolls++;
                if (_waitingPolls < MaxWaitForSteamVrPolls)
                {
                    return SteamVrExitDecision.None;
                }

                stop = MutationOrSuppressed(
                    SteamVrExitActionKind.StopNeverHealthyRuntime,
                    $"SteamVR exit watch (run #{RunGeneration}): vrserver never became healthy — stopping the leftover runtime.");
            }
            else
            {
                // Was healthy, compositor gone: the user left SteamVR and vrserver lingers.
                stop = MutationOrSuppressed(
                    SteamVrExitActionKind.StopCompositorlessRuntime,
                    $"SteamVR exit watch (run #{RunGeneration}): compositor gone after a healthy session — stopping the leftover vrserver.");
            }

            _sawRunning = true;
        }

        if (!_sawRunning)
        {
            _waitingPolls++;
            if (_waitingPolls >= MaxWaitForSteamVrPolls)
            {
                ResetWatch();
                Phase = SteamVrExitPhase.Disarmed;
                return new(SteamVrExitActionKind.Disarmed, "SteamVR exit watch: vrserver never appeared — disarming.");
            }

            return SteamVrExitDecision.None;
        }

        _gonePolls++;
        if (_gonePolls < ExitConfirmPolls)
        {
            return stop;
        }

        // SteamVR exit confirmed.
        var metaStreamedWithSteamVr = _metaStreamedWithSteamVr;
        var run = RunGeneration;
        ResetWatch();
        Phase = SteamVrExitPhase.Disarmed;
        if (!observation.MetaLinkStreaming || !metaStreamedWithSteamVr)
        {
            return new(SteamVrExitActionKind.RecoveryNotNeeded,
                $"SteamVR exited (run #{run}) without a live Meta Link stream under it — OVRService left running "
                + "(Steam Link, Virtual Desktop and SteamVR-only sessions do not need a Link drop).");
        }

        if (ObserveOnly)
        {
            return new(SteamVrExitActionKind.Suppressed,
                $"Observe-only: SteamVR exited over Meta Link (run #{run}); would stop OVRService for 10s. Nothing changed.");
        }

        PruneRecoveries(now);
        if (_recentRecoveries.Count >= MaxRecoveriesPerWindow)
        {
            Phase = SteamVrExitPhase.CircuitOpen;
            return new(SteamVrExitActionKind.CircuitOpened,
                $"SteamVR exited over Meta Link again (run #{run}), but the tray already stopped OVRService "
                + $"{_recentRecoveries.Count} times in {(int)RecoveryWindow.TotalMinutes} minutes. Automatic SteamVR exit "
                + "handling is paused so it cannot make the connection worse. Use Recover PCVR if Link is stuck, or "
                + "start SteamVR from the tray to resume automatic handling.");
        }

        _recentRecoveries.Enqueue(now);
        _activeOperationId = ++_operationId;
        Phase = SteamVrExitPhase.Recovering;
        return new(SteamVrExitActionKind.BeginOvrRecovery,
            $"SteamVR exited over Meta Link (run #{run}) — OVRService recovery #{_activeOperationId}: stop, hold 10s, start.",
            _activeOperationId);
    }

    /// <summary>The recovery started by <see cref="ObserveWatch"/> finished (or was cancelled).</summary>
    public void RecoveryCompleted(long operationId, TimeSpan now)
    {
        if (Phase != SteamVrExitPhase.Recovering || operationId != _activeOperationId)
        {
            return;
        }

        Phase = SteamVrExitPhase.AwaitingLinkIdle;
        _latchUntil = now + LatchLifetime;
        _idlePolls = 0;
        _respawnStops = 0;
    }

    /// <summary>
    /// One Meta Link poll (the DashToSteamVrService session timer): the post-recovery latch first, then arming
    /// for SteamVR seen over a live Meta stream. The service executes both decisions and applies the effect.
    /// </summary>
    public SteamVrLinkPollResult OnLinkPoll(SteamVrRuntimeObservation observation, TimeSpan now, bool exitHandlingEnabled)
    {
        var latch = SteamVrExitDecision.None;
        var effect = SteamVrLinkSessionEffect.Continue;
        if (HoldsAutoLaunch)
        {
            latch = ObserveAuto(observation, now);
            effect = latch.Kind switch
            {
                SteamVrExitActionKind.HoldAutoLaunch
                    or SteamVrExitActionKind.StopRespawnedRuntime
                    or SteamVrExitActionKind.CircuitOpened
                    or SteamVrExitActionKind.Suppressed => SteamVrLinkSessionEffect.HoldThisStream,
                SteamVrExitActionKind.LatchExpired when observation.MetaLinkStreaming => SteamVrLinkSessionEffect.HoldThisStream,
                SteamVrExitActionKind.LatchClearedForNewSteamVrRun => SteamVrLinkSessionEffect.MarkStreamHandled,
                _ => SteamVrLinkSessionEffect.ResetStream
            };
        }

        var arm = SteamVrExitDecision.None;
        if (effect != SteamVrLinkSessionEffect.HoldThisStream
            && exitHandlingEnabled
            && observation.MetaLinkStreaming
            && observation.SteamVrPresent)
        {
            arm = Arm(SteamVrArmSource.Observed, observation);
        }

        return new SteamVrLinkPollResult(latch, arm, effect);
    }

    /// <summary>One Meta Link poll. Handles the bounded post-recovery latch.</summary>
    public SteamVrExitDecision ObserveAuto(SteamVrRuntimeObservation observation, TimeSpan now)
    {
        if (Phase == SteamVrExitPhase.Recovering)
        {
            return new(SteamVrExitActionKind.HoldAutoLaunch);
        }

        if (Phase != SteamVrExitPhase.AwaitingLinkIdle)
        {
            return SteamVrExitDecision.None;
        }

        if (observation.SteamLinkEvidence && observation.AnyRuntimeProcess && !observation.MetaLinkStreaming)
        {
            Phase = SteamVrExitPhase.Disarmed;
            return new(SteamVrExitActionKind.LatchCleared,
                "Steam Link is connecting — leaving SteamVR alone (it belongs to the new Steam Link session).");
        }

        if (observation.MetaLinkStreaming && observation.SteamVrPresent)
        {
            // SteamVR started during a live Meta stream: the user (or a game) started it on purpose.
            Phase = SteamVrExitPhase.Disarmed;
            return new(SteamVrExitActionKind.LatchClearedForNewSteamVrRun,
                "SteamVR started again while Meta Link is streaming — treating it as a new SteamVR run, not a respawn.");
        }

        if (now >= _latchUntil)
        {
            Phase = SteamVrExitPhase.Disarmed;
            return new(SteamVrExitActionKind.LatchExpired,
                observation.MetaLinkStreaming
                    ? "Meta Link is still streaming after the SteamVR exit recovery — the tray will not start SteamVR "
                      + "automatically on this stream. Start it from the tray or the headset if you want it."
                    : "SteamVR exit recovery finished — automatic SteamVR start is armed for the next Meta Link connect.");
        }

        if (observation.MetaLinkStreaming)
        {
            _idlePolls = 0;
            return new(SteamVrExitActionKind.HoldAutoLaunch);
        }

        if (observation.AnyRuntimeProcess)
        {
            if (ObserveOnly)
            {
                return new(SteamVrExitActionKind.Suppressed,
                    "Observe-only: SteamVR reappeared while Meta Link was dropping; would stop it. Nothing changed.");
            }

            if (_respawnStops >= MaxRespawnStops)
            {
                Phase = SteamVrExitPhase.CircuitOpen;
                return new(SteamVrExitActionKind.CircuitOpened,
                    $"SteamVR reappeared {_respawnStops + 1} times after the SteamVR exit — something (Steam, a game or "
                    + "Steam Link) keeps starting it. The tray stopped intervening and leaves SteamVR running. Start "
                    + "SteamVR from the tray to resume automatic handling.");
            }

            _respawnStops++;
            _idlePolls = 0;
            return new(SteamVrExitActionKind.StopRespawnedRuntime,
                $"SteamVR reappeared while Meta Link was dropping after the exit ({_respawnStops}/{MaxRespawnStops}) — "
                + "stopping it so the headset can return to Quest Home");
        }

        _idlePolls++;
        if (_idlePolls < LinkIdleConfirmPolls)
        {
            return new(SteamVrExitActionKind.HoldAutoLaunch,
                $"Meta Link idle suspected after SteamVR exit ({_idlePolls}/{LinkIdleConfirmPolls}).");
        }

        Phase = SteamVrExitPhase.Disarmed;
        return new(SteamVrExitActionKind.LatchCleared,
            "Quest Home confirmed after SteamVR exit — next Air Link / Quest Link connect will auto-start SteamVR.");
    }

    /// <summary>An explicit user start clears a pending latch (the user wants SteamVR now).</summary>
    public void ClearLatchForExplicitStart()
    {
        if (Phase == SteamVrExitPhase.AwaitingLinkIdle)
        {
            Phase = SteamVrExitPhase.Disarmed;
        }
    }

    /// <summary>The feature was turned off: drop every watch and latch (a running recovery finishes on its own).</summary>
    public void Reset()
    {
        if (Phase is SteamVrExitPhase.ShuttingDown or SteamVrExitPhase.Recovering)
        {
            return;
        }

        ResetWatch();
        Phase = SteamVrExitPhase.Disarmed;
    }

    public void BeginShutdown()
    {
        ResetWatch();
        Phase = SteamVrExitPhase.ShuttingDown;
    }

    private SteamVrExitDecision MutationOrSuppressed(SteamVrExitActionKind kind, string message) =>
        ObserveOnly
            ? new(SteamVrExitActionKind.Suppressed, "Observe-only: " + message + " Nothing changed.")
            : new(kind, message);

    private void ResetWatch()
    {
        _sawRunning = false;
        _sawHealthy = false;
        _metaStreamedWithSteamVr = false;
        _gonePolls = 0;
        _waitingPolls = 0;
    }

    private void PruneRecoveries(TimeSpan now)
    {
        while (_recentRecoveries.Count > 0 && now - _recentRecoveries.Peek() >= RecoveryWindow)
        {
            _recentRecoveries.Dequeue();
        }
    }

    private static string Describe(SteamVrArmSource source) => source switch
    {
        SteamVrArmSource.Observed => "SteamVR seen over a live Meta Link stream",
        SteamVrArmSource.Baseline => "Meta Link and SteamVR already running at tray start",
        SteamVrArmSource.AutoLaunch => "started automatically on Meta Link connect",
        _ => "started from the tray"
    };
}
