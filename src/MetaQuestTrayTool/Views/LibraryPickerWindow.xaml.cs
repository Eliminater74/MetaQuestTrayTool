using System.IO;
using System.Windows;
using System.Windows.Controls;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Views;

public partial class LibraryPickerWindow : Window
{
    private readonly PcvrGameLibrary _library = App.Instance.GameSessions;
    private readonly GameProfile? _preferred;
    private IReadOnlyList<PcvrLibraryEntry> _entries = [];
    private IReadOnlyList<GameProfile>? _profiles;
    private IReadOnlyList<PcvrGameHistory>? _history;
    private PcvrLibraryPreference? _displayedPreference;
    private CancellationTokenSource? _artwork;
    private bool _closed;
    private bool _updatingList;
    private bool _ready;

    public LibraryGame? SelectedGame { get; private set; }

    public LibraryPickerWindow() : this(false) { }

    public LibraryPickerWindow(bool chooseGame, GameProfile? preferred = null)
    {
        _preferred = preferred;
        InitializeComponent();
        AddButton.Visibility = chooseGame ? Visibility.Visible : Visibility.Collapsed;
        FilterBox.ItemsSource = new[] { "All storefronts", "Steam", "Meta", "Custom" };
        SortBox.ItemsSource = new[] { "Name", "Recently played", "Favorites" };
        FilterBox.SelectedIndex = 0;
        SortBox.SelectedIndex = 0;
        PolicyBox.ItemsSource = new[]
        {
            new PolicyOption(PcvrGameProfileMode.Never, "Never apply"),
            new PolicyOption(PcvrGameProfileMode.Ask, "Ask before applying"),
            new PolicyOption(PcvrGameProfileMode.Automatic, "Apply automatically")
        };
        _ready = true;
        Loaded += async (_, _) => await ReloadAsync(false);
        Closed += (_, _) =>
        {
            _closed = true;
            _library.Changed -= LibraryChanged;
            CancelArtwork();
        };
        _library.Changed += LibraryChanged;
    }

    private PcvrLibraryEntry? SelectedEntry => GameList.SelectedItem is LibraryGame game
        ? _entries.FirstOrDefault(entry => ReferenceEquals(entry.Game, game)) : null;

    private async Task ReloadAsync(bool force)
    {
        StatusText.Text = "Reading the installed game library…";
        await _library.RefreshAsync(force);
        if (!_closed)
            UpdateWindow();
    }

    private void LibraryChanged()
    {
        if (!_closed)
            Dispatcher.BeginInvoke(() =>
            {
                if (!_closed)
                    UpdateWindow();
            });
    }

    private void UpdateWindow()
    {
        var entries = _library.Entries;
        var history = _library.History;
        if (!ReferenceEquals(entries, _entries))
        {
            _entries = entries;
            ApplyFilter();
        }
        else if (SortBox.SelectedIndex == 1 && !ReferenceEquals(history, _history))
        {
            ApplyFilter();
        }
        if (!ReferenceEquals(_history, history))
        {
            _history = history;
            HistoryList.ItemsSource = history.Select(DescribeHistory).ToArray();
        }
        RenderSelection();
        RenderSession();
    }

    private static string DescribeHistory(PcvrGameHistory row)
    {
        var time = row.Started ?? row.Ended;
        var when = time?.ToLocalTime().ToString("g") ?? string.Empty;
        return $"{row.GameName} · {row.Storefront} · {PcvrGameLibrary.StageLabel(row.Stage)} · {when}"
            + (row.External ? " · External" : string.Empty);
    }

    private void ApplyFilter()
    {
        if (!_ready || _updatingList)
            return;
        _updatingList = true;
        try
        {
            var selection = SelectedEntry?.Target.Key ?? GameList.SelectedValue as string;
            IEnumerable<PcvrLibraryEntry> query = FilterBox.SelectedIndex switch
            {
                1 => _entries.Where(entry => entry.Game.Platform == GamePlatform.Steam),
                2 => _entries.Where(entry => entry.Game.Platform == GamePlatform.Meta),
                3 => _entries.Where(entry => entry.Game.Platform == GamePlatform.Custom),
                _ => _entries
            };
            var search = SearchBox.Text.Trim();
            if (search.Length > 0)
                query = query.Where(entry => entry.Game.Name.Contains(search, StringComparison.OrdinalIgnoreCase));
            if (SortBox.SelectedIndex == 1)
            {
                var recent = _library.RecentTimes();
                query = query.OrderByDescending(entry => recent.GetValueOrDefault(entry.Target.Key));
            }
            else if (SortBox.SelectedIndex == 2)
                query = query.Where(entry => _library.Preference(entry).Favorite);

            var visible = query.ToArray();
            GameList.ItemsSource = visible.Select(entry => entry.Game).ToArray();
            var selected = visible.FirstOrDefault(entry => entry.Target.Key == selection);
            if (selected is null && _preferred is not null)
                selected = visible.FirstOrDefault(entry => entry.Game.Platform == _preferred.Platform
                    && (_preferred.AppId is { Length: > 0 } && string.Equals(entry.Game.AppId, _preferred.AppId, StringComparison.OrdinalIgnoreCase)
                        || _preferred.Platform == GamePlatform.Meta && _preferred.InstallPath is { Length: > 0 }
                           && string.Equals(_preferred.InstallPath, entry.Game.InstallPath, StringComparison.OrdinalIgnoreCase)));
            GameList.SelectedItem = selected?.Game;
        }
        finally { _updatingList = false; }
        _displayedPreference = null;
        LoadSelectedArtwork();
    }

    private void RenderSelection()
    {
        var entry = SelectedEntry;
        var session = _library.Current;
        FavoriteButton.IsEnabled = ProfileControls.IsEnabled = entry is not null;
        AddButton.IsEnabled = entry is not null;
        if (entry is null)
        {
            GameDetails.Text = "Select a game";
            CompatibilityText.Text = ProfileDetails.Text = string.Empty;
            LaunchButton.IsEnabled = false;
            return;
        }

        var capability = _library.Capability(entry);
        var installed = Directory.Exists(entry.Game.InstallPath);
        var preference = _library.Preference(entry);
        GameDetails.Text = $"{entry.Game.Name} · {entry.Game.PlatformLabel} · {(installed ? "Installed" : "Install unavailable")}";
        var transport = App.Instance.LinkConnection.RecentDashboardTransport() switch
        {
            VrConnectionKind.MetaWiredLink => "Meta wired Link",
            VrConnectionKind.MetaAirLink => "Meta Air Link",
            VrConnectionKind.VirtualDesktop => "Virtual Desktop",
            VrConnectionKind.SteamLinkOrSteamVr => "SteamVR connection (transport unconfirmed)",
            _ => null
        };
        CompatibilityText.Text = capability.Detail + (transport is null ? string.Empty : " Headset connection: " + transport + ".");
        FavoriteButton.Content = preference.Favorite ? "Remove favorite" : "Add favorite";
        LaunchButton.IsEnabled = capability.Available && (session is not { Active: true } || session.External && session.Target.Key != entry.Target.Key)
            && !_library.HasPendingRecovery;
        var profiles = _library.Profiles;
        if (_displayedPreference != preference || !ReferenceEquals(_profiles, profiles))
        {
            _displayedPreference = preference;
            _profiles = profiles;
            var options = profiles.Select(profile => new ProfileOption(profile.LibraryId, profile.Name)).Prepend(new ProfileOption(null, "No profile")).ToArray();
            ProfileBox.ItemsSource = options;
            ProfileBox.SelectedItem = options.First(option => option.Id == preference.ProfileId);
            PolicyBox.SelectedItem = ((IEnumerable<PolicyOption>)PolicyBox.ItemsSource).First(option => option.Mode == preference.EffectiveMode);
        }
    }

    private void RenderSession()
    {
        var session = _library.Current;
        CancelLaunchButton.Visibility = session?.CanCancel == true ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = _library.Notice
            ?? (session is { Stage: not PcvrGameSessionStage.Selected }
                ? $"{session.Target.Game.Name} · {PcvrGameLibrary.StageLabel(session.Stage)}. {session.Detail}"
                : $"{_entries.Count} game entries");
    }

    private void GameList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _updatingList)
            return;
        _displayedPreference = null;
        if (SelectedEntry is { } entry)
            _library.Select(entry);
        RenderSelection();
        LoadSelectedArtwork();
    }

    private void LoadSelectedArtwork()
    {
        CancelArtwork();
        if (SelectedEntry is not { Game: var game } || game.ArtworkPath is not null || !IsVisible || _library.Active)
            return;

        var cancellation = _artwork = new CancellationTokenSource();
        _ = LoadArtworkAsync(game, cancellation.Token);
    }

    private async Task LoadArtworkAsync(LibraryGame game, CancellationToken token)
    {
        try
        {
            var library = App.Instance.Library;
            var path = await Task.Run(() => game.Platform switch
            {
                GamePlatform.Steam when game.AppId is not null && library.DetectSteamRoot() is { } root =>
                    library.Artwork.FindSteamLocal(root, game.AppId),
                GamePlatform.Meta when game.CanonicalName is not null =>
                    library.Artwork.FindMetaLocal(game.CanonicalName, library.GetMetaStoreAssetRoots()),
                _ => null
            }, token);
            if (!token.IsCancellationRequested && !_closed && IsVisible && !_library.Active)
                game.ArtworkPath = path;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.Instance.Log.Warn("Could not read local game artwork. " + ex.Message);
        }
    }

    private void CancelArtwork()
    {
        _artwork?.Cancel();
        _artwork?.Dispose();
        _artwork = null;
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEntry is not { } entry)
            return;
        var preference = _library.Preference(entry);
        var choice = PcvrGameLaunchChoice.Default;
        Guid? profileId = null;
        if (preference.EffectiveMode == PcvrGameProfileMode.Ask)
        {
            profileId = preference.ProfileId;
            var profile = _library.FindProfile(profileId);
            var answer = System.Windows.MessageBox.Show(this,
                $"Apply “{profile?.Name}” before launching {entry.Game.Name}?\n\n{_library.ProfileDescription(profileId)}\n\nChoose No to launch without the profile.",
                "Confirm game profile", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
            if (answer == MessageBoxResult.Cancel)
                return;
            choice = answer == MessageBoxResult.Yes ? PcvrGameLaunchChoice.WithProfile : PcvrGameLaunchChoice.WithoutProfile;
        }
        else if (preference.EffectiveMode == PcvrGameProfileMode.Automatic)
            profileId = preference.ProfileId;

        CancelArtwork();
        _library.RequestLaunch(entry.Id, choice, profileId);
        UpdateWindow();
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEntry is not { } entry || ProfileBox.SelectedItem is not ProfileOption profile)
            return;
        var mode = (PolicyBox.SelectedItem as PolicyOption)?.Mode ?? PcvrGameProfileMode.Never;
        if (mode == PcvrGameProfileMode.Automatic && profile.Id is not null
            && System.Windows.MessageBox.Show(this, $"Automatically apply “{profile.Name}” when you launch {entry.Game.Name}?\n\n{_library.ProfileDescription(profile.Id)}",
                "Enable automatic profile", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        TryUpdate(() =>
        {
            if (profile.Id is not null)
                App.Instance.Profiles.Save();
            _library.SetProfile(entry, profile.Id, mode);
        });
    }

    private void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready)
            return;
        var profileId = (ProfileBox.SelectedItem as ProfileOption)?.Id;
        PolicyBox.IsEnabled = profileId is not null;
        ProfileDetails.Text = _library.ProfileDescription(profileId);
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEntry is not { } entry)
            return;
        TryUpdate(() => _library.SetFavorite(entry, !_library.Preference(entry).Favorite));
        if (SortBox.SelectedIndex == 2)
            ApplyFilter();
        RenderSelection();
    }

    private void TryUpdate(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            System.Windows.MessageBox.Show(this, ex.Message, App.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CancelLaunch_Click(object sender, RoutedEventArgs e)
    {
        if (_library.Current is { } session)
            _library.Cancel(session.Id);
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEntry is not { } entry)
            return;
        SelectedGame = entry.Game;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAsync(true);
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) { ApplyFilter(); if (_ready) RenderSelection(); }
    private void FilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { ApplyFilter(); if (_ready) RenderSelection(); }

    private sealed record ProfileOption(Guid? Id, string Name);
    private sealed record PolicyOption(PcvrGameProfileMode Mode, string Label);
}
