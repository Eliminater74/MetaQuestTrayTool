#nullable enable
using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Overlay;

public enum DashboardLibraryMode { List, Details, Profiles, ConfirmLaunch, ConfirmCancel }

public sealed class DashboardLibraryState
{
    private Guid? _selected;
    private Guid? _cancelSession;
    private DashboardLibraryCommand? _command;

    public DashboardLibraryQuery Query { get; private set; } = new();
    public DashboardLibrarySnapshot? Snapshot { get; private set; }
    public DashboardLibraryMode Mode { get; private set; }
    public DashboardGame? Selected
    {
        get
        {
            if (_selected is { } id && Snapshot is { } snapshot)
            {
                for (var i = 0; i < snapshot.Games.Count; i++)
                {
                    if (snapshot.Games[i].Id == id)
                        return snapshot.Games[i];
                }
            }
            return null;
        }
    }
    public string? Feedback { get; private set; }
    public bool AsksAboutProfile => Selected is { ProfileId: not null, ProfilePolicy: DashboardGameProfilePolicy.Ask };

    internal bool SetSnapshot(DashboardLibrarySnapshot? snapshot, out bool controlsChanged)
    {
        controlsChanged = false;
        if (snapshot?.Query != Query)
            snapshot = null;
        if (ReferenceEquals(Snapshot, snapshot))
            return false;

        var previous = Snapshot;
        var confirmedGame = Mode == DashboardLibraryMode.ConfirmLaunch ? Selected : null;
        Snapshot = snapshot;
        controlsChanged = previous is null || snapshot is null
            || previous.PageCount != snapshot.PageCount || previous.ProfilePageCount != snapshot.ProfilePageCount
            || !previous.Games.SequenceEqual(snapshot.Games) || !previous.Profiles.SequenceEqual(snapshot.Profiles)
            || previous.Session?.Id != snapshot.Session?.Id || previous.Session?.CanCancel != snapshot.Session?.CanCancel;

        if (snapshot is null)
        {
            ResetSelection();
            return true;
        }

        var page = Math.Min(Query.Page, Math.Max(0, snapshot.PageCount - 1));
        var profilePage = Math.Min(Query.ProfilePage, Math.Max(0, snapshot.ProfilePageCount - 1));
        if (page != Query.Page || profilePage != Query.ProfilePage)
        {
            ChangeQuery(Query with { Page = page, ProfilePage = profilePage });
            if (page != snapshot.Query.Page)
                ResetSelection();
        }
        else if (_selected is not null && Selected is null)
            ResetSelection();
        else if (confirmedGame is not null && confirmedGame != Selected)
            Mode = DashboardLibraryMode.Details;
        else if (Mode == DashboardLibraryMode.ConfirmCancel &&
            (snapshot.Session?.Id != _cancelSession || snapshot.Session?.CanCancel != true))
            Mode = DashboardLibraryMode.List;

        return true;
    }

    internal void Reset()
    {
        Snapshot = null;
        Feedback = null;
        ResetSelection();
    }

    private void ResetSelection()
    {
        _selected = null;
        _cancelSession = null;
        _command = null;
        Mode = DashboardLibraryMode.List;
    }

    public DashboardLibraryCommand? TakeCommand()
    {
        var command = _command;
        _command = null;
        return command;
    }

    internal bool SetFeedback(string? feedback)
    {
        if (Feedback == feedback)
            return false;
        Feedback = feedback;
        return true;
    }

    internal bool IsAvailable(DashboardControl control) => Mode switch
    {
        DashboardLibraryMode.List => ListControl(control),
        DashboardLibraryMode.Details => control switch
        {
            DashboardControl.LibraryBack => true,
            DashboardControl.LibraryFavorite => Selected is not null,
            DashboardControl.LibraryProfiles => Selected is not null,
            DashboardControl.LibraryLaunch => Selected is { Installed: true, CanLaunch: true },
            DashboardControl.LibraryCancelLaunch => Snapshot?.Session?.CanCancel == true,
            _ => false
        },
        DashboardLibraryMode.Profiles => control switch
        {
            DashboardControl.LibraryBack => true,
            DashboardControl.LibraryClearProfile => Selected?.ProfileId is not null && Snapshot is not null,
            DashboardControl.LibraryProfilePrevious => Snapshot is not null && Query.ProfilePage > 0,
            DashboardControl.LibraryProfileNext => Snapshot is not null && Query.ProfilePage + 1 < Snapshot.ProfilePageCount,
            _ => control is >= DashboardControl.LibraryProfile1 and <= DashboardControl.LibraryProfile4
                && Snapshot?.Profiles.Count > control - DashboardControl.LibraryProfile1
        },
        DashboardLibraryMode.ConfirmLaunch or DashboardLibraryMode.ConfirmCancel => control switch
        {
            DashboardControl.LibraryBack => true,
            DashboardControl.LibraryConfirmPrimary => Snapshot is not null,
            DashboardControl.LibraryConfirmSecondary => Mode == DashboardLibraryMode.ConfirmLaunch && AsksAboutProfile,
            _ => false
        },
        _ => false
    };

    private bool ListControl(DashboardControl control) => control switch
    {
        DashboardControl.LibraryAll or DashboardControl.LibraryFavorites or DashboardControl.LibraryRecent => true,
        DashboardControl.LibraryPrevious => Snapshot is not null && Query.Page > 0,
        DashboardControl.LibraryNext => Snapshot is not null && Query.Page + 1 < Snapshot.PageCount,
        DashboardControl.LibraryCancelLaunch => Snapshot?.Session?.CanCancel == true,
        _ => control is >= DashboardControl.LibraryGame1 and <= DashboardControl.LibraryGame4
            && Snapshot?.Games.Count > control - DashboardControl.LibraryGame1
    };

    internal bool Activate(DashboardControl control)
    {
        if (!IsAvailable(control))
            return false;

        Feedback = null;
        switch (control)
        {
            case DashboardControl.LibraryAll:
            case DashboardControl.LibraryFavorites:
            case DashboardControl.LibraryRecent:
                var filter = control switch
                {
                    DashboardControl.LibraryFavorites => DashboardLibraryFilter.Favorites,
                    DashboardControl.LibraryRecent => DashboardLibraryFilter.Recent,
                    _ => DashboardLibraryFilter.All
                };
                if (filter != Query.Filter)
                    ChangeQuery(new(filter));
                break;
            case DashboardControl.LibraryPrevious:
                ChangeQuery(Query with { Page = Query.Page - 1 });
                break;
            case DashboardControl.LibraryNext:
                ChangeQuery(Query with { Page = Query.Page + 1 });
                break;
            case >= DashboardControl.LibraryGame1 and <= DashboardControl.LibraryGame4:
                var game = Snapshot!.Games[control - DashboardControl.LibraryGame1];
                _selected = game.Id;
                _command = new(DashboardLibraryOperation.SelectGame, game.Id);
                Mode = DashboardLibraryMode.Details;
                break;
            case DashboardControl.LibraryBack:
                if (Mode is DashboardLibraryMode.Profiles or DashboardLibraryMode.ConfirmLaunch)
                    Mode = DashboardLibraryMode.Details;
                else
                    ResetSelection();
                break;
            case DashboardControl.LibraryFavorite when Selected is { } favorite:
                _command = new(favorite.Favorite ? DashboardLibraryOperation.ClearFavorite : DashboardLibraryOperation.SetFavorite, favorite.Id);
                break;
            case DashboardControl.LibraryProfiles:
                Mode = DashboardLibraryMode.Profiles;
                break;
            case DashboardControl.LibraryProfilePrevious:
                ChangeQuery(Query with { ProfilePage = Query.ProfilePage - 1 });
                break;
            case DashboardControl.LibraryProfileNext:
                ChangeQuery(Query with { ProfilePage = Query.ProfilePage + 1 });
                break;
            case >= DashboardControl.LibraryProfile1 and <= DashboardControl.LibraryProfile4 when Selected is { } profileGame:
                var profile = Snapshot!.Profiles[control - DashboardControl.LibraryProfile1];
                _command = new(DashboardLibraryOperation.SetProfile, profileGame.Id, profile.Id);
                Mode = DashboardLibraryMode.Details;
                break;
            case DashboardControl.LibraryClearProfile when Selected is { } profileGame:
                _command = new(DashboardLibraryOperation.ClearProfile, profileGame.Id);
                Mode = DashboardLibraryMode.Details;
                break;
            case DashboardControl.LibraryLaunch:
                Mode = DashboardLibraryMode.ConfirmLaunch;
                break;
            case DashboardControl.LibraryCancelLaunch:
                _cancelSession = Snapshot!.Session!.Id;
                Mode = DashboardLibraryMode.ConfirmCancel;
                break;
            case DashboardControl.LibraryConfirmPrimary when Mode == DashboardLibraryMode.ConfirmCancel:
                _command = new(DashboardLibraryOperation.CancelLaunch, _cancelSession!.Value);
                Mode = DashboardLibraryMode.List;
                break;
            case DashboardControl.LibraryConfirmPrimary when Selected is { } launch:
                _command = new(AsksAboutProfile ? DashboardLibraryOperation.LaunchWithProfile : DashboardLibraryOperation.Launch,
                    launch.Id, AsksAboutProfile || launch.ProfilePolicy == DashboardGameProfilePolicy.Automatic ? launch.ProfileId : null);
                Mode = DashboardLibraryMode.Details;
                break;
            case DashboardControl.LibraryConfirmSecondary when Selected is { } launch:
                _command = new(DashboardLibraryOperation.LaunchWithoutProfile, launch.Id, launch.ProfileId);
                Mode = DashboardLibraryMode.Details;
                break;
        }
        return true;
    }

    private void ChangeQuery(DashboardLibraryQuery query)
    {
        Query = query;
        Snapshot = null;
    }
}
