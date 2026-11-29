using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.DisplaySleep;

public enum MonitorSleepState
{
    /// <summary>The feature is off.</summary>
    Disabled,

    /// <summary>On, but no confirmed PCVR session.</summary>
    WaitingForSession,

    /// <summary>A confirmed session whose transport is not selected, or whose transport is uncertain.</summary>
    SessionNotSelected,

    /// <summary>A selected session is confirmed; the delay is counting down.</summary>
    DelayPending,

    /// <summary>The power-off request was issued; waiting for Windows to report the displays off.</summary>
    SleepRequested,

    /// <summary>Windows reported the displays off (or, without display notifications, the request was issued).</summary>
    DisplaysOff,

    /// <summary>Desktop input woke the displays; they stay on, or go back to sleep after the inactivity interval.</summary>
    DesktopActive,

    /// <summary>The displays did not go off, or came back on without desktop input. No more requests this session.</summary>
    KeptOnByAnotherApp,

    /// <summary>The workstation is locked or the PC is suspending.</summary>
    Suspended,

    /// <summary>Troubleshooting Mode — Observe Only prevented the request.</summary>
    ObserveOnly,

    /// <summary>A Windows call failed. No more requests this session.</summary>
    Failed
}

/// <summary>Windows console display state from GUID_CONSOLE_DISPLAY_STATE.</summary>
public enum DisplayPowerState
{
    Off = 0,
    On = 1,
    Dimmed = 2
}

/// <summary>Streaming transports the feature can be limited to. Only transports with a confirmed-session signal are offered.</summary>
public enum MonitorSleepTransport
{
    None,
    MetaAirLink,
    MetaWiredLink,

    /// <summary>Meta Link confirmed, but USB versus Air Link not determined.</summary>
    MetaLinkUnknownTransport,
    SteamLink,

    /// <summary>Detected only from its running Streamer process, which is not proof of a stream. Never eligible.</summary>
    VirtualDesktop,

    /// <summary>SteamVR without Steam Link, Meta or Virtual Desktop evidence, or an unknown provider. Never eligible.</summary>
    Unconfirmed
}

/// <summary>A confirmed PCVR session as the monitor-sleep feature sees it.</summary>
public sealed record MonitorSleepSession(long Generation, MonitorSleepTransport Transport, string Description)
{
    /// <summary>Maps the session watcher's classification; anything not proven stays <see cref="MonitorSleepTransport.Unconfirmed"/>.</summary>
    public static MonitorSleepSession From(PcvrSessionState state, long generation)
    {
        var transport = !state.Live
            ? MonitorSleepTransport.None
            : state.Provider switch
            {
                PcvrStreamingProvider.MetaLink => state.Transport switch
                {
                    PcvrTransport.Wireless => MonitorSleepTransport.MetaAirLink,
                    PcvrTransport.Usb => MonitorSleepTransport.MetaWiredLink,
                    _ => MonitorSleepTransport.MetaLinkUnknownTransport
                },
                PcvrStreamingProvider.SteamLink => MonitorSleepTransport.SteamLink,
                PcvrStreamingProvider.VirtualDesktop => MonitorSleepTransport.VirtualDesktop,
                _ => MonitorSleepTransport.Unconfirmed
            };
        return new MonitorSleepSession(generation, transport, state.Describe());
    }
}

public readonly record struct PlatformResult(bool Succeeded, string Detail)
{
    public static PlatformResult Ok(string detail = "") => new(true, detail);
    public static PlatformResult Fail(string detail) => new(false, detail);
}

/// <summary>Windows calls behind the feature. Implementations must not block; tests use a fake.</summary>
public interface IMonitorSleepPlatform
{
    /// <summary>True when Windows reports display on/off changes to the tray (GUID_CONSOLE_DISPLAY_STATE).</summary>
    bool CanObserveDisplayState { get; }

    PlatformResult RequestDisplaysOff();
    PlatformResult RequestDisplaysOn();

    /// <summary>Time since the last keyboard or mouse input to the session (any source), or null if unavailable.</summary>
    TimeSpan? GetUserIdleTime();

    bool KeepAwakeHeld { get; }
    PlatformResult AcquireKeepAwake(string reason);
    void ReleaseKeepAwake();
}

public sealed record MonitorSleepEvent(string Kind, string Message, bool Warning = false);

/// <summary>
/// Decides when to ask Windows to turn the physical monitors off during a confirmed PCVR session, and when not to.
/// Single-threaded: every call comes from the UI thread. Holds no timers; the host schedules <see cref="Tick"/> for
/// <see cref="NextDeadline"/>. All time is a monotonic <see cref="TimeSpan"/> from the injected clock.
/// <para>
/// Rules: only a confirmed session of a selected transport counts; a pending request is cancelled whenever the session,
/// lock, suspend or settings state no longer allows it; desktop input that wakes the displays is respected (no immediate
/// re-sleep); displays that come back on without desktop input mean another program wants them on, so the tray stops
/// for that session; a request that Windows does not confirm is reported as unconfirmed, never as done.
/// </para>
/// </summary>
public sealed class MonitorSleepCoordinator
{
    /// <summary>How long Windows has to report the displays off after a request before it counts as not effective.</summary>
    public static readonly TimeSpan VerifyTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Input this close to the power-off request is treated as part of the same moment, not as a wake.</summary>
    public static readonly TimeSpan InputMargin = TimeSpan.FromSeconds(1);

    /// <summary>Upper bound on power-off requests in one session (each needs desktop input and idle time in between).</summary>
    public const int MaxRequestsPerSession = 50;

    /// <summary>
    /// When the delay ends while the desktop is in use, the request waits until there has been no keyboard or mouse
    /// input for this long, so a user still at the desk is not interrupted. Not applied to "Immediately".
    /// </summary>
    public static readonly TimeSpan DesktopUseGuard = TimeSpan.FromSeconds(10);

    private const string ObserveOnlyOffDescription = "turn the PC monitors off during the PCVR session";
    private const string ObserveOnlyAwakeDescription = "keep the PC awake during the PCVR session";

    private enum DeadlineKind
    {
        None,
        Delay,
        Verify,
        Inactivity
    }

    private readonly IMonitorSleepPlatform _platform;
    private readonly Func<TimeSpan> _now;
    private readonly Func<string, bool> _allows;
    private readonly Action<MonitorSleepEvent> _log;

    private DisplaySleepSettings _settings = new();
    private MonitorSleepSession? _session;
    private DeadlineKind _deadlineKind;
    private TimeSpan? _deadline;
    private TimeSpan? _wakeVerifyDeadline;
    private TimeSpan? _offRequestedAt;
    private bool _offObserved;
    private bool _turnedOffThisSession;
    private bool _locked;
    private bool _suspended;
    private int _requestsThisSession;
    private DisplayPowerState? _lastDisplayState;
    private bool _postponedForInput;
    private string _detail = string.Empty;

    public MonitorSleepCoordinator(
        IMonitorSleepPlatform platform,
        Func<TimeSpan> now,
        Func<string, bool> allows,
        Action<MonitorSleepEvent> log)
    {
        _platform = platform;
        _now = now;
        _allows = allows;
        _log = log;
    }

    public MonitorSleepState State { get; private set; } = MonitorSleepState.Disabled;

    public MonitorSleepSession? Session => _session;

    public DisplayPowerState? LastDisplayState => _lastDisplayState;

    public int RequestsThisSession => _requestsThisSession;

    /// <summary>The earliest time <see cref="Tick"/> has work to do, or null.</summary>
    public TimeSpan? NextDeadline => (_deadline, _wakeVerifyDeadline) switch
    {
        ({ } a, { } b) => a < b ? a : b,
        ({ } a, null) => a,
        (null, { } b) => b,
        _ => null
    };

    public static bool IsEligible(MonitorSleepTransport transport, DisplaySleepSettings settings) => transport switch
    {
        MonitorSleepTransport.MetaAirLink => settings.MetaAirLink,
        MonitorSleepTransport.MetaWiredLink => settings.MetaWiredLink,
        // Confirmed Meta Link of unknown transport: allowed only when both Meta transports are selected.
        MonitorSleepTransport.MetaLinkUnknownTransport => settings.MetaAirLink && settings.MetaWiredLink,
        MonitorSleepTransport.SteamLink => settings.SteamLink,
        _ => false
    };

    public string Describe()
    {
        var now = _now();
        var session = _session?.Description ?? "no session";
        return State switch
        {
            MonitorSleepState.Disabled => "Off.",
            MonitorSleepState.WaitingForSession => "Waiting for a confirmed PCVR session of a selected type.",
            MonitorSleepState.SessionNotSelected => $"{session}: not selected (or its connection type is uncertain), so the monitors stay on.",
            MonitorSleepState.DelayPending when _deadline is { } due =>
                $"{session}: monitors turn off in {Math.Max(0, (int)Math.Ceiling((due - now).TotalSeconds))} s.",
            MonitorSleepState.SleepRequested => $"{session}: power-off requested; waiting for Windows to report the displays off.",
            MonitorSleepState.DisplaysOff => _offObserved
                ? $"{session}: Windows reports the displays off."
                : $"{session}: power-off requested. Windows does not report display state here, so it is not confirmed.",
            MonitorSleepState.DesktopActive => _deadlineKind == DeadlineKind.Inactivity && _deadline is { } idleDue
                ? $"{session}: desktop in use; monitors turn off again after {DisplaySleepSettings.DescribeSeconds(_settings.InactivitySeconds)} without input (next check in {Math.Max(0, (int)Math.Ceiling((idleDue - now).TotalSeconds))} s)."
                : $"{session}: desktop in use; the monitors stay on for the rest of this session.",
            MonitorSleepState.KeptOnByAnotherApp => $"{session}: {_detail}",
            MonitorSleepState.Suspended => _locked ? "Workstation locked; nothing pending." : "PC suspending; nothing pending.",
            MonitorSleepState.ObserveOnly => $"{session}: Observe Only is on, so the monitors were left on.",
            MonitorSleepState.Failed => $"{session}: {_detail}",
            _ => State.ToString()
        };
    }

    public void ApplySettings(DisplaySleepSettings settings)
    {
        var wasEnabled = _settings.Enabled;
        var next = settings.Clone();
        next.Normalize();
        _settings = next;

        if (!_settings.Enabled)
        {
            if (wasEnabled)
            {
                Emit("disabled", "Automatic monitor sleep turned off; nothing pending.");
            }

            ClearDeadline();
            ReleaseKeepAwake("feature turned off");
            State = MonitorSleepState.Disabled;
            return;
        }

        if (!wasEnabled)
        {
            Emit("enabled", $"Automatic monitor sleep turned on (delay {DisplaySleepSettings.DescribeSeconds(_settings.DelaySeconds)}; "
                            + $"transports: {DescribeSelected(_settings)}).");
        }

        Reevaluate("settings changed");
    }

    /// <summary>Re-check after settings or Observe Only changed. Never restarts a sleep that already happened.</summary>
    public void Reevaluate(string reason)
    {
        if (!_settings.Enabled)
        {
            State = MonitorSleepState.Disabled;
            return;
        }

        if (_session is null)
        {
            ClearDeadline();
            ReleaseKeepAwake("no confirmed session");
            State = MonitorSleepState.WaitingForSession;
            return;
        }

        if (!IsEligible(_session.Transport, _settings))
        {
            EnterNotSelected();
            return;
        }

        EnsureKeepAwake();
        if (_locked || _suspended)
        {
            ClearDeadline();
            State = MonitorSleepState.Suspended;
            return;
        }

        switch (State)
        {
            case MonitorSleepState.Disabled:
            case MonitorSleepState.WaitingForSession:
            case MonitorSleepState.SessionNotSelected:
            case MonitorSleepState.ObserveOnly:
            case MonitorSleepState.Suspended:
                StartDelay(reason);
                break;
            case MonitorSleepState.DelayPending:
                // A new delay value applies from now.
                StartDelay(reason);
                break;
            case MonitorSleepState.DesktopActive:
                ScheduleInactivity();
                break;
            // SleepRequested, DisplaysOff, KeptOnByAnotherApp and Failed keep their state.
        }
    }

    /// <summary>The session watcher confirmed a PCVR session (connect, confirmation or provider handoff).</summary>
    public void SessionConfirmed(MonitorSleepSession session)
    {
        if (_session is { } current && current.Generation == session.Generation && current.Transport == session.Transport)
        {
            return; // Duplicate event for the same session.
        }

        var previous = _session;
        _session = session;
        var newGeneration = previous is null || previous.Generation != session.Generation;
        var displaysOffByTray = DisplaysOffByTray;
        if (newGeneration)
        {
            _requestsThisSession = 0;
            _turnedOffThisSession = false;
        }

        if (!_settings.Enabled)
        {
            State = MonitorSleepState.Disabled;
            return;
        }

        if (!IsEligible(session.Transport, _settings))
        {
            Emit("not-selected", session.Transport is MonitorSleepTransport.VirtualDesktop or MonitorSleepTransport.Unconfirmed
                ? $"{session.Description} (session #{session.Generation}) is not a confirmed stream the tray can rely on; the monitors stay on."
                : $"{session.Description} (session #{session.Generation}) is not selected for automatic monitor sleep (or its connection type is uncertain); the monitors stay on.");
            if (displaysOffByTray)
            {
                RequestWake("the session changed to a type that is not selected");
            }

            EnterNotSelected();
            return;
        }

        Emit("session", newGeneration
            ? $"Confirmed {session.Description} (session #{session.Generation})."
            : $"Session #{session.Generation} changed to {session.Description}.");
        EnsureKeepAwake();

        if (!newGeneration && State is MonitorSleepState.SleepRequested or MonitorSleepState.DisplaysOff
                or MonitorSleepState.DesktopActive or MonitorSleepState.KeptOnByAnotherApp or MonitorSleepState.Failed)
        {
            return; // Same session, still selected: keep what already happened.
        }

        if (displaysOffByTray && State is MonitorSleepState.DisplaysOff)
        {
            // Provider handoff (new session number) while the tray's power-off is still in effect: stay asleep
            // instead of restarting the countdown; the next desktop input is handled as usual.
            _turnedOffThisSession = true;
            _offObserved = true;
            _offRequestedAt = _now();
            return;
        }

        if (_locked || _suspended)
        {
            ClearDeadline();
            State = MonitorSleepState.Suspended;
            return;
        }

        StartDelay("session confirmed");
    }

    /// <summary>The confirmed session ended (or became unconfirmed).</summary>
    public void SessionEnded(string reason)
    {
        if (_session is null)
        {
            return;
        }

        var ended = _session;
        var hadPending = _deadlineKind != DeadlineKind.None;
        ClearDeadline();
        Emit("session-ended", $"{ended.Description} ended (session #{ended.Generation}){(hadPending ? "; pending monitor sleep cancelled" : string.Empty)}.");
        ReleaseKeepAwake("session ended");
        if (_settings.Enabled && _settings.WakeWhenSessionEnds && DisplaysOffByTray)
        {
            RequestWake("the PCVR session ended");
        }

        _session = null;
        _turnedOffThisSession = false;
        _requestsThisSession = 0;
        _offObserved = false;
        _offRequestedAt = null;
        State = _settings.Enabled ? MonitorSleepState.WaitingForSession : MonitorSleepState.Disabled;
    }

    /// <summary>Windows reported the console display state (also sent once at registration).</summary>
    public void DisplayStateObserved(DisplayPowerState state)
    {
        var previous = _lastDisplayState;
        _lastDisplayState = state;
        var now = _now();

        if (state == DisplayPowerState.On && _wakeVerifyDeadline is not null)
        {
            _wakeVerifyDeadline = null;
            Emit("wake-observed", "Windows reports the displays on after the wake request.");
        }

        if (state == DisplayPowerState.Dimmed || previous == state)
        {
            return;
        }

        if (state == DisplayPowerState.Off)
        {
            if (State == MonitorSleepState.SleepRequested)
            {
                _offObserved = true;
                ClearDeadline();
                State = MonitorSleepState.DisplaysOff;
                Emit("off-observed", "Windows reports the displays off.");
            }
            else if (State == MonitorSleepState.DesktopActive)
            {
                // Windows' own display timeout (or the user) turned them off: same as asleep, not a new request.
                _offObserved = true;
                _offRequestedAt = now;
                ClearDeadline();
                State = MonitorSleepState.DisplaysOff;
            }

            return;
        }

        // On.
        if (State != MonitorSleepState.DisplaysOff || !_offObserved || _offRequestedAt is not { } offAt)
        {
            return;
        }

        var idle = _platform.GetUserIdleTime();
        var sinceOff = now - offAt;
        var desktopInput = idle is null || idle.Value + InputMargin < sinceOff;
        if (!desktopInput)
        {
            _detail = "the displays turned back on without keyboard or mouse input, so another program or the display "
                      + "driver wants them on. The tray will not turn them off again this session.";
            State = MonitorSleepState.KeptOnByAnotherApp;
            ClearDeadline();
            Emit("kept-on", "The displays turned back on without desktop input (another program or the driver); "
                            + "not turning them off again this session.", Warning: true);
            return;
        }

        State = MonitorSleepState.DesktopActive;
        _offObserved = false;
        if (_settings.ReturnToSleepAfterInactivity && idle is not null)
        {
            ScheduleInactivity();
            Emit("desktop-input", $"Desktop input woke the displays; they turn off again after "
                                  + $"{DisplaySleepSettings.DescribeSeconds(_settings.InactivitySeconds)} without input.");
        }
        else
        {
            ClearDeadline();
            Emit("desktop-input", "Desktop input woke the displays; they stay on for the rest of this session.");
        }
    }

    public void WorkstationLocked()
    {
        _locked = true;
        if (_session is null || !_settings.Enabled)
        {
            return;
        }

        var hadPending = _deadlineKind is DeadlineKind.Delay or DeadlineKind.Inactivity;
        ClearDeadline();
        if (State is MonitorSleepState.DelayPending or MonitorSleepState.DesktopActive or MonitorSleepState.SleepRequested)
        {
            State = MonitorSleepState.Suspended;
        }

        if (hadPending)
        {
            Emit("locked", "Workstation locked; pending monitor sleep cancelled.");
        }
    }

    public void WorkstationUnlocked()
    {
        _locked = false;
        ResumeAsDesktopActive("Workstation unlocked");
    }

    public void SystemSuspending()
    {
        _suspended = true;
        ClearDeadline();
        _wakeVerifyDeadline = null;
        ReleaseKeepAwake("PC suspending");
        if (_session is not null && _settings.Enabled)
        {
            State = MonitorSleepState.Suspended;
        }
    }

    public void SystemResumed()
    {
        _suspended = false;
        ResumeAsDesktopActive("PC resumed");
    }

    /// <summary>Runs the work due at <see cref="NextDeadline"/>. Safe to call early or repeatedly.</summary>
    public void Tick()
    {
        var now = _now();
        if (_wakeVerifyDeadline is { } wakeDue && now >= wakeDue)
        {
            _wakeVerifyDeadline = null;
            Emit("wake-unconfirmed", "Windows did not report the displays on after the wake request; move the mouse or press a key to wake them.", Warning: true);
        }

        if (_deadline is not { } due || now < due)
        {
            return;
        }

        var kind = _deadlineKind;
        ClearDeadline();
        switch (kind)
        {
            case DeadlineKind.Delay when State == MonitorSleepState.DelayPending:
                if (!CanRequestNow())
                {
                    Reevaluate("delay elapsed");
                    break;
                }

                if (_settings.DelaySeconds > 0 && _platform.GetUserIdleTime() is { } recentIdle && recentIdle < DesktopUseGuard)
                {
                    SetDeadline(DeadlineKind.Delay, now + (DesktopUseGuard - recentIdle));
                    if (!_postponedForInput)
                    {
                        _postponedForInput = true;
                        Emit("postponed", $"The desktop is in use; monitor sleep waits for {DesktopUseGuard.TotalSeconds:0} s without keyboard or mouse input.");
                    }

                    break;
                }

                RequestOff("delay elapsed");
                break;

            case DeadlineKind.Verify when State == MonitorSleepState.SleepRequested && !_offObserved:
                _detail = $"Windows did not report the displays off within {VerifyTimeout.TotalSeconds:0} s; another program or "
                          + "the display driver may be keeping them on. The tray will not try again this session.";
                State = MonitorSleepState.KeptOnByAnotherApp;
                Emit("off-unconfirmed", "Power-off requested, but Windows did not report the displays off; not retrying this session.", Warning: true);
                break;

            case DeadlineKind.Inactivity when State == MonitorSleepState.DesktopActive:
                var idle = _platform.GetUserIdleTime();
                if (idle is null)
                {
                    break;
                }

                var inactivity = TimeSpan.FromSeconds(_settings.InactivitySeconds);
                if (idle.Value >= inactivity)
                {
                    if (CanRequestNow())
                    {
                        Emit("inactivity", $"No desktop input for {DisplaySleepSettings.DescribeSeconds(_settings.InactivitySeconds)}; turning the displays off again.");
                        RequestOff("desktop inactivity");
                    }
                }
                else
                {
                    SetDeadline(DeadlineKind.Inactivity, now + (inactivity - idle.Value));
                }

                break;
        }
    }

    /// <summary>Tray exit: cancel everything, release the tray's power request, wake displays the tray turned off.</summary>
    public string Shutdown()
    {
        var parts = new List<string>();
        if (_deadlineKind != DeadlineKind.None)
        {
            parts.Add("pending monitor sleep cancelled");
        }

        ClearDeadline();
        _wakeVerifyDeadline = null;
        if (_platform.KeepAwakeHeld)
        {
            ReleaseKeepAwake("tray exit");
            parts.Add("keep-awake request released");
        }

        if (_settings.Enabled && _settings.WakeWhenSessionEnds && DisplaysOffByTray)
        {
            var wake = _platform.RequestDisplaysOn();
            parts.Add(wake.Succeeded ? "display wake requested" : "display wake request failed: " + wake.Detail);
        }

        _session = null;
        State = MonitorSleepState.Disabled;
        return parts.Count == 0
            ? "Monitor sleep: nothing to restore."
            : "Monitor sleep: " + string.Join("; ", parts) + ".";
    }

    /// <summary>The tray's power-off request is (as far as can be told) still in effect.</summary>
    private bool DisplaysOffByTray =>
        _turnedOffThisSession
        && (_lastDisplayState == DisplayPowerState.Off
            || (!_platform.CanObserveDisplayState && State == MonitorSleepState.DisplaysOff));

    private bool CanRequestNow() =>
        _settings.Enabled && _session is { } session && IsEligible(session.Transport, _settings) && !_locked && !_suspended;

    private void StartDelay(string reason)
    {
        _postponedForInput = false;
        if (_settings.DelaySeconds <= 0)
        {
            ClearDeadline();
            State = MonitorSleepState.DelayPending;
            RequestOff(reason + "; no delay");
            return;
        }

        SetDeadline(DeadlineKind.Delay, _now() + TimeSpan.FromSeconds(_settings.DelaySeconds));
        State = MonitorSleepState.DelayPending;
        Emit("scheduled", $"Monitor sleep scheduled in {DisplaySleepSettings.DescribeSeconds(_settings.DelaySeconds)} ({_session?.Description}, {reason}).");
    }

    private void RequestOff(string trigger)
    {
        if (!_allows(ObserveOnlyOffDescription))
        {
            ClearDeadline();
            State = MonitorSleepState.ObserveOnly;
            return;
        }

        if (_requestsThisSession >= MaxRequestsPerSession)
        {
            ClearDeadline();
            _detail = $"the tray already requested monitor sleep {MaxRequestsPerSession} times this session and stops here.";
            State = MonitorSleepState.KeptOnByAnotherApp;
            Emit("limit", $"Monitor sleep limit of {MaxRequestsPerSession} requests reached this session; not requesting again.", Warning: true);
            return;
        }

        var result = _platform.RequestDisplaysOff();
        if (!result.Succeeded)
        {
            ClearDeadline();
            _detail = "Windows refused the monitor power-off request (" + result.Detail + "). The tray will not try again this session.";
            State = MonitorSleepState.Failed;
            Emit("failed", "Monitor power-off request failed: " + result.Detail, Warning: true);
            return;
        }

        _requestsThisSession++;
        _turnedOffThisSession = true;
        _offRequestedAt = _now();
        _offObserved = false;
        if (_platform.CanObserveDisplayState && _lastDisplayState == DisplayPowerState.Off)
        {
            // Already off (for example Windows' own display timeout): no new report will come.
            ClearDeadline();
            _offObserved = true;
            State = MonitorSleepState.DisplaysOff;
            Emit("requested", $"Monitor power-off requested ({trigger}); Windows already reports the displays off.");
            return;
        }

        if (_platform.CanObserveDisplayState)
        {
            State = MonitorSleepState.SleepRequested;
            SetDeadline(DeadlineKind.Verify, _offRequestedAt.Value + VerifyTimeout);
            Emit("requested", $"Monitor power-off requested ({trigger}); waiting for Windows to report the displays off.");
        }
        else
        {
            ClearDeadline();
            State = MonitorSleepState.DisplaysOff;
            _lastDisplayState = null;
            Emit("requested", $"Monitor power-off requested ({trigger}). Windows display-state reports are unavailable, so the result is not confirmed.");
        }
    }

    private void RequestWake(string reason)
    {
        var result = _platform.RequestDisplaysOn();
        if (!result.Succeeded)
        {
            Emit("wake-failed", $"Display wake request failed ({reason}): {result.Detail}. Move the mouse or press a key.", Warning: true);
            return;
        }

        if (_platform.CanObserveDisplayState)
        {
            _wakeVerifyDeadline = _now() + VerifyTimeout;
            Emit("wake-requested", $"Display wake requested ({reason}); waiting for Windows to report the displays on.");
        }
        else
        {
            Emit("wake-requested", $"Display wake requested ({reason}); not confirmed (no display-state reports).");
        }
    }

    private void ResumeAsDesktopActive(string reason)
    {
        if (_session is null || !_settings.Enabled || _locked || _suspended)
        {
            return;
        }

        if (!IsEligible(_session.Transport, _settings))
        {
            EnterNotSelected();
            return;
        }

        EnsureKeepAwake();
        if (State is MonitorSleepState.KeptOnByAnotherApp or MonitorSleepState.Failed or MonitorSleepState.ObserveOnly)
        {
            return;
        }

        // Someone is at the desk: treat it like desktop input rather than sleeping right away.
        State = MonitorSleepState.DesktopActive;
        _offObserved = false;
        ScheduleInactivity();
        Emit("resumed", $"{reason}; treating it as desktop use.");
    }

    private void ScheduleInactivity()
    {
        if (!_settings.ReturnToSleepAfterInactivity)
        {
            ClearDeadline();
            return;
        }

        var idle = _platform.GetUserIdleTime();
        if (idle is null)
        {
            ClearDeadline();
            return;
        }

        var inactivity = TimeSpan.FromSeconds(_settings.InactivitySeconds);
        var remaining = inactivity > idle.Value ? inactivity - idle.Value : TimeSpan.Zero;
        SetDeadline(DeadlineKind.Inactivity, _now() + remaining);
    }

    private void EnterNotSelected()
    {
        ClearDeadline();
        ReleaseKeepAwake("session not selected");
        State = MonitorSleepState.SessionNotSelected;
    }

    private void EnsureKeepAwake()
    {
        if (!_settings.KeepComputerAwake)
        {
            ReleaseKeepAwake("keep-awake option is off");
            return;
        }

        if (_platform.KeepAwakeHeld || !_allows(ObserveOnlyAwakeDescription))
        {
            return;
        }

        var result = _platform.AcquireKeepAwake("Meta Quest Tray Tool: PCVR session active");
        Emit(result.Succeeded ? "awake-acquired" : "awake-failed",
            result.Succeeded
                ? "Keep-awake request acquired (system required, not display required)."
                : "Keep-awake request failed: " + result.Detail,
            Warning: !result.Succeeded);
    }

    private void ReleaseKeepAwake(string reason)
    {
        if (!_platform.KeepAwakeHeld)
        {
            return;
        }

        _platform.ReleaseKeepAwake();
        Emit("awake-released", $"Keep-awake request released ({reason}).");
    }

    private void SetDeadline(DeadlineKind kind, TimeSpan at)
    {
        _deadlineKind = kind;
        _deadline = at;
    }

    private void ClearDeadline()
    {
        _deadlineKind = DeadlineKind.None;
        _deadline = null;
    }

    private void Emit(string kind, string message, bool Warning = false) =>
        _log(new MonitorSleepEvent(kind, message, Warning));

    private static string DescribeSelected(DisplaySleepSettings settings)
    {
        var names = new List<string>();
        if (settings.MetaAirLink) names.Add("Meta Air Link");
        if (settings.MetaWiredLink) names.Add("Meta wired Link");
        if (settings.SteamLink) names.Add("Steam Link");
        return names.Count == 0 ? "none selected" : string.Join(", ", names);
    }
}
