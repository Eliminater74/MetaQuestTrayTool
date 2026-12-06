using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Views;

/// <summary>
/// The Steam &amp; Meta library (the original graphical "Show Games" window). It lists the one authoritative inventory
/// (App.GameSessions) that the in-headset PureFusion VR library also reads, so names, favorites, profile associations
/// and session history are shared. When it opens it resolves cover art and process names for every row: local files
/// first, then the original one-time Steam cover download, which is skipped while a game session is active.
/// </summary>
public partial class LibraryPickerWindow : Window
{
    private const string FetchingCovers = " · fetching missing Steam covers…";

    private readonly PcvrGameLibrary _library = App.Instance.GameSessions;
    private readonly bool _chooseGame;
    private readonly GameProfile? _preferred;
    private IReadOnlyList<PcvrLibraryEntry>? _entries;
    private LibraryRow[] _rows = [];
    private IReadOnlyList<GameProfile>? _profiles;
    private IReadOnlyList<PcvrGameHistory>? _history;
    private PcvrLibraryPreference? _displayedPreference;
    private CancellationTokenSource? _details;
    private bool _fetchingCovers;
    private bool _closed;
    private bool _updatingList;
    private bool _ready;

    public LibraryGame? SelectedGame { get; private set; }

    public LibraryPickerWindow() : this(false) { }

    public LibraryPickerWindow(bool chooseGame, GameProfile? preferred = null)
    {
        _chooseGame = chooseGame;
        _preferred = preferred;
        InitializeComponent();
        // Tall enough for the original list plus the selection panel, but never taller than the screen.
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height));
        if (chooseGame)
        {
            AddButton.ToolTip = "Use the selected game for this profile.";
        }

        FilterBox.ItemsSource = new[] { "All platforms", "Steam", "Meta", "Custom" };
        SortBox.ItemsSource = new[] { "Name", "Recently played", "Favorites only" };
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
            CancelDetails();
            DetachRows();
        };
        _library.Changed += LibraryChanged;
    }

    private LibraryRow? SelectedRow => GameList.SelectedItem as LibraryRow;
    private PcvrLibraryEntry? SelectedEntry => SelectedRow?.Entry;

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
            RebuildRows(entries);
            ApplyFilter();
            StartDetails();
        }
        else if (SortBox.SelectedIndex == 1 && !ReferenceEquals(history, _history))
        {
            ApplyFilter();
        }

        if (RefreshFavorites() && SortBox.SelectedIndex == 2)
            ApplyFilter();
        if (!ReferenceEquals(_history, history))
        {
            _history = history;
            HistoryList.ItemsSource = history.Select(DescribeHistory).ToArray();
        }

        RenderSelection();
        RenderSession();
    }

    private void RebuildRows(IReadOnlyList<PcvrLibraryEntry> entries)
    {
        var processes = _rows.Where(row => row.Entry is not null && row.ProcessName is not null)
            .ToDictionary(row => row.Entry!.Target.Key, row => row.ProcessName, StringComparer.Ordinal);
        DetachRows();
        _rows = InLibraryOrder(entries, entry => entry.Game)
            .Select(entry => new LibraryRow(entry, entry.Game)
            {
                ProcessName = processes.GetValueOrDefault(entry.Target.Key)
            })
            .ToArray();
    }

    /// <summary>The original library order: Steam, then Meta, then custom entries, each by name.</summary>
    internal static IEnumerable<T> InLibraryOrder<T>(IEnumerable<T> items, Func<T, LibraryGame> game) =>
        items.OrderBy(item => PlatformOrder(game(item).Platform))
            .ThenBy(item => game(item).Name, StringComparer.CurrentCultureIgnoreCase);

    private static int PlatformOrder(GamePlatform platform) => platform switch
    {
        GamePlatform.Steam => 0,
        GamePlatform.Meta => 1,
        _ => 2
    };

    private bool RefreshFavorites()
    {
        var changed = false;
        foreach (var row in _rows)
        {
            if (row.Entry is null)
                continue;
            var favorite = _library.Preference(row.Entry).Favorite;
            changed |= row.IsFavorite != favorite;
            row.IsFavorite = favorite;
        }

        return changed;
    }

    private void DetachRows()
    {
        foreach (var row in _rows)
            row.Detach();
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
            var selection = SelectedEntry?.Target.Key;
            IEnumerable<LibraryRow> query = FilterBox.SelectedIndex switch
            {
                1 => _rows.Where(row => row.Game.Platform == GamePlatform.Steam),
                2 => _rows.Where(row => row.Game.Platform == GamePlatform.Meta),
                3 => _rows.Where(row => row.Game.Platform == GamePlatform.Custom),
                _ => _rows
            };
            var search = SearchBox.Text?.Trim() ?? string.Empty;
            if (search.Length > 0)
                query = query.Where(row => row.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || row.ProcessName?.Contains(search, StringComparison.OrdinalIgnoreCase) == true);
            if (SortBox.SelectedIndex == 1)
            {
                var recent = _library.RecentTimes();
                query = query.OrderByDescending(row => row.Entry is null ? default : recent.GetValueOrDefault(row.Entry.Target.Key));
            }
            else if (SortBox.SelectedIndex == 2)
            {
                query = query.Where(row => row.IsFavorite);
            }

            var visible = query.ToArray();
            GameList.ItemsSource = visible;
            var selected = visible.FirstOrDefault(row => row.Entry?.Target.Key == selection);
            if (selected is null && _preferred is not null)
                selected = visible.FirstOrDefault(row => row.Game.Platform == _preferred.Platform
                    && (_preferred.AppId is { Length: > 0 } && string.Equals(row.Game.AppId, _preferred.AppId, StringComparison.OrdinalIgnoreCase)
                        || _preferred.Platform == GamePlatform.Meta && _preferred.InstallPath is { Length: > 0 }
                           && string.Equals(_preferred.InstallPath, row.Game.InstallPath, StringComparison.OrdinalIgnoreCase)));
            GameList.SelectedItem = selected;
            if (selected is not null)
                GameList.ScrollIntoView(selected);
        }
        finally { _updatingList = false; }
        _displayedPreference = null;
    }

    private void StartDetails()
    {
        CancelDetails();
        var cancellation = _details = new CancellationTokenSource();
        _ = LoadDetailsAsync(_rows, cancellation.Token);
    }

    private async Task LoadDetailsAsync(LibraryRow[] rows, CancellationToken token)
    {
        var library = App.Instance.Library;
        try
        {
            // Local pass: one folder listing per Steam title for its process name (the original "Steam · process"
            // line) and cover art from Steam's librarycache, Meta's StoreAssets or the game's icon. No network.
            await Task.Run(() =>
            {
                var steamRoot = library.DetectSteamRoot();
                var metaRoots = library.GetMetaStoreAssetRoots();
                foreach (var row in rows)
                {
                    token.ThrowIfCancellationRequested();
                    var game = row.Game;
                    try
                    {
                        var process = row.ProcessName is null && game.Platform == GamePlatform.Steam
                            ? SteamLibraryService.GuessProcessName(game.InstallPath) : null;
                        var artwork = game.ArtworkPath is null
                            ? library.Artwork.ResolveLocal(game, steamRoot, metaRoots, process ?? row.ProcessName) : null;
                        if (process is null && artwork is null)
                            continue;
                        Dispatcher.BeginInvoke(() =>
                        {
                            if (token.IsCancellationRequested)
                                return;
                            if (process is not null)
                                row.ProcessName = process;
                            if (artwork is not null)
                                game.ArtworkPath ??= artwork;
                        });
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        App.Instance.Log.Warn($"Could not read local artwork for {game.Name}. {ex.Message}");
                    }
                }
            }, token);

            // Network pass (the original behavior): download missing Steam covers once into the artwork cache.
            // Skipped while a game session is active so a launch or a running game never competes with it.
            var missing = rows.Select(row => row.Game)
                .Where(game => game.Platform == GamePlatform.Steam && game.ArtworkPath is null)
                .ToArray();
            if (missing.Length == 0 || _library.Active || token.IsCancellationRequested)
                return;

            SetFetchingCovers(true);
            await library.Artwork.PrefetchSteamAsync(
                missing,
                (game, path) => Dispatcher.BeginInvoke(() =>
                {
                    if (!token.IsCancellationRequested)
                        game.ArtworkPath ??= path;
                }),
                token);
        }
        catch (OperationCanceledException)
        {
            // Window closed or the inventory was refreshed.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            App.Instance.Log.Warn("Library artwork download failed: " + ex.Message);
        }
        finally
        {
            if (!token.IsCancellationRequested && !_closed)
                SetFetchingCovers(false);
        }
    }

    private void SetFetchingCovers(bool fetching)
    {
        if (_fetchingCovers == fetching)
            return;
        _fetchingCovers = fetching;
        RenderSession();
    }

    private void CancelDetails()
    {
        _details?.Cancel();
        _details?.Dispose();
        _details = null;
        _fetchingCovers = false;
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
                : GameLibraryPresentation.Summary(_rows.Select(row => row.Game)) + (_fetchingCovers ? FetchingCovers : string.Empty));
    }

    private void GameList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _updatingList)
            return;
        _displayedPreference = null;
        if (SelectedEntry is { } entry)
            _library.Select(entry);
        RenderSelection();
    }

    private void GameList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(GameList, source) is not ListBoxItem
            || SelectedEntry is null)
            return;

        if (_chooseGame)
            Add_Click(sender, e);
        else if (LaunchButton.IsEnabled)
            Launch_Click(sender, e);
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEntry is not { } entry)
            return;
        if (PcvrLaunchProviders.IsDesktopSteamTitle(entry.Game))
        {
            // Desktop-only Steam games start through Steam, as in the original library. No game session is involved,
            // so the session profile association does not apply and cover loading continues.
            _library.LaunchDesktop(entry.Id);
            UpdateWindow();
            return;
        }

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
        {
            profileId = preference.ProfileId;
        }

        // A launch takes priority over the cover download.
        CancelDetails();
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
        if (SelectedRow is not { Entry: { } entry } row)
            return;
        TryUpdate(() => _library.SetFavorite(entry, !_library.Preference(entry).Favorite));
        row.IsFavorite = _library.Preference(entry).Favorite;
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
        if (SelectedRow is not { } row)
            return;
        if (_chooseGame)
        {
            SelectedGame = row.Game;
            DialogResult = true;
            return;
        }

        // Browsing (Game Settings / Advanced): create or open the personal profile, as the original window promised.
        ProfilesWindow.AddOrEditLibraryProfile(this, row.Game);
        RenderSelection();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAsync(true);
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) { ApplyFilter(); if (_ready) RenderSelection(); }
    private void FilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { ApplyFilter(); if (_ready) RenderSelection(); }

    private sealed record ProfileOption(Guid? Id, string Name);
    private sealed record PolicyOption(PcvrGameProfileMode Mode, string Label);
}
