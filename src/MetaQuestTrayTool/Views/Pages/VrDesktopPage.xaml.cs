using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Shapes;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Services.VrDesktop;
using WpfButton = System.Windows.Controls.Button;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfCanvas = System.Windows.Controls.Canvas;

namespace MetaQuestTrayTool.Views.Pages;

public partial class VrDesktopPage : System.Windows.Controls.UserControl, IShellPage
{
    private static readonly bool CaptureSupported = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362);

    private readonly DesktopWorkspaceHost _viewing;
    private readonly PerformancePage _dashboard;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DesktopWorkspaceSnapshot? _snapshot;
    private DesktopWorkspaceOptions? _loadedOptions;
    private Guid? _editedPanel;
    private DesktopPlacement? _loadedPlacement;
    private DesktopQuality? _loadedQuality;
    private Window? _owner;
    private string? _message;
    private bool _ready;
    private bool _updating;
    private bool _working;
    private PanelPreview[] _preview = [];

    internal VrDesktopPage(PerformancePage dashboard)
    {
        _dashboard = dashboard;
        _viewing = dashboard.DesktopViewing;
        InitializeComponent();

        _timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) =>
        {
            _owner = Window.GetWindow(this);
            if (_owner is not null)
                _owner.StateChanged += Owner_StateChanged;
            SyncTimer();
        };
        IsVisibleChanged += (_, _) => SyncTimer();
        Unloaded += (_, _) =>
        {
            if (_owner is not null)
                _owner.StateChanged -= Owner_StateChanged;
            _owner = null;
            _timer.Stop();
        };
    }

    private bool IsPresented => IsLoaded && IsVisible && _owner?.WindowState != WindowState.Minimized;

    private void Owner_StateChanged(object? sender, EventArgs e) => SyncTimer();

    private void SyncTimer()
    {
        if (!IsPresented)
        {
            _timer.Stop();
            return;
        }
        Refresh();
        _timer.Start();
    }

    public void Refresh()
    {
        if (!IsPresented)
            return;

        _updating = true;
        try
        {
            var previous = _snapshot;
            _snapshot = _viewing.Snapshot;
            _ready = _viewing.Ready;
            var layoutChanged = previous?.Layout != _snapshot.Layout;
            var layout = _snapshot.Layouts.FirstOrDefault(entry => entry.Id == _snapshot.Layout);
            var selectedLayout = layoutChanged ? _snapshot.Layout : (LayoutsBox.SelectedItem as DesktopWorkspaceLayout)?.Id;
            ReplaceRows(LayoutsBox, _snapshot.Layouts, selectedLayout, _snapshot.Layout, row => row.Id);
            if (layoutChanged && layout is not null)
            {
                LayoutNameBox.Text = layout.Name;
                SlotCountBox.SelectedIndex = layout.Slots - 1;
                LoadOptions(_snapshot.Options);
            }
            else if (_loadedOptions != _snapshot.Options && ReadOptions() == _loadedOptions)
            {
                LoadOptions(_snapshot.Options);
            }

            var candidateRows = _snapshot.Candidates.Select(row => new CandidateRow(row)).ToArray();
            ReplaceRows(WindowsList, candidateRows, (WindowsList.SelectedItem as CandidateRow)?.Id, null, row => row.Id);
            var monitorRows = (_snapshot.Monitors ?? []).Select(row => new MonitorRow(row)).ToArray();
            ReplaceRows(MonitorsList, monitorRows, (MonitorsList.SelectedItem as MonitorRow)?.Id, null, row => row.Id);

            var panelRows = _snapshot.Panels.Select(panel => CreatePanelRow(panel, _snapshot.Selected)).ToArray();
            var highlighted = (PanelsList.SelectedItem as PanelRow)?.Id;
            if (highlighted == previous?.Selected && previous?.Selected != _snapshot.Selected)
                highlighted = _snapshot.Selected;
            ReplaceRows(PanelsList, panelRows, highlighted, _snapshot.Selected, row => row.Id);
            UpdatePreview(_snapshot);
        }
        finally
        {
            _updating = false;
        }

        UpdateControls();
    }

    private static void ReplaceRows<T>(Selector selector, T[] rows, Guid? selected, Guid? fallback, Func<T, Guid> key)
        where T : class
    {
        if (selector.ItemsSource is not T[] previous || !previous.SequenceEqual(rows))
            selector.ItemsSource = rows;
        else
            rows = previous;

        var match = rows.FirstOrDefault(row => key(row) == selected)
            ?? rows.FirstOrDefault(row => key(row) == fallback);
        if (!ReferenceEquals(selector.SelectedItem, match))
            selector.SelectedItem = match;
    }

    private DesktopWorkspacePanel? SelectedPanel => PanelsList.SelectedItem is PanelRow row
        ? _snapshot?.Panels.FirstOrDefault(panel => panel.Id == row.Id) : null;

    private void Picker_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_updating && _snapshot is not null)
            UpdateControls();
    }

    private async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (_working || sender is not WpfButton { Tag: string tag }
            || !Enum.TryParse<DesktopWorkspaceOperation>(tag, out var operation))
            return;

        if (BuildCommand(operation) is { } command)
            await RunCommandAsync(command);
        else
            UpdateControls();
    }

    private async void TogglePanel_Click(object sender, RoutedEventArgs e)
    {
        if (!_working && SelectedPanel is { } panel)
        {
            var operation = panel.Visible && panel.Capture is not null ? DesktopWorkspaceOperation.Hide
                : panel.Source == DesktopSourceKind.Monitor ? DesktopWorkspaceOperation.RequestMonitor : DesktopWorkspaceOperation.Show;
            await RunCommandAsync(new(operation, panel.Id));
        }
    }

    private void StartCompanion_Click(object sender, RoutedEventArgs e)
    {
        _message = _dashboard.StartDashboard();
        Refresh();
    }

    private void StopCompanion_Click(object sender, RoutedEventArgs e)
    {
        _dashboard.StopDashboard();
        _message = "PureFusion VR stopped.";
        Refresh();
    }

    private DesktopWorkspaceCommand? BuildCommand(DesktopWorkspaceOperation operation)
    {
        if (_snapshot is not { } snapshot)
            return null;

        var panel = SelectedPanel;
        var panelId = panel?.Id ?? Guid.Empty;
        switch (operation)
        {
            case DesktopWorkspaceOperation.Add:
                return new(operation, (WindowsList.SelectedItem as CandidateRow)?.Id ?? Guid.Empty);
            case DesktopWorkspaceOperation.RequestMonitor:
                return new(operation, (MonitorsList.SelectedItem as MonitorRow)?.Id ?? Guid.Empty);
            case DesktopWorkspaceOperation.Switch:
                return new(operation, (LayoutsBox.SelectedItem as DesktopWorkspaceLayout)?.Id ?? Guid.Empty);
            case DesktopWorkspaceOperation.Create:
                return new(operation, Value: SlotCountBox.SelectedIndex + 1, Name: LayoutNameBox.Text.Trim());
            case DesktopWorkspaceOperation.Rename:
                return new(operation, snapshot.Layout, Name: LayoutNameBox.Text.Trim());
            case DesktopWorkspaceOperation.Duplicate:
                return new(operation, (LayoutsBox.SelectedItem as DesktopWorkspaceLayout)?.Id ?? Guid.Empty, Name: LayoutNameBox.Text.Trim());
            case DesktopWorkspaceOperation.Options:
                return new(operation, Options: ReadOptions());
            case DesktopWorkspaceOperation.Quality:
                return new(operation, panelId, QualityBox.SelectedIndex);
            case DesktopWorkspaceOperation.Place:
                if (panel is null)
                    return null;
                if (!TryReadPlacement(out var placement) || !placement.IsValid)
                {
                    _message = "Enter placement values within the limits shown in each field’s tooltip.";
                    return null;
                }
                if (panel.Placement != _loadedPlacement)
                {
                    LoadPlacement(panel.Placement);
                    _message = "Placement changed in SteamVR. Review the current values before applying.";
                    return null;
                }
                return new(operation, panelId, Placement: placement);
            case DesktopWorkspaceOperation.Select:
            case DesktopWorkspaceOperation.Close:
            case DesktopWorkspaceOperation.ResetPlacement:
            case DesktopWorkspaceOperation.Authorize:
            case DesktopWorkspaceOperation.ViewOnly:
                return new(operation, panelId);
            default:
                return new(operation);
        }
    }

    private async Task RunCommandAsync(DesktopWorkspaceCommand command)
    {
        if (!command.IsValid)
        {
            _message = command.Operation is DesktopWorkspaceOperation.Create or DesktopWorkspaceOperation.Rename or DesktopWorkspaceOperation.Duplicate
                ? "Enter a workspace name of 1 to 32 characters." : "Select a valid workspace item and try again.";
            UpdateControls();
            return;
        }

        _working = true;
        _message = null;
        UpdateControls();
        try
        {
            if (!await Task.Run(() => _viewing.Dispatch(command)))
                _message = _viewing.Snapshot.Notice ?? "The workspace changed or this action is unavailable.";
            else if (command.Operation == DesktopWorkspaceOperation.RequestMonitor)
            {
                await ConfirmMonitorAsync();
            }
            else
            {
                _message = command.Operation switch
                {
                    DesktopWorkspaceOperation.Authorize => "Controller allowed for this active panel. Bring the application to the foreground in Windows.",
                    DesktopWorkspaceOperation.Save => "Layout saved.",
                    DesktopWorkspaceOperation.ViewOnly => "Controller authorization revoked.",
                    _ => null
                };
                if (command.Operation == DesktopWorkspaceOperation.Options)
                    LoadOptions(_viewing.Snapshot.Options);
                if (command.Operation is DesktopWorkspaceOperation.Place or DesktopWorkspaceOperation.ResetPlacement
                    && _viewing.Snapshot.Panels.FirstOrDefault(panel => panel.Id == command.Target) is { } changed
                    && _editedPanel == changed.Id)
                    LoadPlacement(changed.Placement);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or IOException)
        {
            _message = "The workspace action could not be completed.";
        }
        finally
        {
            _working = false;
            Refresh();
        }
    }

    private async Task ConfirmMonitorAsync()
    {
        if (_viewing.Snapshot.MonitorConsent is not { } consent)
        {
            _message = "The display changed before confirmation. Select it again.";
            return;
        }
        var monitor = consent.Info;
        var identity = $"{monitor.Name}{(monitor.Primary ? " (primary)" : "")} · {MonitorMode(monitor)} · origin ({monitor.X}, {monitor.Y})";
        var approved = IsPresented && _owner is { } owner && System.Windows.MessageBox.Show(owner,
            $"View this entire display in SteamVR?\n\n{identity}\n\nOther applications and notifications on this monitor may be visible. Viewing remains read-only and ends when you stop it or leave Desktop.",
            "Confirm full-monitor viewing", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        var operation = approved ? DesktopWorkspaceOperation.ConfirmMonitor : DesktopWorkspaceOperation.CancelMonitor;
        if (!await Task.Run(() => _viewing.Dispatch(new(operation, consent.Id))) && approved)
            _message = _viewing.Snapshot.Notice ?? "The display authorization expired. Select it again.";
    }

    private void UpdateControls()
    {
        if (_snapshot is not { } snapshot)
            return;

        var running = _dashboard.IsDashboardRunning;
        StartCompanionButton.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        StopCompanionButton.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        ConnectionText.Text = !CaptureSupported ? "Desktop capture requires Windows 10 version 1903 or later."
            : !running ? "Start PureFusion VR, then open its Desktop page in SteamVR."
            : !_ready ? "Open Desktop in the PureFusion VR dashboard to start viewing."
            : "Desktop is open in SteamVR. Add a window or monitor to start viewing.";

        var notice = _working ? "Updating workspace…" : _message ?? snapshot.Notice;
        NoticeText.Text = notice ?? "";
        NoticeText.Visibility = string.IsNullOrEmpty(notice) ? Visibility.Collapsed : Visibility.Visible;

        var activeLayout = snapshot.Layouts.FirstOrDefault(item => item.Id == snapshot.Layout);
        CurrentWorkspaceText.Text = activeLayout is null ? "" : $"Current workspace · {activeLayout.Name}";
        var visiblePanels = snapshot.Panels.Count(panel => panel.Visible && panel.Capture is not null);
        var livePanels = snapshot.Panels.Count(panel => panel.Report.State == DesktopCaptureState.Viewing);
        var textureMiB = snapshot.Panels.Sum(panel => panel.Report.TextureMiB);
        var frames = snapshot.Panels.Sum(panel => panel.Report.FpsTenths) / 10.0;
        var capacity = Math.Min(snapshot.Options.MaxPanels, activeLayout?.Slots ?? snapshot.Options.MaxPanels);
        MetricsText.Text = $"{livePanels} viewing · {snapshot.Panels.Length}/{capacity} panels · {frames:0.#} FPS acquired · ~{textureMiB} MiB texture data";

        var allow = !_working;
        LoadLayoutButton.IsEnabled = allow && LayoutsBox.SelectedItem is DesktopWorkspaceLayout;
        DuplicateLayoutButton.IsEnabled = LoadLayoutButton.IsEnabled;
        SaveLayoutButton.IsEnabled = ResetLayoutButton.IsEnabled = RenameLayoutButton.IsEnabled = allow && activeLayout is not null;
        HideAllButton.IsEnabled = allow && visiblePanels > 0;
        CloseAllButton.IsEnabled = allow && snapshot.Panels.Length > 0;
        RefreshButton.IsEnabled = allow && CaptureSupported;
        AddButton.IsEnabled = allow && CaptureSupported && _ready && snapshot.Panels.Length < capacity
            && WindowsList.SelectedItem is CandidateRow { Eligible: true };
        PreviousWindowsButton.IsEnabled = allow && snapshot.CandidatePage > 0;
        NextWindowsButton.IsEnabled = allow && snapshot.CandidatePage + 1 < snapshot.CandidatePages;
        PageText.Text = snapshot.CandidatePages == 0 ? "Refresh to list Windows applications."
            : $"Page {snapshot.CandidatePage + 1} of {snapshot.CandidatePages}";
        RefreshMonitorsButton.IsEnabled = allow && CaptureSupported;
        AddMonitorButton.IsEnabled = allow && CaptureSupported && _ready && snapshot.Panels.Length < capacity
            && MonitorsList.SelectedItem is MonitorRow { Eligible: true };
        PreviousMonitorsButton.IsEnabled = allow && snapshot.MonitorPage > 0;
        NextMonitorsButton.IsEnabled = allow && snapshot.MonitorPage + 1 < snapshot.MonitorPages;
        MonitorPageText.Text = snapshot.MonitorPages == 0 ? "Refresh to list connected displays."
            : $"Page {snapshot.MonitorPage + 1} of {snapshot.MonitorPages}";

        UpdatePanelEditor(snapshot, SelectedPanel);
    }

    private void UpdatePanelEditor(DesktopWorkspaceSnapshot snapshot, DesktopWorkspacePanel? panel)
    {
        if (panel is null)
        {
            PanelEditor.Visibility = Visibility.Collapsed;
            _editedPanel = null;
            PanelDetailsText.Text = snapshot.Panels.Length == 0 ? "No capture panels yet." : "Choose a panel to see its settings.";
            return;
        }

        var changedPanel = _editedPanel != panel.Id;
        var editedQuality = (DesktopQuality)QualityBox.SelectedIndex;
        if (changedPanel || _loadedQuality != panel.Quality && (editedQuality == _loadedQuality || editedQuality == panel.Quality))
        {
            QualityBox.SelectedIndex = (int)panel.Quality;
            _loadedQuality = panel.Quality;
        }
        if (changedPanel || _loadedPlacement != panel.Placement && TryReadPlacement(out var placement)
            && (placement == _loadedPlacement || placement == panel.Placement))
            LoadPlacement(panel.Placement);
        _editedPanel = panel.Id;

        var active = snapshot.Selected == panel.Id;
        var viewing = panel.Visible && panel.Capture is not null;
        var authorized = panel.Capture?.Interaction is not null;
        var report = panel.Report;
        var measurements = report.State == DesktopCaptureState.Viewing
            ? $" · {report.SourceWidth} × {report.SourceHeight} · {report.FpsTenths / 10.0:0.#} FPS · ~{report.TextureMiB} MiB" : "";
        var display = panel.Monitor is { } monitor ? $" · {monitor.Name} · {MonitorMode(monitor)} · {MonitorArrangement(monitor)}" : "";
        PanelDetailsText.Text = $"{(active ? "Active panel" : "Selected panel")} · {Describe(report.State, viewing)}{measurements}{display}";
        PanelEditor.Visibility = Visibility.Visible;
        PanelEditor.IsEnabled = !_working;
        MakeActiveButton.IsEnabled = !active;
        TogglePanelButton.Content = viewing ? "Stop Viewing" : panel.Source == DesktopSourceKind.Monitor ? "Authorize Monitor" : "Show Panel";
        TogglePanelButton.IsEnabled = viewing || CaptureSupported && _ready;
        AllowControlButton.IsEnabled = panel.Source == DesktopSourceKind.Application && _ready && active && viewing
            && report.State == DesktopCaptureState.Viewing;
        ViewOnlyButton.IsEnabled = authorized;
    }

    private void UpdatePreview(DesktopWorkspaceSnapshot snapshot)
    {
        var next = snapshot.Panels.Select(p => new PanelPreview(p.Id, p.Title, p.Source, p.Placement, p.Id == snapshot.Selected)).ToArray();
        if (_preview.SequenceEqual(next))
            return;
        _preview = next;
        LayoutPreview.Children.Clear();
        LayoutPreview.Visibility = next.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var panel in next)
        {
            var size = panel.Placement;
            var rectangle = new System.Windows.Shapes.Rectangle
            {
                Width = Math.Max(14, size.Width * .24),
                Height = Math.Max(10, size.Height * .19),
                StrokeThickness = panel.Selected ? 2 : 1,
                RadiusX = 3,
                RadiusY = 3,
                ToolTip = $"{panel.Source} · {panel.Title}"
            };
            rectangle.SetResourceReference(Shape.StrokeProperty, panel.Selected ? "AppAccentBrush" : "AppMutedBrush");
            rectangle.SetResourceReference(Shape.FillProperty, "AppBorderBrush");
            WpfCanvas.SetLeft(rectangle, Math.Clamp(124 + size.X * .25 - rectangle.Width / 2, 0, 248 - rectangle.Width));
            WpfCanvas.SetTop(rectangle, Math.Clamp(36 - size.Y * .16 - rectangle.Height / 2, 0, 72 - rectangle.Height));
            LayoutPreview.Children.Add(rectangle);
        }
    }

    private DesktopWorkspaceOptions ReadOptions() => new(MaximumPanelsBox.SelectedIndex + 1,
        (DesktopWorkspacePreset)PresetBox.SelectedIndex, AdaptiveBox.IsChecked == true);

    private void LoadOptions(DesktopWorkspaceOptions options)
    {
        _loadedOptions = options;
        MaximumPanelsBox.SelectedIndex = options.MaxPanels - 1;
        PresetBox.SelectedIndex = (int)options.Preset;
        AdaptiveBox.IsChecked = options.Adaptive;
    }

    private bool TryReadPlacement(out DesktopPlacement placement)
    {
        placement = new();
        if (!ReadNumber(PlacementXBox, out var x) || !ReadNumber(PlacementYBox, out var y)
            || !ReadNumber(PlacementDistanceBox, out var distance) || !ReadNumber(PlacementWidthBox, out var width)
            || !ReadNumber(PlacementHeightBox, out var height) || !ReadNumber(PlacementYawBox, out var yaw)
            || !ReadNumber(PlacementPitchBox, out var pitch))
            return false;

        placement = new(x, y, distance, width, height, yaw, pitch, (DesktopPlacementMode)PlacementModeBox.SelectedIndex);
        return true;
    }

    private static bool ReadNumber(WpfTextBox box, out int number) =>
        int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out number);

    private void LoadPlacement(DesktopPlacement placement)
    {
        _loadedPlacement = placement;
        PlacementModeBox.SelectedIndex = (int)placement.Mode;
        PlacementXBox.Text = placement.X.ToString(CultureInfo.CurrentCulture);
        PlacementYBox.Text = placement.Y.ToString(CultureInfo.CurrentCulture);
        PlacementDistanceBox.Text = placement.Distance.ToString(CultureInfo.CurrentCulture);
        PlacementWidthBox.Text = placement.Width.ToString(CultureInfo.CurrentCulture);
        PlacementHeightBox.Text = placement.Height.ToString(CultureInfo.CurrentCulture);
        PlacementYawBox.Text = placement.Yaw.ToString(CultureInfo.CurrentCulture);
        PlacementPitchBox.Text = placement.Pitch.ToString(CultureInfo.CurrentCulture);
    }

    private static PanelRow CreatePanelRow(DesktopWorkspacePanel panel, Guid? active) => new(panel.Id, panel.Application,
        panel.Title, PanelStatus(panel.Report.State, panel.Visible && panel.Capture is not null),
        panel.Capture?.Interaction is not null ? "Authorized" : panel.Id == active ? "Active · View only" : "View only");

    private static string PanelStatus(DesktopCaptureState state, bool viewing) => state switch
    {
        DesktopCaptureState.Starting or DesktopCaptureState.Waiting => "Starting",
        DesktopCaptureState.Viewing => "Viewing",
        DesktopCaptureState.Closed => "Source closed",
        DesktopCaptureState.Minimized => "Minimized",
        DesktopCaptureState.Restricted => "Restricted",
        DesktopCaptureState.Unsupported => "Unsupported",
        DesktopCaptureState.GraphicsChanged => "Graphics changed",
        DesktopCaptureState.TopologyChanged => "Display changed",
        DesktopCaptureState.Unavailable => "Unavailable",
        DesktopCaptureState.TooLarge => "Capture limit",
        DesktopCaptureState.ResourceLimited => "Budget limit",
        DesktopCaptureState.Failed => "Capture failed",
        DesktopCaptureState.Disconnected => "Disconnected",
        _ => viewing ? "Starting" : "Hidden"
    };

    private static string Describe(DesktopCaptureState state, bool viewing) => state switch
    {
        DesktopCaptureState.Closed => "The source window closed. Add a new window to view it.",
        DesktopCaptureState.Minimized => "Restore the Windows application before showing this panel.",
        DesktopCaptureState.Restricted => "Windows or the application restricted this source.",
        DesktopCaptureState.Unsupported => "Windows Graphics Capture is unavailable.",
        DesktopCaptureState.GraphicsChanged => "The display or graphics device changed. Show the panel to retry.",
        DesktopCaptureState.TopologyChanged => "Display topology changed. Refresh monitors and authorize this display again.",
        DesktopCaptureState.Unavailable => "The saved monitor is unavailable. Reconnect that display and refresh monitors.",
        DesktopCaptureState.TooLarge => "The source exceeds the capture size limit. Reduce its resolution before retrying.",
        DesktopCaptureState.ResourceLimited => "The source and other panels exceed this workspace’s texture budget. Hide another panel or choose a larger budget.",
        DesktopCaptureState.Failed => "Capture or SteamVR presentation failed. Check the source and show the panel to retry.",
        DesktopCaptureState.Disconnected => "Viewing ended when the workspace or companion disconnected.",
        _ => PanelStatus(state, viewing)
    };

    private sealed record PanelRow(Guid Id, string Application, string Title, string Status, string Interaction);
    private sealed record PanelPreview(Guid Id, string Title, DesktopSourceKind Source, DesktopPlacement Placement, bool Selected);
    private static string MonitorMode(DesktopMonitorInfo m) => $"{m.Width} × {m.Height}"
        + (m.RefreshMilliHz > 0 ? $" · {m.RefreshMilliHz / 1000.0:0.##} Hz" : "");
    private static string MonitorArrangement(DesktopMonitorInfo m) =>
        $"({m.X}, {m.Y}) · {m.Rotation}°" + (m.ScalePercent is { } scale ? $" · {scale}%" : "");
    private sealed record MonitorRow(DesktopMonitorCandidate Candidate)
    {
        public Guid Id => Candidate.Id;
        public string Title => Candidate.Info.Name + (Candidate.Info.Primary ? " (primary)" : "");
        public string Mode => MonitorMode(Candidate.Info);
        public string Arrangement => MonitorArrangement(Candidate.Info);
        public bool Eligible => Candidate.Eligible;
        public string Eligibility => Eligible ? "View only" : "Unavailable";
    }
    private sealed record CandidateRow(DesktopWorkspaceCandidate Candidate)
    {
        public Guid Id => Candidate.Id;
        public string Application => Candidate.Application;
        public string Title => Candidate.Title;
        public bool Eligible => Candidate.Eligible;
        public string Eligibility => Eligible ? "Eligible" : "Unavailable";
    }
}
