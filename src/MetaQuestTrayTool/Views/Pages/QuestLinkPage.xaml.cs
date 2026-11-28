using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Views.Pages;

public partial class QuestLinkPage : System.Windows.Controls.UserControl, IShellPage
{
    private bool _loading;
    private bool _suppressLiveApply;

    public QuestLinkPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _ = LegacyHeadsetNotice.ShowAsync(LegacyHeadsetText);
            }
        };

        foreach (var preset in LinkPresetCatalog.All)
        {
            PresetBox.Items.Add(new ComboBoxItem
            {
                Content = preset.Name,
                Tag = preset
            });
        }

        if (PresetBox.Items.Count > 0)
        {
            PresetBox.SelectedIndex = 0;
        }

        foreach (var width in LinkSettings.EncodeWidthPresets)
        {
            EncodeWidthBox.Items.Add(new ComboBoxItem
            {
                Content = width <= 0 ? "Default / auto" : width.ToString(),
                Tag = width
            });
        }

        foreach (var bitrate in LinkSettings.BitratePresets)
        {
            BitrateBox.Items.Add(new ComboBoxItem
            {
                Content = bitrate <= 0 ? "Default" : $"{bitrate} Mbps",
                Tag = bitrate
            });
            DynamicMaxBox.Items.Add(new ComboBoxItem
            {
                Content = bitrate <= 0 ? "0 (unused)" : $"{bitrate} Mbps",
                Tag = bitrate
            });
        }

        DynamicOffsetBox.Items.Add(new ComboBoxItem { Content = "0 (none)", Tag = 0 });
        foreach (var offset in new[] { 25, 50, 75, 100, 150, 200 })
        {
            DynamicOffsetBox.Items.Add(new ComboBoxItem
            {
                Content = $"+{offset} Mbps",
                Tag = offset
            });
        }

        foreach (EncodeDynamicBitrateMode mode in Enum.GetValues<EncodeDynamicBitrateMode>())
        {
            DynamicBox.Items.Add(new ComboBoxItem { Content = mode.ToString(), Tag = mode });
        }

        foreach (LinkSharpeningMode mode in Enum.GetValues<LinkSharpeningMode>())
        {
            SharpenBox.Items.Add(new ComboBoxItem { Content = mode.ToString(), Tag = mode });
        }

        foreach (DistortionCurvature mode in Enum.GetValues<DistortionCurvature>())
        {
            DistortionBox.Items.Add(new ComboBoxItem { Content = mode.ToString(), Tag = mode });
        }

        foreach (MobileAswMode mode in Enum.GetValues<MobileAswMode>())
        {
            MobileAswBox.Items.Add(new ComboBoxItem { Content = mode.ToString(), Tag = mode });
        }

        foreach (LinkCodecMode mode in Enum.GetValues<LinkCodecMode>())
        {
            CodecBox.Items.Add(new ComboBoxItem { Content = LinkCodecModeLabels.Describe(mode), Tag = mode });
        }

        foreach (SlicedEncodingMode mode in Enum.GetValues<SlicedEncodingMode>())
        {
            SlicesBox.Items.Add(new ComboBoxItem { Content = SlicedEncodingModeLabels.Describe(mode), Tag = mode });
        }

        WireLivePersist(EncodeWidthBox);
        WireLivePersist(BitrateBox);
        WireLivePersist(DynamicBox);
        WireLivePersist(DynamicMaxBox);
        WireLivePersist(DynamicOffsetBox);
        WireLivePersist(SharpenBox);
        WireLivePersist(DistortionBox);
        WireLivePersist(MobileAswBox);
        WireLivePersist(CodecBox);
        WireLivePersist(SlicesBox);
        ApplyOnStartBox.Checked += (_, _) => PersistApply();
        ApplyOnStartBox.Unchecked += (_, _) => PersistApply();
    }

    public void Refresh()
    {
        _loading = true;
        var link = App.Instance.Settings.Current.LinkSettings;
        SelectMatchingPreset(link);
        LoadFieldsFrom(link);
        ApplyOnStartBox.IsChecked = App.Instance.Settings.Current.ApplyLinkSettingsOnStart;
        LiveStatusText.Text = App.Instance.Link.DescribeRegistryStatus();

        var caps = App.Instance.LinkConnection.GetCapabilities();
        if (string.IsNullOrWhiteSpace(caps.Banner) || caps.AllowsMetaLinkRegistry)
        {
            SessionBanner.Visibility = Visibility.Collapsed;
            SessionBanner.Text = string.Empty;
        }
        else
        {
            SessionBanner.Visibility = Visibility.Visible;
            SessionBanner.Text = caps.Banner;
        }

        _loading = false;
        UpdatePresetHint();
        UpdateGpuHint();
    }

    private void UpdateGpuHint()
    {
        var rec = App.Instance.Gpu.GetRecommendation();
        GpuHintText.Text = rec is null
            ? "No GPU detected — Link presets below still work manually."
            : $"{rec.Banner} {rec.Rationale}";
    }

    private void ApplyGpu_Click(object sender, RoutedEventArgs e)
    {
        var summary = App.Instance.ApplyGpuRecommendedPresets();
        Refresh();
        LiveStatusText.Text = summary;
    }

    private void WireLivePersist(System.Windows.Controls.ComboBox box) =>
        box.SelectionChanged += (_, _) => PersistApply();

    private void PresetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded)
        {
            return;
        }

        UpdatePresetHint();
    }

    private void ApplyPresetFields_Click(object sender, RoutedEventArgs e)
    {
        if (PresetBox.SelectedItem is not ComboBoxItem { Tag: LinkPreset preset })
        {
            return;
        }

        _loading = true;
        LoadFieldsFrom(preset.Settings);
        _loading = false;
        PersistApply($"Loaded preset “{preset.Name}”. ");
        App.Instance.Log.Info($"Quest Link preset loaded: {preset.Name}.");
    }

    private void DashToSteamVr_Click(object sender, RoutedEventArgs e)
    {
        var summary = App.Instance.DashToSteamVr.RunNow("Quest Link page");
        LiveStatusText.Text = summary;
    }

    private void QuestLinkScreenshot_Click(object sender, RoutedEventArgs e) =>
        RunScreenshot("Taking Quest Link mirror screenshot…", () =>
            App.Instance.CaptureQuestLinkMirrorScreenshot("Quest Link page"));

    private void SmartScreenshot_Click(object sender, RoutedEventArgs e) =>
        RunScreenshot("Taking screenshot…", () =>
            App.Instance.CaptureScreenshot("Quest Link page"));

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
            LiveStatusText.Text = ex.Message;
        }
    }

    private async void StartSteamVr_Click(object sender, RoutedEventArgs e)
    {
        LiveStatusText.Text = "Starting SteamVR…";
        try
        {
            var summary = await Task.Run(() =>
                App.Instance.DashToSteamVr.StartSteamVrNow("Quest Link page")).ConfigureAwait(true);
            LiveStatusText.Text = summary;
        }
        catch (Exception ex)
        {
            App.Instance.Log.Warn(ex.Message);
            LiveStatusText.Text = ex.Message;
        }
    }

    private async void RunScreenshot(string progress, Func<string> action)
    {
        LiveStatusText.Text = progress;
        try
        {
            var summary = await Task.Run(action).ConfigureAwait(true);
            LiveStatusText.Text = summary;
        }
        catch (Exception ex)
        {
            App.Instance.Log.Warn(ex.Message);
            App.Instance.HeadsetAnnouncer.AnnounceScreenshotFailed();
            LiveStatusText.Text = ex.Message;
        }
    }

    private void ApplyPresetSave_Click(object sender, RoutedEventArgs e)
    {
        if (PresetBox.SelectedItem is not ComboBoxItem { Tag: LinkPreset preset })
        {
            return;
        }

        _loading = true;
        LoadFieldsFrom(preset.Settings);
        _loading = false;
        PersistApply($"Applied preset “{preset.Name}”. ");
    }

    private void RestartService_Click(object sender, RoutedEventArgs e)
    {
        PersistApply(restartService: true);
    }

    private async void ReadLive_Click(object sender, RoutedEventArgs e)
    {
        var suppressing = false;
        try
        {
            var current = App.Instance.Link.ReadCurrent();

            suppressing = true;
            _suppressLiveApply = true;
            try
            {
                _loading = true;
                LoadFieldsFrom(current);
                PresetBox.SelectedItem = null;
                UpdatePresetHint();
            }
            finally
            {
                _loading = false;
            }

            PresetHintText.Text = "Loaded registry overrides. Your next edit applies these values.";
            LiveStatusText.Text = "Read registry overrides: " + current.Describe() + ". Runtime state is not queried.";
            App.Instance.Log.Info(LiveStatusText.Text);
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        }
        catch (Exception ex)
        {
            LiveStatusText.Text = "Could not read Link registry overrides: " + ex.Message;
            App.Instance.Log.Error(LiveStatusText.Text);
        }
        finally
        {
            if (suppressing)
            {
                _suppressLiveApply = false;
            }
        }
    }

    private void PersistApply(string? prefix = null, bool restartService = false)
    {
        if (_loading || _suppressLiveApply || !IsLoaded)
        {
            return;
        }

        WriteToSettings();
        if (restartService)
        {
            App.Instance.Settings.Save();
        }
        else
        {
            App.Instance.Settings.SaveSoon();
        }

        var caps = App.Instance.LinkConnection.GetCapabilities();
        if (!caps.AllowsMetaLinkRegistry)
        {
            LiveStatusText.Text = (prefix ?? string.Empty) + "Saved to settings. " + caps.MetaLinkSkipMessage;
            App.Instance.Log.Info($"{LiveStatusText.Text} Detected session: {caps.Kind}; active: {caps.SessionActive}. "
                                  + $"Requested: {App.Instance.Settings.Current.LinkSettings.Describe()}.");
            return;
        }

        var summary = App.Instance.ApplyMetaLinkSettings(App.Instance.Settings.Current.LinkSettings, deleteUnsetOverrides: true);
        App.Instance.Log.Info(summary);

        if (restartService)
        {
            LiveStatusText.Text = (prefix ?? string.Empty) + summary + " Restarting OVRService…";
            var prefixCopy = prefix;
            Task.Run(() =>
            {
                try
                {
                    var serviceResult = App.Instance.Oculus.Restart();
                    App.Instance.Dispatcher.BeginInvoke(() =>
                    {
                        App.Instance.Log.Info(serviceResult);
                        LiveStatusText.Text = (prefixCopy ?? string.Empty) + summary + " " + serviceResult;
                    });
                }
                catch (Exception ex)
                {
                    App.Instance.Dispatcher.BeginInvoke(() =>
                    {
                        App.Instance.Log.Warn(ex.Message);
                        LiveStatusText.Text = (prefixCopy ?? string.Empty) + summary + " " + ex.Message;
                    });
                }
            });
        }
        else
        {
            LiveStatusText.Text = (prefix ?? string.Empty) + summary;
        }
    }

    private void LoadFieldsFrom(LinkSettings link)
    {
        NumericControlSelection.Select(EncodeWidthBox, link.EncodeResolutionWidth);
        NumericControlSelection.Select(BitrateBox, link.BitrateMbps);
        NumericControlSelection.Select(DynamicBox, link.EncodeDynamicBitrate);
        NumericControlSelection.Select(DynamicMaxBox, link.DynamicBitrateMax);
        NumericControlSelection.Select(DynamicOffsetBox, link.DynamicBitrateOffsetMbps);
        NumericControlSelection.Select(SharpenBox, link.Sharpening);
        NumericControlSelection.Select(DistortionBox, link.DistortionCurvature);
        NumericControlSelection.Select(MobileAswBox, link.MobileAsw);
        NumericControlSelection.Select(CodecBox, link.Codec);
        NumericControlSelection.Select(SlicesBox, link.SlicedEncoding);
    }

    private void WriteToSettings()
    {
        var link = App.Instance.Settings.Current.LinkSettings;
        if (EncodeWidthBox.SelectedItem is ComboBoxItem { Tag: int width })
        {
            link.EncodeResolutionWidth = width;
        }

        if (BitrateBox.SelectedItem is ComboBoxItem { Tag: int bitrate })
        {
            link.BitrateMbps = bitrate;
        }

        if (DynamicBox.SelectedItem is ComboBoxItem { Tag: EncodeDynamicBitrateMode dynamic })
        {
            link.EncodeDynamicBitrate = dynamic;
        }

        if (DynamicMaxBox.SelectedItem is ComboBoxItem { Tag: int max })
        {
            link.DynamicBitrateMax = max;
        }

        if (DynamicOffsetBox.SelectedItem is ComboBoxItem { Tag: int offset })
        {
            link.DynamicBitrateOffsetMbps = offset;
        }

        if (SharpenBox.SelectedItem is ComboBoxItem { Tag: LinkSharpeningMode sharpen })
        {
            link.Sharpening = sharpen;
        }

        if (DistortionBox.SelectedItem is ComboBoxItem { Tag: DistortionCurvature distortion })
        {
            link.DistortionCurvature = distortion;
        }

        if (MobileAswBox.SelectedItem is ComboBoxItem { Tag: MobileAswMode mobileAsw })
        {
            link.MobileAsw = mobileAsw;
        }

        if (CodecBox.SelectedItem is ComboBoxItem { Tag: LinkCodecMode codec })
        {
            link.Codec = codec;
        }

        if (SlicesBox.SelectedItem is ComboBoxItem { Tag: SlicedEncodingMode slices })
        {
            link.SlicedEncoding = slices;
        }
        if (PresetBox.SelectedItem is ComboBoxItem { Tag: LinkPreset preset })
        {
            link.PresetName = preset.Name;
        }
        else
        {
            link.PresetName = "Custom";
        }

        App.Instance.Settings.Current.ApplyLinkSettingsOnStart = ApplyOnStartBox.IsChecked == true;
    }

    private void SelectMatchingPreset(LinkSettings link)
    {
        foreach (ComboBoxItem item in PresetBox.Items)
        {
            if (item.Tag is LinkPreset preset
                && string.Equals(preset.Name, link.PresetName, StringComparison.OrdinalIgnoreCase))
            {
                PresetBox.SelectedItem = item;
                return;
            }
        }

        PresetBox.SelectedItem = null;
    }

    private void UpdatePresetHint()
    {
        if (PresetBox.SelectedItem is ComboBoxItem { Tag: LinkPreset preset })
        {
            PresetHintText.Text = preset.Description;
        }
        else
        {
            PresetHintText.Text = "Custom saved settings.";
        }
    }


}
