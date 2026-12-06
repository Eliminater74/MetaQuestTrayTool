using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.VrDesktop;

namespace MetaQuestTrayTool.Views.Pages;

public partial class PerformancePage : System.Windows.Controls.UserControl, IShellPage
{
    // PC samples come from the shared telemetry hub (one collector for every consumer). This page holds a
    // subscription only while monitoring runs and the page is visible; without it, nothing is collected for it.
    private Services.Modules.TelemetrySubscription? _pcSubscription;
    private TimeSpan _pcInterval = TimeSpan.FromSeconds(5);
    private long _lastPcSequence;
    private readonly List<double> _gpuHistory = [];
    private readonly List<TelemetryMetric> _latest = [];
    private readonly List<TelemetryMetric> _shown = [];
    private readonly LivePerformanceMonitor _monitor = new();
    private bool _monitoring;
    private int _headsetFlight;
    private bool _loading = true;
    private OverlayIpcServer? _overlay;
    internal DesktopWorkspaceHost DesktopViewing { get; } = new();
    private DashboardTelemetry? _dashboardTelemetry;
    private volatile bool _desktopTimingVisible;
    private string _overlaySnapshot = "no-sample";
    private sealed class BenchmarkRun : CancellationTokenSource
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    private BenchmarkRun? _benchmark;
    private string? _lastPerformanceNotice;

    // TEL-008: per-frame SteamVR timing from the overlay companion. The status timer runs only while the pipe is
    // running and the page is visible; it reads the in-memory store and never talks to SteamVR or adb.
    private SteamVrFrameTimingStore _frames = new();
    private readonly DispatcherTimer _framesTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public PerformancePage()
    {
        InitializeComponent();
        IntervalBox.Items.Add(new ComboBoxItem { Content = "2 seconds", Tag = 2 });
        IntervalBox.Items.Add(new ComboBoxItem { Content = "5 seconds", Tag = 5 });
        IntervalBox.Items.Add(new ComboBoxItem { Content = "10 seconds", Tag = 10 });
        IntervalBox.SelectedIndex = 1;
        BenchmarkBox.Items.Add(new ComboBoxItem { Content = "30 seconds", Tag = 30 });
        BenchmarkBox.Items.Add(new ComboBoxItem { Content = "60 seconds", Tag = 60 });
        BenchmarkBox.Items.Add(new ComboBoxItem { Content = "5 minutes", Tag = 300 });
        BenchmarkBox.SelectedIndex = 0;
        ComparisonBox.Items.Add(new ComboBoxItem { Content = "PC GPU A/B", Tag = ComparisonOrder.Ab });
        ComparisonBox.Items.Add(new ComboBoxItem { Content = "PC GPU ABBA", Tag = ComparisonOrder.Abba });
        ComparisonBox.SelectedIndex = 0;
        _framesTimer.Tick += (_, _) => ShowSteamVrTiming();
        _loading = false;
        IsVisibleChanged += (_, _) =>
        {
            SyncTimer();
            UpdateDesktopTimingVisibility();
        };
        Unloaded += (_, _) =>
        {
            _monitoring = false;
            _monitor.Stop();
            SyncTimer();
            _framesTimer.Stop();
            _desktopTimingVisible = false;
            _benchmark?.Cancel();
        };
        SummaryText.Text = "Monitoring is stopped. No headset polling is running.";
    }

    public void CancelOwnedSessions()
    {
        _monitoring = false;
        SyncTimer();
        _framesTimer.Stop();
        _monitor.Stop();
        _benchmark?.Cancel();
        StopDashboard();
    }

    internal void UpdateDesktopTimingVisibility()
    {
        _desktopTimingVisible = IsVisible && Window.GetWindow(this)?.WindowState != WindowState.Minimized;
        if (_desktopTimingVisible && _overlay?.IsRunning == true)
        {
            _framesTimer.Start();
            ShowSteamVrTiming();
        }
        else
        {
            _framesTimer.Stop();
        }
    }

    public void Refresh()
    {
        if (!_monitoring)
        {
            SummaryText.Text = "Monitoring is stopped. Headset samples run only from the button.";
        }

        ShowThermalWatch();
    }

    private void Analyze_Click(object sender, RoutedEventArgs e)
    {
        var when = DateTimeOffset.Now;
        var headset = HeadsetPerformanceSample.Parse(LogBox.Text ?? string.Empty, TimeSpan.FromSeconds(10));
        var pasted = new List<TelemetryMetric>();
        pasted.AddRange(HeadsetTelemetry.FromSample(headset, when, "pasted-log"));
        pasted.AddRange(StreamingTelemetry.Parse(LogBox.Text, "pasted-log", when));
        var metrics = LivePerformanceMonitor.Label(pasted, EvidenceKind.PastedLog, when).ToList();
        metrics.AddRange(LivePerformanceMonitor.Label(
            _latest.Where(metric => metric.Source == "nvidia-smi" || metric.Name == "PcCpuUtilization").ToList(),
            EvidenceKind.LiveSample,
            when));
        Show(metrics, headset.ToDisplayText(), EvidenceKind.PastedLog);
    }

    private async void HeadsetSample_Click(object sender, RoutedEventArgs e)
    {
        if (!TelemetryCollectionPolicy.AllowHeadsetAdb(pcvrSessionActive: false, userRequested: true))
        {
            return;
        }

        SummaryText.Text = "Sampling headset logcat for 10 seconds…";
        try
        {
            var sample = await Task.Run(() => App.Instance.Headset.CapturePerformanceSampleModel(
                App.Instance.Settings.Current.Headset, TimeSpan.FromSeconds(10)));
            var when = DateTimeOffset.Now;
            var metrics = HeadsetTelemetry.FromSample(sample, when, "headset").ToList();
            metrics.AddRange(StreamingTelemetry.Parse(string.Join('\n', sample.Samples.Select(item => item.RawLine)), "headset", when));
            _monitor.TryRecord(metrics, EvidenceKind.RuntimeEvidence, when);
            Show(LivePerformanceMonitor.Label(metrics, EvidenceKind.RuntimeEvidence, when), sample.ToDisplayText(), EvidenceKind.RuntimeEvidence);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
        {
            ReportBox.Text = ex.Message;
            _overlaySnapshot = ReportBox.Text;
        }
    }

    private async void PcSample_Click(object sender, RoutedEventArgs e) => await SamplePcAsync();

    private async void HeadsetHardware_Click(object sender, RoutedEventArgs e)
    {
        if (!TelemetryCollectionPolicy.AllowHeadsetAdb(pcvrSessionActive: false, userRequested: true))
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _headsetFlight, 1, 0) != 0)
        {
            HardwareBox.Text = "A headset sample is already running.";
            return;
        }

        HardwareBox.Text = "Reading headset CPU/GPU…";
        try
        {
            var settings = App.Instance.Settings.Current.Headset;
            var sample = await Task.Run(() => App.Instance.Headset.ReadHardwareSample(settings)).ConfigureAwait(true);
            ShowHardware(sample);
            var when = DateTimeOffset.Now;
            _monitor.TryRecord(sample.ToTelemetry(when, "headset"), EvidenceKind.LiveSample, when);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
        {
            HardwareBox.Text = "Headset CPU/GPU not read: " + ex.Message;
        }
        finally
        {
            Interlocked.Exchange(ref _headsetFlight, 0);
            ShowThermalWatch();
        }
    }

    private void ShowHardware(HeadsetHardwareSample sample)
    {
        var headset = App.Instance.Settings.Current.Headset;
        int? Requested(MetaQuestTrayTool.Models.HeadsetPerformanceLevel level) =>
            level == MetaQuestTrayTool.Models.HeadsetPerformanceLevel.AppDefault ? null : (int)level;
        HardwareBox.Text = sample.ToDisplayText(Requested(headset.EffectiveCpuLevel), Requested(headset.EffectiveGpuLevel))
            + Environment.NewLine + "Sampled " + sample.SampledUtc.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + ".";
    }

    private int _connectionCheck;

    /// <summary>USB-001: explicit, read-only; no ADB, no device reset, no power change.</summary>
    private async void UsbCheck_Click(object sender, RoutedEventArgs e)
    {
        if (Interlocked.CompareExchange(ref _connectionCheck, 1, 0) != 0)
        {
            return;
        }

        ConnectionBox.Text = "Reading USB devices…";
        try
        {
            var trusted = App.Instance.Settings.Current.Headset.TrustedSerial;
            bool? link;
            try
            {
                // Same session probe the page already uses on the UI thread; it does not use ADB.
                var caps = App.Instance.LinkConnection.GetCapabilities();
                link = caps.SessionActive && caps.Kind is Models.VrConnectionKind.MetaWiredLink or Models.VrConnectionKind.MetaLinkUnknownTransport;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                link = null;
            }

            var report = await Task.Run(() =>
            {
                var (devices, error) = Services.Diagnostics.UsbTopologyReader.ReadMetaDevices();
                return Services.Diagnostics.UsbLinkDiagnostics.Diagnose(devices, trusted, link, error, DateTimeOffset.UtcNow);
            }).ConfigureAwait(true);
            ConnectionBox.Text = report.ToDisplayText();
            App.Instance.Log.Info("USB Link check: " + string.Join(" | ", report.Findings.Select(finding => finding.Text)));
        }
        finally
        {
            Interlocked.Exchange(ref _connectionCheck, 0);
        }
    }

    /// <summary>NET-001: explicit, read-only; the headset part runs one ADB command only if a trusted headset is ready.</summary>
    private async void NetworkCheck_Click(object sender, RoutedEventArgs e)
    {
        if (Interlocked.CompareExchange(ref _connectionCheck, 1, 0) != 0)
        {
            return;
        }

        ConnectionBox.Text = "Reading network interfaces…";
        App.Instance.HeadsetWatch?.BeginManualAdb();
        try
        {
            var settings = App.Instance.Settings.Current.Headset;
            var report = await Task.Run(() =>
            {
                var (interfaces, error) = Services.Diagnostics.HostNetworkReader.ReadInterfaces();
                Services.Diagnostics.HeadsetWifiInfo? headset;
                try
                {
                    headset = App.Instance.Headset.ReadHeadsetWifi(settings);
                }
                catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
                {
                    headset = null;
                }

                var route = Services.Diagnostics.HostNetworkReader.BestInterfaceFor(headset?.Address);
                var routed = route is int index ? interfaces.FirstOrDefault(item => item.Index == index) : null;
                var usesWifi = (routed ?? interfaces.FirstOrDefault(item => item.HasGateway && !item.IsVirtual))?.Type == Services.Diagnostics.HostLinkType.WiFi;
                var wifi = usesWifi ? Services.Diagnostics.HostNetworkReader.ReadWifi() : null;
                return Services.Diagnostics.NetworkDiagnostics.Diagnose(interfaces, wifi, headset, route, error, DateTimeOffset.UtcNow);
            }).ConfigureAwait(true);
            ConnectionBox.Text = report.ToDisplayText();
            App.Instance.Log.Info("Network check: " + string.Join(" | ", report.Findings.Select(finding => finding.Text)));
        }
        finally
        {
            App.Instance.HeadsetWatch?.EndManualAdb();
            Interlocked.Exchange(ref _connectionCheck, 0);
        }
    }

    private void ShowSteamVrTiming()
    {
        var now = DateTimeOffset.UtcNow;
        if (!_frames.IsFresh(now))
        {
            SteamVrTimingText.Text = _overlay?.IsRunning == true
                ? "Waiting for SteamVR frames from the overlay companion. It attaches only if SteamVR is already running and an application is submitting frames."
                : "Start PureFusion VR to receive SteamVR frame timings.";
            return;
        }

        // About five seconds at 120 Hz, enough frames for a 1% low.
        var summary = _frames.Recent(600, now);
        SteamVrTimingText.Text = summary.ToDisplayText();
        if (_monitoring)
        {
            var stamped = DateTimeOffset.Now;
            _monitor.TryRecord(summary.ToTelemetry(stamped), EvidenceKind.LiveSample, stamped);
        }
    }

    private void ShowThermalWatch()
    {
        var session = App.Instance.Headset.PerformanceSession;
        ThermalWatchText.Text = session is null ? "Thermal watch unavailable." : session.Status.ToDisplayText(DateTimeOffset.UtcNow);
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        _monitoring = true;
        _monitor.Start();
        SyncTimer();
        SummaryText.Text = "Monitoring is running while this page is visible. Headset ADB stays off unless a PCVR session is already active.";
    }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        _monitoring = false;
        _monitor.Pause();
        SyncTimer();
        SummaryText.Text = "Monitoring paused. No headset sample is in progress from this page.";
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _monitoring = false;
        _monitor.Stop();
        _gpuHistory.Clear();
        DrawChart();
        SyncTimer();
        SummaryText.Text = "Monitoring stopped and the retained history was cleared.";
    }

    private void Overlay_Click(object sender, RoutedEventArgs e)
    {
        if (IsDashboardRunning)
        {
            StopDashboard();
            return;
        }

        StartDashboard();
    }

    internal bool IsDashboardRunning => _overlay is not null && OverlayProcessHost.IsRunning;

    internal string StartDashboard()
    {
        if (App.Instance.IsShuttingDown || MetaQuestTrayTool.Bridge.Security.InstallerActivity.UpgradeInProgress)
            return "Wait for Meta Quest Tray Tool Setup to finish.";

        if (IsDashboardRunning)
            return "PureFusion VR is running. Open its Desktop page in SteamVR.";
        if (_overlay is not null)
            StopDashboard();

        var app = App.Instance;
        var server = _overlay = new OverlayIpcServer();
        var telemetry = _dashboardTelemetry = new DashboardTelemetry(app.Telemetry);
        var frames = _frames;
        server.Start(() => _overlaySnapshot, frames: batch => frames.Append(batch, DateTimeOffset.UtcNow),
            dashboard: demand => ReadDashboard(app, telemetry, demand),
            cancelDashboardBenchmark: run =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (ReferenceEquals(_overlay, server) && _benchmark is { } benchmark && benchmark.Id == run)
                        benchmark.Cancel();
                });
            }, library: app.GameSessions.ReadDashboardLibrary,
            libraryCommand: app.GameSessions.HandleDashboardLibrary,
            observeSteamScene: app.GameSessions.ObserveSteamScene, workspace: DesktopViewing);
        var companion = OverlayProcessHost.TryStart(server.Token, () =>
        {
            telemetry.Dispose();
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (!ReferenceEquals(_overlay, server))
                    return;
                StopDashboard();
                SummaryText.Text = "The PureFusion VR companion exited. Start PureFusion VR to reconnect.";
            });
        });
        if (OverlayProcessHost.IsRunning)
        {
            OverlayButton.Content = "Stop PureFusion VR";
            UpdateDesktopTimingVisibility();
        }
        else
        {
            StopDashboard();
        }

        SummaryText.Text = companion;
        return companion;
    }

    private DashboardSnapshot ReadDashboard(App app, DashboardTelemetry telemetry, DashboardDemand demand)
    {
        var now = DateTimeOffset.UtcNow;
        telemetry.Update(demand, now);
        var benchmark = Volatile.Read(ref _benchmark);
        var snapshot = demand is DashboardDemand.Performance or DashboardDemand.System
            ? DashboardTelemetry.FromSample(app.Telemetry.Latest, now) : new DashboardSnapshot();
        if (demand == DashboardDemand.Home)
        {
            var profile = app.ActiveProfileName;
            snapshot = snapshot with { Profile = string.IsNullOrWhiteSpace(profile) ? "No active profile" : profile[..Math.Min(profile.Length, 80)] };
        }
        else if (demand == DashboardDemand.System)
        {
            var transport = app.LinkConnection.RecentDashboardTransport() switch
            {
                VrConnectionKind.MetaWiredLink => "Meta wired Link (USB)",
                VrConnectionKind.MetaAirLink => "Meta Air Link (wireless)",
                VrConnectionKind.MetaLinkUnknownTransport => "Meta Link (transport unknown)",
                _ => null
            };
            var modules = app.Modules.Hosts;
            snapshot = snapshot with
            {
                Windows = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                Transport = transport,
                Modules = $"PC telemetry {app.Telemetry.Host.State} / {modules.Count(host => host.State == Services.Modules.ModuleState.Active)} active"
            };
        }

        return snapshot with
        {
            BenchmarkId = demand == DashboardDemand.QuickSettings ? benchmark?.Id : null,
            CaptureDesktopFrames = _desktopTimingVisible || benchmark is not null
        };
    }

    internal void StopDashboard()
    {
        DesktopViewing.Leave();
        _dashboardTelemetry?.Dispose();
        _dashboardTelemetry = null;
        var server = _overlay;
        _overlay = null;
        if (server is not null)
        {
            OverlayProcessHost.Stop();
            server.Dispose();
            ReleaseIdleFrameStore();
        }
        App.Instance.GameSessions.ObserveSteamScene(null, DashboardSteamSceneState.Offline);

        _framesTimer.Stop();
        OverlayButton.Content = "Start PureFusion VR";
        SummaryText.Text = "PureFusion VR stopped.";
        ShowSteamVrTiming();
    }

    private void ReleaseIdleFrameStore()
    {
        if (_overlay is null && _benchmark is null)
            _frames = new SteamVrFrameTimingStore();
    }

    private void ScoreHistory_Click(object sender, RoutedEventArgs e)
    {
        var report = BenchmarkMath.FromPeriodicSamples("PC GPU %", _gpuHistory);
        ReportBox.Text = report.ToDisplayText() + Environment.NewLine
            + "This score does not restart SteamVR or change headset settings.";
        _overlaySnapshot = ReportBox.Text;
        SummaryText.Text = "PC history scored. 1% lows are unavailable for these periodic samples.";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Text report|*.txt",
            FileName = "pcvr-performance.txt"
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, ReportBox.Text ?? string.Empty);
        SummaryText.Text = "Saved " + dialog.FileName;
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e) => Export("CSV export|*.csv", "pcvr-performance.csv", TelemetryExport.ToCsv(_shown));

    private void ExportJson_Click(object sender, RoutedEventArgs e) => Export("JSON export|*.json", "pcvr-performance.json", TelemetryExport.ToJson(_shown));

    private void Export(string filter, string fileName, string contents)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = filter, FileName = fileName };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, contents);
        SummaryText.Text = "Saved " + dialog.FileName;
    }

    private async void Benchmark_Click(object sender, RoutedEventArgs e)
    {
        if (_benchmark is not null)
        {
            SummaryText.Text = "A PC benchmark is already running.";
            return;
        }

        var duration = BenchmarkBox.SelectedItem is ComboBoxItem { Tag: int seconds } ? seconds : 30;
        _benchmark = new BenchmarkRun();
        var token = _benchmark.Token;
        SummaryText.Text = duration.ToString() + " second PC benchmark started. Warm-up samples are discarded. SteamVR is not restarted.";
        // Warm-up is 5 s (the value passed below); SteamVR frames are taken only from the measured window after it.
        var measuredFrom = DateTimeOffset.UtcNow.AddSeconds(5);
        try
        {
            var result = await Task.Run(() => BenchmarkSession.Run(
                duration,
                5,
                () => DateTimeOffset.UtcNow,
                SampleGpuOnce,
                delay => Thread.Sleep(delay),
                token,
                "PC GPU %"));
            BenchmarkHistoryStore.Append(AppPaths.BenchmarkHistoryFile, result);
            var steamVr = _frames.Between(measuredFrom, DateTimeOffset.UtcNow);
            ReportBox.Text = result.ToDisplayText()
                + Environment.NewLine + Environment.NewLine
                + (steamVr.Frames > 0
                    ? "SteamVR frames during the measured window:" + Environment.NewLine + steamVr.ToDisplayText()
                    : "SteamVR per-frame timing: none received during this run (overlay companion not running, or SteamVR not running).");
            _overlaySnapshot = ReportBox.Text;
            SummaryText.Text = result.Cancelled
                ? "PC benchmark cancelled. No headset setting was changed."
                : steamVr.OnePercentLowFps is not null
                    ? "Benchmark finished. SteamVR 1% low comes from per-frame times. History was saved."
                    : "PC benchmark finished. 1% lows were not calculated from PC samples. History was saved.";
            App.Instance.TrayNotify("Benchmark", SummaryText.Text);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            ReportBox.Text = ex.Message;
            _overlaySnapshot = ReportBox.Text;
            App.Instance.TrayNotify("Benchmark", ex.Message);
        }
        finally
        {
            _benchmark?.Dispose();
            _benchmark = null;
            ReleaseIdleFrameStore();
        }
    }

    private async void Compare_Click(object sender, RoutedEventArgs e)
    {
        if (_benchmark is not null)
        {
            SummaryText.Text = "A timed run is already active.";
            return;
        }

        var order = ComparisonBox.SelectedItem is ComboBoxItem { Tag: ComparisonOrder selected } ? selected : ComparisonOrder.Ab;
        var duration = BenchmarkBox.SelectedItem is ComboBoxItem { Tag: int seconds } ? seconds : 30;
        _benchmark = new BenchmarkRun();
        var token = _benchmark.Token;
        SummaryText.Text = "Checking whether this PC run changes a setting.";
        try
        {
            var result = await Task.Run(() => SettingsComparison.Run(
                new ComparisonRequest
                {
                    Setting = "PC GPU %",
                    Baseline = "unchanged",
                    Candidate = "unchanged",
                    ChangesSetting = false,
                    Disruption = BenchmarkDisruption.NonDisruptive,
                    Order = order,
                    DurationSeconds = duration,
                    WarmupSeconds = 1
                },
                _ => throw new InvalidOperationException("A comparison that does not change a setting must not sample."),
                () => throw new InvalidOperationException("A comparison that does not change a setting must not sample."),
                () => null,
                () => DateTimeOffset.UtcNow,
                _ => throw new InvalidOperationException("A comparison that does not change a setting must not wait."),
                () => throw new InvalidOperationException("A comparison that does not change a setting must not restore."),
                token));
            ReportBox.Text = result.ToDisplayText() + Environment.NewLine
                + "Refresh, bitrate, and GPU-level comparisons are not offered from this page because they can interrupt the session.";
            _overlaySnapshot = ReportBox.Text;
            SummaryText.Text = result.Summary;
            App.Instance.TrayNotify("Benchmark", result.Summary);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            ReportBox.Text = ex.Message;
            _overlaySnapshot = ReportBox.Text;
            App.Instance.TrayNotify("Benchmark", ex.Message);
        }
        finally
        {
            _benchmark?.Dispose();
            _benchmark = null;
            ReleaseIdleFrameStore();
        }
    }

    private void CancelBenchmark_Click(object sender, RoutedEventArgs e)
    {
        _benchmark?.Cancel();
        SummaryText.Text = "Benchmark cancel requested. No process was killed.";
    }

    private static double? SampleGpuOnce()
    {
        // The benchmark samples about once a second; a result the monitor took within the last 0.5 s is reused
        // instead of starting a second nvidia-smi, and two probes never run at once.
        var snapshot = App.Instance.Telemetry.SampleNow(TimeSpan.FromMilliseconds(500));
        return snapshot?.Metrics.FirstOrDefault(metric => metric.Name == "PcGpuUtilization")?.Value;
    }

    private void Interval_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || IntervalBox.SelectedItem is not ComboBoxItem { Tag: int seconds })
        {
            return;
        }

        _pcInterval = TimeSpan.FromSeconds(seconds);
        _pcSubscription?.ChangeInterval(_pcInterval);
    }

    /// <summary>Subscribes to shared PC telemetry while monitoring runs and the page is visible; otherwise lets go.</summary>
    private void SyncTimer()
    {
        if (_monitoring && IsVisible)
        {
            _pcSubscription ??= App.Instance.Telemetry.Subscribe(
                "Performance page",
                _pcInterval,
                snapshot => Dispatcher.BeginInvoke(() => ApplyPcSnapshot(snapshot)));
        }
        else
        {
            _pcSubscription?.Dispose();
            _pcSubscription = null;
        }
    }

    private async Task SamplePcAsync()
    {
        // The Sample button: a fresh collection (or the one already running), shared with other consumers.
        var snapshot = await Task.Run(() => App.Instance.Telemetry.SampleNow(TimeSpan.Zero));
        if (snapshot is not null)
        {
            ApplyPcSnapshot(snapshot);
        }
    }

    private void ApplyPcSnapshot(Services.Modules.TelemetrySnapshot snapshot)
    {
        // A subscription callback and the Sample button can deliver the same snapshot; record it once.
        if (snapshot.Sequence <= _lastPcSequence)
        {
            return;
        }

        _lastPcSequence = snapshot.Sequence;
        _latest.Clear();
        _latest.AddRange(snapshot.Metrics);
        var gpu = _latest.FirstOrDefault(metric => metric.Name == "PcGpuUtilization" && metric.Value is not null)?.Value;
        if (gpu is double value)
        {
            _gpuHistory.Add(value);
            if (_gpuHistory.Count > 120)
            {
                _gpuHistory.RemoveAt(0);
            }

            DrawChart();
        }

        var now = DateTimeOffset.Now;
        if (_monitor.State == MonitorState.Running)
        {
            _monitor.TryRecord(_latest, EvidenceKind.LiveSample, now);
            MaybeSampleHeadset(now);
        }

        Show(LivePerformanceMonitor.Label(_latest, EvidenceKind.LiveSample, now), snapshot.Detail ?? "No PC sample.", EvidenceKind.LiveSample);
    }

    private void MaybeSampleHeadset(DateTimeOffset now)
    {
        var sessionActive = false;
        try
        {
            sessionActive = App.Instance.LinkConnection.GetCapabilities().SessionActive;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            sessionActive = false;
        }

        if (Interlocked.CompareExchange(ref _headsetFlight, 1, 0) != 0)
        {
            return;
        }

        if (!_monitor.TryReserveHeadsetSample(sessionActive, userRequestedHeadset: false, now))
        {
            Interlocked.Exchange(ref _headsetFlight, 0);
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var sample = App.Instance.Headset.CapturePerformanceSampleModel(
                    App.Instance.Settings.Current.Headset,
                    TimeSpan.FromSeconds(2));
                var stamped = DateTimeOffset.Now;
                var metrics = HeadsetTelemetry.FromSample(sample, stamped, "headset").ToList();
                metrics.AddRange(StreamingTelemetry.Parse(string.Join('\n', sample.Samples.Select(item => item.RawLine)), "headset", stamped));
                HeadsetHardwareSample? hardware = null;
                try
                {
                    // Same 15 s cadence and session gate as the logcat sample; one more adb process per tick.
                    hardware = App.Instance.Headset.ReadHardwareSample(App.Instance.Settings.Current.Headset);
                    metrics.AddRange(hardware.ToTelemetry(stamped, "headset"));
                }
                catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
                {
                    metrics.Add(TelemetryMetric.Unavailable("HeadsetGpuClock", "MHz", "kgsl", "headset", stamped, "Hardware sample failed: " + ex.GetType().Name));
                }

                Dispatcher.Invoke(() =>
                {
                    if (hardware is not null)
                    {
                        ShowHardware(hardware);
                    }

                    ShowThermalWatch();
                    _monitor.TryRecord(metrics, EvidenceKind.RuntimeEvidence, stamped);
                    Show(LivePerformanceMonitor.Label(metrics, EvidenceKind.RuntimeEvidence, stamped), sample.ToDisplayText(), EvidenceKind.RuntimeEvidence);
                });
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException)
            {
                try
                {
                    Dispatcher.Invoke(() => SummaryText.Text = "Headset session sample failed: " + ex.Message);
                }
                catch (InvalidOperationException)
                {
                }
            }
            finally
            {
                Interlocked.Exchange(ref _headsetFlight, 0);
            }
        });
    }

    private void Show(IReadOnlyList<TelemetryMetric> metrics, string evidence, EvidenceKind kind)
    {
        var findings = BottleneckAnalyzer.Analyze(metrics);
        var lines = metrics.Select(metric => metric.Availability == MetricAvailability.Available
            ? $"{metric.Name}: {metric.Value?.ToString("0.##") ?? metric.Text} {metric.Unit} [{metric.Quality}, {metric.Source}]"
            : $"{metric.Name}: unavailable ({metric.Note})");
        _shown.Clear();
        _shown.AddRange(metrics.Take(240));
        var banner = kind switch
        {
            EvidenceKind.PastedLog => "Source: pasted log. This is not live monitoring and it is not a property readback.",
            EvidenceKind.RuntimeEvidence => "Source: runtime headset sample. This is not a requested setting or a property readback.",
            EvidenceKind.PropertyReadback => "Source: property readback. This does not prove the panel rate or a GPU clock.",
            EvidenceKind.RequestedSetting => "Source: requested setting. This was not measured at runtime.",
            _ => "Source: live PC sample. Headset fields that were not sampled stay unavailable."
        };
        ReportBox.Text = banner + Environment.NewLine + evidence + Environment.NewLine + Environment.NewLine
            + string.Join(Environment.NewLine, lines) + Environment.NewLine + Environment.NewLine
            + BottleneckAnalyzer.ToDisplayText(findings);
        _overlaySnapshot = ReportBox.Text;
        SummaryText.Text = findings[0].Title;
        if ((findings[0].Title.Contains("bottleneck", StringComparison.OrdinalIgnoreCase)
                || findings[0].Title.Contains("thermal", StringComparison.OrdinalIgnoreCase))
            && !string.Equals(_lastPerformanceNotice, findings[0].Title, StringComparison.Ordinal))
        {
            _lastPerformanceNotice = findings[0].Title;
            App.Instance.TrayNotify("Performance", findings[0].Title);
        }
    }

    private void DrawChart()
    {
        ChartCanvas.Children.Clear();
        if (_gpuHistory.Count < 2 || ChartCanvas.ActualWidth < 10)
        {
            ChartCanvas.Width = Math.Max(ChartCanvas.ActualWidth, 300);
        }

        var width = ChartCanvas.ActualWidth > 10 ? ChartCanvas.ActualWidth : 640;
        var height = 110d;
        ChartCanvas.Width = width;
        ChartCanvas.Height = height;
        var accent = TryFindResource("AppAccentBrush") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.DeepSkyBlue;
        var line = new Polyline
        {
            Stroke = accent,
            StrokeThickness = 2
        };
        for (var i = 0; i < _gpuHistory.Count; i++)
        {
            var x = _gpuHistory.Count == 1 ? 0 : i * (width - 8) / (_gpuHistory.Count - 1);
            var y = height - 8 - Math.Clamp(_gpuHistory[i], 0, 100) / 100d * (height - 16);
            line.Points.Add(new System.Windows.Point(x + 4, y));
        }

        ChartCanvas.Children.Add(line);
    }
}
