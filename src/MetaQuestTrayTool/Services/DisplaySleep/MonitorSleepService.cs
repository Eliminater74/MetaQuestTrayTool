using System.Diagnostics;
using System.Text;
using System.Windows.Threading;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.DisplaySleep;

/// <summary>
/// "PCVR Display Management" host. Feeds <see cref="MonitorSleepCoordinator"/> from the existing session watcher
/// (<see cref="LinkSessionWatchService"/>), power watcher (suspend / resume), Observe Only policy, settings page and
/// tray exit. Owns one one-shot <see cref="DispatcherTimer"/> armed only for the coordinator's next deadline: no
/// polling loop, no second session detector. The Windows layer is created the first time the feature is turned on.
/// Every call runs on the UI thread.
/// </summary>
public sealed class MonitorSleepService : IDisposable
{
    private const int HistoryLimit = 40;

    private readonly App _app;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Queue<string> _history = new();
    private readonly LazyPlatform _platform;
    private readonly MonitorSleepCoordinator _coordinator;
    private string _platformDetail = "not started (the feature has not been turned on in this run)";
    private bool _shutDown;

    public MonitorSleepService(App app)
    {
        _app = app;
        _timer = new DispatcherTimer(DispatcherPriority.Normal, app.Dispatcher);
        _timer.Tick += (_, _) => Run(c => c.Tick());
        _platform = new LazyPlatform(this);
        _coordinator = new MonitorSleepCoordinator(
            _platform,
            () => _clock.Elapsed,
            description => _app.Automation.Allows(AutomaticAction.DisplayPowerManagement, description),
            OnEvent);
    }

    public MonitorSleepState State => _coordinator.State;

    public string StatusText => _coordinator.Describe();

    public void Start() => ApplySettings();

    public void ApplySettings()
    {
        if (_shutDown)
        {
            return; // Never create the Windows layer again once exit cleanup ran.
        }

        var settings = _app.Settings.Current.DisplaySleep;
        if (settings.Enabled)
        {
            _platform.EnsureCreated();
        }

        Run(c => c.ApplySettings(settings));
    }

    public void NotifySessionConfirmed(PcvrSessionState state, long generation) =>
        Run(c => c.SessionConfirmed(MonitorSleepSession.From(state, generation)));

    public void NotifySessionEnded(string reason) => Run(c => c.SessionEnded(reason));

    public void NotifySystemSuspending() => Run(c => c.SystemSuspending());

    public void NotifySystemResumed() => Run(c => c.SystemResumed());

    /// <summary>Observe Only changed (or anything else that should be re-checked).</summary>
    public void Reevaluate(string reason) => Run(c => c.Reevaluate(reason));

    /// <summary>Tray exit: cancel, release the keep-awake request, wake displays the tray turned off.</summary>
    public string Shutdown()
    {
        if (_shutDown)
        {
            return "Monitor sleep: already stopped.";
        }

        _shutDown = true;
        _timer.Stop();
        var summary = _coordinator.Shutdown();
        SessionFlightRecorder.State("display-sleep", "Shutdown", summary, nameof(MonitorSleepService));
        _platform.Dispose();
        return summary;
    }

    public void Dispose() => Shutdown();

    /// <summary>Plain-text status for support bundles: settings, state and recent events. No input data.</summary>
    public string BuildDiagnostics()
    {
        var settings = _app.Settings.Current.DisplaySleep;
        var text = new StringBuilder();
        text.AppendLine("PCVR Display Management (automatic monitor sleep)");
        text.AppendLine($"Enabled: {settings.Enabled}");
        text.AppendLine($"Delay: {DisplaySleepSettings.DescribeSeconds(settings.DelaySeconds)}");
        text.AppendLine($"Return to sleep after inactivity: {settings.ReturnToSleepAfterInactivity} ({DisplaySleepSettings.DescribeSeconds(settings.InactivitySeconds)})");
        text.AppendLine($"Wake when the session ends: {settings.WakeWhenSessionEnds}");
        text.AppendLine($"Keep computer awake: {settings.KeepComputerAwake}");
        text.AppendLine($"Transports: Meta Air Link={settings.MetaAirLink}, Meta wired Link={settings.MetaWiredLink}, Steam Link={settings.SteamLink}");
        text.AppendLine($"State: {_coordinator.State} — {_coordinator.Describe()}");
        text.AppendLine($"Last display state reported by Windows: {_coordinator.LastDisplayState?.ToString() ?? "none yet"}");
        text.AppendLine($"Power-off requests this session: {_coordinator.RequestsThisSession}");
        text.AppendLine($"Keep-awake request held: {_platform.KeepAwakeHeld}");
        text.AppendLine($"Windows layer: {_platformDetail}");
        text.AppendLine("Recent events:");
        if (_history.Count == 0)
        {
            text.AppendLine("  (none)");
        }

        foreach (var line in _history)
        {
            text.AppendLine("  " + line);
        }

        return text.ToString().TrimEnd();
    }

    private void Run(Action<MonitorSleepCoordinator> action)
    {
        if (_shutDown)
        {
            return;
        }

        try
        {
            action(_coordinator);
        }
        catch (Exception ex)
        {
            // Never let display management disturb the session watcher or the UI thread.
            _app.Log.Warn("Automatic monitor sleep error: " + ex.Message);
        }

        Reschedule();
    }

    private void Reschedule()
    {
        _timer.Stop();
        if (_shutDown || _coordinator.NextDeadline is not { } due)
        {
            return;
        }

        var wait = due - _clock.Elapsed;
        _timer.Interval = wait > TimeSpan.FromMilliseconds(50) ? wait : TimeSpan.FromMilliseconds(50);
        _timer.Start();
    }

    private void OnEvent(MonitorSleepEvent e)
    {
        var line = $"{DateTime.Now:HH:mm:ss} {e.Kind}: {e.Message}";
        _history.Enqueue(line);
        while (_history.Count > HistoryLimit)
        {
            _history.Dequeue();
        }

        SessionFlightRecorder.State("display-sleep", e.Kind, e.Message, nameof(MonitorSleepService));
        if (e.Warning)
        {
            _app.Log.Warn("Monitor sleep: " + e.Message);
        }
        else
        {
            _app.Log.Info("Monitor sleep: " + e.Message);
        }
    }

    private void OnDisplayState(DisplayPowerState state) => Run(c => c.DisplayStateObserved(state));

    private void OnLockChanged(bool locked) => Run(c =>
    {
        if (locked)
        {
            c.WorkstationLocked();
        }
        else
        {
            c.WorkstationUnlocked();
        }
    });

    /// <summary>Creates the Windows layer on first use so a user who never turns the feature on gets no window or registrations.</summary>
    private sealed class LazyPlatform(MonitorSleepService owner) : IMonitorSleepPlatform, IDisposable
    {
        private WindowsMonitorSleepPlatform? _inner;

        public bool CanObserveDisplayState => _inner?.CanObserveDisplayState == true;

        public bool KeepAwakeHeld => _inner?.KeepAwakeHeld == true;

        public void EnsureCreated()
        {
            if (_inner is not null)
            {
                return;
            }

            _inner = WindowsMonitorSleepPlatform.Create(owner.OnDisplayState, owner.OnLockChanged, out var detail);
            owner._platformDetail = detail;
            SessionFlightRecorder.State("display-sleep", "PlatformCreated", detail, nameof(MonitorSleepService));
            if (detail != "ready")
            {
                owner._app.Log.Warn("Monitor sleep: Windows layer partly unavailable — " + detail + ".");
            }
        }

        public PlatformResult RequestDisplaysOff() =>
            _inner?.RequestDisplaysOff() ?? PlatformResult.Fail("the Windows layer was not created");

        public PlatformResult RequestDisplaysOn() =>
            _inner?.RequestDisplaysOn() ?? PlatformResult.Fail("the Windows layer was not created");

        public TimeSpan? GetUserIdleTime() => _inner?.GetUserIdleTime();

        public PlatformResult AcquireKeepAwake(string reason) =>
            _inner?.AcquireKeepAwake(reason) ?? PlatformResult.Fail("the Windows layer was not created");

        public void ReleaseKeepAwake() => _inner?.ReleaseKeepAwake();

        public void Dispose()
        {
            _inner?.Dispose();
            _inner = null;
        }
    }
}
