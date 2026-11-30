using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Bridge;

namespace MetaQuestTrayTool.Views.Pages;

public partial class ServiceStartupPage : System.Windows.Controls.UserControl, IShellPage
{
    private bool _loading;

    public ServiceStartupPage()
    {
        InitializeComponent();
    }

    public void Refresh()
    {
        _loading = true;
        App.Instance.Oculus.Refresh();
        StartAsAdminBox.IsChecked = App.Instance.Settings.Current.AutomaticElevation;
        ElevationStatusText.Text = App.Instance.StartupRegistration.DescribeStatus();
        BridgeEnabledBox.IsChecked = App.Instance.Settings.Current.Bridge.Enabled;
        BridgeAllowChangesBox.IsChecked = App.Instance.Settings.Current.Bridge.AllowChanges;
        BridgeAllowChangesBox.IsEnabled = App.Instance.Settings.Current.Bridge.Enabled;
        BridgeStatusText.Text = App.Instance.Bridge.IsListening ? "Bridge listening." : "Bridge not listening.";
        var service = App.Instance.Settings.Current.Service;
        StartOnToolBox.IsChecked = service.StartServiceWhenToolStarts;
        StopOnExitBox.IsChecked = service.StopServiceWhenToolExits;
        RestartOnWakeBox.IsChecked = service.RestartServiceWhenComputerWakes
                                     || App.Instance.Settings.Current.Power.RestartServiceAfterSleep;
        var dash = App.Instance.Settings.Current.DashToSteamVr;
        DashOpenXrBox.IsChecked = dash.SwitchOpenXrToSteamVr;
        PreventDashBox.IsChecked = App.Instance.DashToSteamVr.IsPreventDashLaunchEnabled()
                                   || dash.PreferPreventDashLaunch;
        NoUpdatesWithDashBox.IsChecked = dash.AlsoSetNoUpdatesWithPreventDash;
        RestartOvrOnSteamVrExitBox.IsChecked = dash.RestartOvrServiceWhenSteamVrExits;
        LoadCoreChannelBox();
        DashPathText.Text = App.Instance.DashToSteamVr.DescribeSteamVrPaths();
        PreventDashStatusText.Text = App.Instance.DashToSteamVr.DescribePreventDashLaunch();
        CoreChannelStatusText.Text = App.Instance.DashToSteamVr.DescribeCoreChannel();
        ServiceStatusText.Text = $"{OculusRuntimeService.ServiceName}: {App.Instance.Oculus.ServiceStatus}";
        OvrServiceBootStartBox.IsChecked = App.Instance.Oculus.IsBootStartEnabled();
        OvrServiceBootStatusText.Text = App.Instance.Oculus.DescribeBootStartMode()
                                        + (service.PreferManualOvrServiceAtBoot
                                            ? " · Tray will re-apply Manual if Meta resets this to Automatic."
                                            : string.Empty);
        UpdateServiceButtons();
        _loading = false;
    }

    private void LoadCoreChannelBox()
    {
        CoreChannelBox.Items.Clear();
        var live = App.Instance.DashToSteamVr.ReadCoreChannel();
        foreach (var channel in DashToSteamVrService.KnownCoreChannels)
        {
            CoreChannelBox.Items.Add(new ComboBoxItem
            {
                Content = channel switch
                {
                    "LIVE" => "LIVE — Stable",
                    "PublicTest" => "PublicTest — Public Test Channel (beta)",
                    "NO_UPDATES" => "NO_UPDATES — Block Meta updates",
                    _ => channel
                },
                Tag = channel
            });
        }

        if (!string.IsNullOrWhiteSpace(live)
            && DashToSteamVrService.KnownCoreChannels.All(c =>
                !string.Equals(c, live, StringComparison.OrdinalIgnoreCase)))
        {
            CoreChannelBox.Items.Add(new ComboBoxItem
            {
                Content = $"{live} — current (custom)",
                Tag = live
            });
        }

        for (var i = 0; i < CoreChannelBox.Items.Count; i++)
        {
            if (CoreChannelBox.Items[i] is ComboBoxItem { Tag: string tag }
                && string.Equals(tag, live, StringComparison.OrdinalIgnoreCase))
            {
                CoreChannelBox.SelectedIndex = i;
                return;
            }
        }

        if (CoreChannelBox.Items.Count > 0)
        {
            CoreChannelBox.SelectedIndex = 0;
        }
    }

    private void UpdateServiceButtons()
    {
        var oculus = App.Instance.Oculus;
        var running = oculus.IsServiceRunning;
        var exists = oculus.ServiceExists;

        StartButton.IsEnabled = exists && !running;
        StopButton.IsEnabled = exists && running;
        RestartButton.IsEnabled = exists;

        StartButton.Style = running || !exists
            ? (Style)FindResource("GhostButtonStyle")
            : (Style)FindResource("AccentButtonStyle");
        StopButton.Style = running
            ? (Style)FindResource("AccentButtonStyle")
            : (Style)FindResource("GhostButtonStyle");
        RestartButton.Style = (Style)FindResource("GhostButtonStyle");
    }

    private void RestartElevated_Click(object sender, RoutedEventArgs e) =>
        StartupUiHelper.TryRestartElevated(Window.GetWindow(this));

    /// <summary>SEC-010: saves the bridge choice, then starts or stops the endpoint off the UI thread.</summary>
    private async void Bridge_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var bridge = App.Instance.Settings.Current.Bridge;
        bridge.Enabled = BridgeEnabledBox.IsChecked == true;
        bridge.AllowChanges = bridge.Enabled && BridgeAllowChangesBox.IsChecked == true;
        _loading = true;
        BridgeAllowChangesBox.IsChecked = bridge.AllowChanges;
        BridgeAllowChangesBox.IsEnabled = bridge.Enabled;
        _loading = false;
        App.Instance.Settings.Save();
        App.Instance.Log.Info($"Privileged bridge settings changed on Service & Startup: serve status {bridge.Enabled}, allow changes {bridge.AllowChanges}.");
        BridgeStatusText.Text = "Applying…";
        var summary = await Task.Run(() => App.Instance.Bridge.ApplySettings());
        App.Instance.Log.Info(summary);
        BridgeStatusText.Text = summary;
    }

    private async void OpenBridgeControl_Click(object sender, RoutedEventArgs e)
    {
        BridgeStatusText.Text = "Opening Bridge Control…";
        var summary = await Task.Run(BridgeClientMode.Launch);
        App.Instance.Log.Info(summary);
        BridgeStatusText.Text = summary;
    }

    private void Start_Click(object sender, RoutedEventArgs e) => Run(App.Instance.Oculus.Start);
    private void Stop_Click(object sender, RoutedEventArgs e) => Run(App.Instance.Oculus.Stop);
    private void Restart_Click(object sender, RoutedEventArgs e) => Run(App.Instance.Oculus.Restart);
    private void StartSteamVr_Click(object sender, RoutedEventArgs e) =>
        Run(() => App.Instance.DashToSteamVr.StartSteamVrNow("Service & Startup button"));

    private void OpenMetaLink_Click(object sender, RoutedEventArgs e)
    {
        var summary = App.Instance.Oculus.ShowMetaHorizonLink();
        if (summary.Contains("not found", StringComparison.OrdinalIgnoreCase)
            || summary.Contains("Could not", StringComparison.OrdinalIgnoreCase))
        {
            App.Instance.Log.Warn(summary);
        }
        else
        {
            App.Instance.Log.Info(summary);
        }
    }

    private void OpenDebugTool_Click(object sender, RoutedEventArgs e)
    {
        var summary = App.Instance.Oculus.ShowOculusDebugTool();
        ServiceStatusText.Text = summary;
        if (summary.Contains("not found", StringComparison.OrdinalIgnoreCase)
            || summary.Contains("Could not", StringComparison.OrdinalIgnoreCase))
        {
            App.Instance.Log.Warn(summary);
        }
        else
        {
            App.Instance.Log.Info(summary);
        }
    }

    private void DashToSteamVr_Click(object sender, RoutedEventArgs e)
    {
        var summary = App.Instance.DashToSteamVr.RunNow("Service & Startup button");
        System.Windows.MessageBox.Show(
            Window.GetWindow(this),
            summary,
            App.AppName,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void PersistDash_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var dash = App.Instance.Settings.Current.DashToSteamVr;
        dash.SwitchOpenXrToSteamVr = DashOpenXrBox.IsChecked == true;
        dash.AlsoSetNoUpdatesWithPreventDash = NoUpdatesWithDashBox.IsChecked == true;
        dash.RestartOvrServiceWhenSteamVrExits = RestartOvrOnSteamVrExitBox.IsChecked == true;
        App.Instance.Settings.Save();
        App.Instance.DashToSteamVr.SyncSessionWatch();
        App.Instance.DashToSteamVr.SyncSteamVrExitWatch();
    }

    private void PreventDash_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var enabled = PreventDashBox.IsChecked == true;
        if (enabled
            && NoUpdatesWithDashBox.IsChecked != true
            && !string.Equals(
                App.Instance.DashToSteamVr.ReadCoreChannel(),
                "NO_UPDATES",
                StringComparison.OrdinalIgnoreCase))
        {
            var ask = System.Windows.MessageBox.Show(
                Window.GetWindow(this),
                "Also set CoreChannel to NO_UPDATES while PreventDashLaunch is on?\n\n"
                + "Optional precaution (from OculusKiller): Meta won’t push PC client/runtime updates that can undo Dash tweaks.\n"
                + "Your current channel is remembered so you can restore Stable / PublicTest later.\n\n"
                + "Yes = set NO_UPDATES now\nNo = keep your current channel ("
                + (App.Instance.DashToSteamVr.ReadCoreChannel() ?? "unknown") + ")",
                App.AppName,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (ask == MessageBoxResult.Yes)
            {
                NoUpdatesWithDashBox.IsChecked = true;
                App.Instance.Settings.Current.DashToSteamVr.AlsoSetNoUpdatesWithPreventDash = true;
            }
        }

        // PreferPreventDashLaunch is set inside SetPreventDashLaunch only after registry write succeeds.
        var summary = App.Instance.DashToSteamVr.SetPreventDashLaunch(enabled, restartOvrService: false);
        // Re-sync checkbox if the write failed (typically missing elevation).
        _loading = true;
        PreventDashBox.IsChecked = App.Instance.DashToSteamVr.IsPreventDashLaunchEnabled()
                                   || App.Instance.Settings.Current.DashToSteamVr.PreferPreventDashLaunch;
        RestartOvrOnSteamVrExitBox.IsChecked =
            App.Instance.Settings.Current.DashToSteamVr.RestartOvrServiceWhenSteamVrExits;
        _loading = false;

        PreventDashStatusText.Text = App.Instance.DashToSteamVr.DescribePreventDashLaunch() + " " + summary;
        CoreChannelStatusText.Text = App.Instance.DashToSteamVr.DescribeCoreChannel();
        LoadCoreChannelBox();
        App.Instance.DashToSteamVr.SyncSessionWatch();
    }

    private void ApplyPreventDash_Click(object sender, RoutedEventArgs e)
    {
        var enabled = PreventDashBox.IsChecked == true;
        var summary = App.Instance.DashToSteamVr.SetPreventDashLaunch(enabled, restartOvrService: true);
        _loading = true;
        PreventDashBox.IsChecked = App.Instance.DashToSteamVr.IsPreventDashLaunchEnabled()
                                   || App.Instance.Settings.Current.DashToSteamVr.PreferPreventDashLaunch;
        RestartOvrOnSteamVrExitBox.IsChecked =
            App.Instance.Settings.Current.DashToSteamVr.RestartOvrServiceWhenSteamVrExits;
        _loading = false;
        PreventDashStatusText.Text = App.Instance.DashToSteamVr.DescribePreventDashLaunch();
        CoreChannelStatusText.Text = App.Instance.DashToSteamVr.DescribeCoreChannel();
        LoadCoreChannelBox();
        ServiceStatusText.Text = $"{OculusRuntimeService.ServiceName}: {App.Instance.Oculus.ServiceStatus}";
        UpdateServiceButtons();
        App.Instance.DashToSteamVr.SyncSessionWatch();
        System.Windows.MessageBox.Show(
            Window.GetWindow(this),
            summary,
            App.AppName,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void ApplyCoreChannel_Click(object sender, RoutedEventArgs e)
    {
        if (CoreChannelBox.SelectedItem is not ComboBoxItem { Tag: string channel })
        {
            return;
        }

        var summary = App.Instance.DashToSteamVr.SetCoreChannel(channel, restartOvrService: true);
        CoreChannelStatusText.Text = App.Instance.DashToSteamVr.DescribeCoreChannel();
        LoadCoreChannelBox();
        ServiceStatusText.Text = $"{OculusRuntimeService.ServiceName}: {App.Instance.Oculus.ServiceStatus}";
        UpdateServiceButtons();
        System.Windows.MessageBox.Show(
            Window.GetWindow(this),
            summary,
            App.AppName,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void RestoreCoreChannel_Click(object sender, RoutedEventArgs e)
    {
        var summary = App.Instance.DashToSteamVr.RestoreCoreChannelBeforeNoUpdates(restartOvrService: true);
        CoreChannelStatusText.Text = App.Instance.DashToSteamVr.DescribeCoreChannel();
        LoadCoreChannelBox();
        ServiceStatusText.Text = $"{OculusRuntimeService.ServiceName}: {App.Instance.Oculus.ServiceStatus}";
        UpdateServiceButtons();
        System.Windows.MessageBox.Show(
            Window.GetWindow(this),
            summary,
            App.AppName,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void OvrServiceBootStart_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var startAtBoot = OvrServiceBootStartBox.IsChecked == true;
        var service = App.Instance.Settings.Current.Service;

        if (!startAtBoot)
        {
            var confirm = System.Windows.MessageBox.Show(
                Window.GetWindow(this),
                "Turn OFF automatic OVRService at Windows boot?\n\n"
                + "• OVRService startup type becomes Manual — it will not start when you sign in.\n"
                + "• Meta Horizon Link usually stays closed until you start the runtime.\n\n"
                + "Before Quest Link / PCVR you must: Start OVRService (button above), open Meta Horizon Link, "
                + "or enable “Start Oculus service when tool starts”.\n\n"
                + "This does not block Meta when you choose to start Link. Meta updates may reset Automatic — "
                + "this tool re-applies Manual on tray launch when that preference is saved.\n\n"
                + "Apply Manual now?",
                App.AppName,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
            {
                _loading = true;
                OvrServiceBootStartBox.IsChecked = true;
                _loading = false;
                return;
            }
        }

        var summary = App.Instance.Oculus.SetBootStartEnabled(startAtBoot);
        service.PreferManualOvrServiceAtBoot = !startAtBoot;
        App.Instance.Settings.Save();
        App.Instance.Log.Info(summary);
        OvrServiceBootStatusText.Text = App.Instance.Oculus.DescribeBootStartMode()
                                        + (service.PreferManualOvrServiceAtBoot
                                            ? " · Tray will re-apply Manual if Meta resets this to Automatic."
                                            : string.Empty);
        ServiceStatusText.Text = $"{OculusRuntimeService.ServiceName}: {App.Instance.Oculus.ServiceStatus}";

        if (!startAtBoot && App.Instance.Oculus.IsServiceRunning)
        {
            var stopNow = System.Windows.MessageBox.Show(
                Window.GetWindow(this),
                "OVRService is still running from before this change.\n\n"
                + "Manual-at-boot applies on the next Windows restart. "
                + "Stop the service now as well?",
                App.AppName,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (stopNow == MessageBoxResult.Yes)
            {
                Run(App.Instance.Oculus.Stop);
                return;
            }
        }

        if (summary.Contains("denied", StringComparison.OrdinalIgnoreCase)
            || summary.Contains("Could not", StringComparison.OrdinalIgnoreCase))
        {
            System.Windows.MessageBox.Show(
                Window.GetWindow(this),
                summary,
                App.AppName,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            _loading = true;
            OvrServiceBootStartBox.IsChecked = App.Instance.Oculus.IsBootStartEnabled();
            _loading = false;
        }
    }

    private void Persist_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var settings = App.Instance.Settings.Current;
        var startAsAdmin = StartAsAdminBox.IsChecked == true;
        if (settings.AutomaticElevation != startAsAdmin)
        {
            if (!StartupUiHelper.TryApply(
                    Window.GetWindow(this),
                    startWithWindows: startAsAdmin || settings.StartWithWindows,
                    asAdministrator: startAsAdmin))
            {
                _loading = true;
                StartAsAdminBox.IsChecked = settings.AutomaticElevation;
                _loading = false;
                return;
            }

            _loading = true;
            StartAsAdminBox.IsChecked = settings.AutomaticElevation;
            ElevationStatusText.Text = App.Instance.StartupRegistration.DescribeStatus();
        BridgeEnabledBox.IsChecked = App.Instance.Settings.Current.Bridge.Enabled;
        BridgeAllowChangesBox.IsChecked = App.Instance.Settings.Current.Bridge.AllowChanges;
        BridgeAllowChangesBox.IsEnabled = App.Instance.Settings.Current.Bridge.Enabled;
        BridgeStatusText.Text = App.Instance.Bridge.IsListening ? "Bridge listening." : "Bridge not listening.";
            _loading = false;
        }

        var service = settings.Service;
        service.StartServiceWhenToolStarts = StartOnToolBox.IsChecked == true;
        service.StopServiceWhenToolExits = StopOnExitBox.IsChecked == true;
        service.RestartServiceWhenComputerWakes = RestartOnWakeBox.IsChecked == true;
        App.Instance.Settings.Current.Power.RestartServiceAfterSleep = service.RestartServiceWhenComputerWakes;
        App.Instance.Settings.Save();
    }

    private void OpenSteamVrHome_Click(object sender, RoutedEventArgs e)
    {
        var summary = App.Instance.SteamVrInstall.OpenSteamVrHome();
        App.Instance.Log.Info(summary);
        System.Windows.MessageBox.Show(
            Window.GetWindow(this),
            summary,
            App.AppName,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private async void Run(Func<string> action)
    {
        try
        {
            StartButton.IsEnabled = false;
            StopButton.IsEnabled = false;
            RestartButton.IsEnabled = false;
            var result = await Task.Run(action).ConfigureAwait(true);
            App.Instance.Log.Info(result);
        }
        catch (Exception ex)
        {
            App.Instance.Log.Warn(ex.Message);
        }
        finally
        {
            Refresh();
        }
    }
}
