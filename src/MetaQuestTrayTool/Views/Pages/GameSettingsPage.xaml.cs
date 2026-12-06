using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Views.Pages;

public partial class GameSettingsPage : System.Windows.Controls.UserControl, IShellPage
{
    private bool _loading;

    public GameSettingsPage()
    {
        InitializeComponent();

        foreach (var value in GameSettings.SuperSamplingPresets)
        {
            SuperSamplingBox.Items.Add(new ComboBoxItem
            {
                Content = value <= 0 ? "Off (no override)" : value.ToString("0.0"),
                Tag = value
            });
        }

        foreach (AswMode mode in Enum.GetValues<AswMode>())
        {
            AswBox.Items.Add(new ComboBoxItem { Content = FormatAsw(mode), Tag = mode });
        }

        AdaptiveGpuBox.Items.Add(new ComboBoxItem { Content = "On", Tag = true });
        AdaptiveGpuBox.Items.Add(new ComboBoxItem { Content = "Off", Tag = false });

        foreach (var priority in new[] { "Idle", "BelowNormal", "Normal", "AboveNormal", "High", "Realtime" })
        {
            PriorityBox.Items.Add(new ComboBoxItem { Content = priority, Tag = priority });
        }

        ForceMipBox.Items.Add(new ComboBoxItem { Content = "False", Tag = false });
        ForceMipBox.Items.Add(new ComboBoxItem { Content = "True", Tag = true });

        OffsetMipBox.Items.Add(new ComboBoxItem { Content = "False", Tag = 0.0 });
        OffsetMipBox.Items.Add(new ComboBoxItem { Content = "True", Tag = 1.0 });

        FovStencilBox.Items.Add(new ComboBoxItem { Content = "On", Tag = true });
        FovStencilBox.Items.Add(new ComboBoxItem { Content = "Off", Tag = false });

        foreach (VisualHudMode hud in Enum.GetValues<VisualHudMode>())
        {
            HudBox.Items.Add(new ComboBoxItem { Content = FormatHud(hud), Tag = hud, IsEnabled = VisualHudMapping.ToCliMode(hud).HasValue });
        }

        OpenXrBox.Items.Add(new ComboBoxItem { Content = "Meta / Oculus", Tag = OpenXrRuntimeKind.Meta });
        OpenXrBox.Items.Add(new ComboBoxItem { Content = "SteamVR", Tag = OpenXrRuntimeKind.SteamVr });

        SuperSamplingBox.SelectionChanged += (_, _) => PersistIfReady();
        AswBox.SelectionChanged += (_, _) => PersistIfReady();
        AdaptiveGpuBox.SelectionChanged += (_, _) => PersistIfReady();
        PriorityBox.SelectionChanged += (_, _) => PersistIfReady();
        ForceMipBox.SelectionChanged += (_, _) => PersistIfReady();
        OffsetMipBox.SelectionChanged += (_, _) => PersistIfReady();
        FovStencilBox.SelectionChanged += (_, _) => PersistIfReady();
        HudBox.SelectionChanged += (_, _) => PersistIfReady();
        OpenXrBox.SelectionChanged += (_, _) => PersistOpenXr();
        OpenXrOnStartBox.Checked += (_, _) => PersistOpenXr();
        OpenXrOnStartBox.Unchecked += (_, _) => PersistOpenXr();
        SteamLinkOpenXrBox.Checked += (_, _) => PersistOpenXr();
        SteamLinkOpenXrBox.Unchecked += (_, _) => PersistOpenXr();
        ApplyOnStartBox.Checked += (_, _) => PersistFlags();
        ApplyOnStartBox.Unchecked += (_, _) => PersistFlags();
        AutoApplyBox.Checked += (_, _) => PersistFlags();
        AutoApplyBox.Unchecked += (_, _) => PersistFlags();
        FovHBox.LostFocus += (_, _) => PersistIfReady();
        FovVBox.LostFocus += (_, _) => PersistIfReady();
    }

    public void Refresh()
    {
        _loading = true;
        try
        {
            var settings = App.Instance.Settings.Current;
            var game = settings.DefaultGameSettings;
            NumericControlSelection.Select(SuperSamplingBox, game.SuperSampling);
            NumericControlSelection.Select(AswBox, game.AswMode);
            NumericControlSelection.Select(AdaptiveGpuBox, game.AdaptiveGpuScaling);
            NumericControlSelection.Select(PriorityBox, game.OvrServerPriority);
            NumericControlSelection.Select(ForceMipBox, game.ForceMipMapOnLayers);
            NumericControlSelection.Select(OffsetMipBox, Math.Abs(game.OffsetMipMapOnLayers) > 0.001 ? 1.0 : 0.0);
            NumericControlSelection.Select(FovStencilBox, game.UseFovStencil);
            NumericControlSelection.Select(HudBox, game.VisualHud);
            FovHBox.Text = game.FovMultiplierHorizontal.ToString("0.00", CultureInfo.InvariantCulture);
            FovVBox.Text = game.FovMultiplierVertical.ToString("0.00", CultureInfo.InvariantCulture);
            ApplyOnStartBox.IsChecked = settings.ApplyGameSettingsOnStart;
            AutoApplyBox.IsChecked = settings.AutoApplyProfiles;
            NumericControlSelection.Select(OpenXrBox, settings.OpenXr.PreferredRuntime == OpenXrRuntimeKind.Inherit
                ? OpenXrRuntimeKind.Meta
                : settings.OpenXr.PreferredRuntime);
            OpenXrOnStartBox.IsChecked = settings.OpenXr.ApplyOnStart;
            SteamLinkOpenXrBox.IsChecked = settings.OpenXr.PreferSteamVrDuringSteamLink;
            OpenXrStatusText.Text = App.Instance.OpenXr.Describe()
                + "  Writes HKLM\\SOFTWARE\\Khronos\\OpenXR\\1\\ActiveRuntime (may prompt for Administrator).";
            var steamTip = App.Instance.SteamLinkAssist.DescribeOpenXrMismatch();
            if (!string.IsNullOrWhiteSpace(steamTip))
            {
                OpenXrStatusText.Text += "  " + steamTip;
            }
            CliCommandsBox.Text = settings.CustomCommands.ToCliText();
            AdbCommandsBox.Text = settings.CustomCommands.ToAdbText();
            IgnoreListBox.Text = string.Join(Environment.NewLine, settings.ProfileIgnoreProcesses ?? []);
            CloseOverlaysBox.IsChecked = settings.CloseOverlaysOnLinkConnect;
            OverlayListBox.Text = string.Join(Environment.NewLine, settings.OverlayCloseProcesses ?? []);
            ApplySessionCapabilities();
            var active = App.Instance.ActiveProfile;
            SaveLastGoodButton.IsEnabled = active is not null;
            SaveLastGoodButton.Content = active is null
                ? "Save to active profile"
                : $"Save to “{active.Name}”";
            StatusText.Text = BuildStatus();
        }
        finally
        {
            _loading = false;
        }
    }

    private void ApplySessionCapabilities()
    {
        var caps = App.Instance.LinkConnection.GetCapabilities();
        MetaOdtPanel.IsEnabled = caps.AllowsOculusDebugTool;
        CliCommandsLabel.IsEnabled = caps.AllowsOculusDebugTool;
        CliCommandsHint.IsEnabled = caps.AllowsOculusDebugTool;
        CliCommandsBox.IsEnabled = caps.AllowsOculusDebugTool;
        // Apply now still runs ADB when ODT is gated.
        ApplyNowButton.IsEnabled = true;

        if (string.IsNullOrWhiteSpace(caps.Banner) || !caps.RestrictsMetaPipeline)
        {
            SessionBanner.Visibility = Visibility.Collapsed;
            SessionBanner.Text = string.Empty;
        }
        else
        {
            SessionBanner.Visibility = Visibility.Visible;
            SessionBanner.Text = caps.Banner;
        }
    }

    private void Profiles_Click(object sender, RoutedEventArgs e)
    {
        var window = new ProfilesWindow { Owner = Window.GetWindow(this) };
        window.Show();
    }

    private void Library_Click(object sender, RoutedEventArgs e) =>
        new LibraryPickerWindow { Owner = Window.GetWindow(this) }.ShowDialog();

    private void GlobalDefaults_Click(object sender, RoutedEventArgs e)
    {
        var window = new GlobalDefaultsWindow { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() == true)
        {
            Refresh();
        }
    }

    private void OpenDebugTool_Click(object sender, RoutedEventArgs e)
    {
        var summary = App.Instance.Oculus.ShowOculusDebugTool();
        StatusText.Text = summary;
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

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!TryWriteAll())
        {
            return;
        }

        App.Instance.Settings.Save();
        var summary = App.Instance.ApplyGlobalGameSettings();
        App.Instance.Log.Info(summary);
        App.Instance.HeadsetAnnouncer.AnnounceActionResult("Game settings", summary);
        StatusText.Text = summary;
    }

    private void SaveLastGood_Click(object sender, RoutedEventArgs e)
    {
        if (!TryWriteAll(showErrors: false))
        {
            // still allow saving whatever is already in settings
        }

        App.Instance.Settings.Save();
        var summary = App.Instance.SaveLastGoodToActiveProfile();
        StatusText.Text = summary;
        Refresh();
        System.Windows.MessageBox.Show(Window.GetWindow(this), summary, App.AppName);
    }

    private void CustomCommands_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var commands = App.Instance.Settings.Current.CustomCommands;
        commands.SetCliFromText(CliCommandsBox.Text);
        commands.SetAdbFromText(AdbCommandsBox.Text);
        App.Instance.Settings.Save();
    }

    private void IgnoreList_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        PersistIgnoreList();
    }

    private void PersistIgnoreList()
    {
        var lines = (IgnoreListBox.Text ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(ProfileService.NormalizeProcessName)
            .Where(line => line.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(line => line, StringComparer.OrdinalIgnoreCase)
            .ToList();
        App.Instance.Settings.Current.ProfileIgnoreProcesses = lines;
        App.Instance.Settings.Save();
        App.Instance.Log.Info($"Profile ignore list saved ({lines.Count} process names).");
    }

    private void OverlaySettings_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        App.Instance.Settings.Current.CloseOverlaysOnLinkConnect = CloseOverlaysBox.IsChecked == true;
        PersistOverlayList(saveLog: false);
        App.Instance.Settings.Save();
    }

    private void OverlayList_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        PersistOverlayList(saveLog: true);
        App.Instance.Settings.Save();
    }

    private void PersistOverlayList(bool saveLog)
    {
        var lines = (OverlayListBox.Text ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(ProfileService.NormalizeProcessName)
            .Where(line => line.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(line => line, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var current = App.Instance.Settings.Current;
        if (!lines.SequenceEqual(current.OverlayCloseProcesses ?? [], StringComparer.OrdinalIgnoreCase))
        {
            // A real edit is the user's own list, so it no longer waits for import review.
            current.OverlayCloseProcesses = lines;
            current.OverlayCloseRequiresReview = false;
        }

        if (saveLog)
        {
            App.Instance.Log.Info($"Overlay close list saved ({lines.Count} process names).");
        }
    }

    private void PersistIfReady()
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        if (!TryWriteAll(showErrors: false))
        {
            return;
        }

        App.Instance.Settings.Save();
        App.Instance.Log.Info("Game settings saved.");

        if (App.Instance.LinkConnection.GetCapabilities().AllowsOculusDebugTool)
        {
            var summary = App.Instance.ApplyGlobalGameSettings();
            App.Instance.Log.Info(summary);
            StatusText.Text = summary;
        }
        else
        {
            StatusText.Text = "Saved (Meta ODT apply skipped for this session).";
        }
    }

    private void SwitchOpenXr_Click(object sender, RoutedEventArgs e)
    {
        PersistOpenXr();
        if (OpenXrBox.SelectedItem is not ComboBoxItem { Tag: OpenXrRuntimeKind kind }
            || kind is OpenXrRuntimeKind.Inherit)
        {
            return;
        }

        var result = App.Instance.OpenXr.Set(kind);
        App.Instance.Log.Info(result);
        App.Instance.HeadsetAnnouncer.AnnounceActionResult(
            $"OpenXR switched to {OpenXrRuntimeService.Label(kind)}",
            result);
        OpenXrStatusText.Text = App.Instance.OpenXr.Describe() + "  " + result;
        System.Windows.MessageBox.Show(Window.GetWindow(this), result, App.AppName);
    }

    private void PersistOpenXr()
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var settings = App.Instance.Settings.Current.OpenXr;
        if (OpenXrBox.SelectedItem is ComboBoxItem { Tag: OpenXrRuntimeKind kind }
            && kind is OpenXrRuntimeKind.Meta or OpenXrRuntimeKind.SteamVr)
        {
            settings.PreferredRuntime = kind;
        }

        settings.ApplyOnStart = OpenXrOnStartBox.IsChecked == true;
        settings.PreferSteamVrDuringSteamLink = SteamLinkOpenXrBox.IsChecked == true;
        App.Instance.Settings.Save();
    }

    private void PersistFlags()
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        var settings = App.Instance.Settings.Current;
        settings.ApplyGameSettingsOnStart = ApplyOnStartBox.IsChecked == true;
        settings.AutoApplyProfiles = AutoApplyBox.IsChecked == true;
        App.Instance.Settings.Save();
        if (settings.AutoApplyProfiles)
        {
            App.Instance.ProcessWatcher?.Start();
        }
        else
        {
            App.Instance.ProcessWatcher?.Stop();
        }
    }

    private bool TryWriteAll(bool showErrors = true)
    {
        if (!TryWriteFov(showErrors))
        {
            return false;
        }

        var game = App.Instance.Settings.Current.DefaultGameSettings;
        if (SuperSamplingBox.SelectedItem is ComboBoxItem { Tag: double ss })
        {
            game.SuperSampling = ss;
        }

        if (AswBox.SelectedItem is ComboBoxItem { Tag: AswMode asw })
        {
            game.AswMode = asw;
        }

        if (AdaptiveGpuBox.SelectedItem is ComboBoxItem { Tag: bool adaptive })
        {
            game.AdaptiveGpuScaling = adaptive;
        }

        if (PriorityBox.SelectedItem is ComboBoxItem { Tag: string priority })
        {
            game.OvrServerPriority = priority;
        }

        if (ForceMipBox.SelectedItem is ComboBoxItem { Tag: bool forceMip })
        {
            game.ForceMipMapOnLayers = forceMip;
        }

        if (OffsetMipBox.SelectedItem is ComboBoxItem { Tag: double offset })
        {
            game.OffsetMipMapOnLayers = offset;
        }

        if (FovStencilBox.SelectedItem is ComboBoxItem { Tag: bool stencil })
        {
            game.UseFovStencil = stencil;
        }

        if (HudBox.SelectedItem is ComboBoxItem { Tag: VisualHudMode hud })
        {
            game.VisualHud = hud;
        }

        PersistFlags();
        var commands = App.Instance.Settings.Current.CustomCommands;
        commands.SetCliFromText(CliCommandsBox.Text);
        commands.SetAdbFromText(AdbCommandsBox.Text);
        return true;
    }

    private bool TryWriteFov(bool showErrors = true)
    {
        if (!double.TryParse(FovHBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var h)
            || !double.TryParse(FovVBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            || !GameSettings.IsValidFov(h) || !GameSettings.IsValidFov(v))
        {
            if (showErrors)
            {
                System.Windows.MessageBox.Show(
                    Window.GetWindow(this),
                    "FOV multipliers must be between 0.50 and 1.50.",
                    App.AppName);
            }

            return false;
        }

        var game = App.Instance.Settings.Current.DefaultGameSettings;
        game.FovMultiplierHorizontal = h;
        game.FovMultiplierVertical = v;
        return true;
    }

    private static string FormatAsw(AswMode mode) => mode switch
    {
        AswMode.Inherit => "Inherit",
        AswMode.Off => "Off",
        AswMode.Auto => "Auto",
        AswMode.Clock45 => "45 FPS",
        AswMode.Clock30 => "30 FPS",
        AswMode.Clock18 => "18 FPS",
        _ => mode.ToString()
    };

    private static string FormatHud(VisualHudMode mode) => mode switch
    {
        VisualHudMode.None => "None",
        VisualHudMode.Performance => "Performance",
        VisualHudMode.AppRenderTiming => "App render timing",
        VisualHudMode.CompositorTiming => "Compositor timing",
        VisualHudMode.PerformanceHeadroom => "Performance summary (headroom)",
        VisualHudMode.Version => "Version (legacy)",
        VisualHudMode.AsynchronousSpacewarp => "ASW",
        _ => mode.ToString()
    };

    private static string BuildStatus()
    {
        var debug = App.Instance.DebugTool;
        if (!debug.IsAvailable)
        {
            return "OculusDebugToolCLI not found. Install Meta Quest PC software.";
        }

        var headsets = debug.LastHeadsetSerials;
        var headsetText = headsets.Count == 0
            ? "No headset serial cached yet (probed at startup when OVRService is up)."
            : "Headset serials: " + string.Join(", ", headsets);
        var aswText = string.IsNullOrWhiteSpace(debug.LastAswMode) ? "ASW mode unknown" : $"Live ASW: {debug.LastAswMode}";
        return $"{headsetText}  ·  {aswText}  ·  CLI: {debug.CliPath}";
    }


}
