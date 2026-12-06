using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Bridge;
using MetaQuestTrayTool.Tray;
using MetaQuestTrayTool.Views.Pages;

namespace MetaQuestTrayTool;

public partial class App : System.Windows.Application
{
    public static string AppName => AppInfo.ProductName;
    private const string MutexName = SingleInstanceGuard.PrimaryMutexName;
    private const string ShowShellEventName = @"Local\MetaQuestTrayTool.ShowShell";
    private static readonly string InstancePidFile =
        System.IO.Path.Combine(AppPaths.AppDataDirectory, "instance.pid");

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _showShellEvent;
    private RegisteredWaitHandle? _showShellWait;
    private bool _pendingShowShell;
    private bool _isSessionHelper;
    private bool _isBridgeClient;
    private Mutex? _bridgeClientMutex;
    private bool _allowExitCleanup;
    private bool _exitForInstaller;

    /// <summary>
    /// Set when this copy hands over to another copy before any service has started (UAC hand-over, SEC-013 step-down).
    /// Its exit then only releases the single-instance lock: there is nothing to restore, and running the full exit
    /// sequence (Meta exit, power plan, …) from a copy that is only passing through could undo the user's state.
    /// </summary>
    private bool _handingOver;

    /// <summary>SEC-013 notice shown once the tray icon exists, when the user asked for Administrator and it was refused.</summary>
    private string? _installLocationNotice;
    private readonly UserExitRouter _userExit = new();
    private readonly MetaLinkExitCoordinator _metaExit = new();
    private TrayIconHost? _tray;
    private ProcessWatcherService? _processWatcher;
    private AudioSwitchWatcher? _audioWatcher;
    private PowerWatchService? _powerWatcher;
    private HeadsetWatchService? _headsetWatcher;
    private UpdateWatchService? _updateWatcher;
    private SteamLinkAssistService? _steamLinkAssist;
    private LinkSessionWatchService? _linkSessionWatcher;
    private Services.DisplaySleep.MonitorSleepService? _monitorSleep;
    private DashToSteamVrService? _dashToSteamVr;

    public static App Instance => (App)Current;

    static App()
    {
        // SEC-013: before any native library loads, take the current directory out of the DLL search order.
        ProcessHardening.ApplyEarly();
    }

    /// <summary>Set when the main tray's exit begins. Watchers must not start new automatic work after this.</summary>
    public bool IsShuttingDown { get; private set; }

    /// <summary>Troubleshooting Mode — Observe Only (suspends automatic interventions, never thermal safety).</summary>
    public AutomationPolicy Automation { get; }
    public SettingsService Settings { get; } = new();
    public LogService Log { get; } = new();
    public OculusRuntimeService Oculus { get; } = new();
    public OculusDebugToolService DebugTool { get; }
    public ProfileService Profiles { get; }
    public GameLibraryService Library { get; } = new();
    public LinkSettingsService Link { get; } = new();
    public WindowsHdrService WindowsHdr { get; } = new(new WindowsDisplayConfigHdrApi(), WindowsHdrService.DefaultSnapshotPath);
    public AudioDeviceService Audio { get; } = new();
    public PowerPlanService Power { get; } = new();
    public OpenXrRuntimeService OpenXr { get; } = new();
    public StartupRegistrationService StartupRegistration { get; } = new();
    public AdbService Adb { get; } = new();
    public HeadsetSettingsService Headset { get; }
    public CustomCommandService CustomCommands { get; }
    public HotKeyCommandService HotKeyCommands { get; }
    public HotKeyService HotKeys { get; }
    public VoiceCommandService Voice { get; }
    public HeadsetAnnouncerService HeadsetAnnouncer { get; }
    public UpdateService Updates { get; }
    public LinkConnectionProbeService LinkConnection { get; }
    public SteamLinkAssistService SteamLinkAssist { get; }
    public DashToSteamVrService DashToSteamVr { get; }
    public GpuDetectionService Gpu { get; } = new();
    public PcvrReadyService PcvrReady { get; }
    public SessionRecoverService SessionRecover { get; }
    public GameLaunchService GameLaunch { get; }
    internal PcvrGameLibrary GameSessions { get; }
    public ExperimentalMsfsVrService ExperimentalMsfsVr { get; }
    public OverlayCloseService OverlayClose { get; }
    public SteamVrInstallService SteamVrInstall { get; } = new();
    public QuestLinkMirrorService QuestLinkMirror { get; }
    public RuntimeSnapshotService RuntimeSnapshots { get; }
    public StatusDashboardService StatusDashboard { get; }
    public MetaRuntimeCompatibilityService RuntimeCompatibility { get; }
    public SupportBundleService SupportBundles { get; }
    public SessionFlightRecorder SessionTrace { get; }
    public PcvrProfileLifecycle PcvrProfiles { get; } = new();

    /// <summary>Privileged IPC bridge for unelevated clients (SEC-010); hosted only by the main tray instance.</summary>
    public PrivilegedBridgeHost Bridge { get; }

    /// <summary>Optional modules that hold resources only while a consumer needs them (docs/RESOURCE-EFFICIENCY.md).</summary>
    public Services.Modules.ModuleRegistry Modules { get; } = new();
    private Services.Modules.RecoveryCenterLauncher? _recoveryCenter;
    internal Services.Modules.RecoveryCenterLauncher RecoveryCenter => _recoveryCenter ??= new(this);

    /// <summary>
    /// Shared PC telemetry: one collector for every consumer (Performance page, benchmark, future VR menus and
    /// analysis). Holds nothing and starts no process until someone subscribes.
    /// </summary>
    public Services.Modules.SharedTelemetryHub Telemetry { get; }

    public ProcessWatcherService? ProcessWatcher => _processWatcher;
    public PowerWatchService? PowerWatch => _powerWatcher;
    public AudioSwitchWatcher? AudioWatch => _audioWatcher;
    public HeadsetWatchService? HeadsetWatch => _headsetWatcher;
    public LinkSessionWatchService? LinkSessionWatch => _linkSessionWatcher;

    /// <summary>PCVR Display Management (automatic monitor sleep); null until startup creates it.</summary>
    public Services.DisplaySleep.MonitorSleepService? MonitorSleep => _monitorSleep;
    public bool IsGameProfileActive => _processWatcher?.IsProfileActive == true;
    public string? ActiveProfileName => GameSessions.ActiveProfileName ?? _processWatcher?.ActiveProfileName;
    public GameProfile? ActiveProfile => _processWatcher?.GetActiveProfile();

    public App()
    {
        InitializeComponent();
        DebugTool = new OculusDebugToolService(Oculus);
        Profiles = new ProfileService(Settings);
        Headset = new HeadsetSettingsService(Adb);
        // One thermal watch for every CPU/GPU level this app pins (standard 0-4 and experimental GPU 7).
        // It samples the headset only while a pin is owned. The latch file name is unchanged from v1.2.0-beta.1.
        Headset.PerformanceSession = new PerformanceOverrideGuard(
            Headset.ReadThermal,
            (serial, fingerprint) => Headset.CreateCoordinator().RestoreAllOwned(serial, fingerprint, Headset.ReadBootId(serial)),
            message => Log.Info(message),
            AppPaths.GpuThermalLatchFile,
            notify: message =>
            {
                Log.Warn(message);
                var shortText = message.Length > 160 ? message[..157] + "…" : message;
                Dispatcher.BeginInvoke(() => TrayNotify("Thermal protection", shortText));
            });
        CustomCommands = new CustomCommandService(DebugTool, Adb);
        HotKeyCommands = new HotKeyCommandService(this);
        HotKeys = new HotKeyService(this, HotKeyCommands);
        Voice = new VoiceCommandService(this, HotKeyCommands);
        HeadsetAnnouncer = new HeadsetAnnouncerService(this);
        Updates = new UpdateService(this);
        LinkConnection = new LinkConnectionProbeService(this);
        SteamLinkAssist = new SteamLinkAssistService(this);
        DashToSteamVr = new DashToSteamVrService(this);
        PcvrReady = new PcvrReadyService(this);
        SessionRecover = new SessionRecoverService(this);
        GameLaunch = new GameLaunchService(this);
        ExperimentalMsfsVr = new ExperimentalMsfsVrService(this);
        OverlayClose = new OverlayCloseService(this);
        QuestLinkMirror = new QuestLinkMirrorService(this);
        RuntimeSnapshots = new RuntimeSnapshotService(this);
        StatusDashboard = new StatusDashboardService(this);
        RuntimeCompatibility = new MetaRuntimeCompatibilityService(this);
        SupportBundles = new SupportBundleService(this);
        SessionTrace = new SessionFlightRecorder(Log, SessionFlightRecorder.DefaultFilePath);
        SessionFlightRecorder.Current = SessionTrace;
        Automation = new AutomationPolicy(message => Log.Info(message));
        Bridge = new PrivilegedBridgeHost(this);
        GameSessions = new PcvrGameLibrary(this);
        Profiles.Changed += GameSessions.LoadProfiles;
        Telemetry = new Services.Modules.SharedTelemetryHub("PC telemetry", PcTelemetry.Sample, message => Log.Info(message));
        Modules.Register(Telemetry.Host);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (InstallerActivity.UpgradeInProgress)
        {
            Shutdown();
            return;
        }

        if (SessionHelperHost.IsHelperProcess(e.Args))
        {
            // The helper only launches unelevated processes. It must not change Windows HDR.
            _isSessionHelper = true;
            // The helper shares app.log with the tray: tag its lines so its exit is not read as the tray's.
            LogService.ProcessTag = $"session helper pid {Environment.ProcessId}";
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SessionHelperHost.Attach(this, e.Args);
            return;
        }

        if (BridgeClientMode.IsClientProcess(e.Args))
        {
            // SEC-010 demonstration client: a window and a bridge client only. No single-instance lock, no services,
            // no watchers, no elevation, no HDR, no settings writes.
            _isBridgeClient = true;
            LogService.ProcessTag = $"bridge control pid {Environment.ProcessId}";
            if (!BridgeClientMode.TryTakeClientSlot(out _bridgeClientMutex))
            {
                Shutdown();
                return;
            }

            ShutdownMode = ShutdownMode.OnMainWindowClose;
            var bridgeWindow = new Views.BridgeControlWindow();
            MainWindow = bridgeWindow;
            bridgeWindow.Show();
            Log.Info($"Bridge Control started ({(UnelevatedProcessLauncher.IsCurrentProcessElevated() ? "elevated — meant to run unelevated" : "unelevated")}).");
            return;
        }

        var restarting = e.Args.Any(arg => string.Equals(arg, "--restart", StringComparison.OrdinalIgnoreCase));
        if (!TryTakeSingleInstance(restarting, out _singleInstanceMutex))
        {
            LogService.ProcessTag = $"second instance pid {Environment.ProcessId}";
            RequestExistingInstanceToShow();
            ShowAlreadyRunningMessage();
            Shutdown();
            return;
        }

        // A previous elevated process can leave only its unelevated session helper behind
        // after a crash. It is not a second tray instance and should not block startup.
        SessionHelperClient.RequestQuit();
        _allowExitCleanup = true;
        SessionEnding += OnSessionEnding;
        ArmShowShellListener();

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            Log.Error("Fatal unhandled exception — process will exit.", ex);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Unobserved background task exception.", args.Exception);
            args.SetObserved();
        };

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Unhandled UI exception.", args.Exception);
            System.Windows.MessageBox.Show(
                $"An unexpected error occurred:\n\n{args.Exception.Message}",
                AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        Settings.Load();
        // The trusted headset serial can appear in log text before ADB lists the device: register it first.
        SensitiveIdentifiers.RegisterHeadsetSerial(Settings.Current.Headset.TrustedSerial);
        ThemeService.Apply(Settings.Current.Tray.Theme);
        Log.Info($"{AppName} {GetVersion()} started.");
        Log.Info($"Installed build: {Services.Updates.InstalledBuild.Current.Describe()}. "
                 + $"Selected update channel: {ReleaseChannels.DisplayName(Settings.Current.Tray.SelectedUpdateChannel)}.");
        if (Settings.UnrecognizedUpdateChannel is { } unknownChannel)
        {
            Log.Warn($"The saved update channel '{unknownChannel}' is not Stable, Beta or Experimental; using Stable.");
        }
        SessionFlightRecorder.State(
            "app",
            "started",
            $"{AppName} {GetVersion()}",
            nameof(App));
        if (Settings.RestoredFromBackup)
        {
            Log.Warn(
                "settings.json was missing, corrupt, or truncated (often after a power loss). Restored from settings.json.bak — your options should be back. Saves work normally again.");
            try
            {
                System.Windows.MessageBox.Show(
                    "Your settings file was damaged (this often happens after a sudden power loss).\n\n" +
                    "The tray restored the last good backup from:\n" +
                    AppPaths.SettingsFile + ".bak\n\n" +
                    "Please glance over Settings to confirm everything looks right.",
                    AppName,
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            catch
            {
                // MessageBox must never block startup permanently.
            }
        }
        else if (Settings.UsedFallbackSettings)
        {
            Log.Warn(
                "settings.json could not be read and no usable backup was found. Using built-in defaults — changing options and quitting will create a fresh settings file.");
        }

        // SEC-013: may this installation run as Administrator? An elevated start from a folder standard users can change
        // hands over to an unelevated copy before anything else starts.
        ProcessHardening.UseApplicationFolderAsCurrentDirectory(message => Log.Warn(message));
        var installLocation = StartupRegistration.InstallLocation;
        if (installLocation.Decision == ElevationLocationDecision.Allowed)
        {
            Log.Info(installLocation.Explanation);
        }
        else
        {
            Log.Warn(installLocation.Explanation);
            if (Settings.Current.AutomaticElevation || Settings.Current.StartWithWindowsAsAdministrator)
            {
                _installLocationNotice = ElevationLocationGate.RefusalMessage;
            }
        }

        if (StepDownFromUnprotectedElevation(e.Args))
        {
            return;
        }

        if (StartupRegistration.TryEnterHandsFreeMode(
                Settings.Current,
                message => Log.Info(message),
                (message, ex) => Log.Error(message, ex)))
        {
            _handingOver = true;
            return;
        }

        Settings.Save();
        if (AppPaths.IsDataDirectoryOverridden)
        {
            Log.Warn("Isolated data directory in use (" + AppPaths.DataDirectoryVariable + "): settings, logs, and recovery files are not the installed ones.");
        }

        Log.Info(StartupRegistration.DescribeStatus());
        Adb.Refresh();
        Log.Info(AdbSessionGate.IdleLogMessage);
        if (Headset.PerformanceSession is PerformanceOverrideGuard thermalGuard)
        {
            // SEC-006: recovery may run adb (20 s timeout per command), so it stays off the UI thread and the
            // tray icon appears immediately. A concurrent apply is refused by the property operation lock.
            _ = Task.Run(() =>
            {
                try
                {
                    var pending = thermalGuard.RecoverPendingLease()
                        ?? PerformanceOverrideCoordinator.RecoverSnapshotWithoutWatch(thermalGuard, AppPaths.PropertyRecoveryFile);
                    if (pending is not null)
                    {
                        Log.Warn(pending.Summary);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("Startup CPU/GPU override recovery failed.", ex);
                }
            });
        }
        if (Settings.RetiredExclusiveWirelessSweep)
        {
            Log.Info(
                "Retired automatic disconnect of non-headset wireless ADB devices. Phones, TVs, emulators, and other ADB apps stay connected.");
        }

        Oculus.Refresh();
        Log.Info(Oculus.DescribeStatus());
        var metaCompatibility = RuntimeCompatibility.Check(remember: true, runDebugToolProbe: false);
        if (metaCompatibility.HasWarnings)
        {
            Log.Warn(metaCompatibility.Summary);
        }
        else
        {
            Log.Info(metaCompatibility.Summary);
        }
        var openXrAlign = PcvrSetup.SyncSavedOpenXrToSetup(this);
        if (!string.IsNullOrWhiteSpace(openXrAlign))
        {
            Log.Info(openXrAlign);
        }

        var bootPref = Oculus.EnsurePreferredBootStartMode(Settings.Current.Service.PreferManualOvrServiceAtBoot);
        if (!string.IsNullOrWhiteSpace(bootPref))
        {
            Log.Info(bootPref);
        }

        Log.Info(Gpu.Describe());
        Log.Info(DebugTool.IsAvailable
            ? $"Debug Tool CLI: {DebugTool.CliPath}"
            : "Debug Tool CLI was not found.");
        if (DebugTool.IsAvailable)
        {
            var headsets = DebugTool.EnumerateHeadsets();
            Log.Info(headsets.Count == 0
                ? "Debug Tool reported no headset serials (headset may be idle/disconnected)."
                : "Debug Tool headsets: " + string.Join(", ", headsets));
            var asw = DebugTool.QueryAswMode();
            if (!string.IsNullOrWhiteSpace(asw))
            {
                Log.Info($"Debug Tool live ASW mode: {asw}");
            }
        }

        if (Settings.Current.Service.StartServiceWhenToolStarts)
        {
            Log.Info(Oculus.Start());
        }

        if (Settings.Current.ApplyGameSettingsOnStart || Settings.Current.ApplyLinkSettingsOnStart)
        {
            Log.Info(ApplyGlobalBaseline(reason: "startup"));
        }
        else
        {
            Log.Info(Link.DescribeRegistryStatus());
        }

        Log.Info(OpenXr.Describe());

        if (!GameSessions.HasPendingRecovery && Settings.Current.Power is { AutoSwitchEnabled: true, ApplyOn: PowerPlanTrigger.ToolStartExit })
        {
            Log.Info(Power.ApplyVrPlan(Settings.Current.Power));
        }

        _tray = new TrayIconHost(this);
        _tray.Show();
        if (_installLocationNotice is { } notice)
        {
            _installLocationNotice = null;
            Dispatcher.BeginInvoke(() => TrayNotify("Administrator features are off", notice.Length > 240 ? notice[..237] + "…" : notice));
        }
        if (_pendingShowShell)
        {
            _pendingShowShell = false;
            _tray.ShowShell();
        }

        _processWatcher = new ProcessWatcherService(this);
        GameSessions.LoadProfiles();
        _processWatcher.Start();
        _ = GameSessions.RefreshAsync();

        _audioWatcher = new AudioSwitchWatcher(this);
        _audioWatcher.Start();

        _powerWatcher = new PowerWatchService(this);
        _powerWatcher.Start();

        _headsetWatcher = new HeadsetWatchService(this);
        _headsetWatcher.Start();

        HotKeys.Reload();
        Voice.Reload();
        HeadsetAnnouncer.Reload();

        _updateWatcher = new UpdateWatchService(this);
        _updateWatcher.Start();

        _steamLinkAssist = SteamLinkAssist;
        _steamLinkAssist.Start();

        // Created before the session watcher starts so the first confirmed session (also after a tray restart
        // during a session) reaches it. Off by default; its Windows layer is created only once it is turned on.
        _monitorSleep = new Services.DisplaySleep.MonitorSleepService(this);
        _monitorSleep.Start();
        Automation.Changed += (_, _) => Dispatcher.BeginInvoke(() => _monitorSleep?.Reevaluate("Observe Only changed"));

        _linkSessionWatcher = new LinkSessionWatchService(this);
        _linkSessionWatcher.Start();

        _dashToSteamVr = DashToSteamVr;
        _dashToSteamVr.Start();

        // SEC-010: the endpoint is created after every service it reports on exists, and stopped first at exit.
        Log.Info(Bridge.Start());
        if (UnelevatedProcessLauncher.IsCurrentProcessElevated())
        {
            _ = Task.Run(() =>
            {
                try
                {
                    var message = SessionHelperClient.EnsureRunning();
                    Dispatcher.BeginInvoke(() => Log.Info(message));
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(() =>
                        Log.Warn("Session helper start failed: " + ex.Message));
                }
            });
            if (SessionHelperClient.IsSteamRunningElevated())
            {
                Log.Info(
                    "Steam is running as Administrator — SteamVR / steam:// will skip the helper so they match that Steam.");
            }
        }

        // First, once per installed prerelease: offer its own update channel (never switched silently). Then the
        // optional start-up update check, so it uses whatever channel the user chose.
        _ = OfferChannelThenCheckForUpdatesAsync(Settings.Current.Tray.CheckForUpdatesOnStart);

        TryApplyStartupHdrPolicy();
        ScheduleOpenMetaHorizonLinkOnStart();
    }

    private void TryApplyStartupHdrPolicy()
    {
        try
        {
            var result = Settings.Current.Tray.DisableWindowsHdrWhileRunning
                ? WindowsHdr.DisableForSession()
                : WindowsHdr.RecoverStaleSnapshot();
            LogHdr(result);
        }
        catch (Exception ex)
        {
            Log.Warn("HDR control unsupported/failed: " + ex.Message);
        }
    }

    private void TryRestoreWindowsHdr()
    {
        try
        {
            LogHdr(WindowsHdr.RestoreSession());
        }
        catch (Exception ex)
        {
            Log.Warn("HDR control unsupported/failed: " + ex.Message);
        }
    }

    private void LogHdr(HdrActionResult result)
    {
        if (string.IsNullOrWhiteSpace(result.Summary))
        {
            return;
        }

        if (result.Succeeded)
        {
            Log.Info(result.Summary);
        }
        else
        {
            Log.Warn(result.Summary);
        }
    }

    private void ScheduleOpenMetaHorizonLinkOnStart()
    {
        if (!Settings.Current.Tray.OpenMetaLinkOnStart)
        {
            return;
        }

        // ShowMetaHorizonLink uses SessionHelperClient, which starts the unelevated
        // helper when this process is elevated. Keep that off the UI thread.
        _ = Task.Run(() =>
        {
            MetaLinkStartupLauncher.LaunchIfEnabled(
                enabled: true,
                open: () => Oculus.ShowMetaHorizonLink(),
                info: message => Dispatcher.BeginInvoke(() => Log.Info(message)),
                warn: message => Dispatcher.BeginInvoke(() => Log.Warn(message)));
        });
    }

    private async Task OfferChannelThenCheckForUpdatesAsync(bool checkForUpdates)
    {
        try
        {
            await Task.Delay(2500).ConfigureAwait(false);
            await Updates.OfferInstalledBuildChannelAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warn($"Update channel offer failed: {ex.Message}");
        }

        if (!checkForUpdates)
        {
            return;
        }

        try
        {
            await Updates.CheckInteractivelyAsync(owner: null, quietIfUpToDate: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warn($"Startup update check failed: {ex.Message}");
        }
    }

    public void RequestUserExit(string source)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => RequestUserExit(source));
            return;
        }

        var first = _userExit.TryBegin(source, () =>
        {
            _exitForInstaller |= source is UserExitSource.Installer or UserExitSource.Updater;
            Shutdown();
        });
        Log.Info(first
            ? "Exit requested from " + source + "."
            : "Duplicate exit ignored from " + source + ".");
    }

    private void OnSessionEnding(object? sender, SessionEndingCancelEventArgs e)
    {
        if (!InstallerActivity.UpgradeInProgress)
        {
            RequestUserExit(UserExitSource.WindowsSession);
            return;
        }

        // Keep Windows from ending the process while the ordinary exit sequence drains on the Dispatcher.
        // Setup waits on the verified tray process handle, even when Restart Manager reports a veto.
        e.Cancel = true;
        if (IsShuttingDown)
            return;
        if (!Updates.TryPrepareInstallerShutdown(out var reason))
        {
            Log.Info("Setup exit deferred: " + reason);
            return;
        }

        IsShuttingDown = true;
        _ = Dispatcher.BeginInvoke(new Action(() => RequestUserExit(UserExitSource.Installer)));
    }

    public void TrayNotify(string title, string message) => _tray?.Notify(title, message);

    public void NotifyStillRunningInTray() => _tray?.NotifyStillRunning();

    public string CaptureHeadsetScreenshot(string source)
    {
        var result = Headset.CaptureScreenshot(Settings.Current.Headset);
        var summary = result.Summary;
        Log.Info($"Headset screenshot ({source}): {summary}");
        RuntimeSnapshots.Invalidate();
        HeadsetAnnouncer.AnnounceScreenshotTaken();
        return summary;
    }

    public string CaptureQuestLinkMirrorScreenshot(string source)
    {
        var result = QuestLinkMirror.CaptureScreenshot();
        var summary = result.Summary;
        Log.Info($"Quest Link mirror screenshot ({source}): {summary}");
        RuntimeSnapshots.Invalidate();
        HeadsetAnnouncer.AnnounceScreenshotTaken();
        return summary;
    }

    public string CaptureScreenshot(string source)
    {
        var status = LinkConnection.Probe();
        return QuestLinkMirrorService.IsMirrorCaptureAvailable(status)
            ? CaptureQuestLinkMirrorScreenshot(source)
            : CaptureHeadsetScreenshot(source);
    }

    /// <summary>Refresh tray tooltip / menu pause state (e.g. after timed ADB resume).</summary>
    public void RefreshTrayUi() => _tray?.RefreshUi();

    /// <summary>
    /// Re-bind timers / listeners after settings reset or import so watchers match disk state.
    /// </summary>
    public void ReloadFeatureWatchers()
    {
        HotKeys.Reload();
        Voice.Reload();
        HeadsetAnnouncer.Reload();
        ThemeService.Apply(Settings.Current.Tray.Theme);
        _audioWatcher?.SyncTimer();
        _powerWatcher?.SyncTimer();
        _headsetWatcher?.SyncWatch();
        GameSessions.LoadProfiles();
        if (Settings.Current.AutoApplyProfiles)
        {
            _processWatcher?.Start();
        }
        else
        {
            _processWatcher?.Stop();
        }

        DashToSteamVr.SyncSessionWatch();
        DashToSteamVr.SyncSteamVrExitWatch();
        Log.Info("Reloaded feature watchers after settings change.");
    }

    private static void RequestExistingInstanceToShow()
    {
        try
        {
            using var show = EventWaitHandle.OpenExisting(ShowShellEventName);
            show.Set();
        }
        catch
        {
            // no running instance, or this process cannot signal it
        }
    }

    private void ArmShowShellListener()
    {
        try
        {
            var security = new EventWaitHandleSecurity();
            security.AddAccessRule(new EventWaitHandleAccessRule(
                new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                EventWaitHandleRights.FullControl,
                AccessControlType.Allow));
            _showShellEvent = EventWaitHandleAcl.Create(
                initialState: false,
                EventResetMode.AutoReset,
                ShowShellEventName,
                out _,
                security);
        }
        catch
        {
            _showShellEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowShellEventName);
        }

        // A registered wait, not a polling loop: no thread is blocked and nothing wakes up until a second launch signals
        // the event (it used to wake twice a second for the life of the tray, holding a thread-pool thread).
        _showShellWait = ThreadPool.RegisterWaitForSingleObject(
            _showShellEvent,
            (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (IsShuttingDown)
                {
                    return;
                }

                if (_tray is null)
                {
                    _pendingShowShell = true;
                    return;
                }

                try
                {
                    _tray.ShowShell();
                }
                catch (Exception ex)
                {
                    Log.Warn("Could not open settings window: " + ex.Message);
                }
            }),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_isSessionHelper)
        {
            Log.Info($"Session helper exiting: {SessionHelperHost.ExitReason} (code {e.ApplicationExitCode}). The tray is not affected.");
            base.OnExit(e);
            return;
        }

        if (_isBridgeClient)
        {
            try
            {
                _bridgeClientMutex?.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // not owned
            }

            _bridgeClientMutex?.Dispose();
            base.OnExit(e);
            return;
        }

        if (!_allowExitCleanup)
        {
            Log.Info($"Second tray instance exiting without cleanup (code {e.ApplicationExitCode}); the running tray keeps working.");
            base.OnExit(e);
            return;
        }

        if (_handingOver)
        {
            // Nothing was started yet: release the single-instance lock for the copy that takes over, and leave.
            Log.Info($"Handing over to the new tray copy (code {e.ApplicationExitCode}); nothing was started here, so there is nothing to restore.");
            Settings.FlushPendingSave();
            try
            {
                _singleInstanceMutex?.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // not owned
            }

            _singleInstanceMutex?.Dispose();
            TryDeleteInstancePid();
            base.OnExit(e);
            return;
        }

        IsShuttingDown = true;
        var exitClock = System.Diagnostics.Stopwatch.StartNew();
        Log.Info($"Meta Quest Tray Tool exiting (code {e.ApplicationExitCode}): shutdown requested — stopping automatic work, then restoring what the tray owns.");

        // Every step below is bounded on its own, but one unbounded wait was enough for a user to have to force-close
        // the tray. The watchdog logs a stuck step and ends the process; budgets are well above each step's own limits.
        // Slow-but-finished steps are informational: the non-elevated copy that hands over to the elevated tray at every
        // start spends ~4 s in the session-helper step (two 2 s connect attempts while no helper exists yet).
        var watchdog = new ShutdownWatchdog(
            message => Log.Warn(message),
            () =>
            {
                if (!_exitForInstaller)
                    System.Diagnostics.Process.GetCurrentProcess().Kill();
            },
            logSlowStep: message => Log.Info(message));

        // 1. Block new automatic work before restoring anything: no SteamVR arming, recovery or stops, no session
        //    events, no resume restarts. A running OVRService link-drop recovery is cancelled and awaited (bounded):
        //    it restores the service itself, and the process must not end while it does.
        // 0. No new requests from unelevated clients; a running one gets a bounded wait (it refuses new changes
        //    as soon as IsShuttingDown is set).
        watchdog.Step("stop the privileged bridge", TimeSpan.FromSeconds(15));
        var bridgeStop = Bridge.Stop(TimeSpan.FromSeconds(5));
        if (!string.IsNullOrWhiteSpace(bridgeStop))
        {
            Log.Info(bridgeStop);
        }

        watchdog.Step("stop SteamVR exit recovery", TimeSpan.FromSeconds(30));
        var drain = _dashToSteamVr?.ShutdownAndDrain(TimeSpan.FromSeconds(20));
        if (!string.IsNullOrWhiteSpace(drain))
        {
            Log.Info(drain);
        }

        watchdog.Step("stop session watchers", TimeSpan.FromSeconds(15));
        _linkSessionWatcher?.Dispose();
        _steamLinkAssist?.Dispose();
        _updateWatcher?.Dispose();
        _powerWatcher?.Dispose();
        if (GameSessions.Current is { CanCancel: true } pendingGameLaunch)
            GameSessions.Cancel(pendingGameLaunch.Id);
        _processWatcher?.Dispose();
        Log.Info($"Shutdown: automatic work stopped after {exitClock.Elapsed.TotalSeconds:0.0}s; cleanup in progress (profiles, CPU/GPU pins, HDR, audio, companions, Meta exit).");

        // Pending monitor sleep is cancelled, the tray's keep-awake request released, and displays the tray turned
        // off are asked to wake. All calls are non-blocking; the budget is a backstop.
        watchdog.Step("restore display management", TimeSpan.FromSeconds(10));
        if (_monitorSleep is not null)
        {
            Log.Info(_monitorSleep.Shutdown());
        }

        watchdog.Step("restore PCVR profile settings", TimeSpan.FromSeconds(30));
        try
        {
            var profileRestore = PcvrProfiles.Restore(new HeadsetPcvrProfileActions(this));
            if (!string.IsNullOrWhiteSpace(profileRestore.Summary))
            {
                Log.Info(profileRestore.Summary);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            Log.Warn("Profile GPU restore during shutdown failed: " + ex.Message);
        }

        watchdog.Step("restore CPU/GPU levels", TimeSpan.FromSeconds(20));
        if (Headset.PerformanceSession is PerformanceOverrideGuard shuttingDown)
        {
            var thermal = shuttingDown.RestoreOwnedAndStop("Application shutting down.", TimeSpan.FromSeconds(8));
            Log.Info(thermal.Summary);
        }

        watchdog.Step("restore Windows HDR", TimeSpan.FromSeconds(10));
        TryRestoreWindowsHdr();
        watchdog.Step("stop the session helper", TimeSpan.FromSeconds(15));
        SessionHelperClient.RequestQuit();
        watchdog.Step("stop watchers, hotkeys, voice and announcer", TimeSpan.FromSeconds(15));
        _showShellWait?.Unregister(null);
        _showShellWait = null;
        _showShellEvent?.Dispose();
        _showShellEvent = null;

        // Session watchers were stopped first, so stopping OVRService does not fire exit toasts / audio restore races.
        _headsetWatcher?.Dispose();
        _audioWatcher?.Dispose();
        if (_exitForInstaller)
        {
            watchdog.Step("release bundled ADB for Setup", TimeSpan.FromSeconds(15));
            try
            {
                Log.Info(Adb.KillServerForUpdate());
                Log.Info(Adb.WaitUntilProcessesExit(TimeSpan.FromSeconds(8)));
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
            {
                Log.Warn("Could not release the bundled ADB file for Setup: " + ex.Message);
            }
        }
        HotKeys.Dispose();
        Voice.Dispose();
        ExperimentalMsfsVr.Dispose();
        HeadsetAnnouncer.Dispose();
        watchdog.Step("stop owned sessions and the overlay companion", TimeSpan.FromSeconds(15));
        try
        {
            _tray?.CancelOwnedSessions();
            OverlayProcessHost.Stop();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            Log.Warn("Owned session cleanup during shutdown failed: " + ex.Message);
        }
        // Release consumers before disposing the shared collectors they use.
        Modules.Dispose();

        // Client close (4 s graceful, then forced), OVRService stop (12 s) and server close (4 s) when enabled.
        watchdog.Step("Meta exit", TimeSpan.FromSeconds(45));
        var client = Oculus.ResolveClientExePath();
        var server = Oculus.RuntimeServerPath;
        if (string.IsNullOrWhiteSpace(server) || !File.Exists(server))
        {
            server = null;
        }

        var meta = _metaExit.Run(
            new MetaLinkExitRequest
            {
                StopMetaOnExit = !_exitForInstaller && Settings.Current.Service.StopServiceWhenToolExits,
                ClientExecutable = client,
                RuntimeServerExecutable = server
            },
            new WindowsMetaProcessProbe(),
            () => Oculus.Stop(TimeSpan.FromSeconds(12)));
        Log.Info(meta.Summary);

        watchdog.Step("restore the power plan", TimeSpan.FromSeconds(15));
        if (!GameSessions.HasPendingRecovery && Settings.Current.Power is { AutoSwitchEnabled: true, ApplyOn: PowerPlanTrigger.ToolStartExit })
        {
            Log.Info(Power.RestoreFallbackPlan(Settings.Current.Power));
        }

        watchdog.Step("remove the tray icon and save settings", TimeSpan.FromSeconds(15));
        _tray?.Dispose();
        Settings.FlushPendingSave();
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // not owned
        }

        _singleInstanceMutex?.Dispose();
        TryDeleteInstancePid();
        Log.Info($"Shutdown cleanup completed in {exitClock.Elapsed.TotalSeconds:0.0}s; the tray process exits now.");

        // Not disposed: if something (for example a foreground thread) keeps the process alive after cleanup, the
        // watchdog ends it. Its own thread is a background thread and does not delay a normal exit.
        watchdog.Step("process exit after cleanup", TimeSpan.FromSeconds(20));
        base.OnExit(e);
    }

    public static string GetVersion() => AppInfo.Version;

    /// <summary>
    /// SEC-013: this process is elevated, but its folder is not protected (and no development override applies).
    /// Removes the elevated logon task if it starts this executable, then hands over to an unelevated copy. Returns true
    /// when this process is exiting. A copy that is still elevated after such a hand-over (no lower token exists, for
    /// example with UAC turned off) keeps running: there is no standard-user boundary to protect in that case.
    /// </summary>
    private bool StepDownFromUnprotectedElevation(string[] args)
    {
        var location = StartupRegistration.InstallLocation;
        if (location.MayElevate || !StartupRegistration.IsProcessElevated)
        {
            return false;
        }

        try
        {
            Log.Info(StartupRegistration.RetireElevatedStartForThisExecutable(Settings.Current));
            Settings.Save();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException
                                       or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            Log.Warn("Could not remove the elevated logon task for this folder: " + ex.Message);
        }

        if (args.Any(arg => string.Equals(arg, StartupRegistrationService.SteppedDownArgument, StringComparison.OrdinalIgnoreCase)))
        {
            Log.Warn("Still elevated after starting unelevated: Windows gave no standard-user token (UAC may be off), so every "
                     + "program of this account already runs as Administrator. Continuing; the elevated logon task stays off.");
            return false;
        }

        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe))
        {
            Log.Warn("Could not hand over to an unelevated copy: the program path is unknown.");
            return false;
        }

        var arguments = "--restart --no-elevate " + StartupRegistrationService.SteppedDownArgument;
        var detail = string.Empty;
        // At logon a leftover task can start the tray before the Explorer shell exists; wait for it briefly.
        for (var attempt = 0; attempt < 15; attempt++)
        {
            if (UnelevatedProcessLauncher.TryRestartSelfUnelevated(exe, arguments, AppContext.BaseDirectory, out detail))
            {
                Log.Info("SEC-013: started as Administrator from an unprotected folder; handed over to an unelevated copy (" + detail + ").");
                _handingOver = true;
                Shutdown();
                return true;
            }

            if (!detail.Contains("shell", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            Thread.Sleep(1000);
        }

        Log.Warn("Could not start an unelevated copy (" + detail + "); exiting instead of running as Administrator from this folder.");
        try
        {
            System.Windows.MessageBox.Show(
                ElevationLocationGate.RefusalMessage + "\n\nStart Meta Quest Tray Tool normally (not with Run as administrator).",
                AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch
        {
            // A message box must never keep the process here.
        }

        _handingOver = true;
        Shutdown();
        return true;
    }

    private static bool TryTakeSingleInstance(bool restarting, out Mutex? mutex)
    {
        mutex = null;
        if (restarting)
        {
            WaitForInstanceRelease(TimeSpan.FromSeconds(15));
        }

        var attempts = restarting ? 100 : 1;
        for (var i = 0; i < attempts; i++)
        {
            if (SingleInstanceGuard.TryAcquire(MutexName, out mutex))
            {
                WriteInstancePid();
                return true;
            }

            if (!restarting)
            {
                return false;
            }

            if (i + 1 < attempts)
            {
                Thread.Sleep(150);
            }
        }

        return false;
    }

    private static void WriteInstancePid()
    {
        try
        {
            AppPaths.EnsureAppDataDirectory();
            File.WriteAllText(InstancePidFile, Environment.ProcessId.ToString());
        }
        catch
        {
            // The mutex remains authoritative if the diagnostic PID file cannot be written.
        }
    }

    private static void TryDeleteInstancePid()
    {
        try
        {
            if (File.Exists(InstancePidFile)
                && int.TryParse(File.ReadAllText(InstancePidFile), out var pid)
                && pid == Environment.ProcessId)
            {
                File.Delete(InstancePidFile);
            }
        }
        catch
        {
            // Best effort cleanup; a future startup will replace stale diagnostics.
        }
    }

    private static void WaitForInstanceRelease(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            using var probe = new Mutex(false, MutexName, out var created);
            if (created)
            {
                return;
            }

            try
            {
                if (probe.WaitOne(0))
                {
                    probe.ReleaseMutex();
                    return;
                }
            }
            catch (AbandonedMutexException)
            {
                return;
            }

            Thread.Sleep(150);
        }
    }

    private static void ShowAlreadyRunningMessage()
    {
        var process = ReadRunningProcessDescription();
        try
        {
            System.Windows.MessageBox.Show(
                $"Meta Quest Tray Tool is already running.\n\n{process}\n\n" +
                "Close that process before starting another copy. If the tray window is hidden, " +
                "use the notification-area icon or end the listed process in Task Manager.",
                AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch
        {
            // Startup must still terminate cleanly if a desktop message box is unavailable.
        }
    }

    private static string ReadRunningProcessDescription()
    {
        try
        {
            if (int.TryParse(File.ReadAllText(InstancePidFile), out var pid)
                && pid > 0)
            {
                using var process = Process.GetProcessById(pid);
                return $"Process {pid} ({process.ProcessName}.exe) is running.";
            }
        }
        catch
        {
            // The PID file may be stale after a crash.
        }

        return "Another instance is holding the single-instance lock.";
    }

    public ProfileApplyResult ApplyProfile(GameProfile profile)
    {
        SessionFlightRecorder.Mutation(
            "profile",
            "ApplyProfile",
            $"name={profile.Name} process={profile.ProcessName} hasLink={profile.Link.HasAny}",
            nameof(ApplyProfile));
        var caps = LinkConnection.GetCapabilities();
        var coordinator = new ProfileApplyCoordinator();
        coordinator.Run("ODT", () =>
        {
            if (!caps.AllowsOculusDebugTool)
                return new("ODT", ProfileStepStatus.Skipped, caps.OdtSkipMessage);
            var result = DebugTool.Apply(profile.Settings, profile.CustomCommands.RunnableCli);
            var held = profile.CustomCommands.CliRequiresReview && profile.CustomCommands.CliCommands.Count > 0
                ? " " + profile.CustomCommands.CliCommands.Count + " imported CLI line(s) were not run; they await review."
                : string.Empty;
            return new("ODT", result.Succeeded ? ProfileStepStatus.Succeeded : ProfileStepStatus.Failed, result.Summary + held);
        });
        if (profile.CustomCommands.AdbRequiresReview && profile.CustomCommands.AdbCommands.Count > 0)
            coordinator.Run("ADB", () => new("ADB", ProfileStepStatus.Skipped, profile.CustomCommands.AdbCommands.Count + " imported ADB line(s) were not run; they await review on the Advanced page."));
        else if (profile.CustomCommands.AdbCommands.Count > 0)
            coordinator.Run("ADB", () => ApplyCustomAdbResult(profile.CustomCommands.RunnableAdb));
        if (profile.Link.HasAny)
            coordinator.Run("Link", () =>
            {
                if (!caps.AllowsMetaLinkRegistry)
                    return new("Link", ProfileStepStatus.Skipped, caps.MetaLinkSkipMessage);
                var result = Link.Apply(profile.Link.Overlay(Settings.Current.LinkSettings), deleteUnsetOverrides: true);
                return new("Link", result.Succeeded ? ProfileStepStatus.Succeeded : ProfileStepStatus.Failed, result.Summary);
            });
        if (profile.OpenXrRuntime is OpenXrRuntimeKind.Meta or OpenXrRuntimeKind.SteamVr)
            coordinator.Run("OpenXR", () =>
            {
                OpenXr.CaptureBeforeProfile();
                return OpenXr.SetResult(profile.OpenXrRuntime);
            });
        if (profile.Pcvr is not null)
            coordinator.Run("PCVR", () => ApplyPcvrProfile(profile.Pcvr));
        return coordinator.Result;
    }

    /// <summary>
    /// Copy the current live game / Link defaults into the active personal profile ("remember last good").
    /// </summary>
    public string SaveLastGoodToActiveProfile()
    {
        var profile = ActiveProfile;
        if (profile is null)
        {
            return "No personal profile is active — start a game with auto-apply first.";
        }

        profile.Settings = Settings.Current.DefaultGameSettings.Clone();
        var link = Settings.Current.LinkSettings;
        if (profile.Link.HasAny
            || link.BitrateMbps > 0
            || link.EncodeResolutionWidth > 0
            || link.Sharpening != LinkSharpeningMode.Default)
        {
            profile.Link.BitrateMbps = link.BitrateMbps > 0 ? link.BitrateMbps : profile.Link.BitrateMbps;
            profile.Link.EncodeResolutionWidth = link.EncodeResolutionWidth > 0
                ? link.EncodeResolutionWidth
                : profile.Link.EncodeResolutionWidth;
            if (link.Sharpening != LinkSharpeningMode.Default)
            {
                profile.Link.Sharpening = link.Sharpening;
            }
        }

        Profiles.Save();
        Settings.Save();
        var summary =
            $"Saved last-good settings into '{profile.Name}' ({profile.Settings.Describe()}). "
            + "Next launch of this game will use them.";
        Log.Info(summary);
        TrayNotify("Profile updated", $"{profile.Name}\n{profile.Settings.Describe()}");
        return summary;
    }

    public string RestoreGlobalDefaults()
    {
        SessionFlightRecorder.Mutation(
            "profile",
            "RestoreGlobalDefaults",
            "restoring ODT + Link + OpenXR globals after profile",
            nameof(RestoreGlobalDefaults));
        var caps = LinkConnection.GetCapabilities();
        var parts = new List<string>();

        if (caps.AllowsOculusDebugTool && DebugTool.IsAvailable)
        {
            parts.Add(ApplyGlobalGameSettings(includeOdt: true));
        }
        else
        {
            if (!caps.AllowsOculusDebugTool)
            {
                parts.Add(caps.OdtSkipMessage);
            }

            var adb = TryApplyCustomAdb(Settings.Current.CustomCommands.RunnableAdb);
            if (!string.IsNullOrWhiteSpace(adb))
            {
                parts.Add(adb);
            }
        }

        if (caps.AllowsMetaLinkRegistry)
        {
            var link = Link.Apply(Settings.Current.LinkSettings, deleteUnsetOverrides: true);
            parts.Add(link.Summary);
        }
        else
        {
            parts.Add(caps.MetaLinkSkipMessage);
        }

        parts.Add(OpenXr.RestoreAfterProfile(Settings.Current.OpenXr.PreferredRuntime));
        parts.Add(PcvrProfiles.Restore(new HeadsetPcvrProfileActions(this)).Summary);

        var summary = string.Join(" ", parts.Where(part => !string.IsNullOrWhiteSpace(part))).Trim();
        if (summary.Length == 0)
        {
            return "Global defaults restored.";
        }

        if (caps.AllowsMetaLinkRegistry)
        {
            return $"{summary} Link: {Settings.Current.LinkSettings.Describe()}.";
        }

        return summary;
    }

    public string ApplyGlobalBaseline(bool includeLink = true, bool includeOpenXrRestore = false, bool notify = false, string? reason = null)
    {
        if (IsGameProfileActive)
        {
            SessionFlightRecorder.State(
                "global-baseline",
                "skipped-profile-active",
                $"reason={reason ?? "unspecified"} profile={ActiveProfileName ?? "profile"}",
                reason);
            return "Global baseline skipped — a personal profile is active.";
        }

        var caps = LinkConnection.GetCapabilities();
        var parts = new List<string>();
        SessionFlightRecorder.Mutation(
            "global-baseline",
            "ApplyGlobalBaseline",
            $"reason={reason ?? "unspecified"} includeLink={includeLink} includeOpenXrRestore={includeOpenXrRestore} "
            + $"applyGame={Settings.Current.ApplyGameSettingsOnStart} applyLink={Settings.Current.ApplyLinkSettingsOnStart} "
            + $"allowsLink={caps.AllowsMetaLinkRegistry} allowsOdt={caps.AllowsOculusDebugTool} "
            + $"sessionKind={caps.Kind} sessionActive={caps.SessionActive}",
            reason);
        if (Settings.Current.ApplyGameSettingsOnStart)
        {
            if (caps.AllowsOculusDebugTool && DebugTool.IsAvailable)
            {
                parts.Add(ApplyGlobalGameSettings(includeOdt: true));
            }
            else if (!caps.AllowsOculusDebugTool)
            {
                parts.Add(caps.OdtSkipMessage);
                var adb = TryApplyCustomAdb(Settings.Current.CustomCommands.RunnableAdb);
                if (!string.IsNullOrWhiteSpace(adb))
                {
                    parts.Add(adb);
                }
            }
        }

        if (includeLink && Settings.Current.ApplyLinkSettingsOnStart)
        {
            if (caps.AllowsMetaLinkRegistry)
            {
                var preflight = PreflightStartupLinkApply();
                if (!string.IsNullOrWhiteSpace(preflight.Summary))
                {
                    parts.Add(preflight.Summary);
                }

                if (preflight.CanApplyLinkSettings)
                {
                    var link = Link.Apply(Settings.Current.LinkSettings, deleteUnsetOverrides: true);
                    parts.Add(link.Summary);
                }
            }
            else
            {
                parts.Add(caps.MetaLinkSkipMessage);
            }
        }

        if (includeOpenXrRestore)
        {
            parts.Add(OpenXr.RestoreAfterProfile(Settings.Current.OpenXr.PreferredRuntime));
        }
        else if (!includeOpenXrRestore
                 && Settings.Current.OpenXr.ApplyOnStart
                 && Settings.Current.OpenXr.PreferredRuntime is OpenXrRuntimeKind.Meta or OpenXrRuntimeKind.SteamVr)
        {
            var session = PcvrSessionState.From(LinkConnection.Probe(includeEnumHmd: false));
            if (OpenXrRuntimeService.AutomaticSwitchAllowed(session, Settings.Current.OpenXr.PreferredRuntime, out var openXrSkip))
            {
                parts.Add(OpenXr.Set(Settings.Current.OpenXr.PreferredRuntime));
            }
            else
            {
                SessionFlightRecorder.State("openxr", "AutomaticSwitchSkipped", openXrSkip, reason);
                parts.Add(openXrSkip);
            }
        }

        var summary = string.Join(" ", parts.Where(part => !string.IsNullOrWhiteSpace(part))).Trim();
        if (notify && Settings.Current.ShowNotifications && summary.Length > 0)
        {
            TrayNotify("Global defaults", "Applied your global VR settings.");
        }

        return summary.Length == 0 ? "Global baseline ready (nothing to push)." : summary;
    }

    private LinkStartupApplyPreflightResult PreflightStartupLinkApply()
    {
        var preflight = Link.PreflightStartupLinkApply(Settings.Current.LinkSettings);
        if (preflight.ShouldSaveResolvedSettings)
        {
            Settings.Current.LinkSettings = preflight.ResolvedSettings;
            Settings.SaveSoon();
            Log.Info(preflight.Summary ?? "Preserved existing ODT Link startup bitrate values.");
        }
        else if (!preflight.CanApplyLinkSettings)
        {
            Log.Warn(preflight.Summary ?? "Skipped startup Link apply because existing Link registry values could not be checked.");
        }

        return preflight;
    }

    public string ApplyGlobalGameSettings(bool includeOdt = true)
    {
        var caps = LinkConnection.GetCapabilities();
        var extras = Settings.Current.CustomCommands;
        var parts = new List<string>();

        if (includeOdt)
        {
            if (!caps.AllowsOculusDebugTool)
            {
                parts.Add(caps.OdtSkipMessage);
                Log.Info(caps.OdtSkipMessage);
            }
            else
            {
                var result = DebugTool.Apply(Settings.Current.DefaultGameSettings, extras.RunnableCli);
                parts.Add(result.Summary);
            }
        }

        if (extras.HasCommandsAwaitingReview)
        {
            parts.Add("Imported global command lines were not run; they await review on the Advanced page.");
        }

        if (extras.RunnableAdb.Count > 0)
        {
            parts.Add(TryApplyCustomAdb(extras.RunnableAdb));
        }

        return string.Join(" ", parts.Where(part => !string.IsNullOrWhiteSpace(part))).Trim();
    }

    /// <summary>
    /// Persistent half of a troubleshooting global preset: writes the saved global Link settings with
    /// global-defaults semantics and returns the registry read-back. Skipped under Steam Link / Virtual
    /// Desktop, and deferred while a personal profile is active (its game-exit restore writes these globals).
    /// </summary>
    public GlobalPresetLinkOutcome ApplyGlobalPresetLink(ProfilePreset preset)
    {
        var caps = LinkConnection.GetCapabilities();
        var outcome = GlobalPresetApplier.ApplyLink(
            preset.GlobalLink is null ? null : Settings.Current.LinkSettings,
            caps,
            IsGameProfileActive,
            ActiveProfileName,
            link => Link.Apply(link, deleteUnsetOverrides: true));
        SessionFlightRecorder.Mutation(
            "global-preset",
            "ApplyLink",
            $"preset={preset.Id} status={outcome.Status} sessionKind={caps.Kind} sessionActive={caps.SessionActive} "
            + $"elevated={StartupRegistration.IsProcessElevated} profileActive={IsGameProfileActive}",
            nameof(ApplyGlobalPresetLink));
        if (outcome.Status == GlobalPresetLinkStatus.Failed)
        {
            Log.Error($"Global preset '{preset.Name}' Link apply failed — {outcome.Summary}");
        }
        else if (outcome.Summary.Length > 0)
        {
            Log.Info($"Global preset '{preset.Name}' Link: {outcome.Summary}");
        }

        return outcome;
    }

    /// <summary>Current answer of the OVRService restart guard (no restart is performed).</summary>
    public OvrServiceRestartAssessment AssessOvrServiceRestart()
    {
        Oculus.Refresh(force: true);
        return GlobalPresetApplier.AssessRestart(new OvrServiceRestartInputs
        {
            Session = LinkConnection.GetCapabilities(),
            ServiceExists = Oculus.ServiceExists,
            ServiceRunning = Oculus.IsServiceRunning,
            MutationInProgress = Oculus.IsMutationInProgress,
            ProcessElevated = StartupRegistration.IsProcessElevated,
            PersonalProfileActive = IsGameProfileActive,
            PersonalProfileName = ActiveProfileName
        });
    }

    /// <summary>
    /// Explicit, user-confirmed OVRService restart offered after a troubleshooting preset. Re-checks the guard
    /// immediately before acting, then reads the Link registry back to confirm nothing reverted, and applies
    /// the runtime-only Debug Tool globals again (an OVRService restart discards them). Blocking: call off the UI thread.
    /// </summary>
    public OvrServiceRestartOutcome RestartOvrServiceAndVerifyGlobals(string reason)
    {
        var assessment = AssessOvrServiceRestart();
        SessionFlightRecorder.Mutation(
            "global-preset",
            "OvrServiceRestart",
            $"reason={reason} availability={assessment.Availability}",
            nameof(RestartOvrServiceAndVerifyGlobals));
        if (!assessment.Allowed)
        {
            Log.Info($"OVRService restart ({reason}) not performed — {assessment.Message}");
            return new OvrServiceRestartOutcome(false, false, assessment.Message, Attempted: false);
        }

        var restartSummary = Oculus.Restart();
        var parts = new List<string> { restartSummary };
        Oculus.Refresh(force: true);
        var restarted = GlobalPresetApplier.RestartSucceeded(restartSummary, Oculus.IsServiceRunning);

        // Operational settle time before the read-back and CLI re-apply; not a verified Meta requirement.
        Thread.Sleep(TimeSpan.FromSeconds(3));
        var verify = Link.VerifyStored(Settings.Current.LinkSettings);
        parts.Add("After the restart: " + verify.Summary);
        if (verify.Succeeded)
        {
            Log.Info($"OVRService restart ({reason}) — {verify.Summary}");
        }
        else
        {
            Log.Warn($"OVRService restart ({reason}) — Link registry changed or could not be read: {verify.Summary}");
        }

        if (Oculus.IsServiceRunning)
        {
            var caps = LinkConnection.GetCapabilities();
            if (caps.AllowsOculusDebugTool && DebugTool.IsAvailable && !IsGameProfileActive)
            {
                parts.Add("Runtime settings applied again: " + ApplyGlobalGameSettings(includeOdt: true));
            }
        }

        parts.Add(restarted
            ? "Reconnect Air Link so the next stream starts with these settings."
            : Oculus.IsServiceRunning
                ? "OVRService was not restarted, so Meta may still use the settings it loaded earlier."
                : "OVRService is not running; start it from Service & Startup, then reconnect Air Link.");
        var summary = string.Join(" ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
        Log.Info($"OVRService restart ({reason}): {summary}");
        return new OvrServiceRestartOutcome(restarted, verify.Succeeded, summary);
    }

    /// <summary>Applies Meta Link registry only when the current session uses Meta's pipeline.</summary>
    public string ApplyMetaLinkSettings(LinkSettings settings, bool deleteUnsetOverrides = true)
    {
        var caps = LinkConnection.GetCapabilities();
        if (!caps.AllowsMetaLinkRegistry)
        {
            Log.Info($"Skipped Meta Link apply — {caps.MetaLinkSkipMessage}");
            return caps.MetaLinkSkipMessage;
        }

        var result = Link.Apply(settings, deleteUnsetOverrides);
        if (result.Succeeded)
        {
            Log.Info(result.Summary);
        }
        else
        {
            Log.Error($"Meta Link apply failed — {result.Summary}");
        }

        return result.Summary;
    }

    /// <summary>
    /// Detect GPU tier and apply matching Link + global game presets (no NVIDIA driver registry writes).
    /// </summary>
    public string ApplyGpuRecommendedPresets()
    {
        var recommendation = Gpu.GetRecommendation(forceRefresh: true);
        if (recommendation is null)
        {
            return "No GPU detected — could not apply recommended presets.";
        }

        Settings.Current.LinkSettings = recommendation.Link.Clone();
        Settings.Current.DefaultGameSettings = recommendation.Game.Clone();
        Settings.Save();

        var parts = new List<string>
        {
            $"GPU {recommendation.Adapter.Name} ({recommendation.Adapter.TierLabel})",
            $"Link → {recommendation.LinkPresetName}",
            $"Globals → {recommendation.GlobalPresetName}"
        };

        parts.Add(ApplyMetaLinkSettings(Settings.Current.LinkSettings, deleteUnsetOverrides: true));
        parts.Add(ApplyGlobalGameSettings(includeOdt: true));
        parts.Add(recommendation.Rationale);

        var summary = string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        Log.Info("Applied GPU recommended presets — " + summary);
        return summary;
    }

    private ProfileStepResult ApplyPcvrProfile(PcvrProfilePreferences preferences) =>
        PcvrProfiles.Apply(preferences, BuildPcvrProfileContext(preferences), new HeadsetPcvrProfileActions(this));

    private PcvrProfileContext BuildPcvrProfileContext(PcvrProfilePreferences preferences)
    {
        VrSessionCapabilities caps;
        try
        {
            caps = LinkConnection.GetCapabilities();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            caps = new VrSessionCapabilities { Kind = VrConnectionKind.Unknown, SessionActive = false, Banner = ex.Message };
        }

        var context = new PcvrProfileContext
        {
            SessionActive = caps.SessionActive,
            ActiveProvider = DescribeActiveProvider(caps),
            TrustedSerial = Settings.Current.Headset.TrustedSerial,
            ExperimentalGpuOptIn = Settings.Current.Headset.ExperimentalGpuMaximumEnabled,
            ThermalReapplyBlocked = Headset.PerformanceSession?.AutomaticReapplyBlocked == true
        };
        if (preferences.ExperimentalGpuMaximum != true || !context.ExperimentalGpuOptIn || !context.SessionActive)
        {
            return context;
        }

        try
        {
            var identity = Headset.ReadIdentity(Settings.Current.Headset);
            context = context with
            {
                HeadsetSerial = identity.Serial,
                AdbSerial = identity.AdbSerial,
                Model = identity.Model,
                HeadsetReady = identity.IsReady && identity.IsVrHeadset && !identity.IsRogue && identity.IsTrusted
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            return context;
        }

        if (!context.HeadsetReady || string.IsNullOrWhiteSpace(context.AdbSerial))
        {
            return context;
        }

        var thermal = Headset.ReadThermal(context.AdbSerial);
        string? fingerprint = null;
        try
        {
            fingerprint = Adb.GetProp(context.AdbSerial, "ro.build.fingerprint");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            fingerprint = null;
        }

        return context with
        {
            BatteryCelsius = thermal.HeadsetReachable ? thermal.BatteryCelsius : null,
            Fingerprint = fingerprint
        };
    }

    private static string? DescribeActiveProvider(VrSessionCapabilities caps)
    {
        if (!caps.SessionActive)
        {
            return null;
        }

        return caps.Kind switch
        {
            VrConnectionKind.MetaWiredLink or VrConnectionKind.MetaAirLink or VrConnectionKind.MetaLinkUnknownTransport => "Meta Quest Link",
            VrConnectionKind.VirtualDesktop => "Virtual Desktop",
            _ => null
        };
    }

    private sealed class HeadsetPcvrProfileActions : IPcvrProfileActions
    {
        private readonly App _app;
        public HeadsetPcvrProfileActions(App app) => _app = app;

        public bool OwnsRestore { get; private set; }

        public string ApplyExperimentalGpu(PcvrProfileContext context)
        {
            OwnsRestore = false;
            var serial = context.AdbSerial ?? string.Empty;
            string? current;
            try
            {
                current = _app.Adb.GetProp(serial, ExperimentalGpuPolicy.PropertyName);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
            {
                throw new InvalidOperationException("The current GPU level was not read. The profile did not write it and did not launch a provider. " + ex.GetType().Name);
            }

            if (!PcvrProfileLifecycle.OwnsNewGpuOverride(current))
            {
                return "GPU level 7 was already applied. This profile did not take ownership and will not restore it when the game exits. No streaming provider was launched.";
            }

            var result = _app.Headset.ApplyTrustedExperimentalGpu(serial, context.Model, context.Fingerprint);
            if (result.Status != PropertyTransactionStatus.Verified)
            {
                throw new InvalidOperationException(result.ToDisplayText());
            }

            OwnsRestore = true;
            return result.Summary + " This profile will restore it when the game exits. No streaming provider was launched.";
        }

        public string RestoreExperimentalGpu(string serial)
        {
            var result = _app.Headset.RestoreTrustedExperimentalGpu(serial);
            if (result.Status == PropertyTransactionStatus.Failed)
            {
                throw new InvalidOperationException(result.ToDisplayText());
            }

            return result.Summary;
        }
    }

    private string TryApplyCustomAdb(IReadOnlyList<string> commands) => ApplyCustomAdbResult(commands).Summary;

    private ProfileStepResult ApplyCustomAdbResult(IReadOnlyList<string> commands)
    {
        if (commands.Count == 0)
        {
            return new("ADB", ProfileStepStatus.Skipped, string.Empty);
        }

        try
        {
            // Explicit profile/custom ADB. Saved commands do not keep a background watcher alive.
            var quest = Headset.ReadIdentity(Settings.Current.Headset);
            if (!quest.IsVrHeadset || !quest.IsReady || quest.IsRogue || string.IsNullOrWhiteSpace(quest.AdbSerial))
            {
                return new("ADB", ProfileStepStatus.Skipped, quest.IsIgnored
                    ? "Custom ADB skipped (not a VR headset)."
                    : quest.IsRogue
                        ? "Custom ADB skipped (untrusted headset)."
                        : "Custom ADB skipped (no VR headset).");
            }

            if (Settings.Current.Headset.RequireTrustedHeadset && !quest.IsTrusted)
            {
                return new("ADB", ProfileStepStatus.Skipped, "Custom ADB skipped (trust this headset first, or disable the trusted-headset requirement).");
            }

            return new("ADB", ProfileStepStatus.Succeeded, CustomCommands.ApplyAdb(commands, quest.AdbSerial));
        }
        catch (Exception ex)
        {
            return new("ADB", ProfileStepStatus.Failed, ex.Message);
        }
    }
}
