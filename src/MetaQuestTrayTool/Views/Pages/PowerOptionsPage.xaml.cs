using System.Windows;
using System.Windows.Controls;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Views.Pages;

public partial class PowerOptionsPage : System.Windows.Controls.UserControl, IShellPage
{
    private bool _loading;

    public PowerOptionsPage()
    {
        InitializeComponent();

        TriggerBox.Items.Add(new ComboBoxItem { Content = "Link audio session", Tag = PowerPlanTrigger.LinkAudioSession });
        TriggerBox.Items.Add(new ComboBoxItem { Content = "Oculus service", Tag = PowerPlanTrigger.OculusService });
        TriggerBox.Items.Add(new ComboBoxItem { Content = "Tool start / exit", Tag = PowerPlanTrigger.ToolStartExit });

        UsbBox.Items.Add(new ComboBoxItem { Content = "Disabled while VR plan active", Tag = true });
        UsbBox.Items.Add(new ComboBoxItem { Content = "Leave Windows default", Tag = false });

        VrPlanBox.SelectionChanged += (_, _) => Persist_Changed();
        FallbackPlanBox.SelectionChanged += (_, _) => Persist_Changed();
        TriggerBox.SelectionChanged += (_, _) => Persist_Changed();
        UsbBox.SelectionChanged += (_, _) => Persist_Changed();
        AutoSwitchBox.Checked += (_, _) => Persist_Changed();
        AutoSwitchBox.Unchecked += (_, _) => Persist_Changed();
        SleepBox.Checked += (_, _) => Persist_Changed();
        SleepBox.Unchecked += (_, _) => Persist_Changed();

        foreach (var seconds in DisplaySleepSettings.DelayChoicesSeconds)
        {
            DisplaySleepDelayBox.Items.Add(new ComboBoxItem { Content = DisplaySleepSettings.DescribeSeconds(seconds), Tag = seconds });
        }

        foreach (var seconds in DisplaySleepSettings.InactivityChoicesSeconds)
        {
            ReturnToSleepAfterBox.Items.Add(new ComboBoxItem { Content = DisplaySleepSettings.DescribeSeconds(seconds), Tag = seconds });
        }

        foreach (var box in new[]
                 {
                     DisplaySleepEnabledBox, DisplaySleepAirLinkBox, DisplaySleepWiredLinkBox, DisplaySleepSteamLinkBox,
                     ReturnToSleepBox, WakeOnSessionEndBox, KeepComputerAwakeBox
                 })
        {
            box.Checked += (_, _) => DisplaySleep_Changed();
            box.Unchecked += (_, _) => DisplaySleep_Changed();
        }

        DisplaySleepDelayBox.SelectionChanged += (_, _) => DisplaySleep_Changed();
        ReturnToSleepAfterBox.SelectionChanged += (_, _) => DisplaySleep_Changed();
    }

    public void Refresh()
    {
        _loading = true;
        var settings = App.Instance.Settings.Current.Power;
        var plans = App.Instance.Power.ListPlans();
        PopulatePlans(VrPlanBox, plans, settings.VrPlanGuid);
        PopulatePlans(FallbackPlanBox, plans, settings.FallbackPlanGuid);
        SelectByTag(TriggerBox, settings.ApplyOn);
        SelectByTag(UsbBox, settings.DisableUsbSelectiveSuspendWhileRunning);
        AutoSwitchBox.IsChecked = settings.AutoSwitchEnabled;
        SleepBox.IsChecked = settings.RestartServiceAfterSleep;
        ActivePlanText.Text = "Active plan: " + (App.Instance.Power.GetActivePlan()?.Name ?? "unknown");

        var display = App.Instance.Settings.Current.DisplaySleep;
        DisplaySleepEnabledBox.IsChecked = display.Enabled;
        SelectByTag(DisplaySleepDelayBox, display.DelaySeconds);
        DisplaySleepAirLinkBox.IsChecked = display.MetaAirLink;
        DisplaySleepWiredLinkBox.IsChecked = display.MetaWiredLink;
        DisplaySleepSteamLinkBox.IsChecked = display.SteamLink;
        ReturnToSleepBox.IsChecked = display.ReturnToSleepAfterInactivity;
        SelectByTag(ReturnToSleepAfterBox, display.InactivitySeconds);
        WakeOnSessionEndBox.IsChecked = display.WakeWhenSessionEnds;
        KeepComputerAwakeBox.IsChecked = display.KeepComputerAwake;
        UpdateDisplaySleepControls();
        _loading = false;
    }

    private void DisplaySleep_Changed()
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var display = App.Instance.Settings.Current.DisplaySleep;
        var wasEnabled = display.Enabled;
        display.Enabled = DisplaySleepEnabledBox.IsChecked == true;
        if (DisplaySleepDelayBox.SelectedItem is ComboBoxItem { Tag: int delay })
        {
            display.DelaySeconds = delay;
        }

        display.MetaAirLink = DisplaySleepAirLinkBox.IsChecked == true;
        display.MetaWiredLink = DisplaySleepWiredLinkBox.IsChecked == true;
        display.SteamLink = DisplaySleepSteamLinkBox.IsChecked == true;
        display.ReturnToSleepAfterInactivity = ReturnToSleepBox.IsChecked == true;
        if (ReturnToSleepAfterBox.SelectedItem is ComboBoxItem { Tag: int inactivity })
        {
            display.InactivitySeconds = inactivity;
        }

        display.WakeWhenSessionEnds = WakeOnSessionEndBox.IsChecked == true;
        display.KeepComputerAwake = KeepComputerAwakeBox.IsChecked == true;
        display.Normalize();
        App.Instance.Settings.Save();
        if (wasEnabled != display.Enabled)
        {
            App.Instance.Log.Info(display.Enabled
                ? "PCVR Display Management: automatic monitor sleep turned on."
                : "PCVR Display Management: automatic monitor sleep turned off.");
        }

        App.Instance.MonitorSleep?.ApplySettings();
        UpdateDisplaySleepControls();
    }

    private void UpdateDisplaySleepControls()
    {
        var enabled = DisplaySleepEnabledBox.IsChecked == true;
        foreach (var control in new System.Windows.Controls.Control[]
                 {
                     DisplaySleepDelayBox, DisplaySleepAirLinkBox, DisplaySleepWiredLinkBox, DisplaySleepSteamLinkBox,
                     ReturnToSleepBox, WakeOnSessionEndBox, KeepComputerAwakeBox
                 })
        {
            control.IsEnabled = enabled;
        }

        ReturnToSleepAfterBox.IsEnabled = enabled && ReturnToSleepBox.IsChecked == true;
        DisplaySleepStatusText.Text = "Status: " + (App.Instance.MonitorSleep?.StatusText ?? "not started.");
    }

    private void Persist_Changed()
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        WriteToSettings();
        App.Instance.Settings.Save();
        App.Instance.Log.Info("Power options saved.");
        App.Instance.PowerWatch?.SyncTimer();
    }

    private void ApplyVr_Click(object sender, RoutedEventArgs e)
    {
        WriteToSettings();
        App.Instance.Settings.Save();
        var result = App.Instance.Power.ApplyVrPlan(App.Instance.Settings.Current.Power);
        App.Instance.Log.Info(result);
        if (App.Instance.Settings.Current.Power.DisableUsbSelectiveSuspendWhileRunning)
        {
            App.Instance.Log.Info(App.Instance.Power.SetUsbSelectiveSuspend(enabled: false));
        }

        Refresh();
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        WriteToSettings();
        App.Instance.Settings.Save();
        var result = App.Instance.Power.RestoreFallbackPlan(App.Instance.Settings.Current.Power);
        App.Instance.Log.Info(result);
        Refresh();
    }

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        var result = App.Instance.Power.CaptureCurrentAsFallback(App.Instance.Settings.Current.Power);
        App.Instance.Settings.Save();
        App.Instance.Log.Info(result);
        Refresh();
    }

    private void WriteToSettings()
    {
        var settings = App.Instance.Settings.Current.Power;
        settings.AutoSwitchEnabled = AutoSwitchBox.IsChecked == true;
        settings.RestartServiceAfterSleep = SleepBox.IsChecked == true;
        settings.VrPlanGuid = SelectedGuid(VrPlanBox);
        settings.FallbackPlanGuid = SelectedGuid(FallbackPlanBox);
        if (TriggerBox.SelectedItem is ComboBoxItem { Tag: PowerPlanTrigger trigger })
        {
            settings.ApplyOn = trigger;
        }

        if (UsbBox.SelectedItem is ComboBoxItem { Tag: bool usb })
        {
            settings.DisableUsbSelectiveSuspendWhileRunning = usb;
        }

        App.Instance.Settings.Current.Service.RestartServiceWhenComputerWakes = settings.RestartServiceAfterSleep;
    }

    private static void PopulatePlans(System.Windows.Controls.ComboBox box, IReadOnlyList<PowerPlanInfo> plans, string? selectedGuid)
    {
        box.Items.Clear();
        box.Items.Add(new ComboBoxItem { Content = "Not Used", Tag = null });
        foreach (var plan in plans)
        {
            box.Items.Add(new ComboBoxItem
            {
                Content = plan.ToString(),
                Tag = plan.Guid.ToString("D")
            });
        }

        foreach (ComboBoxItem item in box.Items)
        {
            if (Equals(item.Tag, selectedGuid) || (item.Tag is null && string.IsNullOrWhiteSpace(selectedGuid)))
            {
                box.SelectedItem = item;
                return;
            }
        }

        box.SelectedIndex = 0;
    }

    private static string? SelectedGuid(System.Windows.Controls.ComboBox box) =>
        box.SelectedItem is ComboBoxItem item ? item.Tag as string : null;

    private static void SelectByTag(System.Windows.Controls.ComboBox box, object tag)
    {
        foreach (ComboBoxItem item in box.Items)
        {
            if (Equals(item.Tag, tag))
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
}
