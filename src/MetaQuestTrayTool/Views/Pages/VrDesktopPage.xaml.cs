using System.Windows;
using System.Windows.Threading;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Services.VrDesktop;

namespace MetaQuestTrayTool.Views.Pages;

public partial class VrDesktopPage : System.Windows.Controls.UserControl, IShellPage
{
    private readonly DesktopViewingHost _viewing;
    private readonly Func<string> _startCompanion;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DesktopWindow? _selected;
    private bool _refreshing;

    internal VrDesktopPage(DesktopViewingHost viewing, Func<string> startCompanion)
    {
        _viewing = viewing;
        _startCompanion = startCompanion;
        InitializeComponent();
        _timer.Tick += (_, _) => UpdateStatus();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                UpdateStatus();
                _timer.Start();
            }
            else
                _timer.Stop();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    public void Refresh()
    {
        if (IsVisible && WindowsList.ItemsSource is null)
            _ = RefreshWindowsAsync();
        UpdateStatus();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshWindowsAsync();

    private async Task RefreshWindowsAsync()
    {
        if (_refreshing || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            return;
        _refreshing = true;
        RefreshButton.IsEnabled = false;
        try
        {
            var rows = await Task.Run(DesktopWindowCatalog.Enumerate);
            WindowsList.ItemsSource = rows;
            if (_selected is { } selected)
                SetSelection(rows.FirstOrDefault(row => row.Key == selected.Key && row.Eligible));
            NoticeText.Text = rows.Count == 0 ? "No application windows are available. Open a window and refresh the list." : "";
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
        {
            NoticeText.Text = "Windows could not list the application windows.";
        }
        finally
        {
            _refreshing = false;
            RefreshButton.IsEnabled = true;
            UpdateStatus();
        }
    }

    private void Window_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => UpdateStatus();

    private void Select_Click(object sender, RoutedEventArgs e)
    {
        if (WindowsList.SelectedItem is not DesktopWindow { Eligible: true } window)
            return;
        SetSelection(window);
        NoticeText.Text = "";
        UpdateStatus();
    }

    private void SetSelection(DesktopWindow? window)
    {
        _selected = window;
        SelectionText.Text = window is null ? "Selected window: none" : $"Selected window: {window.Title}";
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } selected || !_viewing.Ready || !StartButton.IsEnabled)
            return;

        StartButton.IsEnabled = false;
        try
        {
            // Keep this check synchronous with the click, so changing the selection cannot authorize a different window.
            var state = DesktopWindowCatalog.Revalidate(selected.Key);
            NoticeText.Text = state != DesktopCaptureState.Waiting ? Describe(state)
                : _viewing.Start(selected.Key, (DesktopQuality)QualityBox.SelectedIndex) ? ""
                : "Open the Desktop page in PureFusion VR and try again.";
        }
        catch (InvalidOperationException)
        {
            NoticeText.Text = "Windows could not verify the selected application window.";
        }
        finally { UpdateStatus(); }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _viewing.Stop();
        NoticeText.Text = "";
        UpdateStatus();
    }

    private void AllowControl_Click(object sender, RoutedEventArgs e)
    {
        if (_viewing.SetInteraction(_viewing.Status.Grant, true))
            NoticeText.Text = "Controller authorized for this window. Bring it to the foreground on Windows before using the docked view.";
    }

    private void RevokeControl_Click(object sender, RoutedEventArgs e)
    {
        if (_viewing.SetInteraction(_viewing.Status.Grant, false))
            NoticeText.Text = "Controller authorization revoked.";
    }

    private void Companion_Click(object sender, RoutedEventArgs e)
    {
        NoticeText.Text = _startCompanion();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (StatusText is null || QualityBox is null || WindowsList is null)
            return;

        var report = _viewing.Status;
        var ready = _viewing.Ready;
        var busy = report.State is DesktopCaptureState.Starting or DesktopCaptureState.Waiting or DesktopCaptureState.Viewing;
        var supported = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362);
        RefreshButton.IsEnabled = supported && !_refreshing;
        SelectButton.IsEnabled = supported && !busy && WindowsList.SelectedItem is DesktopWindow { Eligible: true };
        StartButton.IsEnabled = supported && ready && !busy && _selected is not null;
        StopButton.IsEnabled = busy;
        AllowControlButton.IsEnabled = RevokeControlButton.IsEnabled = report.State == DesktopCaptureState.Viewing;
        QualityBox.IsEnabled = !busy;
        var status = !supported ? "Window capture requires Windows 10 version 1903 or later."
            : report.State != DesktopCaptureState.Idle ? Describe(report.State)
            : ready ? "Ready. Select an application window and start viewing."
            : "Open the Desktop page in the PureFusion VR dashboard.";
        if (StatusText.Text != status)
            StatusText.Text = status;
        MetricsText.Text = report.State == DesktopCaptureState.Viewing
            ? $"Source {report.SourceWidth} × {report.SourceHeight}   •   {report.FpsTenths / 10.0:0.#} FPS acquired   •   ~{report.TextureMiB} MiB texture data"
            : "";
    }

    private static string Describe(DesktopCaptureState state) => state switch
    {
        DesktopCaptureState.Starting => "Viewing authorized. Waiting for the companion to start capture.",
        DesktopCaptureState.Waiting => "Capture active. Waiting for a fresh frame.",
        DesktopCaptureState.Viewing => "Capture active in SteamVR.",
        DesktopCaptureState.Stopped => "Viewing stopped.",
        DesktopCaptureState.Closed => "The selected window closed or changed. Refresh the window list.",
        DesktopCaptureState.Minimized => "The selected window is minimized. Restore it, then start viewing again.",
        DesktopCaptureState.Restricted => "Windows or the app restricted this window. Choose another window.",
        DesktopCaptureState.Unsupported => "Windows Graphics Capture is unavailable on this PC.",
        DesktopCaptureState.GraphicsChanged => "The display or graphics device changed. Start viewing again when SteamVR is ready.",
        DesktopCaptureState.TooLarge => "The window exceeds the capture limit. Resize it and try again.",
        DesktopCaptureState.Failed => "The capture or SteamVR texture failed. Check the source window and try again.",
        DesktopCaptureState.Disconnected => "Viewing ended when the Desktop panel or companion disconnected. Open Desktop to start again.",
        _ => "Capture is idle."
    };
}
