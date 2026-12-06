using System.Windows;
using System.Windows.Input;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Views;

public partial class ProfilesWindow : Window
{
    public ProfilesWindow()
    {
        InitializeComponent();
        Reload();
    }

    public void Reload()
    {
        ProfileList.ItemsSource = null;
        ProfileList.ItemsSource = App.Instance.Profiles.All
            .OrderBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase)
            .Select(profile => new ProfileRow(profile))
            .ToList();
    }

    private void AddFromLibrary_Click(object sender, RoutedEventArgs e)
    {
        var picker = new LibraryPickerWindow(chooseGame: true)
        {
            Owner = this
        };

        if (picker.ShowDialog() != true || picker.SelectedGame is not { } game)
        {
            return;
        }

        if (AddOrEditLibraryProfile(this, game))
        {
            Reload();
        }
    }

    /// <summary>
    /// Creates a personal profile for a library game (or opens the existing one) in the profile editor. Shared by the
    /// profile list's "Add from library" and the Steam &amp; Meta library's "Add selected". Returns true when profiles changed.
    /// </summary>
    internal static bool AddOrEditLibraryProfile(Window owner, LibraryGame game)
    {
        var existing = App.Instance.Profiles.All.FirstOrDefault(profile => profile.Platform == game.Platform
            && (game.AppId is not null && string.Equals(profile.AppId, game.AppId, StringComparison.OrdinalIgnoreCase)
                || game.Platform == GamePlatform.Meta && game.InstallPath is not null
                   && string.Equals(profile.InstallPath, game.InstallPath, StringComparison.OrdinalIgnoreCase)
                || game.Platform == GamePlatform.Custom && game.AppId == profile.LibraryId.ToString("N")));
        if (existing is not null)
        {
            var overwrite = System.Windows.MessageBox.Show(
                owner,
                $"A personal profile for '{(string.IsNullOrWhiteSpace(existing.ProcessName) ? game.Name : existing.ProcessName)}' already exists ({existing.Name}). Open it?",
                App.AppName,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (overwrite != MessageBoxResult.Yes)
            {
                return false;
            }

            Edit(owner, existing);
            App.Instance.Profiles.Save();
            return true;
        }

        var profile = new GameProfile
        {
            Name = game.Name,
            ProcessName = game.ProcessName,
            Platform = game.Platform,
            Scope = ProfileScope.Personal,
            AppId = game.AppId,
            InstallPath = game.InstallPath,
            LaunchFile = game.LaunchFile,
            Settings = App.Instance.Settings.Current.DefaultGameSettings.Clone(),
            Comments = $"{game.PlatformLabel} library import"
        };
        var preset = ProfilePresetCatalog.BestGamePresetForProcess(game.ProcessName);
        if (preset is not null)
        {
            ProfilePresetCatalog.ApplyToProfile(profile, preset);
            profile.Comments = preset.Description;
        }

        if (Edit(owner, profile) != true)
        {
            return false;
        }

        App.Instance.Profiles.Add(profile);
        App.Instance.Log.Info($"Created personal profile '{profile.Name}' from {game.PlatformLabel}.");
        return true;
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        var profile = new GameProfile
        {
            Scope = ProfileScope.Personal,
            Platform = GamePlatform.Custom,
            Settings = App.Instance.Settings.Current.DefaultGameSettings.Clone()
        };

        if (Edit(profile) == true)
        {
            App.Instance.Profiles.Add(profile);
            App.Instance.Log.Info($"Created custom personal profile '{profile.Name}' for {profile.ProcessName}.");
            Reload();
        }
    }

    private void GlobalDefaults_Click(object sender, RoutedEventArgs e)
    {
        var window = new GlobalDefaultsWindow
        {
            Owner = this
        };
        window.ShowDialog();
    }

    private void Edit_Click(object sender, RoutedEventArgs e) => EditSelected();

    private void ProfileList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => EditSelected();

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is not { } profile)
        {
            return;
        }

        var confirm = System.Windows.MessageBox.Show(
            this,
            $"Delete personal profile '{profile.Name}'?",
            App.AppName,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        App.Instance.Profiles.Remove(profile);
        App.Instance.Log.Info($"Deleted profile '{profile.Name}'.");
        Reload();
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is not { } profile)
        {
            return;
        }

        var summary = App.Instance.ApplyProfile(profile);
        App.Instance.Log.Info($"Applied personal profile '{profile.Name}': {summary}");
        App.Instance.HeadsetAnnouncer.AnnounceProfileResult(profile.Name, summary);
        if (App.Instance.Settings.Current.ShowNotifications)
        {
            App.Instance.TrayNotify(summary.Title, summary.Summary);
        }
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile() is not { } profile)
        {
            return;
        }

        if (profile.Platform != GamePlatform.Custom)
        {
            new LibraryPickerWindow(chooseGame: false, preferred: profile) { Owner = this }.ShowDialog();
            return;
        }

        try
        {
            var summary = App.Instance.GameLaunch.LaunchProfile(profile);
            App.Instance.Log.Info(summary);
            System.Windows.MessageBox.Show(this, summary, App.AppName);
            Reload();
        }
        catch (Exception ex)
        {
            App.Instance.Log.Warn(ex.Message);
            System.Windows.MessageBox.Show(this, ex.Message, App.AppName);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void EditSelected()
    {
        if (SelectedProfile() is not { } profile)
        {
            return;
        }

        if (Edit(profile) == true)
        {
            App.Instance.Profiles.Save();
            App.Instance.Log.Info($"Updated profile '{profile.Name}'.");
            Reload();
        }
    }

    private bool? Edit(GameProfile profile) => Edit(this, profile);

    private static bool? Edit(Window owner, GameProfile profile)
    {
        var editor = new ProfileEditorWindow(profile)
        {
            Owner = owner
        };
        return editor.ShowDialog();
    }

    private GameProfile? SelectedProfile() =>
        ProfileList.SelectedItem is ProfileRow row ? row.Profile : null;

    private sealed class ProfileRow(GameProfile profile)
    {
        public GameProfile Profile { get; } = profile;
        public string Name => Profile.Name;
        public string PlatformGlyph => Profile.Platform == GamePlatform.Steam ? "S" : Profile.Platform == GamePlatform.Meta ? "M" : "•";
        public string? Artwork { get; } = App.Instance.Library.Artwork.ResolveForProfile(
            profile,
            App.Instance.Library.DetectSteamRoot(),
            App.Instance.Library.GetMetaStoreAssetRoots());

        public string Detail
        {
            get
            {
                var platform = Profile.Platform switch
                {
                    GamePlatform.Steam => "Steam",
                    GamePlatform.Meta => "Meta",
                    _ => "Custom"
                };
                return $"{platform}  ·  {Profile.ProcessName}  ·  {Profile.Settings.Describe()}  ·  {Profile.Link.Describe()}  ·  XR {OpenXrRuntimeService.Label(Profile.OpenXrRuntime)}";
            }
        }
    }
}
