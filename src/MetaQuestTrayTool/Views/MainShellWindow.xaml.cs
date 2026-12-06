using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Updates;
using MetaQuestTrayTool.Views.Pages;

namespace MetaQuestTrayTool.Views;

public partial class MainShellWindow : Window
{
    private readonly StatusPage _statusPage = new();
    private readonly GameSettingsPage _gamePage = new();
    private readonly TrayToolPage _trayPage = new();
    private readonly PowerOptionsPage _powerPage = new();
    private readonly ServiceStartupPage _servicePage = new();
    private readonly LogWindowPage _logPage = new();
    private readonly AdvancedPage _advancedPage = new();
    private readonly QuestLinkPage _linkPage = new();
    private readonly HeadsetPage _headsetPage = new();
    private readonly PerformancePage _performancePage = new();
    private VrDesktopPage? _desktopPage;
    private readonly InfoPage _infoPage = new();
    private readonly VrToolsPage _vrToolsPage = new();
    private bool _forceClose;

    public MainShellWindow()
    {
        InitializeComponent();
        AuthorText.Text = $"By {AppInfo.Author}";
        var build = InstalledBuild.Current;
        VersionText.Text = build.IsPrivateCandidate ? $"v{build.Label} · Private" : $"v{build.Label}";
        VersionText.ToolTip = build.Describe();
        ApplyAltTabPreference();
        NavStatus.IsChecked = true;
        Closed += (_, _) => CancelOwnedSessions();
        StateChanged += (_, _) => _performancePage.UpdateDesktopTimingVisibility();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _statusPage.SetLiveRefresh(true);
                _infoPage.SetLiveRefresh(true);
            }
            else
            {
                _statusPage.SetLiveRefresh(false);
                _infoPage.SetLiveRefresh(false);
            }
        };
    }

    public void ShowPage(string tag)
    {
        var nav = tag switch
        {
            "Status" => NavStatus,
            "Tray" => NavTray,
            "Power" => NavPower,
            "Service" => NavService,
            "Log" => NavLog,
            "Advanced" => NavAdvanced,
            "Link" => NavLink,
            "Headset" => NavHeadset,
            "Performance" => NavPerformance,
            "VrDesktop" => NavDesktop,
            "Info" => NavInfo,
            "VrTools" => NavVrTools,
            "Game" => NavGame,
            _ => NavStatus
        };
        nav.IsChecked = true;
        Activate();
        WindowState = WindowState.Normal;
    }

    public void CancelOwnedSessions() => _performancePage.CancelOwnedSessions();

    public void RefreshActivePage()
    {
        if (PageHost.Content is IShellPage page)
        {
            page.Refresh();
        }

        UpdateLogNavLabel();
    }

    public void ForceClose()
    {
        _forceClose = true;
        Close();
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.RadioButton { Tag: string tag })
        {
            return;
        }

        System.Windows.Controls.UserControl page = tag switch
        {
            "Status" => _statusPage,
            "Tray" => _trayPage,
            "Power" => _powerPage,
            "Service" => _servicePage,
            "Log" => _logPage,
            "Advanced" => _advancedPage,
            "Link" => _linkPage,
            "Headset" => _headsetPage,
            "Performance" => _performancePage,
            "VrDesktop" => _desktopPage ??= new(_performancePage),
            "Info" => _infoPage,
            "VrTools" => _vrToolsPage,
            "Game" => _gamePage,
            _ => _statusPage
        };

        PageHeaderText.Text = tag switch
        {
            "Status" => "Status",
            "Tray" => "Tray Tool",
            "Power" => "Power Options",
            "Service" => "Service & Startup",
            "Log" => "Log Window",
            "Advanced" => "Advanced",
            "Link" => "Quest Link",
            "Headset" => "Headset",
            "Performance" => "Performance",
            "VrDesktop" => "VR Desktop",
            "Info" => "Info",
            "VrTools" => "VR Tools",
            "Game" => "Game Settings",
            _ => "Status"
        };

        // Paint the page first, then refresh off the click handler so sidebar feels instant.
        // Some Refresh() paths hit ADB / Link probe / ServiceController on the UI thread.
        PageHost.Content = page;
        UpdateLogNavLabel();
        if (page is IShellPage shellPage)
        {
            Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Background,
                shellPage.Refresh);
        }
    }

    private void UpdateLogNavLabel()
    {
        var count = App.Instance.Log.Entries.Count;
        NavLog.Content = count > 0 ? $"Log Window ({count})" : "Log Window";
    }

    private void Donate_Click(object sender, RoutedEventArgs e) =>
        Services.DonateService.Open(this);

    private void OpenRecoveryCenter_Click(object sender, RoutedEventArgs e) =>
        App.Instance.RecoveryCenter.Open(this);

    private void OpenGameLibrary_Click(object sender, RoutedEventArgs e) =>
        new LibraryPickerWindow { Owner = this }.ShowDialog();

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var about = new AboutWindow { Owner = this };
        about.ShowDialog();
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (_forceClose)
        {
            return;
        }

        if (App.Instance.Settings.Current.Tray.MinimizeOnClose)
        {
            e.Cancel = true;
            Hide();
            App.Instance.NotifyStillRunningInTray();
            return;
        }

        var result = System.Windows.MessageBox.Show(
            this,
            "Exit Meta Quest Tray Tool completely?\n\nChoose No to keep it running in the tray.",
            App.AppName,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            Hide();
            App.Instance.NotifyStillRunningInTray();
        }
        else
        {
            App.Instance.RequestUserExit(UserExitSource.MainWindow);
        }
    }

    public void ApplyAltTabPreference()
    {
        ShowInTaskbar = !App.Instance.Settings.Current.Tray.HideFromAltTab;
    }
}
