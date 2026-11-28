using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Views.Pages;

public partial class HeadsetPage : System.Windows.Controls.UserControl, IShellPage
{
    private bool _loading;
    private int _trustRefreshVersion;

    // Reads only in-memory guard state (no ADB) and runs only while the page is visible.
    private readonly System.Windows.Threading.DispatcherTimer _watchStatusTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    public HeadsetPage()
    {
        InitializeComponent();
        _watchStatusTimer.Tick += (_, _) => ShowPerformanceWatchStatus();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                ShowPerformanceWatchStatus();
                _watchStatusTimer.Start();
                _ = LegacyHeadsetNotice.ShowAsync(LegacyHeadsetText);
            }
            else
            {
                _watchStatusTimer.Stop();
            }
        };
        foreach (var box in new[] { CpuBox, GpuBox })
            foreach (var level in Enum.GetValues<HeadsetPerformanceLevel>())
                Add(box, level == HeadsetPerformanceLevel.AppDefault ? "App default (no new override)" : $"Level {(int)level}", level);

        Add(TextureBox, "Device default", HeadsetTexturePreset.DeviceDefault);
        Add(TextureBox, "Default — Quest 1 (1216×1344)", HeadsetTexturePreset.Quest1);
        Add(TextureBox, "Default — Quest 2 / Pro (1440×1584)", HeadsetTexturePreset.Quest2);
        Add(TextureBox, "Default — Quest 3 / 3S (1680×1760)", HeadsetTexturePreset.Quest3);
        Add(TextureBox, "512", HeadsetTexturePreset.Square512);
        Add(TextureBox, "768", HeadsetTexturePreset.Square768);
        Add(TextureBox, "1024", HeadsetTexturePreset.Square1024);
        Add(TextureBox, "1280", HeadsetTexturePreset.Square1280);
        Add(TextureBox, "1536", HeadsetTexturePreset.Square1536);
        Add(TextureBox, "2048", HeadsetTexturePreset.Square2048);
        Add(TextureBox, "2560", HeadsetTexturePreset.Square2560);
        Add(TextureBox, "3072", HeadsetTexturePreset.Square3072);

        Add(FoveationModeBox, "App default (no new override)", HeadsetFoveationMode.AppDefault);
        Add(FoveationModeBox, "Dynamic", HeadsetFoveationMode.Dynamic);
        Add(FoveationModeBox, "Fixed", HeadsetFoveationMode.Fixed);
        Add(FfrBox, "Off (best quality)", HeadsetFfrLevel.Off);
        Add(FfrBox, "Low", HeadsetFfrLevel.Low);
        Add(FfrBox, "Medium", HeadsetFfrLevel.Medium);
        Add(FfrBox, "High", HeadsetFfrLevel.High);
        Add(FfrBox, "High Top — legacy/VrApi (OpenXR behaves as High)", HeadsetFfrLevel.HighTop);

        Add(ChromaBox, "App selected (default)", HeadsetChromaMode.AppSelected);
        Add(ChromaBox, "On", HeadsetChromaMode.On);
        Add(ChromaBox, "Off", HeadsetChromaMode.Off);

        foreach (var box in new[] { LocalDimmingBox, SubsampledFoveationBox })
        {
            Add(box, "App default (no new override)", HeadsetExperimentalOverride.AppDefault);
            Add(box, "Force off", HeadsetExperimentalOverride.ForceOff);
            Add(box, "Force on", HeadsetExperimentalOverride.ForceOn);
        }

        Add(CaptureSizeBox, "Device default (1024×1024)", HeadsetCaptureSize.DeviceDefault);
        Add(CaptureSizeBox, "640 × 480", HeadsetCaptureSize.Size640x480);
        Add(CaptureSizeBox, "1280 × 720", HeadsetCaptureSize.Size1280x720);
        Add(CaptureSizeBox, "1920 × 1080", HeadsetCaptureSize.Size1920x1080);
        Add(CaptureSizeBox, "1024 × 1024", HeadsetCaptureSize.Size1024x1024);
        Add(CaptureSizeBox, "1600 × 1600", HeadsetCaptureSize.Size1600x1600);

        Add(CaptureFpsBox, "Device default", HeadsetCaptureFps.DeviceDefault);
        Add(CaptureFpsBox, "24 fps — legacy / firmware-dependent", HeadsetCaptureFps.Fps24);
        Add(CaptureFpsBox, "30 fps — legacy / firmware-dependent", HeadsetCaptureFps.Fps30);
        Add(CaptureFpsBox, "60 fps — legacy / firmware-dependent", HeadsetCaptureFps.Fps60);

        Add(CaptureBitrateBox, "Device default (5 Mbps)", HeadsetCaptureBitrate.DeviceDefault);
        Add(CaptureBitrateBox, "5 Mbps", HeadsetCaptureBitrate.Mbps5);
        Add(CaptureBitrateBox, "10 Mbps", HeadsetCaptureBitrate.Mbps10);
        Add(CaptureBitrateBox, "15 Mbps", HeadsetCaptureBitrate.Mbps15);
        Add(CaptureBitrateBox, "20 Mbps", HeadsetCaptureBitrate.Mbps20);
        Add(CaptureBitrateBox, "30 Mbps", HeadsetCaptureBitrate.Mbps30);
        Add(CaptureBitrateBox, "40 Mbps", HeadsetCaptureBitrate.Mbps40);
        Add(ExperimentalRefreshRateBox, "Not selected", 0);
        Add(ExperimentalRefreshRateBox, "144 Hz experimental (Quest 3 property only)", 144);
        Add(ExperimentalRefreshRateBox, "207 Hz experimental (Quest 3 property only)", 207);
    }

    public void Refresh()
    {
        _loading = true;
        var headset = App.Instance.Settings.Current.Headset;
        ApplyOnConnectBox.IsChecked = headset.ApplyWhenHeadsetConnects;
        Select(CpuBox, headset.EffectiveCpuLevel);
        Select(GpuBox, headset.EffectiveGpuLevel);
        UpdateRefreshOptions(headset.TrustedModel);
        Select(TextureBox, headset.TextureSize);
        Select(RefreshBox, headset.RefreshRate);
        Select(FoveationModeBox, headset.EffectiveFoveationMode);
        Select(FfrBox, headset.Ffr == HeadsetFfrLevel.DeviceDefault ? HeadsetFfrLevel.Off : headset.Ffr);
        FfrBox.IsEnabled = headset.EffectiveFoveationMode == HeadsetFoveationMode.Fixed;
        Select(ChromaBox, headset.ChromaticAberration);
        Select(LocalDimmingBox, headset.LocalDimming);
        Select(SubsampledFoveationBox, headset.SubsampledFoveation);
        Select(CaptureSizeBox, headset.CaptureSize);
        Select(CaptureFpsBox, headset.CaptureFps);
        Select(CaptureBitrateBox, headset.CaptureBitrate);
        StereoBox.IsChecked = headset.StereoCapture;
        FullRateBox.IsChecked = headset.FullRateCapture;
        ExperimentalGpuBox.IsChecked = headset.ExperimentalGpuMaximumEnabled;
        ExperimentalRefreshBox.IsChecked = headset.ExperimentalRefreshEnabled;
        Select(ExperimentalRefreshRateBox, headset.ExperimentalRefreshHz ?? 0);
        RequireTrustBox.IsChecked = headset.RequireTrustedHeadset;
        CustomAdbBox.Text = string.Join(Environment.NewLine, headset.CustomAdbCommands);
        WirelessHostBox.Text = headset.WirelessHost ?? string.Empty;
        WirelessPortBox.Text = headset.WirelessPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        WirelessAutoBox.IsChecked = headset.WirelessAutoReconnect;
        _loading = false;
        ShowPassiveHeadsetStatus();
    }

    private void CheckAdb_Click(object sender, RoutedEventArgs e) => ProbeHeadsetIdentity();

    private void ComboPersist_Changed(object sender, SelectionChangedEventArgs e) => Persist_Changed(sender, e);

    private void Persist_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var headset = App.Instance.Settings.Current.Headset;
        headset.ApplyWhenHeadsetConnects = ApplyOnConnectBox.IsChecked == true;
        headset.CpuLevel = Read<HeadsetPerformanceLevel>(CpuBox, headset.EffectiveCpuLevel);
        headset.GpuLevel = Read<HeadsetPerformanceLevel>(GpuBox, headset.EffectiveGpuLevel);
        headset.CpuGpuLevel = HeadsetCpuGpuLevel.AppDefault;
        headset.TextureSize = Read<HeadsetTexturePreset>(TextureBox, headset.TextureSize);
        headset.RefreshRate = Read<HeadsetRefreshRate>(RefreshBox, headset.RefreshRate);
        headset.FoveationMode = Read<HeadsetFoveationMode>(FoveationModeBox, headset.EffectiveFoveationMode);
        headset.Ffr = Read<HeadsetFfrLevel>(FfrBox, headset.Ffr);
        FfrBox.IsEnabled = headset.EffectiveFoveationMode == HeadsetFoveationMode.Fixed;
        headset.ChromaticAberration = Read<HeadsetChromaMode>(ChromaBox, headset.ChromaticAberration);
        headset.LocalDimming = Read<HeadsetExperimentalOverride>(LocalDimmingBox, headset.LocalDimming);
        headset.SubsampledFoveation = Read<HeadsetExperimentalOverride>(SubsampledFoveationBox, headset.SubsampledFoveation);
        headset.CaptureSize = Read<HeadsetCaptureSize>(CaptureSizeBox, headset.CaptureSize);
        headset.CaptureFps = Read<HeadsetCaptureFps>(CaptureFpsBox, headset.CaptureFps);
        headset.CaptureBitrate = Read<HeadsetCaptureBitrate>(CaptureBitrateBox, headset.CaptureBitrate);
        headset.StereoCapture = StereoBox.IsChecked == true;
        headset.FullRateCapture = FullRateBox.IsChecked == true;
        headset.ExperimentalGpuMaximumEnabled = ExperimentalGpuBox.IsChecked == true;
        headset.ExperimentalRefreshEnabled = ExperimentalRefreshBox.IsChecked == true;
        var experimentalHz = Read(ExperimentalRefreshRateBox, headset.ExperimentalRefreshHz ?? 0);
        headset.ExperimentalRefreshHz = experimentalHz is 144 or 207 ? experimentalHz : null;
        headset.RequireTrustedHeadset = RequireTrustBox.IsChecked == true;
        var customAdb = CustomCommandSet.ParseLines(CustomAdbBox.Text);
        if (!customAdb.SequenceEqual(headset.CustomAdbCommands, StringComparer.Ordinal))
        {
            // A real edit is the user's own content, so it no longer waits for import review.
            headset.CustomAdbCommands = customAdb;
            headset.CustomAdbCommandsRequireReview = false;
        }
        headset.WirelessHost = string.IsNullOrWhiteSpace(WirelessHostBox.Text) ? null : WirelessHostBox.Text.Trim();
        if (int.TryParse(WirelessPortBox.Text?.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var port)
            && port is >= 1 and <= 65535)
        {
            headset.WirelessPort = port;
        }
        else
        {
            WirelessPortBox.Text = headset.WirelessPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        headset.WirelessAutoReconnect = WirelessAutoBox.IsChecked == true;
        App.Instance.Settings.Save();
        App.Instance.HeadsetWatch?.SyncWatch();
    }

    private void WirelessConnect_Click(object sender, RoutedEventArgs e)
    {
        Persist_Changed(this, new RoutedEventArgs());
        RunPrepared(() =>
        {
            var headset = App.Instance.Settings.Current.Headset;
            var host = (WirelessHostBox.Text ?? string.Empty).Trim();
            if (host.Length == 0)
            {
                throw new InvalidOperationException("Enter the headset LAN IP first.");
            }

            var port = headset.WirelessPort;
            var endpoint = AdbService.FormatEndpoint(host, port);
            var parts = endpoint.Split(':');
            headset.WirelessHost = parts[0];
            if (parts.Length > 1 && int.TryParse(parts[1], out var parsedPort))
            {
                headset.WirelessPort = parsedPort;
            }

            WirelessHostBox.Text = headset.WirelessHost ?? string.Empty;
            WirelessPortBox.Text = headset.WirelessPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var connectHost = headset.WirelessHost!;
            var connectPort = headset.WirelessPort;
            return () => App.Instance.Adb.ConnectWirelessHeadset(connectHost, connectPort, headset);
        });
    }

    private void WirelessPair_Click(object sender, RoutedEventArgs e)
    {
        Persist_Changed(this, new RoutedEventArgs());
        RunPrepared(() =>
        {
            var host = (WirelessHostBox.Text ?? string.Empty).Trim();
            if (host.Length == 0)
            {
                throw new InvalidOperationException("Enter the headset LAN IP first.");
            }

            if (!int.TryParse(PairingPortBox.Text?.Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var pairingPort)
                || pairingPort is < 1 or > 65535)
            {
                throw new InvalidOperationException(
                    "Enter the pairing port from Wireless debugging → Pair device with pairing code.");
            }

            var code = (PairingCodeBox.Text ?? string.Empty).Trim();
            return () => App.Instance.Adb.PairWireless(host, pairingPort, code);
        }, () => PairingCodeBox.Text = string.Empty);
    }

    private void WirelessDisconnect_Click(object sender, RoutedEventArgs e)
    {
        Persist_Changed(this, new RoutedEventArgs());
        Run(() =>
        {
            var headset = App.Instance.Settings.Current.Headset;
            if (string.IsNullOrWhiteSpace(headset.WirelessHost))
            {
                throw new InvalidOperationException(
                    "Enter the Quest LAN IP first. Disconnect will not drop every wireless ADB device.");
            }

            return App.Instance.Adb.DisconnectWireless(headset.WirelessHost, headset.WirelessPort);
        });
    }

    private async void WirelessTcpip_Click(object sender, RoutedEventArgs e)
    {
        Persist_Changed(this, new RoutedEventArgs());
        try
        {
            var headset = App.Instance.Settings.Current.Headset;
            var (summary, suggested) = await Task.Run(() =>
            {
                var text = App.Instance.Adb.EnableTcpipMode(headset.WirelessPort, out var host);
                return (text, host);
            }).ConfigureAwait(true);

            if (!string.IsNullOrWhiteSpace(suggested))
            {
                headset.WirelessHost = suggested;
                WirelessHostBox.Text = suggested;
            }

            App.Instance.Log.Info(summary);
            ResultText.Text = summary;
            App.Instance.Settings.Save();
            ProbeHeadsetIdentity();
        }
        catch (Exception ex)
        {
            App.Instance.Log.Warn(ex.Message);
            App.Instance.HeadsetAnnouncer.AnnounceHeadsetAction("Headset action failed. Check Log.");
            ResultText.Text = ex.Message;
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e) =>
        Run(() => App.Instance.Headset.Apply(App.Instance.Settings.Current.Headset));
    private void ResetOverrides_Click(object sender, RoutedEventArgs e) =>
        Run(() => App.Instance.Headset.ResetDocumentedOverrides(App.Instance.Settings.Current.Headset));
    private void ProxOn_Click(object sender, RoutedEventArgs e) =>
        Run(() => App.Instance.Headset.SetProximitySensor(true, App.Instance.Settings.Current.Headset));
    private void ProxOff_Click(object sender, RoutedEventArgs e) =>
        Run(() => App.Instance.Headset.SetProximitySensor(false, App.Instance.Settings.Current.Headset));
    private void GuardianPause_Click(object sender, RoutedEventArgs e) =>
        Run(() => App.Instance.Headset.SetGuardianPaused(true, App.Instance.Settings.Current.Headset));
    private void GuardianResume_Click(object sender, RoutedEventArgs e) =>
        Run(() => App.Instance.Headset.SetGuardianPaused(false, App.Instance.Settings.Current.Headset));

    private void SendText_Click(object sender, RoutedEventArgs e) =>
        RunPrepared(() =>
        {
            var text = PasteBox.Text ?? string.Empty;
            var settings = App.Instance.Settings.Current.Headset;
            return () => App.Instance.Headset.SendText(text, settings);
        });

    private void SmartScreenshot_Click(object sender, RoutedEventArgs e) =>
        RunScreenshot(() => App.Instance.CaptureScreenshot("Headset page"));

    private void HeadsetScreenshot_Click(object sender, RoutedEventArgs e) =>
        RunScreenshot(() => App.Instance.CaptureHeadsetScreenshot("Headset page"));

    private void OpenScreenshotsFolder_Click(object sender, RoutedEventArgs e)
    {
        OpenFolder(AppPaths.ScreenshotsDirectory, "screenshots");
    }

    private void OpenCapturesFolder_Click(object sender, RoutedEventArgs e)
    {
        OpenFolder(AppPaths.CapturesDirectory, "captures");
    }

    private void OpenFolder(string folder, string label)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            App.Instance.Log.Warn($"Could not open {label} folder: " + ex.Message);
            ResultText.Text = ex.Message;
        }
    }

    private void StartRecording_Click(object sender, RoutedEventArgs e) =>
        Run(() => App.Instance.Headset.SetRecording(App.Instance.Settings.Current.Headset, true));

    private void StopRecording_Click(object sender, RoutedEventArgs e) =>
        Run(() => App.Instance.Headset.SetRecording(App.Instance.Settings.Current.Headset, false));

    private void StopAndDownloadRecording_Click(object sender, RoutedEventArgs e)
    {
        ResultText.Text = "Stopping headset recording and downloading the newest video…";
        Run(() => App.Instance.Headset.StopAndDownloadLatestRecording(App.Instance.Settings.Current.Headset));
    }

    private void PerformanceSample_Click(object sender, RoutedEventArgs e)
    {
        ResultText.Text = "Capturing 10-second headset performance sample…";
        Run(() => App.Instance.Headset.CapturePerformanceSample(App.Instance.Settings.Current.Headset, TimeSpan.FromSeconds(10)));
    }

    private void Trust_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Persist_Changed(this, new RoutedEventArgs());
            var result = App.Instance.Headset.TrustCurrentHeadset(App.Instance.Settings.Current.Headset);
            App.Instance.Settings.Save();
            App.Instance.Log.Info(result);
            App.Instance.HeadsetAnnouncer.AnnounceHeadsetAction(result);
            ResultText.Text = result;
            ProbeHeadsetIdentity();
        }
        catch (Exception ex)
        {
            App.Instance.Log.Warn(ex.Message);
            App.Instance.HeadsetAnnouncer.AnnounceHeadsetAction("Headset action failed. Check Log.");
            ResultText.Text = ex.Message;
        }
    }

    private void ClearTrust_Click(object sender, RoutedEventArgs e)
    {
        var headset = App.Instance.Settings.Current.Headset;
        headset.TrustedSerial = null;
        headset.TrustedModel = null;
        App.Instance.Settings.Save();
        ShowPassiveHeadsetStatus();
        ResultText.Text = "Trusted headset cleared. The next connected Quest will be remembered.";
    }

    private void ShowPassiveHeadsetStatus()
    {
        var headset = App.Instance.Settings.Current.Headset;
        var adb = App.Instance.Adb;
        StatusText.Text = adb.ActivityMode == AdbActivityMode.Idle
            ? AdbSessionGate.HeadsetPageIdleText
            : adb.DescribeCachedStatus();
        RuntimeText.Text = "Battery / Wi‑Fi: not queried. Use Check ADB now, or wait for a PCVR session.";
        TrustText.Text = string.IsNullOrWhiteSpace(headset.TrustedSerial)
            ? "No trusted headset saved. Trust is checked when you use Check ADB now."
            : $"Saved trust: {headset.TrustedModel ?? "headset"} ({headset.TrustedSerial}). Not rechecked until Check ADB now or a PCVR session applies settings.";
        var pendingGpu = App.Instance.Headset.PerformanceSession?.PendingSummary;
        if (!string.IsNullOrWhiteSpace(pendingGpu))
        {
            TrustText.Text = pendingGpu + Environment.NewLine + TrustText.Text;
        }
        UpdateRefreshOptions(headset.TrustedModel);
        ShowPerformanceWatchStatus();
    }

    private void ShowPerformanceWatchStatus()
    {
        var session = App.Instance.Headset.PerformanceSession;
        PerformanceWatchText.Text = session is null
            ? "Thermal watch unavailable."
            : session.Status.ToDisplayText(DateTimeOffset.UtcNow);
    }

    private void SetAsideSnapshot_Click(object sender, RoutedEventArgs e)
    {
        var answer = System.Windows.MessageBox.Show(
            Window.GetWindow(this),
            "Set aside a CPU/GPU snapshot that belongs to a different headset?" + Environment.NewLine + Environment.NewLine
            + "Use this only when that other headset is no longer available. The file is kept as a .discarded copy, nothing is written to either headset, "
            + "and a level this app pinned on the other headset stays until that headset restarts.",
            App.AppName,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        Run(() => App.Instance.Headset.SetAsideForeignSnapshot(App.Instance.Settings.Current.Headset));
    }

    private async void ProbeHeadsetIdentity()
    {
        var version = Interlocked.Increment(ref _trustRefreshVersion);
        App.Instance.HeadsetWatch?.BeginManualAdb();
        StatusText.Text = "ADB: Manual check";
        try
        {
            var result = await Task.Run(() =>
            {
                var identity = App.Instance.Headset.ReadIdentity(App.Instance.Settings.Current.Headset);
                var status = App.Instance.Adb.DescribeCachedStatus();
                var runtime = identity.IsReady && identity.IsVrHeadset
                    ? "Battery / Wi‑Fi: " + (identity.Runtime?.Summary ?? "reading…")
                    : "Battery / Wi‑Fi: connect USB or wireless ADB to read.";
                return (identity.Summary, status, runtime, identity.Model);
            }).ConfigureAwait(true);

            if (!IsLoaded || version != _trustRefreshVersion)
            {
                return;
            }

            TrustText.Text = result.Summary;
            StatusText.Text = result.status;
            RuntimeText.Text = result.runtime;
            UpdateRefreshOptions(result.Model);
        }
        catch (Exception ex)
        {
            if (!IsLoaded || version != _trustRefreshVersion)
            {
                return;
            }

            TrustText.Text = "Could not read headset identity.";
            StatusText.Text = ex.Message;
            RuntimeText.Text = "Battery / Wi‑Fi: connect USB or wireless ADB to read.";
        }
        finally
        {
            App.Instance.HeadsetWatch?.EndManualAdb();
        }
    }

    private void UpdateRefreshOptions(string? model)
    {
        var wasLoading = _loading;
        _loading = true;
        try
        {
            RefreshBox.Items.Clear();
            var saved = App.Instance.Settings.Current.Headset.RefreshRate;
            var supported = HeadsetCapabilities.RefreshRates(model);
            foreach (var rate in supported)
                Add(RefreshBox, rate == HeadsetRefreshRate.DeviceDefault ? "Device default (no new override)" : rate.ToString()[2..] + " Hz", rate);
            if (!supported.Contains(saved))
                RefreshBox.Items.Add(new ComboBoxItem { Content = $"Saved {saved} (unsupported for this model)", Tag = saved, IsEnabled = false });
            Select(RefreshBox, saved);
        }
        finally { _loading = wasLoading; }
    }

    private void Run(Func<string> action) => RunPrepared(() => action);

    private async void RunPrepared(Func<Func<string>> prepare, Action? completed = null)
    {
        App.Instance.HeadsetWatch?.BeginManualAdb();
        try
        {
            Persist_Changed(this, new RoutedEventArgs());
            // Capture and validate all WPF input on the UI thread before starting ADB work.
            var action = prepare();
            var result = await Task.Run(action).ConfigureAwait(true);
            completed?.Invoke();
            App.Instance.Log.Info(result);
            App.Instance.HeadsetAnnouncer.AnnounceHeadsetAction(result);
            ResultText.Text = result;
            App.Instance.Settings.Save();
        }
        catch (Exception ex)
        {
            App.Instance.Log.Warn(ex.Message);
            App.Instance.HeadsetAnnouncer.AnnounceHeadsetAction("Headset action failed. Check Log.");
            ResultText.Text = ex.Message;
        }
        finally
        {
            App.Instance.HeadsetWatch?.EndManualAdb();
            ShowPerformanceWatchStatus();
        }
    }

    private async void RunScreenshot(Func<string> action)
    {
        try
        {
            Persist_Changed(this, new RoutedEventArgs());
            ResultText.Text = "Taking screenshot…";
            var result = await Task.Run(action).ConfigureAwait(true);
            ResultText.Text = result;
            App.Instance.Settings.Save();
        }
        catch (Exception ex)
        {
            App.Instance.Log.Warn(ex.Message);
            App.Instance.HeadsetAnnouncer.AnnounceScreenshotFailed();
            ResultText.Text = ex.Message;
        }
    }

    private static void Add(System.Windows.Controls.ComboBox box, string label, object tag) =>
        box.Items.Add(new ComboBoxItem { Content = label, Tag = tag });

    private static void Select(System.Windows.Controls.ComboBox box, object value)
    {
        foreach (ComboBoxItem item in box.Items)
        {
            if (Equals(item.Tag, value))
            {
                box.SelectedItem = item;
                return;
            }
        }

        if (box.Items.Count > 0)
        {
            box.SelectedIndex = 0;
        }
    }

    private static T Read<T>(System.Windows.Controls.ComboBox box, T fallback) =>
        box.SelectedItem is ComboBoxItem { Tag: T value } ? value : fallback;
}
