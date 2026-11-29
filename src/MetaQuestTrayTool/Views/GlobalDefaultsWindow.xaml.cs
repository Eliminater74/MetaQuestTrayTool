using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Views;

public partial class GlobalDefaultsWindow : Window
{
    private bool _loading;

    public GlobalDefaultsWindow()
    {
        InitializeComponent();

        foreach (var preset in ProfilePresetCatalog.GlobalPresets)
        {
            PresetBox.Items.Add(new ComboBoxItem
            {
                Content = preset.Name,
                Tag = preset,
                ToolTip = new TextBlock { Text = preset.HoverText, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 }
            });
        }

        if (PresetBox.Items.Count > 0)
        {
            // Show the preset the saved globals came from when it is known; otherwise the first (Balanced).
            // Selecting here only changes the display: nothing is applied until Apply preset.
            var savedPresetName = App.Instance.Settings.Current.LinkSettings.PresetName;
            var index = ProfilePresetCatalog.GlobalPresets
                .Select((preset, i) => (preset, i))
                .FirstOrDefault(pair => string.Equals(pair.preset.Name, savedPresetName, StringComparison.OrdinalIgnoreCase))
                .i;
            PresetBox.SelectedIndex = index;
            UpdatePresetHint(ProfilePresetCatalog.GlobalPresets[index]);
        }

        PresetBox.SelectionChanged += (_, _) =>
        {
            if (PresetBox.SelectedItem is ComboBoxItem { Tag: ProfilePreset selected })
            {
                UpdatePresetHint(selected);
            }
        };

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
            AswBox.Items.Add(new ComboBoxItem { Content = mode.ToString(), Tag = mode });
        }

        OpenXrBox.Items.Add(new ComboBoxItem { Content = "Meta / Oculus", Tag = OpenXrRuntimeKind.Meta });
        OpenXrBox.Items.Add(new ComboBoxItem { Content = "SteamVR", Tag = OpenXrRuntimeKind.SteamVr });

        SuperSamplingBox.SelectionChanged += (_, _) => PersistIfValid();
        AswBox.SelectionChanged += (_, _) => PersistIfValid();
        OpenXrBox.SelectionChanged += (_, _) => PersistIfValid();
        FovBox.LostFocus += (_, _) => PersistIfValid();
        FovVBox.LostFocus += (_, _) => PersistIfValid();
        CliCommandsBox.LostFocus += (_, _) => PersistIfValid();
        AdbCommandsBox.LostFocus += (_, _) => PersistIfValid();

        _loading = true;
        var defaults = App.Instance.Settings.Current.DefaultGameSettings;
        NumericControlSelection.Select(SuperSamplingBox, defaults.SuperSampling);
        NumericControlSelection.Select(AswBox, defaults.AswMode);
        NumericControlSelection.Select(OpenXrBox, App.Instance.Settings.Current.OpenXr.PreferredRuntime == OpenXrRuntimeKind.Inherit
            ? OpenXrRuntimeKind.Meta
            : App.Instance.Settings.Current.OpenXr.PreferredRuntime);
        FovBox.Text = defaults.FovMultiplier.ToString("0.00", CultureInfo.InvariantCulture);
        FovVBox.Text = defaults.FovMultiplierVertical.ToString("0.00", CultureInfo.InvariantCulture);
        CliCommandsBox.Text = App.Instance.Settings.Current.CustomCommands.ToCliText();
        AdbCommandsBox.Text = App.Instance.Settings.Current.CustomCommands.ToAdbText();
        _loading = false;
    }

    private void ApplyPreset_Click(object sender, RoutedEventArgs e)
    {
        if (PresetBox.SelectedItem is not ComboBoxItem { Tag: ProfilePreset preset })
        {
            return;
        }

        if (preset.IsTroubleshootingWorkaround
            && System.Windows.MessageBox.Show(
                this,
                $"{preset.Name}\n\n{preset.HoverText}\n\n"
                + "This replaces your global defaults and writes these Link encoding settings now, then reads them back:\n\n"
                + GlobalPresetApplier.DescribePersistence(preset)
                + "\n\nPersonal profiles keep their own overrides. Apply this preset?",
                App.AppName,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }

        ProfilePresetCatalog.ApplyGlobalPreset(App.Instance.Settings.Current, preset);
        _loading = true;
        NumericControlSelection.Select(SuperSamplingBox, App.Instance.Settings.Current.DefaultGameSettings.SuperSampling);
        NumericControlSelection.Select(AswBox, App.Instance.Settings.Current.DefaultGameSettings.AswMode);
        NumericControlSelection.Select(OpenXrBox, App.Instance.Settings.Current.OpenXr.PreferredRuntime == OpenXrRuntimeKind.Inherit
            ? OpenXrRuntimeKind.Meta
            : App.Instance.Settings.Current.OpenXr.PreferredRuntime);
        FovBox.Text = App.Instance.Settings.Current.DefaultGameSettings.FovMultiplier.ToString("0.00", CultureInfo.InvariantCulture);
        FovVBox.Text = App.Instance.Settings.Current.DefaultGameSettings.FovMultiplierVertical.ToString("0.00", CultureInfo.InvariantCulture);
        _loading = false;
        UpdatePresetHint(preset);
        if (!PersistIfValid(applyPreset: true) || !preset.IsTroubleshootingWorkaround)
        {
            // Other global presets keep their existing behavior: Link settings are saved and written by the
            // next global apply (tray start, game exit, Quest Link page).
            return;
        }

        var link = App.Instance.ApplyGlobalPresetLink(preset);
        ShowPresetStatus(link.Summary, link.Status == GlobalPresetLinkStatus.Failed);
        switch (link.Status)
        {
            case GlobalPresetLinkStatus.Verified:
                OfferOvrServiceRestart(
                    $"{preset.Name} was saved and its Link encoding settings were verified in the registry.\n\n{link.Summary}");
                break;
            case GlobalPresetLinkStatus.Failed:
                System.Windows.MessageBox.Show(this,
                    $"{preset.Name} was saved, but its Link encoding settings could not be verified:\n\n{link.Summary}\n\n"
                    + "Close Oculus Debug Tool if it is open, then select Apply preset again. Restarting OVRService is not "
                    + "offered until the registry matches.",
                    App.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
                break;
            default:
                System.Windows.MessageBox.Show(this, $"{preset.Name} was saved.\n\n{link.Summary}",
                    App.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
                break;
        }
    }

    private void RestartOvrService_Click(object sender, RoutedEventArgs e) =>
        OfferOvrServiceRestart("Restart OVRService so Meta reloads the saved Link encoding settings.");

    /// <summary>
    /// Asks before an explicit restart. Refused (with the reason) during any live VR session, while a personal
    /// profile is active, or without elevation; the guard runs again right before the restart.
    /// </summary>
    private void OfferOvrServiceRestart(string context)
    {
        var assessment = App.Instance.AssessOvrServiceRestart();
        if (!assessment.Allowed)
        {
            ShowPresetStatus(assessment.Message, isError: false);
            System.Windows.MessageBox.Show(this, $"{context}\n\n{assessment.Message}",
                App.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var answer = System.Windows.MessageBox.Show(this,
            $"{context}\n\n{assessment.Message}\n\nRestart OVRService now? Meta reloads its settings; afterwards the tray reads "
            + "the registry back, applies its runtime settings (SS / ASW / FOV) again, and you reconnect Air Link.",
            App.AppName, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            ShowPresetStatus("OVRService was not restarted. Use Restart OVRService… when you are ready, then reconnect Air Link.", isError: false);
            return;
        }

        RestartOvrButton.IsEnabled = false;
        ShowPresetStatus("Restarting OVRService…", isError: false);
        Task.Run(() =>
        {
            OvrServiceRestartOutcome outcome;
            try
            {
                outcome = App.Instance.RestartOvrServiceAndVerifyGlobals("global-defaults");
            }
            catch (Exception ex)
            {
                outcome = new OvrServiceRestartOutcome(false, false, "OVRService restart failed: " + ex.Message);
                App.Instance.Log.Warn(outcome.Summary);
            }

            App.Instance.Dispatcher.BeginInvoke(() =>
            {
                if (!IsLoaded)
                {
                    return;
                }

                RestartOvrButton.IsEnabled = true;
                var ok = outcome.Restarted && outcome.RegistryVerified;
                ShowPresetStatus(outcome.Summary, isError: !ok);
                System.Windows.MessageBox.Show(this, outcome.Summary, App.AppName, MessageBoxButton.OK,
                    ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
            });
        });
    }

    private void ShowPresetStatus(string text, bool isError)
    {
        PresetStatusText.Text = text;
        PresetStatusText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
        PresetStatusText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "AppLogWarnBrush" : "AppMutedBrush");
    }

    private void UpdatePresetHint(ProfilePreset preset) =>
        PresetHintText.Text = preset.Description;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (PersistIfValid())
        {
            DialogResult = true;
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!PersistIfValid(applyOnly: true))
        {
            return;
        }

        var summary = App.Instance.ApplyGlobalGameSettings();
        App.Instance.Log.Info("Applied global defaults: " + summary);
        App.Instance.HeadsetAnnouncer.AnnounceActionResult("Global defaults", summary);
        System.Windows.MessageBox.Show(this, summary, App.AppName);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private bool PersistIfValid(bool applyOnly = false, bool applyPreset = false)
    {
        if (_loading || !IsLoaded)
        {
            return false;
        }

        if (!TryWrite(out _))
        {
            return false;
        }

        App.Instance.Settings.Save();
        App.Instance.Log.Info(applyPreset ? "Applied global preset." : "Saved global default game settings.");

        if (!applyOnly && App.Instance.IsGameProfileActive)
        {
            // Same precedence as the global baseline: an active personal profile keeps its runtime values;
            // the game-exit restore applies these saved globals.
            App.Instance.Log.Info($"Saved global defaults; live apply deferred while personal profile "
                                  + $"'{App.Instance.ActiveProfileName ?? "profile"}' is active.");
        }
        else if (!applyOnly && App.Instance.LinkConnection.GetCapabilities().AllowsOculusDebugTool)
        {
            var summary = App.Instance.ApplyGlobalGameSettings();
            App.Instance.Log.Info(summary);
        }

        return true;
    }

    private bool TryWrite(out GameSettings settings)
    {
        settings = App.Instance.Settings.Current.DefaultGameSettings;
        if (!double.TryParse(FovBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fov)
            || !double.TryParse(FovVBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fovV)
            || !GameSettings.IsValidFov(fov) || !GameSettings.IsValidFov(fovV))
        {
            if (IsLoaded)
            {
                System.Windows.MessageBox.Show(this, "FOV multiplier must be between 0.50 and 1.50.", App.AppName);
            }

            return false;
        }

        settings.SuperSampling = SuperSamplingBox.SelectedItem is ComboBoxItem ssItem && ssItem.Tag is double ss
            ? ss
            : 1.0;
        settings.AswMode = AswBox.SelectedItem is ComboBoxItem aswItem && aswItem.Tag is AswMode mode
            ? mode
            : AswMode.Auto;
        settings.FovMultiplierHorizontal = fov;
        settings.FovMultiplierVertical = fovV;
        if (OpenXrBox.SelectedItem is ComboBoxItem { Tag: OpenXrRuntimeKind openXr }
            && openXr is OpenXrRuntimeKind.Meta or OpenXrRuntimeKind.SteamVr)
        {
            App.Instance.Settings.Current.OpenXr.PreferredRuntime = openXr;
        }

        App.Instance.Settings.Current.CustomCommands.SetCliFromText(CliCommandsBox.Text);
        App.Instance.Settings.Current.CustomCommands.SetAdbFromText(AdbCommandsBox.Text);
        return true;
    }


}
