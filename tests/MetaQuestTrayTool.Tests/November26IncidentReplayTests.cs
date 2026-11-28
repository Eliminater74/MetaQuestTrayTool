using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Deterministic replay of the 2026-11-26 PCVR incident (docs/investigations/2026-11-26-pcvr-session-transition.md).
/// Time is a plain <see cref="TimeSpan"/> after 18:12:00 local; both SteamVR timers tick every 6 s (phase aligned with
/// the logged recovery requests at 18:17:05 and 18:20:07), as the log's kill timestamps show. No clocks, sleeps, processes or settings files are touched.
/// <para>
/// <see cref="LegacyRules"/> transcribes the v1.1.37 / v1.2.0-beta.1 DashToSteamVrService exit logic (identical in both
/// releases and in main before Phase 3) so the test can show the old rules reproduce the logged sequence and the new
/// <see cref="SteamVrExitCoordinator"/> does not.
/// </para>
/// </summary>
public class November26IncidentReplayTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(6);

    /// <summary>
    /// The world as the log shows it (including the effect of the old build's own kills). One modeling assumption:
    /// Air Link reconnected right after OVRService came back at 18:17:36 (from 18:17:40); the Link session watcher's
    /// 30 s idle cadence only reported it at 18:17:55. That is why the old latch never saw three idle polls.
    /// </summary>
    private static SteamVrRuntimeObservation RecordedWorld(TimeSpan t)
    {
        var s = t.TotalSeconds;
        var steamLinkSteamVr = s is >= 25 and < 295;          // 18:12:25 – 18:16:55 Steam Link with SteamVR
        var metaStreaming = s is >= 340 and < 451;            // 18:17:40 – 18:19:31 Air Link (dropped by OVR stop #2)
        var steamVrDuringAirLink = s is >= 401 and < 431      // 18:18:41 – 18:19:11 SteamVR started (and killed) repeatedly
                                   || s is >= 446 and < 452   // 18:19:26 – 18:19:32 appears during recovery #2
                                   || s is >= 458 and < 476;  // 18:19:38 – 18:19:56 appears again after it
        var healthy = steamLinkSteamVr || steamVrDuringAirLink;
        return new SteamVrRuntimeObservation(
            MetaLinkStreaming: metaStreaming,
            SteamVrHealthy: healthy,
            VrServerRunning: healthy,
            VrStartupRunning: steamVrDuringAirLink,
            AnyRuntimeProcess: healthy,
            SteamLinkEvidence: steamLinkSteamVr);
    }

    private static IEnumerable<TimeSpan> Ticks(int fromSeconds, int toSeconds)
    {
        for (var t = TimeSpan.FromSeconds(fromSeconds); t.TotalSeconds <= toSeconds; t += Tick)
        {
            yield return t;
        }
    }

    [Fact]
    public void LegacyRules_ReproduceTheLoggedSequence()
    {
        var legacy = new LegacyRules(recoveryDuration: TimeSpan.FromSeconds(21));
        foreach (var t in Ticks(29, 600))
        {
            legacy.PollSteamVrExit(RecordedWorld(t), t);
            legacy.PollAuto(RecordedWorld(t), t);
        }

        var events = legacy.Events.Select(e => e.Name).ToList();
        // 18:12:29 (log: 18:12:25): armed for a Steam Link session.
        Assert.Equal(("armed", 29), (legacy.Events[0].Name, (int)legacy.Events[0].At.TotalSeconds));
        // Three OVRService recoveries, the first for the Steam Link exit, the others caused by its own kills.
        var recoveries = legacy.Events.Where(e => e.Name == "recovery").Select(e => (int)e.At.TotalSeconds).ToList();
        Assert.Equal([305, 437, 485], recoveries);
        // Repeated "Steam respawned SteamVR" kills while Air Link was streaming (log: five bursts 18:18:43–19:07).
        var killsWhileStreaming = legacy.Events
            .Count(e => e.Name == "kill-respawn" && RecordedWorld(e.At).MetaLinkStreaming);
        Assert.Equal(5, killsWhileStreaming);
        Assert.Equal(8, events.Count(name => name == "kill-respawn"));
        // 18:19:29: armed while recovery #2 was still running.
        Assert.Contains("armed-during-recovery", events);
        // The latch survived both earlier recoveries; it cleared only after the third one took Link down
        // (log: "Meta Link idle suspected after SteamVR exit" at 18:20:44 and 18:20:49).
        var cleared = Assert.Single(legacy.Events, e => e.Name == "latch-cleared");
        Assert.True(cleared.At.TotalSeconds > recoveries[^1]);
    }

    [Fact]
    public void NewRules_OnTheSameRecordedSequence_RecoverOnceAndNeverStopSteamVr()
    {
        var run = NewRulesRun.Replay(RecordedWorld, recoveryDuration: TimeSpan.FromSeconds(21), 29, 600);

        // Never armed for the Steam Link session, so no recovery at its exit (18:17:05 in the log).
        Assert.DoesNotContain(run.Decisions, d => d.At.TotalSeconds < 295 && d.Kind == SteamVrExitActionKind.Armed);
        Assert.DoesNotContain(run.Decisions, d => d.At.TotalSeconds < 400 && d.Kind == SteamVrExitActionKind.BeginOvrRecovery);
        // No SteamVR process is stopped while Meta Link streams.
        Assert.DoesNotContain(run.Decisions, d => IsStop(d.Kind) && RecordedWorld(d.At).MetaLinkStreaming);
        // Nothing arms during a recovery.
        Assert.DoesNotContain(run.Decisions, d => d.Kind == SteamVrExitActionKind.Armed && d.PhaseBefore == SteamVrExitPhase.Recovering);
        // At most one recovery (the old build made three) and, since Phase 4, no SteamVR stop at all: SteamVR that
        // reappears after the recovery (18:19:38 in the log) is treated as a new run.
        Assert.Equal(1, run.Decisions.Count(d => d.Kind == SteamVrExitActionKind.BeginOvrRecovery));
        Assert.DoesNotContain(run.Decisions, d => IsStop(d.Kind));
        Assert.Contains(run.Decisions, d => d.Kind == SteamVrExitActionKind.LatchCleared);
        Assert.DoesNotContain(run.Decisions, d => d.Kind == SteamVrExitActionKind.CircuitOpened);
    }

    /// <summary>
    /// Phase 4, scenario 10.1: Steam Link ends at 300 s but its SteamVR keeps closing for 25 s; Air Link connects at
    /// 310 s and stays up. The closing SteamVR predates the Meta stream, so its exit at 325 s must not stop OVRService
    /// and end the new Air Link session (the released and Phase 3 builds would have).
    /// </summary>
    [Fact]
    public void SteamLinkSteamVrStillClosingWhenAirLinkConnects_DoesNotDropTheNewSession()
    {
        static SteamVrRuntimeObservation World(TimeSpan t)
        {
            var s = t.TotalSeconds;
            var steamLink = s < 300;
            var closingSteamVr = s < 325;                    // vrserver lingers after Steam Link ended
            var meta = s >= 310;
            return new SteamVrRuntimeObservation(
                MetaLinkStreaming: meta,
                SteamVrHealthy: s < 300,
                VrServerRunning: closingSteamVr,
                VrStartupRunning: false,
                AnyRuntimeProcess: closingSteamVr,
                SteamLinkEvidence: steamLink,
                DashBlocked: true,
                SteamVrPredatesMetaStream: meta && closingSteamVr);
        }

        var run = NewRulesRun.Replay(World, TimeSpan.FromSeconds(31), 250, 600);

        Assert.DoesNotContain(run.Decisions, d => d.Kind is SteamVrExitActionKind.Armed or SteamVrExitActionKind.BeginOvrRecovery);
        Assert.DoesNotContain(run.Decisions, d => IsStop(d.Kind));
        Assert.Contains(run.Decisions, d => d.Kind == SteamVrExitActionKind.NotArmed);
    }

    /// <summary>The same world under the Phase 3 arming rule (no age check) would have dropped the new Air Link session.</summary>
    [Fact]
    public void SameSequenceWithoutTheAgeCheck_WouldHaveDroppedTheNewSession()
    {
        static SteamVrRuntimeObservation World(TimeSpan t)
        {
            var s = t.TotalSeconds;
            var closingSteamVr = s < 325;
            return new SteamVrRuntimeObservation(s >= 310, s < 300, closingSteamVr, false, closingSteamVr, s < 300, true, false);
        }

        var run = NewRulesRun.Replay(World, TimeSpan.FromSeconds(31), 250, 600);

        Assert.Contains(run.Decisions, d => d.Kind == SteamVrExitActionKind.BeginOvrRecovery);
    }

    /// <summary>
    /// What the developer was doing, without the old build's interference: Steam Link, then Air Link with SteamVR
    /// started at 18:18:41 and played until 18:30, then SteamVR closed while Air Link still streamed (PreventDash
    /// black void): exactly one recovery, no stops, and the latch clears once Link goes idle.
    /// </summary>
    [Fact]
    public void NewRules_WithoutTheOldInterference_KeepTheAirLinkSessionAndRecoverOnceAtTheRealExit()
    {
        TimeSpan? recoveryRequested = null;
        SteamVrRuntimeObservation World(TimeSpan t)
        {
            var s = t.TotalSeconds;
            var steamLink = s is >= 25 and < 295;
            var linkDroppedByRecovery = recoveryRequested is { } r && s >= r.TotalSeconds + 13;
            var meta = s >= 340 && !linkDroppedByRecovery;
            var steamVr = s is >= 401 and < 1080;               // 18:18:41 – 18:30:00
            return new SteamVrRuntimeObservation(meta, steamLink || steamVr, steamLink || steamVr, false, steamLink || steamVr, steamLink);
        }

        var run = NewRulesRun.Replay(World, TimeSpan.FromSeconds(31), 25, 1300, onRecovery: t => recoveryRequested = t);

        Assert.Single(run.Decisions, d => d.Kind == SteamVrExitActionKind.Armed);
        Assert.DoesNotContain(run.Decisions, d => IsStop(d.Kind));
        var recovery = Assert.Single(run.Decisions, d => d.Kind == SteamVrExitActionKind.BeginOvrRecovery);
        Assert.InRange(recovery.At.TotalSeconds, 1080, 1100);
        Assert.Contains(run.Decisions, d => d.Kind == SteamVrExitActionKind.LatchCleared);
        Assert.Equal(SteamVrExitPhase.Disarmed, run.Coordinator.Phase);
    }

    /// <summary>Provider transitions both ways never touch OVRService or SteamVR.</summary>
    [Fact]
    public void SwitchingSteamLinkAndAirLinkBothWays_NeverIntervenes()
    {
        static SteamVrRuntimeObservation World(TimeSpan t)
        {
            var s = t.TotalSeconds;
            var steamLink = s is < 300 or >= 900;               // Steam Link, then Air Link, then Steam Link again
            var meta = s is >= 330 and < 870;
            return new SteamVrRuntimeObservation(meta, steamLink, steamLink, false, steamLink, steamLink);
        }

        var run = NewRulesRun.Replay(World, TimeSpan.FromSeconds(31), 0, 1200);

        Assert.DoesNotContain(run.Decisions, d => d.Kind is SteamVrExitActionKind.Armed or SteamVrExitActionKind.BeginOvrRecovery);
        Assert.DoesNotContain(run.Decisions, d => IsStop(d.Kind));
    }

    private static bool IsStop(SteamVrExitActionKind kind) =>
        kind is SteamVrExitActionKind.StopCompositorlessRuntime
            or SteamVrExitActionKind.StopNeverHealthyRuntime;

    internal sealed record ReplayDecision(TimeSpan At, SteamVrExitActionKind Kind, SteamVrExitPhase PhaseBefore);

    /// <summary>Drives the coordinator the way DashToSteamVrService's two timers do (exit watch, then Link poll).</summary>
    internal sealed class NewRulesRun
    {
        public SteamVrExitCoordinator Coordinator { get; } = new();
        public List<ReplayDecision> Decisions { get; } = [];

        public static NewRulesRun Replay(
            Func<TimeSpan, SteamVrRuntimeObservation> world,
            TimeSpan recoveryDuration,
            int fromSeconds,
            int toSeconds,
            Action<TimeSpan>? onRecovery = null)
        {
            var run = new NewRulesRun();
            var exit = run.Coordinator;
            (long Id, TimeSpan EndsAt)? recovery = null;
            foreach (var t in Ticks(fromSeconds, toSeconds))
            {
                if (recovery is { } r && t >= r.EndsAt)
                {
                    exit.RecoveryCompleted(r.Id, r.EndsAt);
                    recovery = null;
                }

                var observation = world(t);
                var before = exit.Phase;
                var watch = exit.ObserveWatch(observation, t);
                run.Add(t, watch, before);
                if (watch.Kind == SteamVrExitActionKind.BeginOvrRecovery)
                {
                    recovery = (watch.OperationId, t + recoveryDuration);
                    onRecovery?.Invoke(t);
                }

                before = exit.Phase;
                var poll = exit.OnLinkPoll(observation, t, exitHandlingEnabled: true);
                run.Add(t, poll.Latch, before);
                run.Add(t, poll.Arm, before);
            }

            return run;
        }

        private void Add(TimeSpan t, SteamVrExitDecision decision, SteamVrExitPhase before)
        {
            if (decision.Kind != SteamVrExitActionKind.None)
            {
                Decisions.Add(new ReplayDecision(t, decision.Kind, before));
            }
        }
    }

    /// <summary>
    /// v1.2.0-beta.1 rules with PreferPreventDashLaunch and RestartOvrServiceWhenSteamVrExits on: SyncSteamVrExitWatch
    /// at the start of every Meta Link poll, the awaiting-idle latch, and PollSteamVrExit. Only the exit logic is
    /// transcribed; auto-launch is irrelevant here because the latch returned before it.
    /// </summary>
    private sealed class LegacyRules(TimeSpan recoveryDuration)
    {
        private bool _watchEnabled;
        private bool _sawRunning;
        private bool _sawHealthy;
        private bool _restarting;
        private bool _awaiting;
        private int _gone;
        private int _idle;
        private TimeSpan _recoveryEndsAt;

        public List<(string Name, TimeSpan At)> Events { get; } = [];

        public void PollAuto(SteamVrRuntimeObservation o, TimeSpan t)
        {
            Complete(t);
            // SyncSteamVrExitWatch: PreventDash preferred + any SteamVR process.
            if (o.SteamVrHealthy || o.VrServerRunning || o.VrStartupRunning)
            {
                Arm(o.VrServerRunning || o.SteamVrHealthy, o, t);
            }

            if (o.MetaLinkStreaming && (o.SteamVrHealthy || o.VrServerRunning))
            {
                Arm(true, o, t);
            }

            if (!_awaiting)
            {
                return;
            }

            if (_restarting)
            {
                _idle = 0;
                return;
            }

            if (o.AnyRuntimeProcess)
            {
                Events.Add(("kill-respawn", t));
                _idle = 0;
                return;
            }

            if (o.MetaLinkStreaming)
            {
                _idle = 0;
                return;
            }

            if (++_idle < 3)
            {
                return;
            }

            _awaiting = false;
            Events.Add(("latch-cleared", t));
        }

        public void PollSteamVrExit(SteamVrRuntimeObservation o, TimeSpan t)
        {
            Complete(t);
            if (!_watchEnabled || _restarting)
            {
                return;
            }

            if (o.SteamVrHealthy || o.VrStartupRunning)
            {
                _sawRunning = true;
                _sawHealthy |= o.SteamVrHealthy;
                _gone = 0;
                return;
            }

            if (o.VrServerRunning)
            {
                Events.Add(("kill-compositorless", t));
                _sawRunning = true;
            }

            if (!_sawRunning)
            {
                return;
            }

            if (++_gone < 2)
            {
                return;
            }

            _restarting = true;
            _watchEnabled = false;
            _gone = 0;
            _sawRunning = false;
            _sawHealthy = false;
            _awaiting = true;
            _idle = 0;
            _recoveryEndsAt = t + recoveryDuration;
            Events.Add(("recovery", t));
        }

        private void Arm(bool sawRunning, SteamVrRuntimeObservation o, TimeSpan t)
        {
            if (sawRunning)
            {
                _sawRunning = true;
                _gone = 0;
                _sawHealthy |= o.SteamVrHealthy;
            }

            if (!_watchEnabled)
            {
                _watchEnabled = true;
                Events.Add((_restarting ? "armed-during-recovery" : "armed", t));
            }
        }

        private void Complete(TimeSpan t)
        {
            if (_restarting && t >= _recoveryEndsAt)
            {
                _restarting = false;
            }
        }
    }
}
