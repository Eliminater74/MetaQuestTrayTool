using System.Diagnostics;
using System.IO;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

internal sealed record PcvrLibraryEntry(Guid Id, PcvrGameSessionTarget Target, PcvrGameIdentity? Identity)
{
    public LibraryGame Game => Target.Game;
}

internal sealed class PcvrGameLibrary
{
    private readonly App _app;
    private readonly PcvrLaunchProviders _providers = new();
    private readonly PcvrGameProfileTransaction _transaction;
    private readonly PcvrGameSessionManager _sessions;
    private readonly Lazy<PcvrLibraryState> _state;
    private readonly object _refreshGate = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, CapabilitySample> _capabilities = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, byte> _capabilityPending = new();
    private readonly Dictionary<string, SeenProcess> _tracked = new(StringComparer.Ordinal);
    private PcvrLibraryEntry[] _entries = [];
    private GameProfile[] _profiles = [];
    private Task? _refresh;
    private SceneSample? _scene;
    private bool _inventoryLoaded;
    private bool _recoveryChecked;
    private int _recoveryIdlePolls;
    private string? _notice;

    public PcvrGameLibrary(App app)
    {
        _app = app;
        _state = new(() => new(Path.Combine(AppPaths.AppDataDirectory, "pcvr-game-library.json"), app.Log.Warn));
        _transaction = new(app.Power, globalPowerAutomationEnabled: () => app.Settings.Current.Power.AutoSwitchEnabled
            || app.PowerWatch?.OwnsAutomaticPowerSettings == true);
        _sessions = new(
            game => _providers.Check(game, SteamSceneAvailable),
            Dispatch,
            (id, profile, key) =>
            {
                if (profile.PowerPlanGuid is not null && !app.Automation.Allows(AutomaticAction.ProfileMutation, "apply a PCVR game-session profile"))
                    return new(false, "Observe Only blocks the game profile. Choose Never or launch without the profile.", NeedsRestoration: false);
                if (profile.PowerPlanGuid is not null && key.StartsWith("steam:", StringComparison.Ordinal) && !SteamSceneAvailable)
                    return new(false, "Start the PureFusion VR dashboard before using a game power plan, so launcher and game transitions can be observed.", NeedsRestoration: false);
                Volatile.Write(ref _recoveryChecked, false);
                _recoveryIdlePolls = 0;
                var result = _transaction.Begin(id, profile, key, () => LaunchConflict(key, requiresIdle: true) is null);
                return new(result.Success, result.Message, RetainForRecovery: !result.Success && result.RecoveryPending,
                    NeedsRestoration: result.RecoveryPending);
            },
            id => _transaction.Restore(id, CanRestorePowerPlan).Message);
        _sessions.Changed += session =>
        {
            if (session.Stage != PcvrGameSessionStage.Selected)
                app.Log.Info($"PCVR game session [{session.Stage}] {session.Target.Game.Name}: {session.Detail}");
            Changed?.Invoke();
        };
        _sessions.Recorded += Record;
    }

    public event Action? Changed;
    public IReadOnlyList<PcvrLibraryEntry> Entries => Volatile.Read(ref _entries);
    public IReadOnlyList<GameProfile> Profiles => Volatile.Read(ref _profiles);
    public IReadOnlyList<PcvrGameHistory> History => _state.Value.History;
    public PcvrGameSession? Current => _sessions.Current;
    public string? ActiveProfileName => _sessions.ActiveProfileName;
    public bool Active => _sessions.Active;
    public bool HasPendingRecovery => _transaction.HasPendingRecovery;
    public bool ShouldObserve => Active || HasPendingRecovery && !Volatile.Read(ref _recoveryChecked)
        || SteamSceneAvailable || Entries.Any(entry => entry.Identity is not null);
    public string? Notice => Volatile.Read(ref _notice);

    private SceneSample? FreshScene => Volatile.Read(ref _scene) is { } sample
        && DateTimeOffset.UtcNow - sample.At < TimeSpan.FromSeconds(8) ? sample : null;
    private bool SteamSceneAvailable => FreshScene?.State is DashboardSteamSceneState.Game or DashboardSteamSceneState.Idle;

    public void LoadProfiles()
    {
        Volatile.Write(ref _profiles, _app.Profiles.All.Where(profile => profile.LibraryId != Guid.Empty)
            .GroupBy(profile => profile.LibraryId).Where(group => group.Count() == 1).Select(group => group.Single().Clone())
            .OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase).ToArray());
        Changed?.Invoke();
    }

    public Task RefreshAsync(bool force = false)
    {
        lock (_refreshGate)
        {
            if (_refresh is { IsCompleted: false } || _refresh is not null && !force)
                return _refresh;
            if (force && (Active || HasPendingRecovery))
                SetNotice("Library refresh waits until the active game session or recovery finishes.");
            if (Volatile.Read(ref _inventoryLoaded) && (!force || Active || HasPendingRecovery))
                return Task.CompletedTask;
            _refresh = Task.Run(RefreshInventory);
            return _refresh;
        }
    }

    private void RefreshInventory()
    {
        try
        {
            var oldIds = Entries.ToDictionary(entry => entry.Target.Key, entry => entry.Id, StringComparer.Ordinal);
            var inventory = _app.Library.GetAllGames(includeArtwork: false)
                .Select(game => (Game: game, Key: PcvrLaunchProviders.Key(game)))
                .Where(item => item.Key is not null);
            var custom = Profiles.Where(profile => profile.Platform == GamePlatform.Custom && !string.IsNullOrWhiteSpace(profile.InstallPath))
                .Select(profile => (Game: new LibraryGame
                {
                    Name = profile.Name, Platform = GamePlatform.Custom, AppId = profile.LibraryId.ToString("N"),
                    InstallPath = profile.InstallPath, LaunchFile = profile.LaunchFile, ProcessName = profile.ProcessName
                }, Key: (string?)("custom:" + profile.LibraryId.ToString("N"))));
            var entries = inventory.Concat(custom).GroupBy(item => item.Key!, StringComparer.Ordinal)
                .Select(group => group.First()).Select(item => new PcvrLibraryEntry(
                    oldIds.TryGetValue(item.Key!, out var id) ? id : Guid.NewGuid(),
                    new(item.Key!, item.Game), _providers.Identity(item.Game)))
                .OrderBy(entry => entry.Game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            Volatile.Write(ref _entries, entries);
            _capabilities.Clear();
            Volatile.Write(ref _inventoryLoaded, true);
            SetNotice(entries.Length == 0 ? "No installed game entries were found." : null);
            _app.ProcessWatcher?.Wake();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _app.Log.Warn("Could not read the PCVR library. " + ex.Message);
            SetNotice("The installed game library could not be read. Refresh to retry.");
        }
    }

    public PcvrLibraryPreference Preference(PcvrLibraryEntry entry)
    {
        var preference = _state.Value.Get(entry.Target.Key);
        return FindProfile(preference.ProfileId) is null ? preference with { ProfileId = null, Mode = PcvrGameProfileMode.Never } : preference;
    }

    public PcvrLaunchCapability Capability(PcvrLibraryEntry entry)
    {
        var now = DateTimeOffset.UtcNow;
        var available = SteamSceneAvailable;
        if (_capabilities.TryGetValue(entry.Id, out var sample) && sample.SceneAvailable == available
            && (Active || now - sample.At < TimeSpan.FromSeconds(30)))
            return sample.Capability;
        if (Active)
            return new(false, "Launch compatibility can be checked after the active game session ends.");
        if (_capabilityPending.Count < DashboardWire.LibraryPageSize && _capabilityPending.TryAdd(entry.Id, 0))
        {
            _ = Task.Run(() =>
            {
                try
                {
                    var result = PcvrLaunchProviders.IsDesktopSteamTitle(entry.Game)
                        ? _providers.CheckDesktop(entry.Game) : _providers.Check(entry.Game, available);
                    if (Entries.Any(candidate => ReferenceEquals(candidate, entry)))
                        _capabilities[entry.Id] = new(DateTimeOffset.UtcNow, available, result);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    _app.Log.Warn("Game launch compatibility check failed. " + ex.Message);
                    _capabilities[entry.Id] = new(DateTimeOffset.UtcNow, available, new(false, "Could not verify this game's launch capability."));
                }
                finally
                {
                    _capabilityPending.TryRemove(entry.Id, out _);
                    Changed?.Invoke();
                }
            });
        }
        return new(false, "Checking launch compatibility…");
    }

    public GameProfile? FindProfile(Guid? id) => id is null ? null : Profiles.FirstOrDefault(profile => profile.LibraryId == id.Value);
    public string ProfileDescription(Guid? id) => _transaction.Describe(FindProfile(id));

    public bool RequestLaunch(Guid id, PcvrGameLaunchChoice choice, Guid? confirmedProfileId)
    {
        var entry = Entries.FirstOrDefault(candidate => candidate.Id == id);
        if (entry is null)
            return Reject("This game is no longer listed. Refresh the library and select it again.");
        var preference = Preference(entry);
        if (!preference.Accepts(choice, confirmedProfileId))
            return Reject("The profile choice changed. Review the current game settings and confirm again.");
        var profile = preference.EffectiveMode == PcvrGameProfileMode.Automatic || choice == PcvrGameLaunchChoice.WithProfile
            ? FindProfile(confirmedProfileId) : null;
        if (HasPendingRecovery && !_sessions.Active)
            return Reject("A previous profile is awaiting settings recovery.");
        if (!_sessions.RequestLaunch(entry.Target, profile))
            return Reject("A game is already running or a launch is in progress.");
        SetNotice(null);
        _app.ProcessWatcher?.Wake();
        return true;
    }

    /// <summary>
    /// Starts a desktop-only Steam game through the verified, unelevated Steam client with Steam's own run request, as
    /// the original library did. It is not a game session: no session profile, power plan or restoration is involved.
    /// </summary>
    public bool LaunchDesktop(Guid id)
    {
        var entry = Entries.FirstOrDefault(candidate => candidate.Id == id);
        if (entry is null)
            return Reject("This game is no longer listed. Refresh the library and select it again.");
        if (!PcvrLaunchProviders.IsDesktopSteamTitle(entry.Game))
            return Reject("This title launches through a SteamVR game session.");
        if (_sessions.ManagedKey is not null || HasPendingRecovery)
            return Reject("Wait for the current game session or settings recovery to finish.");
        try
        {
            _providers.DispatchDesktop(entry.Game);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _app.Log.Warn($"Desktop Steam launch of {entry.Game.Name} ({entry.Game.AppId}) refused: {ex.Message}");
            _capabilities.TryRemove(entry.Id, out _);
            return Reject(ex.Message);
        }

        _app.Log.Info($"Asked Steam to start the desktop game {entry.Game.Name} ({entry.Game.AppId}).");
        SetNotice($"Asked Steam to start {entry.Game.Name}.");
        return true;
    }

    public void Select(PcvrLibraryEntry entry) => _sessions.Select(entry.Target);

    public bool Cancel(Guid id)
    {
        if (!_sessions.Cancel(id))
            return Reject("This launch can no longer be cancelled from PureFusion VR.");
        _app.ProcessWatcher?.Wake();
        return true;
    }

    public void SetFavorite(PcvrLibraryEntry entry, bool favorite) =>
        UpdatePreference(entry, value => value with { Favorite = favorite });

    public void SetProfile(PcvrLibraryEntry entry, Guid? profileId, PcvrGameProfileMode? mode = null)
    {
        if (profileId is not null && FindProfile(profileId) is null)
            throw new InvalidOperationException("The chosen profile is no longer available.");
        UpdatePreference(entry, value => value with
        {
            ProfileId = profileId,
            Mode = profileId is null ? PcvrGameProfileMode.Never : mode ?? (value.ProfileId == profileId ? value.EffectiveMode : PcvrGameProfileMode.Never)
        });
    }

    private void UpdatePreference(PcvrLibraryEntry entry, Func<PcvrLibraryPreference, PcvrLibraryPreference> change)
    {
        if (!Entries.Any(candidate => candidate.Id == entry.Id))
            throw new InvalidOperationException("The library row is out of date.");
        _state.Value.Set(entry.Target.Key, change);
        SetNotice(null);
    }

    public bool ShouldUseLegacyProfile(GameProfile profile) => profile.Platform == GamePlatform.Custom
        && !Entries.Any(entry => entry.Identity is { } identity && string.Equals(
            ProfileService.NormalizeProcessName(profile.ProcessName), identity.ProcessName, StringComparison.OrdinalIgnoreCase));

    public void ObserveSteamScene(DashboardSteamScene? scene, DashboardSteamSceneState state)
    {
        var old = Interlocked.Exchange(ref _scene, new SceneSample(DateTimeOffset.UtcNow, state, scene));
        if (old?.State != state || old.Scene != scene)
        {
            _app.ProcessWatcher?.Wake();
            Changed?.Invoke();
        }
    }

    public HashSet<string>? Poll(bool includeLegacy, bool legacyActive)
    {
        var now = DateTimeOffset.UtcNow;
        var pending = _transaction.PendingProcess;
        var observation = ObserveProcesses(includeLegacy);
        RecoverIfIdle(now, observation, pending);
        _sessions.Advance(now, observation.Running, legacyActive || (HasPendingRecovery && _sessions.Current?.Stage == PcvrGameSessionStage.LaunchRequested),
            observationCertain: !observation.SteamUncertain);
        if (_sessions.Current is { Stage: PcvrGameSessionStage.Running, External: false } session
            && HasPendingRecovery && _tracked.TryGetValue(session.Target.Key, out var observed)
            && (pending?.ProcessId != observed.Id || pending.Started != observed.Started))
            _transaction.RecordProcess(session.Id, observed.Id, observed.Started);
        return includeLegacy ? observation.Names : null;
    }

    private void Dispatch(LibraryGame game)
    {
        var session = _sessions.Current ?? throw new InvalidOperationException("The requested game session is no longer available.");
        _providers.Dispatch(game, SteamSceneAvailable, () =>
        {
            if (LaunchConflict(session.Target.Key, requiresIdle: HasPendingRecovery) is { } conflict)
                throw new InvalidOperationException(conflict);
            if (!_transaction.RecordDispatch(session.Id))
                throw new InvalidOperationException("Could not record the game launch before dispatch. The game was not started.");
        });
    }

    private string? LaunchConflict(string key, bool requiresIdle)
    {
        var fresh = ObserveProcesses(includeLegacy: false);
        if (fresh.Running.Any(target => target.Key == key)
            || FreshScene?.Scene is { } scene && key == $"steam:{scene.AppId}")
            return "This game is already running.";
        if (requiresIdle && (fresh.SteamUncertain || fresh.Running.Length > 0 || !SteamSceneAvailable))
            return "Wait for the current game or SteamVR scene transition to finish before applying a power plan.";
        return null;
    }

    internal bool FinishRestorationForInstaller()
    {
        if (!HasPendingRecovery)
            return true;
        if (Active || (_transaction.PendingProcess is null && _transaction.PendingLaunchSince is { } since
                && DateTimeOffset.UtcNow - since < TimeSpan.FromMinutes(2)))
            return false;

        var result = _transaction.Recover(CanRestorePowerPlan);
        _app.Log.Info("Power-plan restoration before Setup: " + result.Message);
        return !result.RecoveryPending;
    }

    private bool CanRestorePowerPlan()
    {
        var fresh = ObserveProcesses(includeLegacy: false);
        return !fresh.SteamUncertain && fresh.Running.Length == 0 && !HasJournalProcess(fresh, _transaction.PendingProcess);
    }

    private static bool HasJournalProcess(ProcessObservation observation, PcvrGameProfileProcess? pending) =>
        pending is not null && (observation.UncertainPids.Contains(pending.ProcessId)
            || (observation.Images.TryGetValue(pending.ProcessId, out var live) && live.Started == pending.Started));

    private ProcessObservation ObserveProcesses(bool includeLegacy)
    {
        var pending = _transaction.PendingProcess;
        var sample = FreshScene;
        var scene = sample?.Scene;
        var entries = Entries;
        var paths = entries.Where(entry => entry.Identity is not null)
            .GroupBy(entry => entry.Identity!.ExecutablePath, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1).Select(group => group.Single()).ToArray();
        var wanted = paths.Select(entry => entry.Identity!.ProcessName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var watchedIds = _tracked.Values.Select(value => value.Id).ToHashSet();
        if (scene is not null) watchedIds.Add(scene.ProcessId);
        if (pending is not null) watchedIds.Add(pending.ProcessId);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var images = new Dictionary<int, SeenProcess>();
        var uncertain = new HashSet<int>();
        var sessionId = ProcessIdentity.CurrentSessionId;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var name = process.ProcessName;
                    var candidateSession = process.SessionIdOrMinusOne();
                    if (candidateSession != sessionId)
                    {
                        if (candidateSession < 0 && watchedIds.Contains(process.Id)) uncertain.Add(process.Id);
                        continue;
                    }
                    if (includeLegacy || name is "vrserver" or "vrcompositor") names.Add(name);
                    if (!wanted.Contains(name) && !watchedIds.Contains(process.Id))
                        continue;
                    var path = ProcessIdentity.TryGetImagePath(process);
                    if (path is null)
                    {
                        uncertain.Add(process.Id);
                        continue;
                    }
                    images[process.Id] = new(process.Id, new DateTimeOffset(process.StartTime.ToUniversalTime()), path);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    if (watchedIds.Contains(process.Id)) uncertain.Add(process.Id);
                }
            }
        }

        var liveMeta = _app.LinkConnection.RecentDashboardTransport() is VrConnectionKind.MetaWiredLink
            or VrConnectionKind.MetaAirLink or VrConnectionKind.MetaLinkUnknownTransport;
        foreach (var entry in paths)
        {
            if (entry.Game.Platform == GamePlatform.Meta && !liveMeta && !_tracked.ContainsKey(entry.Target.Key))
                continue;
            var match = images.Values.FirstOrDefault(image => string.Equals(image.Path, entry.Identity!.ExecutablePath, StringComparison.OrdinalIgnoreCase));
            if (match is not null) _tracked[entry.Target.Key] = match;
        }

        var verifiedScene = false;
        if (scene is not null && images.TryGetValue(scene.ProcessId, out var current))
        {
            var sceneEntry = entries.FirstOrDefault(entry => entry.Target.Key == $"steam:{scene.AppId}");
            if (sceneEntry?.Game.SteamVrMode is not null && PcvrProviderPaths.ExistingExecutable(sceneEntry.Game.InstallPath, current.Path) is not null)
            {
                _tracked[sceneEntry.Target.Key] = current;
                verifiedScene = true;
            }
        }

        foreach (var (key, seen) in _tracked.ToArray())
        {
            if (!uncertain.Contains(seen.Id) && (!images.TryGetValue(seen.Id, out var live) || live != seen))
                _tracked.Remove(key);
        }
        var running = entries.Where(entry => _tracked.ContainsKey(entry.Target.Key)).Select(entry => entry.Target).ToArray();
        var steamUncertain = sample?.State switch
        {
            DashboardSteamSceneState.Idle => false,
            DashboardSteamSceneState.Game => !verifiedScene,
            DashboardSteamSceneState.Uncertain => true,
            _ => names.Contains("vrserver") || names.Contains("vrcompositor")
        };
        var latest = FreshScene;
        steamUncertain |= latest?.State != sample?.State || latest?.Scene != sample?.Scene;
        return new(names, images, uncertain, running, steamUncertain);
    }

    private void RecoverIfIdle(DateTimeOffset now, ProcessObservation observation, PcvrGameProfileProcess? pending)
    {
        if (_sessions.ManagedKey is not null || !HasPendingRecovery || _recoveryChecked || !Volatile.Read(ref _inventoryLoaded))
            return;
        var key = _transaction.PendingGameKey;
        if (observation.Running.Length > 0 || HasJournalProcess(observation, pending))
        {
            _recoveryIdlePolls = 0;
            return;
        }
        if ((key?.StartsWith("steam:", StringComparison.Ordinal) is true && observation.SteamUncertain)
            || (pending is null && _transaction.PendingLaunchSince is { } since && now - since < TimeSpan.FromMinutes(2)))
        {
            _recoveryIdlePolls = 0;
            return;
        }
        if (++_recoveryIdlePolls < 2)
            return;
        var result = _transaction.Recover(CanRestorePowerPlan);
        _recoveryIdlePolls = 0;
        Volatile.Write(ref _recoveryChecked, result.Status != PcvrGameProfileStatus.Deferred);
        _app.Log.Info("PCVR profile recovery: " + result.Message);
        SetNotice(result.Message);
    }

    private void Record(PcvrGameSession session)
    {
        try { _state.Value.Record(session); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _app.Log.Warn("Could not save PCVR game session history. " + ex.Message);
        }
        Changed?.Invoke();
    }

    public DashboardLibrarySnapshot ReadDashboardLibrary(DashboardLibraryQuery query)
    {
        _ = RefreshAsync();
        var recent = RecentTimes();
        var headset = HeadsetEntries(Entries);
        var filtered = query.Filter switch
        {
            DashboardLibraryFilter.Favorites => headset.Where(entry => Preference(entry).Favorite),
            DashboardLibraryFilter.Recent => headset.Where(entry => recent.ContainsKey(entry.Target.Key))
                .OrderByDescending(entry => recent[entry.Target.Key]),
            _ => headset
        };
        var entries = filtered.ToArray();
        var rows = entries.Skip(query.Page * DashboardWire.LibraryPageSize).Take(DashboardWire.LibraryPageSize).Select(entry =>
        {
            var preference = Preference(entry);
            var profile = FindProfile(preference.ProfileId);
            var capability = Capability(entry);
            var mode = preference.EffectiveMode switch
            {
                PcvrGameProfileMode.Ask => DashboardGameProfilePolicy.Ask,
                PcvrGameProfileMode.Automatic => DashboardGameProfilePolicy.Automatic,
                _ => DashboardGameProfilePolicy.Never
            };
            return new DashboardGame(entry.Id, Limit(entry.Game.Name, 90), entry.Game.PlatformLabel, Directory.Exists(entry.Game.InstallPath),
                capability.Available, Limit(capability.Detail, 160), preference.Favorite, profile?.LibraryId, profile is null ? null : Limit(profile.Name, 64), mode);
        }).ToArray();
        var profiles = Profiles;
        var profileRows = profiles.Skip(query.ProfilePage * DashboardWire.ProfilePageSize).Take(DashboardWire.ProfilePageSize)
            .Select(profile => new DashboardGameProfile(profile.LibraryId, Limit(profile.Name, 64))).ToArray();
        var session = Current;
        return new(query, PageCount(entries.Length, DashboardWire.LibraryPageSize), PageCount(profiles.Count, DashboardWire.ProfilePageSize), rows,
            profileRows, session is null ? null : new DashboardGameSession(session.Id, Limit(session.Target.Game.Name, 90), StageLabel(session.Stage),
                Limit(session.Detail, 180), session.CanCancel, session.Stage == PcvrGameSessionStage.Running && SteamSceneAvailable
                    && Volatile.Read(ref _scene)?.Scene is { } scene && session.Target.Key == $"steam:{scene.AppId}"), Notice is { } notice ? Limit(notice, 160) : null);
    }

    public bool HandleDashboardLibrary(DashboardLibraryCommand command)
    {
        if (command.Operation == DashboardLibraryOperation.CancelLaunch)
            return Cancel(command.TargetId);
        if (Entries.FirstOrDefault(entry => entry.Id == command.TargetId) is not { } target)
            return Reject("The selected row no longer exists.");
        try
        {
            switch (command.Operation)
            {
                case DashboardLibraryOperation.SelectGame: Select(target); return true;
                case DashboardLibraryOperation.SetFavorite: SetFavorite(target, true); return true;
                case DashboardLibraryOperation.ClearFavorite: SetFavorite(target, false); return true;
                case DashboardLibraryOperation.SetProfile:
                case DashboardLibraryOperation.ClearProfile:
                    // Persist profile IDs on the desktop dispatcher, including IDs assigned to older profiles.
                    _app.Dispatcher.BeginInvoke(() =>
                    {
                        try
                        {
                            _app.Profiles.Save();
                            SetProfile(target, command.ProfileId);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                        {
                            _app.Log.Warn("Could not save dashboard profile association. " + ex.Message);
                            Reject("Could not save the profile association. Refresh the library and retry.");
                        }
                    });
                    return true;
                case DashboardLibraryOperation.Launch: return RequestLaunch(target.Id, PcvrGameLaunchChoice.Default, command.ProfileId);
                case DashboardLibraryOperation.LaunchWithProfile: return RequestLaunch(target.Id, PcvrGameLaunchChoice.WithProfile, command.ProfileId);
                case DashboardLibraryOperation.LaunchWithoutProfile: return RequestLaunch(target.Id, PcvrGameLaunchChoice.WithoutProfile, command.ProfileId);
                default: return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _app.Log.Warn("Dashboard library change failed. " + ex.Message);
            return Reject("The game library action could not be completed. Refresh and retry.");
        }
    }

    /// <summary>
    /// The in-headset library reads the same inventory as the desktop Steam &amp; Meta library, limited to confirmed VR
    /// titles and custom entries (GameLibraryPresentation.BelongsInHeadsetLibrary).
    /// </summary>
    internal static IEnumerable<PcvrLibraryEntry> HeadsetEntries(IEnumerable<PcvrLibraryEntry> entries) =>
        entries.Where(entry => GameLibraryPresentation.BelongsInHeadsetLibrary(entry.Game));

    public Dictionary<string, DateTimeOffset> RecentTimes() => History.Where(row => row.Started.HasValue)
        .GroupBy(row => row.Key, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Max(row => row.Started!.Value), StringComparer.Ordinal);

    private bool Reject(string notice) { SetNotice(notice); return false; }
    private void SetNotice(string? notice)
    {
        if (Interlocked.Exchange(ref _notice, notice) != notice)
            Changed?.Invoke();
    }
    private static int PageCount(int count, int size) => (count + size - 1) / size;
    private static string Limit(string text, int max) => text[..Math.Min(max, text.Length)];
    public static string StageLabel(PcvrGameSessionStage stage) => stage switch
    {
        PcvrGameSessionStage.LaunchRequested => "Launch requested",
        PcvrGameSessionStage.PreparingProfile => "Preparing profile",
        PcvrGameSessionStage.RestoringProfile => "Restoring profile",
        PcvrGameSessionStage.Failed => "Launch failed",
        _ => stage.ToString()
    };

    private sealed record CapabilitySample(DateTimeOffset At, bool SceneAvailable, PcvrLaunchCapability Capability);
    private sealed record SceneSample(DateTimeOffset At, DashboardSteamSceneState State, DashboardSteamScene? Scene);
    private sealed record SeenProcess(int Id, DateTimeOffset Started, string Path);
    private sealed record ProcessObservation(HashSet<string> Names, Dictionary<int, SeenProcess> Images,
        HashSet<int> UncertainPids, PcvrGameSessionTarget[] Running, bool SteamUncertain);
}
