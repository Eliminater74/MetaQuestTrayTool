using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Updates;
using MetaQuestTrayTool.Views;

namespace MetaQuestTrayTool.Views.Pages;

public partial class TrayToolPage : System.Windows.Controls.UserControl, IShellPage
{
    private bool _loading;

    public TrayToolPage()
    {
        InitializeComponent();
        ThemeBox.Items.Add(new ComboBoxItem { Content = "Pure Black", Tag = AppTheme.Black });
        ThemeBox.Items.Add(new ComboBoxItem { Content = "Dark", Tag = AppTheme.Dark });
        ThemeBox.Items.Add(new ComboBoxItem { Content = "Light", Tag = AppTheme.Light });

        foreach (UpdateCheckInterval interval in Enum.GetValues<UpdateCheckInterval>())
        {
            UpdateIntervalBox.Items.Add(new ComboBoxItem
            {
                Content = UpdateCheckIntervalHelper.Describe(interval),
                Tag = interval
            });
        }

        foreach (var channel in ReleaseChannels.All)
        {
            UpdateChannelBox.Items.Add(new ComboBoxItem
            {
                Content = ReleaseChannels.OptionLabel(channel),
                Tag = channel,
                ToolTip = ReleaseChannels.Description(channel)
            });
        }
    }

    public void Refresh()
    {
        _loading = true;
        var app = App.Instance.Settings.Current;
        StartWithWindowsBox.IsChecked = app.StartWithWindows;
        StartAsAdminBox.IsChecked = app.AutomaticElevation;
        StartMinimizedBox.IsChecked = app.Tray.StartMinimized;
        OpenMetaLinkOnStartBox.IsChecked = app.Tray.OpenMetaLinkOnStart;
        DisableHdrWhileRunningBox.IsChecked = app.Tray.DisableWindowsHdrWhileRunning;
        AudioSwitchBox.IsChecked = app.Audio.AutoSwitchEnabled;
        HideAltTabBox.IsChecked = app.Tray.HideFromAltTab;
        MinimizeOnCloseBox.IsChecked = app.Tray.MinimizeOnClose;
        HotKeysBox.IsChecked = app.HotKeys.Enabled;
        VoiceBox.IsChecked = app.Voice.Enabled;
        UpdatesBox.IsChecked = app.Tray.CheckForUpdatesOnStart;
        SelectUpdateInterval(app.Tray.AutoUpdateCheckInterval);
        ShowUpdateChannel(app.Tray.SelectedUpdateChannel);
        NotificationsBox.IsChecked = app.ShowNotifications;
        ModernNoticesBox.IsChecked = app.Notices.ModernFlyouts;
        NoticeTransparencyBox.IsChecked = app.Notices.Transparency;
        NoticeAnimationBox.IsChecked = app.Notices.Animations;
        QuickClickBox.IsChecked = app.Notices.LeftClickOpensQuickControls;
        LoadHeadsetAnnouncer(app.HeadsetAnnouncer);
        SelectTheme(app.Tray.Theme);
        StatusText.Text = App.Instance.StartupRegistration.DescribeStatus()
                          + " Voice: " + App.Instance.Voice.Status
                          + " " + App.Instance.HeadsetAnnouncer.Status
                          + " " + App.Instance.Updates.DescribeSchedule();
        _loading = false;
    }

    private void LoadHeadsetAnnouncer(HeadsetAnnouncerSettings announcer)
    {
        HeadsetAnnounceBox.IsChecked = announcer.Enabled;
        AnnounceConnectBox.IsChecked = announcer.SessionConnect;
        AnnounceDisconnectBox.IsChecked = announcer.SessionDisconnect;
        AnnounceProfilesBox.IsChecked = announcer.Profiles;
        AnnounceLaunchBox.IsChecked = announcer.GameLaunch;
        AnnounceDashBox.IsChecked = announcer.DashToSteamVr;
        AnnounceSteamLinkBox.IsChecked = announcer.SteamLinkAssist;
        AnnounceActionsBox.IsChecked = announcer.ActionResults;
        AnnounceHotKeysBox.IsChecked = announcer.HotKeyResults;
        AnnounceVoiceCommandsBox.IsChecked = announcer.VoiceCommandResults;
        AnnounceScreenshotsBox.IsChecked = announcer.ScreenshotResults;
        AnnounceAudioBox.IsChecked = announcer.Audio;
        AnnounceHeadsetBox.IsChecked = announcer.Headset;
        AnnounceRecoveryBox.IsChecked = announcer.Recovery;
        AnnounceExperimentalBox.IsChecked = announcer.Experimental;
        AnnounceQuietBox.IsChecked = announcer.QuietWhileGameProfileActive;
        FillHeadsetVoiceBox(announcer.VoiceName);
        HeadsetAnnouncePanel.IsEnabled = announcer.Enabled;
    }

    private void FillHeadsetVoiceBox(string? voiceName)
    {
        HeadsetVoiceBox.Items.Clear();
        HeadsetVoiceBox.Items.Add(new ComboBoxItem
        {
            Content = "Auto — prefer female (recommended)",
            Tag = TtsVoiceCatalog.AutoVoiceName
        });

        foreach (var voice in TtsVoiceCatalog.ListEnabled())
        {
            HeadsetVoiceBox.Items.Add(new ComboBoxItem
            {
                Content = voice.Display,
                Tag = voice.Name
            });
        }

        var want = voiceName ?? TtsVoiceCatalog.AutoVoiceName;
        foreach (ComboBoxItem item in HeadsetVoiceBox.Items)
        {
            if (item.Tag is string name
                && name.Equals(want, StringComparison.OrdinalIgnoreCase))
            {
                HeadsetVoiceBox.SelectedItem = item;
                return;
            }
        }

        HeadsetVoiceBox.SelectedIndex = 0;
    }

    private void SaveHeadsetAnnouncer()
    {
        var announcer = App.Instance.Settings.Current.HeadsetAnnouncer;
        announcer.Enabled = HeadsetAnnounceBox.IsChecked == true;
        announcer.SessionConnect = AnnounceConnectBox.IsChecked == true;
        announcer.SessionDisconnect = AnnounceDisconnectBox.IsChecked == true;
        announcer.Profiles = AnnounceProfilesBox.IsChecked == true;
        announcer.GameLaunch = AnnounceLaunchBox.IsChecked == true;
        announcer.DashToSteamVr = AnnounceDashBox.IsChecked == true;
        announcer.SteamLinkAssist = AnnounceSteamLinkBox.IsChecked == true;
        announcer.ActionResults = AnnounceActionsBox.IsChecked == true;
        announcer.HotKeyResults = AnnounceHotKeysBox.IsChecked == true;
        announcer.VoiceCommandResults = AnnounceVoiceCommandsBox.IsChecked == true;
        announcer.ScreenshotResults = AnnounceScreenshotsBox.IsChecked == true;
        announcer.Audio = AnnounceAudioBox.IsChecked == true;
        announcer.Headset = AnnounceHeadsetBox.IsChecked == true;
        announcer.Recovery = AnnounceRecoveryBox.IsChecked == true;
        announcer.Experimental = AnnounceExperimentalBox.IsChecked == true;
        announcer.QuietWhileGameProfileActive = AnnounceQuietBox.IsChecked == true;
        announcer.VoiceName = HeadsetVoiceBox.SelectedItem is ComboBoxItem { Tag: string name }
            ? name
            : TtsVoiceCatalog.AutoVoiceName;
        App.Instance.Settings.Save();
        App.Instance.HeadsetAnnouncer.Reload();
    }

    private void HeadsetVoice_Changed(object sender, SelectionChangedEventArgs e)
    {
        HeadsetAnnounce_Changed(sender, e);
        if (!_loading && IsLoaded)
        {
            App.Instance.Voice.Reload();
        }
    }

    private void HeadsetAnnounce_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        HeadsetAnnouncePanel.IsEnabled = HeadsetAnnounceBox.IsChecked == true;
        SaveHeadsetAnnouncer();
        StatusText.Text = App.Instance.StartupRegistration.DescribeStatus()
                          + " Voice: " + App.Instance.Voice.Status
                          + " " + App.Instance.HeadsetAnnouncer.Status
                          + " " + App.Instance.Updates.DescribeSchedule();
        App.Instance.Log.Info(App.Instance.HeadsetAnnouncer.Status);
    }

    private void HeadsetAnnounceTest_Click(object sender, RoutedEventArgs e)
    {
        if (HeadsetAnnounceBox.IsChecked != true)
        {
            HeadsetAnnounceBox.IsChecked = true;
            SaveHeadsetAnnouncer();
        }

        App.Instance.HeadsetAnnouncer.TestSpeak();
        StatusText.Text =
            "Test phrase queued — connect Link (or set Audio → VR playback to Oculus/Meta Virtual Audio) if you hear nothing.";
    }

    private void Theme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        if (ThemeBox.SelectedItem is not ComboBoxItem { Tag: AppTheme theme })
        {
            return;
        }

        App.Instance.Settings.Current.Tray.Theme = theme;
        App.Instance.Settings.Save();
        ThemeService.Apply(theme);
        App.Instance.Log.Info($"Theme set to {theme}.");
    }

    private void SelectTheme(AppTheme theme)
    {
        foreach (ComboBoxItem item in ThemeBox.Items)
        {
            if (item.Tag is AppTheme value && value == theme)
            {
                ThemeBox.SelectedItem = item;
                return;
            }
        }

        ThemeBox.SelectedIndex = 0;
    }

    private void SelectUpdateInterval(UpdateCheckInterval interval)
    {
        foreach (ComboBoxItem item in UpdateIntervalBox.Items)
        {
            if (item.Tag is UpdateCheckInterval value && value == interval)
            {
                UpdateIntervalBox.SelectedItem = item;
                return;
            }
        }

        UpdateIntervalBox.SelectedIndex = (int)UpdateCheckInterval.Weekly;
    }

    private void ShowUpdateChannel(ReleaseChannel channel)
    {
        var wasLoading = _loading;
        _loading = true;
        foreach (ComboBoxItem item in UpdateChannelBox.Items)
        {
            if (item.Tag is ReleaseChannel value && value == channel)
            {
                UpdateChannelBox.SelectedItem = item;
                break;
            }
        }

        _loading = wasLoading;
        UpdateChannelDescription.Text = ReleaseChannels.Description(channel);
        InstalledBuildText.Text = UpdateChannelPresenter.InstalledText(InstalledBuild.Current);
        SelectedChannelText.Text = UpdateChannelPresenter.SelectedText(channel);
    }

    private void UpdateChannel_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        if (UpdateChannelBox.SelectedItem is not ComboBoxItem { Tag: ReleaseChannel chosen })
        {
            return;
        }

        var tray = App.Instance.Settings.Current.Tray;
        var previous = tray.SelectedUpdateChannel;
        if (chosen == previous)
        {
            return;
        }

        var owner = Window.GetWindow(this);
        if (ReleaseChannels.IsPrerelease(chosen) && (int)chosen > (int)previous)
        {
            // Opting into more prerelease builds always needs an explicit Yes; the default answer is No.
            var confirm = ShowDialog(owner, UpdateChannelPresenter.ConfirmOptIn(chosen), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes)
            {
                App.Instance.Log.Info($"Update channel stays {ReleaseChannels.DisplayName(previous)} (switch to {ReleaseChannels.DisplayName(chosen)} cancelled).");
                ShowUpdateChannel(previous);
                return;
            }
        }

        tray.SelectedUpdateChannel = chosen;
        App.Instance.Settings.Save();
        App.Instance.Updates.OnUpdateChannelChanged(previous, chosen);
        ShowUpdateChannel(chosen);
        StatusText.Text = App.Instance.Updates.DescribeSchedule();

        if (UpdateChannelPresenter.SwitchNotice(InstalledBuild.Current, chosen) is { } notice)
        {
            var open = ShowDialog(owner, notice + "\n\nOpen the official Stable release page?", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.No);
            if (open == MessageBoxResult.Yes)
            {
                try
                {
                    UrlLaunchService.Open(UpdateService.StableReleasePage.AbsoluteUri);
                }
                catch (Exception ex)
                {
                    App.Instance.Log.Warn("Could not open the Stable release page: " + ex.Message);
                    StatusText.Text = ex.Message;
                }
            }
        }
    }

    private static MessageBoxResult ShowDialog(Window? owner, string text, MessageBoxButton buttons, MessageBoxImage icon, MessageBoxResult defaultResult) =>
        owner is null
            ? System.Windows.MessageBox.Show(text, App.AppName, buttons, icon, defaultResult)
            : System.Windows.MessageBox.Show(owner, text, App.AppName, buttons, icon, defaultResult);

    private void UpdateInterval_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        if (UpdateIntervalBox.SelectedItem is not ComboBoxItem { Tag: UpdateCheckInterval interval })
        {
            return;
        }

        App.Instance.Settings.Current.Tray.AutoUpdateCheckInterval = interval;
        App.Instance.Settings.Save();
        StatusText.Text = App.Instance.StartupRegistration.DescribeStatus()
                          + " Voice: " + App.Instance.Voice.Status
                          + " " + App.Instance.Updates.DescribeSchedule();
        App.Instance.Log.Info($"Auto update check set to {UpdateCheckIntervalHelper.Describe(interval)}.");
    }

    private void Persist_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var settings = App.Instance.Settings.Current;
        var startWithWindows = StartWithWindowsBox.IsChecked == true;
        var startAsAdmin = StartAsAdminBox.IsChecked == true;
        if (settings.StartWithWindows != startWithWindows
            || settings.AutomaticElevation != startAsAdmin)
        {
            if (!StartupUiHelper.TryApply(Window.GetWindow(this), startWithWindows, startAsAdmin))
            {
                _loading = true;
                StartWithWindowsBox.IsChecked = settings.StartWithWindows;
                StartAsAdminBox.IsChecked = settings.AutomaticElevation;
                _loading = false;
                return;
            }

            _loading = true;
            StartWithWindowsBox.IsChecked = settings.StartWithWindows;
            StartAsAdminBox.IsChecked = settings.AutomaticElevation;
            StatusText.Text = App.Instance.StartupRegistration.DescribeStatus()
                              + " Audio switcher leaves your boot/desktop devices alone until a PCVR session starts, then restores them when it ends.";
            _loading = false;
        }

        settings.Tray.StartMinimized = StartMinimizedBox.IsChecked == true;
        settings.Tray.OpenMetaLinkOnStart = OpenMetaLinkOnStartBox.IsChecked == true;
        settings.Tray.DisableWindowsHdrWhileRunning = DisableHdrWhileRunningBox.IsChecked == true;
        settings.Audio.AutoSwitchEnabled = AudioSwitchBox.IsChecked == true;
        settings.Tray.HideFromAltTab = HideAltTabBox.IsChecked == true;
        settings.Tray.MinimizeOnClose = MinimizeOnCloseBox.IsChecked == true;
        settings.Tray.CheckForUpdatesOnStart = UpdatesBox.IsChecked == true;
        settings.ShowNotifications = NotificationsBox.IsChecked == true;
        settings.Notices.ModernFlyouts = ModernNoticesBox.IsChecked == true;
        settings.Notices.Transparency = NoticeTransparencyBox.IsChecked == true;
        settings.Notices.Animations = NoticeAnimationBox.IsChecked == true;
        settings.Notices.LeftClickOpensQuickControls = QuickClickBox.IsChecked == true;
        App.Instance.Settings.Save();
        App.Instance.AudioWatch?.SyncTimer();

        if (Window.GetWindow(this) is MainShellWindow shell)
        {
            shell.ApplyAltTabPreference();
        }
    }

    private void AudioConfigure_Click(object sender, RoutedEventArgs e)
    {
        var window = new AudioSettingsWindow { Owner = Window.GetWindow(this) };
        window.ShowDialog();
        Refresh();
    }

    private void HotKeysConfigure_Click(object sender, RoutedEventArgs e)
    {
        var window = new HotKeysWindow { Owner = Window.GetWindow(this) };
        window.ShowDialog();
        Refresh();
    }

    private void HotKeys_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var enabled = HotKeysBox.IsChecked == true;
        App.Instance.Settings.Current.HotKeys.Enabled = enabled;
        App.Instance.Settings.Current.Tray.EnableHotKeys = enabled;
        App.Instance.Settings.Save();
        App.Instance.HotKeys.Reload();
        StatusText.Text = App.Instance.StartupRegistration.DescribeStatus()
                          + " Voice: " + App.Instance.Voice.Status;
        App.Instance.Log.Info(enabled ? "HotKeys enabled." : "HotKeys disabled.");
    }

    private void VoiceConfigure_Click(object sender, RoutedEventArgs e)
    {
        var window = new VoiceCommandsWindow { Owner = Window.GetWindow(this) };
        window.ShowDialog();
        Refresh();
    }

    private void VoiceListenOnce_Click(object sender, RoutedEventArgs e)
    {
        var voice = App.Instance.Settings.Current.Voice;
        if (!voice.Enabled)
        {
            voice.Enabled = true;
            VoiceBox.IsChecked = true;
            App.Instance.Settings.Save();
            App.Instance.Voice.Reload();
        }

        if (!App.Instance.Voice.IsAvailable)
        {
            StatusText.Text = App.Instance.Voice.Status;
            return;
        }

        if (!voice.PushToTalkOnly)
        {
            StatusText.Text = "Voice is already listening continuously.";
            return;
        }

        App.Instance.Voice.ListenOnce();
        StatusText.Text = "Listening once — say \"take screenshot\", \"take link screenshot\", or any phrase from the voice list.";
    }

    private async void SmartScreenshot_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = "Taking screenshot…";
        try
        {
            var summary = await Task.Run(() =>
                App.Instance.CaptureScreenshot("Tray Tool page")).ConfigureAwait(true);
            StatusText.Text = summary;
        }
        catch (Exception ex)
        {
            App.Instance.Log.Warn(ex.Message);
            App.Instance.HeadsetAnnouncer.AnnounceScreenshotFailed();
            StatusText.Text = ex.Message;
        }
    }

    private void OpenScreenshotsFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.ScreenshotsDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = AppPaths.ScreenshotsDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            App.Instance.Log.Warn("Could not open screenshots folder: " + ex.Message);
            StatusText.Text = ex.Message;
        }
    }

    private void Voice_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var enabled = VoiceBox.IsChecked == true;
        App.Instance.Settings.Current.Voice.Enabled = enabled;
        App.Instance.Settings.Save();
        App.Instance.Voice.Reload();
        StatusText.Text = App.Instance.StartupRegistration.DescribeStatus()
                          + " Voice: " + App.Instance.Voice.Status;
        App.Instance.Log.Info(enabled ? "Voice commands enabled." : "Voice commands disabled.");
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = "Checking GitHub for updates…";
        await App.Instance.Updates.CheckInteractivelyAsync(Window.GetWindow(this), quietIfUpToDate: false);
        StatusText.Text = App.Instance.StartupRegistration.DescribeStatus()
                          + " Voice: " + App.Instance.Voice.Status
                          + " " + App.Instance.Updates.DescribeSchedule();
    }
}
