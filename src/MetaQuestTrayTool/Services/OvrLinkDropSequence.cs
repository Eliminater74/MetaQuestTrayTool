namespace MetaQuestTrayTool.Services;

/// <summary>The OVRService operations the link-drop recovery needs. Production: <see cref="OculusRuntimeService"/>.</summary>
public interface IOvrServiceControl
{
    /// <summary>Re-reads the service state.</summary>
    bool IsRunning();

    string Stop(TimeSpan wait);

    string Start(TimeSpan wait);
}

public enum OvrLinkDropOutcome
{
    Completed,
    AlreadyStopped,
    StopFailed,
    StartFailed,
    CancelledBeforeStop,
    CancelledDuringHoldRestored,
    CancelledDuringHoldRestoreFailed,
    Busy,
    NotInstalled
}

public sealed record OvrLinkDropResult(
    OvrLinkDropOutcome Outcome,
    string Summary,
    TimeSpan StopDuration = default,
    TimeSpan HoldDuration = default,
    TimeSpan StartDuration = default)
{
    /// <summary>True when the recovery stopped OVRService and could not start it again.</summary>
    public bool LeftServiceStopped =>
        Outcome is OvrLinkDropOutcome.StartFailed or OvrLinkDropOutcome.CancelledDuringHoldRestoreFailed;
}

/// <summary>
/// Stop OVRService, hold it down so Air Link / wired Link drops to Quest Home, then start it again.
/// Ownership rules:
/// - a service that was already stopped is left stopped (the recovery never starts a service it did not stop);
/// - a stop that does not take effect ends the recovery with the service still running;
/// - cancellation before the stop changes nothing; cancellation during the hold (tray exiting) restores the service
///   with a bounded wait instead of abandoning it stopped;
/// - cancellation is ignored once the start has begun.
/// The hold waits on the cancellation handle, so an exit does not wait out the remaining seconds.
/// </summary>
public static class OvrLinkDropSequence
{
    public static readonly TimeSpan MinimumHold = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan StopWait = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan StartWait = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan RestoreWait = TimeSpan.FromSeconds(15);

    /// <param name="service">Service control.</param>
    /// <param name="hold">How long to keep the service stopped (at least <see cref="MinimumHold"/>).</param>
    /// <param name="cancellationToken">Cancelled when the tray exits.</param>
    /// <param name="elapsed">Monotonic clock.</param>
    /// <param name="wait">Waits up to the given time; returns early when the token is cancelled.</param>
    public static OvrLinkDropResult Run(
        IOvrServiceControl service,
        TimeSpan hold,
        CancellationToken cancellationToken,
        Func<TimeSpan> elapsed,
        Action<TimeSpan, CancellationToken> wait)
    {
        if (hold < MinimumHold)
        {
            hold = MinimumHold;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return new(OvrLinkDropOutcome.CancelledBeforeStop, "Recovery cancelled before OVRService was stopped; nothing changed.");
        }

        if (!service.IsRunning())
        {
            return new(OvrLinkDropOutcome.AlreadyStopped,
                $"{OculusRuntimeService.ServiceName} was already stopped; the recovery leaves it stopped.");
        }

        var stopStarted = elapsed();
        var stop = service.Stop(StopWait);
        var stopDuration = elapsed() - stopStarted;
        if (service.IsRunning())
        {
            return new(OvrLinkDropOutcome.StopFailed,
                $"{OculusRuntimeService.ServiceName} did not stop ({stop}); it is still running and Link was not dropped.",
                stopDuration);
        }

        var holdStarted = elapsed();
        wait(hold, cancellationToken);
        var holdDuration = elapsed() - holdStarted;
        if (cancellationToken.IsCancellationRequested)
        {
            var restoreStarted = elapsed();
            var restore = service.Start(RestoreWait);
            var restoreDuration = elapsed() - restoreStarted;
            return service.IsRunning()
                ? new(OvrLinkDropOutcome.CancelledDuringHoldRestored,
                    $"Recovery cancelled after {holdDuration.TotalSeconds:0.0}s of the hold (tray exiting); started "
                    + $"{OculusRuntimeService.ServiceName} again. {restore}",
                    stopDuration, holdDuration, restoreDuration)
                : new(OvrLinkDropOutcome.CancelledDuringHoldRestoreFailed,
                    $"Recovery cancelled during the hold and {OculusRuntimeService.ServiceName} did not start again ({restore}). "
                    + "It is stopped: start it from the tray (Oculus Service → Start) or Windows Services.",
                    stopDuration, holdDuration, restoreDuration);
        }

        if (service.IsRunning())
        {
            // Someone (the user, Windows, Meta's updater) started it during the hold: leave it as they chose.
            return new(OvrLinkDropOutcome.Completed,
                $"Stopped {OculusRuntimeService.ServiceName} in {stopDuration.TotalSeconds:0.0}s; it was started by something "
                + "else during the hold, so the recovery did not start it again.",
                stopDuration, holdDuration);
        }

        var startStarted = elapsed();
        var start = service.Start(StartWait);
        var startDuration = elapsed() - startStarted;
        if (!service.IsRunning())
        {
            return new(OvrLinkDropOutcome.StartFailed,
                $"{OculusRuntimeService.ServiceName} did not start again after the hold ({start}). It is stopped: start it "
                + "from the tray (Oculus Service → Start) or Windows Services.",
                stopDuration, holdDuration, startDuration);
        }

        return new(OvrLinkDropOutcome.Completed,
            $"Stopped {OculusRuntimeService.ServiceName} in {stopDuration.TotalSeconds:0.0}s, held it {holdDuration.TotalSeconds:0.0}s "
            + $"so Link could drop to Quest Home, started it in {startDuration.TotalSeconds:0.0}s.",
            stopDuration, holdDuration, startDuration);
    }
}
