using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Views;

public partial class ProfileEditorWindow : Window
{
    private static readonly string[] Priorities = ["Normal", "AboveNormal", "High"];
    private readonly GameProfile _originalProfile;

    public GameProfile Profile { get; }

    public ProfileEditorWindow(GameProfile profile)
    {
        InitializeComponent();
        _originalProfile = profile;
        Profile = profile.Clone();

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

        foreach (var priority in Priorities)
        {
            PriorityBox.Items.Add(priority);
        }

        PlatformBox.Items.Add(GamePlatform.Custom);
        PlatformBox.Items.Add(GamePlatform.Steam);
        PlatformBox.Items.Add(GamePlatform.Meta);

        SharpenBox.Items.Add(new ComboBoxItem { Content = "Inherit (use global)", Tag = LinkSharpeningMode.Default });
        SharpenBox.Items.Add(new ComboBoxItem { Content = "Off", Tag = LinkSharpeningMode.Disabled });
        SharpenBox.Items.Add(new ComboBoxItem { Content = "Normal", Tag = LinkSharpeningMode.Normal });
        SharpenBox.Items.Add(new ComboBoxItem { Content = "Quality", Tag = LinkSharpeningMode.Quality });

        BitrateBox.Items.Add(new ComboBoxItem { Content = "Inherit (use global)", Tag = null });
        foreach (var bitrate in LinkSettings.BitratePresets)
        {
            BitrateBox.Items.Add(new ComboBoxItem
            {
                Content = bitrate <= 0 ? "Meta default" : $"{bitrate} Mbps",
                Tag = bitrate
            });
        }

        OpenXrBox.Items.Add(new ComboBoxItem { Content = "Inherit (use global)", Tag = OpenXrRuntimeKind.Inherit });
        OpenXrBox.Items.Add(new ComboBoxItem { Content = "Meta / Oculus", Tag = OpenXrRuntimeKind.Meta });
        OpenXrBox.Items.Add(new ComboBoxItem { Content = "SteamVR", Tag = OpenXrRuntimeKind.SteamVr });

        EncodeWidthBox.Items.Add(new ComboBoxItem { Content = "Inherit (use global)", Tag = null });
        foreach (var width in LinkSettings.EncodeWidthPresets)
        {
            EncodeWidthBox.Items.Add(new ComboBoxItem
            {
                Content = width <= 0 ? "Auto / default" : width.ToString(),
                Tag = width
            });
        }

        NameBox.Text = profile.Name;
        ProcessBox.Text = profile.ProcessName;
        PlatformBox.SelectedItem = profile.Platform;
        MsfsVrBox.IsChecked = profile.ExperimentalMsfsVr;
        LaunchArgumentsBox.Text = profile.LaunchArguments
            ?? (profile.ExperimentalMsfsVr ? "-FastLaunch" : string.Empty);
        MsfsAutoToggleBox.IsChecked = profile.ExperimentalMsfsVrAutoToggle;
        MsfsDelayBox.Text = Math.Clamp(profile.ExperimentalMsfsVrToggleDelaySeconds, 5, 600)
            .ToString(CultureInfo.InvariantCulture);
        MsfsHotkeyBox.Text = string.IsNullOrWhiteSpace(profile.ExperimentalMsfsVrHotkey)
            ? "Ctrl+Tab"
            : profile.ExperimentalMsfsVrHotkey;
        MsfsVrPanel.IsEnabled = profile.ExperimentalMsfsVr;
        ScopeText.Text = profile.Scope == ProfileScope.Personal
            ? "Scope: Personal app profile (overrides global defaults while this process runs)."
            : "Scope: Global";
        FovBox.Text = profile.Settings.FovMultiplier.ToString("0.00", CultureInfo.InvariantCulture);
        FovVBox.Text = profile.Settings.FovMultiplierVertical.ToString("0.00", CultureInfo.InvariantCulture);
        CommentsBox.Text = profile.Comments ?? string.Empty;
        CliCommandsBox.Text = profile.CustomCommands.ToCliText();
        AdbCommandsBox.Text = profile.CustomCommands.ToAdbText();
        NumericControlSelection.Select(SuperSamplingBox, profile.Settings.SuperSampling);
        NumericControlSelection.Select(AswBox, profile.Settings.AswMode);
        NumericControlSelection.Select(SharpenBox, profile.Link.Sharpening);
        NumericControlSelection.Select(BitrateBox, profile.Link.BitrateMbps);
        NumericControlSelection.Select(EncodeWidthBox, profile.Link.EncodeResolutionWidth);
        NumericControlSelection.Select(OpenXrBox, profile.OpenXrRuntime);
        PriorityBox.SelectedItem = Priorities.Contains(profile.CpuPriority) ? profile.CpuPriority : "Normal";
        PopulateGamePowerPlans([]);
        GamePowerPlanBox.IsEnabled = false;
        Loaded += LoadGamePowerPlans;
        LoadPresets(profile.ProcessName);
    }

    private async void LoadGamePowerPlans(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadGamePowerPlans;
        var power = App.Instance.Power;
        try
        {
            var plans = await Task.Run(power.ListPlans);
            if (!IsLoaded)
                return;

            PopulateGamePowerPlans(plans);
            GamePowerPlanHint.Text = plans.Count > 0
                ? "The Steam & Meta library can apply this plan before launch and restore the active plan from before the game."
                : "Windows did not report any power plans.";
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or TimeoutException or System.IO.IOException)
        {
            if (IsLoaded)
                GamePowerPlanHint.Text = "Windows power plans could not be loaded.";
        }
        finally
        {
            if (IsLoaded)
                GamePowerPlanBox.IsEnabled = true;
        }
    }

    private void PopulateGamePowerPlans(IReadOnlyList<PowerPlanInfo> plans)
    {
        GamePowerPlanBox.Items.Clear();
        GamePowerPlanBox.Items.Add(new ComboBoxItem { Content = "Keep current Windows power plan" });
        foreach (var plan in plans)
            GamePowerPlanBox.Items.Add(new ComboBoxItem { Content = plan.ToString(), Tag = plan.Guid });

        if (Profile.PowerPlanGuid is Guid saved && !plans.Any(plan => plan.Guid == saved))
            GamePowerPlanBox.Items.Add(new ComboBoxItem { Content = $"Saved plan ({saved:D})", Tag = saved });

        NumericControlSelection.Select(GamePowerPlanBox, Profile.PowerPlanGuid);
    }

    private void LoadPresets(string? processName)
    {
        PresetBox.Items.Clear();
        PresetBox.Items.Add(new ComboBoxItem { Content = "(none — keep current values)", Tag = null });
        foreach (var preset in ProfilePresetCatalog.PresetsForEditor(processName))
        {
            PresetBox.Items.Add(new ComboBoxItem
            {
                Content = preset.Name,
                Tag = preset,
                ToolTip = preset.Description
            });
        }

        PresetBox.SelectedIndex = 0;
        UpdatePresetHint(null);
    }

    private void PresetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || PresetBox.SelectedItem is not ComboBoxItem item)
        {
            UpdatePresetHint(null);
            return;
        }

        UpdatePresetHint(item.Tag as ProfilePreset);
    }

    private void ApplyPreset_Click(object sender, RoutedEventArgs e)
    {
        if (PresetBox.SelectedItem is not ComboBoxItem { Tag: ProfilePreset preset })
        {
            System.Windows.MessageBox.Show(this, "Choose a preset first.", App.AppName);
            return;
        }

        ProfilePresetCatalog.ApplyToProfile(Profile, preset);
        if (string.IsNullOrWhiteSpace(NameBox.Text) && preset.Kind == ProfilePresetKind.Game)
        {
            NameBox.Text = preset.Name;
        }

        if (string.IsNullOrWhiteSpace(ProcessBox.Text) && !string.IsNullOrWhiteSpace(preset.ProcessName))
        {
            ProcessBox.Text = preset.ProcessName;
        }

        FovBox.Text = Profile.Settings.FovMultiplier.ToString("0.00", CultureInfo.InvariantCulture);
        FovVBox.Text = Profile.Settings.FovMultiplierVertical.ToString("0.00", CultureInfo.InvariantCulture);
        CommentsBox.Text = Profile.Comments ?? string.Empty;
        CliCommandsBox.Text = Profile.CustomCommands.ToCliText();
        AdbCommandsBox.Text = Profile.CustomCommands.ToAdbText();
        NumericControlSelection.Select(SuperSamplingBox, Profile.Settings.SuperSampling);
        NumericControlSelection.Select(AswBox, Profile.Settings.AswMode);
        NumericControlSelection.Select(SharpenBox, Profile.Link.Sharpening);
        NumericControlSelection.Select(BitrateBox, Profile.Link.BitrateMbps);
        NumericControlSelection.Select(EncodeWidthBox, Profile.Link.EncodeResolutionWidth);
        NumericControlSelection.Select(OpenXrBox, Profile.OpenXrRuntime);
        PriorityBox.SelectedItem = Priorities.Contains(Profile.CpuPriority) ? Profile.CpuPriority : "Normal";
        UpdatePresetHint(preset);
    }

    private void UpdatePresetHint(ProfilePreset? preset)
    {
        PresetHintText.Text = preset is null
            ? "Pick a built-in PCVR preset (MSFS, Beat Saber, etc.) or a generic template, then Apply preset."
            : preset.Description;
    }

    private void MsfsVr_Changed(object sender, RoutedEventArgs e)
    {
        MsfsVrPanel.IsEnabled = MsfsVrBox.IsChecked == true;
        if (MsfsVrBox.IsChecked == true && string.IsNullOrWhiteSpace(LaunchArgumentsBox.Text))
        {
            LaunchArgumentsBox.Text = "-FastLaunch";
        }
    }

    private void BrowseLibrary_Click(object sender, RoutedEventArgs e)
    {
        var picker = new LibraryPickerWindow(chooseGame: true)
        {
            Owner = this
        };
        if (picker.ShowDialog() != true || picker.SelectedGame is not { } game)
        {
            return;
        }

        NameBox.Text = game.Name;
        ProcessBox.Text = game.ProcessName;
        PlatformBox.SelectedItem = game.Platform;
        Profile.AppId = game.AppId;
        Profile.InstallPath = game.InstallPath;
        if (string.IsNullOrWhiteSpace(CommentsBox.Text))
        {
            CommentsBox.Text = $"{game.PlatformLabel} library import";
        }

        LoadPresets(game.ProcessName);
        var preset = ProfilePresetCatalog.BestGamePresetForProcess(game.ProcessName);
        if (preset is not null)
        {
            foreach (ComboBoxItem item in PresetBox.Items)
            {
                if (item.Tag is ProfilePreset candidate && candidate.Id == preset.Id)
                {
                    PresetBox.SelectedItem = item;
                    break;
                }
            }

            UpdatePresetHint(preset);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            System.Windows.MessageBox.Show(this, "Give the profile a name.", App.AppName);
            return;
        }

        if (string.IsNullOrWhiteSpace(ProcessBox.Text))
        {
            System.Windows.MessageBox.Show(this, "Enter the game process name, for example BeatSaber.", App.AppName);
            return;
        }

        if (!double.TryParse(FovBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fov)
            || !double.TryParse(FovVBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fovV)
            || !GameSettings.IsValidFov(fov) || !GameSettings.IsValidFov(fovV))
        {
            System.Windows.MessageBox.Show(this, "FOV multiplier must be a number between 0.50 and 1.50.", App.AppName);
            return;
        }

        Profile.Name = NameBox.Text.Trim();
        Profile.ProcessName = ProfileService.NormalizeProcessName(ProcessBox.Text);
        Profile.Platform = PlatformBox.SelectedItem is GamePlatform platform ? platform : GamePlatform.Custom;
        Profile.ExperimentalMsfsVr = MsfsVrBox.IsChecked == true;
        if (Profile.ExperimentalMsfsVr && !ExperimentalMsfsVrService.IsMsfs2024(Profile))
        {
            System.Windows.MessageBox.Show(
                this,
                "Experimental MSFS 2024 VR launch requires the process name FlightSimulator2024.",
                App.AppName);
            return;
        }

        Profile.LaunchArguments = string.IsNullOrWhiteSpace(LaunchArgumentsBox.Text)
            ? Profile.ExperimentalMsfsVr ? "-FastLaunch" : null
            : LaunchArgumentsBox.Text.Trim();
        Profile.ExperimentalMsfsVrAutoToggle = MsfsAutoToggleBox.IsChecked == true;
        var hasMsfsDelay = int.TryParse(
            MsfsDelayBox.Text,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var msfsDelay);
        if (Profile.ExperimentalMsfsVr
            && (!hasMsfsDelay || msfsDelay is < 5 or > 600))
        {
            System.Windows.MessageBox.Show(
                this,
                "MSFS VR toggle delay must be between 5 and 600 seconds.",
                App.AppName);
            return;
        }

        Profile.ExperimentalMsfsVrToggleDelaySeconds = Profile.ExperimentalMsfsVr && hasMsfsDelay
            ? Math.Clamp(msfsDelay, 5, 600)
            : Math.Clamp(Profile.ExperimentalMsfsVrToggleDelaySeconds, 5, 600);
        Profile.ExperimentalMsfsVrHotkey = string.IsNullOrWhiteSpace(MsfsHotkeyBox.Text)
            ? "Ctrl+Tab"
            : MsfsHotkeyBox.Text.Trim();
        Profile.Scope = ProfileScope.Personal;
        Profile.Settings.SuperSampling = SuperSamplingBox.SelectedItem is ComboBoxItem ssItem && ssItem.Tag is double ss
            ? ss
            : 1.0;
        Profile.Settings.AswMode = AswBox.SelectedItem is ComboBoxItem aswItem && aswItem.Tag is AswMode mode
            ? mode
            : AswMode.Inherit;
        Profile.Settings.FovMultiplierHorizontal = fov;
        Profile.Settings.FovMultiplierVertical = fovV;
        Profile.Link.Sharpening = SharpenBox.SelectedItem is ComboBoxItem { Tag: LinkSharpeningMode sharpen }
            ? sharpen
            : LinkSharpeningMode.Default;
        Profile.Link.BitrateMbps = BitrateBox.SelectedItem is ComboBoxItem bitrateItem && bitrateItem.Tag is int bitrate
            ? bitrate
            : null;
        Profile.Link.EncodeResolutionWidth = EncodeWidthBox.SelectedItem is ComboBoxItem encodeItem && encodeItem.Tag is int width
            ? width
            : null;
        Profile.OpenXrRuntime = OpenXrBox.SelectedItem is ComboBoxItem { Tag: OpenXrRuntimeKind openXr }
            ? openXr
            : OpenXrRuntimeKind.Inherit;
        Profile.CpuPriority = PriorityBox.SelectedItem as string ?? "Normal";
        Profile.PowerPlanGuid = GamePowerPlanBox.SelectedItem is ComboBoxItem { Tag: Guid selectedPlan }
            ? selectedPlan
            : null;
        Profile.Comments = string.IsNullOrWhiteSpace(CommentsBox.Text) ? null : CommentsBox.Text.Trim();
        Profile.CustomCommands.SetCliFromText(CliCommandsBox.Text);
        Profile.CustomCommands.SetAdbFromText(AdbCommandsBox.Text);
        _originalProfile.CopyFrom(Profile);
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;




}
