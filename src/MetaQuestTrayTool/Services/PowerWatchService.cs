using System.Windows.Threading;
using Microsoft.Win32;

namespace MetaQuestTrayTool.Services;

public sealed class PowerWatchService : IDisposable
{
    private readonly App _app;
    private readonly DispatcherTimer _timer;
    private bool? _wasRunning;
    private volatile bool _vrPlanActive;
    private PowerPlanService.UsbSelectiveSuspendState? _usbSuspendBaseline;

    public PowerWatchService(App app)
    {
        _app = app;
        _timer = new DispatcherTimer
        {
            Interval = IdleCadence.Quiet
        };
        _timer.Tick += (_, _) => Poll();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public void Start()
    {
        SyncTimer();
    }

    internal bool OwnsAutomaticPowerSettings => _vrPlanActive;

    public void Dispose()
    {
        _timer.Stop();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        if (_vrPlanActive)
        {
            Restore("Power watcher stopped — restoring desktop power state.");
        }
    }

    /// <summary>Start/stop the poll timer from settings changes (wake resume still uses SystemEvents).</summary>
    public void SyncTimer()
    {
        var settings = _app.Settings.Current.Power;
        var needsPoll = settings.AutoSwitchEnabled
                        && settings.ApplyOn != Models.PowerPlanTrigger.ToolStartExit;
        if (needsPoll)
        {
            if (!_timer.IsEnabled)
            {
                _timer.Start();
            }

            IdleCadence.Set(_timer, _vrPlanActive ? IdleCadence.Watching : IdleCadence.Quiet);
        }
        else
        {
            _timer.Stop();
            _wasRunning = null;
            if (_vrPlanActive)
            {
                Restore("Automatic power switching disabled — restoring desktop power state.");
            }
        }
    }

    private void Poll()
    {
        var settings = _app.Settings.Current.Power;
        if (!settings.AutoSwitchEnabled || settings.ApplyOn == Models.PowerPlanTrigger.ToolStartExit)
        {
            _wasRunning = null;
            SyncTimer();
            return;
        }

        if (_app.GameSessions.HasPendingRecovery)
        {
            IdleCadence.Set(_timer, IdleCadence.Quiet);
            return;
        }

        var running = IsVrPowerSessionActive(settings);
        if (_wasRunning is null)
        {
            if (!running || _vrPlanActive || ApplyVr("VR power session already active."))
            {
                _wasRunning = running;
            }

            SyncTimer();
            return;
        }

        if (running == _wasRunning)
        {
            SyncTimer();
            return;
        }

        var transitionApplied = running
            ? ApplyVr(settings.ApplyOn == Models.PowerPlanTrigger.OculusService
                ? "Oculus service started."
                : "PCVR / Link session started.")
            : Restore(settings.ApplyOn == Models.PowerPlanTrigger.OculusService
                ? "Oculus service stopped."
                : "PCVR / Link session ended.");
        if (transitionApplied)
            _wasRunning = running;

        SyncTimer();
    }

    private bool IsVrPowerSessionActive(Models.PowerSettings settings)
    {
        if (settings.ApplyOn == Models.PowerPlanTrigger.OculusService)
        {
            _app.Oculus.Refresh();
            return _app.Oculus.IsServiceRunning;
        }

        // LinkAudioSession — live PCVR stream or headset as Windows default (Link audio).
        try
        {
            var status = _app.LinkConnection.Probe(includeEnumHmd: false, includeAudioLink: true);
            if (status.SteamVrRunning || status.VirtualDesktopRunning || status.MetaLinkStreaming)
            {
                return true;
            }

            return _app.Audio.IsLinkAudioSessionActive(_app.Settings.Current.Audio);
        }
        catch
        {
            return false;
        }
    }

    private bool ApplyVr(string reason)
    {
        lock (_app.Power.OperationGate)
        {
            if (_app.GameSessions.HasPendingRecovery)
                return false;

            var settings = _app.Settings.Current.Power;
            if (!settings.AutoSwitchEnabled || settings.ApplyOn == Models.PowerPlanTrigger.ToolStartExit)
                return false;

            if (settings.DisableUsbSelectiveSuspendWhileRunning && _usbSuspendBaseline is null)
            {
                _usbSuspendBaseline = _app.Power.CaptureUsbSelectiveSuspend();
            }

            var planResult = _app.Power.ApplyVrPlan(settings);
            _app.Settings.Save();
            _vrPlanActive = true;
            SessionFlightRecorder.Mutation("power", "ApplyVrPlan", $"{reason} {planResult}", nameof(PowerWatchService));
            _app.Log.Info($"{reason} {planResult}");

            if (settings.DisableUsbSelectiveSuspendWhileRunning)
            {
                _app.Log.Info(_app.Power.SetUsbSelectiveSuspend(enabled: false));
            }

            return true;
        }
    }

    private bool Restore(string reason)
    {
        lock (_app.Power.OperationGate)
        {
            if (_app.GameSessions.HasPendingRecovery)
                return false;

            var result = _app.Power.RestoreFallbackPlan(_app.Settings.Current.Power);
            var usbResult = _app.Power.RestoreUsbSelectiveSuspend(_usbSuspendBaseline);
            _usbSuspendBaseline = null;
            _vrPlanActive = false;
            SessionFlightRecorder.Mutation("power", "RestorePlan", $"{reason} {result} {usbResult}", nameof(PowerWatchService));
            _app.Log.Info($"{reason} {result} {usbResult}");
            return true;
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            // Cancels any pending monitor sleep and releases the tray's keep-awake request.
            _app.Dispatcher.BeginInvoke(() => _app.MonitorSleep?.NotifySystemSuspending());
            return;
        }

        if (e.Mode != PowerModes.Resume)
        {
            return;
        }

        _app.Dispatcher.BeginInvoke(() =>
        {
            _app.LinkSessionWatch?.NotifySystemResumed();
            _app.MonitorSleep?.NotifySystemResumed();

            var restart = _app.Settings.Current.Service.RestartServiceWhenComputerWakes
                          || _app.Settings.Current.Power.RestartServiceAfterSleep;
            if (!restart)
            {
                return;
            }

            if (_app.IsShuttingDown
                || !_app.Automation.Allows(AutomaticAction.RuntimeServiceManagement, "restart OVRService after the PC woke from sleep"))
            {
                return;
            }

            _app.Log.Info("System resumed from sleep — restarting OVRService.");
            SessionFlightRecorder.Mutation(
                "ovrservice",
                "Restart",
                "reason=system-resume",
                nameof(PowerWatchService));
            Task.Run(() =>
            {
                try
                {
                    var result = _app.Oculus.RestartIfRunning("system resume");
                    _app.Dispatcher.BeginInvoke(() => _app.Log.Info(result));
                }
                catch (Exception ex)
                {
                    _app.Dispatcher.BeginInvoke(() =>
                        _app.Log.Warn("OVRService restart after sleep failed: " + ex.Message));
                }
            });
        });
    }
}
