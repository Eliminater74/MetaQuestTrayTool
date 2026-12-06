using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Overlay;

public sealed partial class DashboardSurface
{
    private static void DrawLibrary(OverlaySurface canvas, DashboardState state, DashboardView view, uint tile)
    {
        var library = state.Library;
        switch (library.Mode)
        {
            case DashboardLibraryMode.List:
                DrawLibraryList(canvas, state, view, tile);
                break;
            case DashboardLibraryMode.Details:
                DrawGameDetails(canvas, state, tile);
                break;
            case DashboardLibraryMode.Profiles:
                DrawGameProfiles(canvas, state, tile);
                break;
            case DashboardLibraryMode.ConfirmLaunch:
            case DashboardLibraryMode.ConfirmCancel:
                DrawGameConfirmation(canvas, state, tile);
                break;
        }

        var message = library.Feedback ?? library.Snapshot?.Notice;
        if (message is not null)
            canvas.Text(234, 437, message, Amber, 1, 498);
    }

    private static void DrawLibraryList(OverlaySurface canvas, DashboardState state, DashboardView view, uint tile)
    {
        var library = state.Library;
        DrawButton(canvas, state, DashboardControl.LibraryAll, "ALL GAMES", tile, library.Query.Filter == DashboardLibraryFilter.All);
        DrawButton(canvas, state, DashboardControl.LibraryFavorites, "FAVORITES", tile, library.Query.Filter == DashboardLibraryFilter.Favorites);
        DrawButton(canvas, state, DashboardControl.LibraryRecent, "RECENT", tile, library.Query.Filter == DashboardLibraryFilter.Recent);

        if (library.Snapshot is not { } games)
        {
            canvas.Text(234, 188, view.Host is null ? "CONNECTING TO TRAY" : "LOADING GAME LIBRARY", Muted);
            return;
        }

        if (games.Games.Count == 0)
        {
            var empty = library.Query.Filter switch
            {
                DashboardLibraryFilter.All => "NO GAMES IN THE INVENTORY",
                DashboardLibraryFilter.Favorites => "NO FAVORITE GAMES",
                _ => "NO RECENTLY PLAYED GAMES"
            };
            canvas.Text(234, 188, empty, Muted);
        }
        for (var i = 0; i < games.Games.Count && i < DashboardWire.LibraryPageSize; i++)
        {
            var game = games.Games[i];
            var control = DashboardControl.LibraryGame1 + i;
            var rect = DashboardLayout.Bounds(control);
            canvas.Fill(rect.X, rect.Y, rect.Width, rect.Height, tile);
            if (state.PointerHighlights && state.IsHovered(control))
                canvas.Fill(rect.X, rect.Y, 4, rect.Height, Accent);
            canvas.Text(rect.X + 10, rect.Y + 4, game.Name, Ink, 2, rect.Width - 20);
            var description = game.Storefront + (game.Installed ? " / INSTALLED" : " / UNAVAILABLE") +
                (game.Favorite ? " / FAVORITE" : string.Empty);
            canvas.Text(rect.X + 10, rect.Y + 22, description, Muted, 2, rect.Width - 20);
        }

        DrawLibraryPager(canvas, state, tile, DashboardControl.LibraryPrevious, DashboardControl.LibraryNext,
            library.Query.Page, games.PageCount);
        DrawGameStatus(canvas, state, tile);
    }

    private static void DrawGameDetails(OverlaySurface canvas, DashboardState state, uint tile)
    {
        var library = state.Library;
        DrawButton(canvas, state, DashboardControl.LibraryBack, "BACK", tile);
        if (library.Selected is not { } game)
        {
            canvas.Text(234, 188, "LOADING GAME DETAILS", Muted);
            return;
        }
        canvas.Text(350, 130, game.Name, Ink, 2, 382);
        Row(canvas, 171, "Storefront / installation", game.Storefront + (game.Installed ? " / Installed" : " / Unavailable"));
        canvas.Text(234, 218, "Launch compatibility", Muted);
        DrawWrapped(canvas, 236, game.LaunchDetail ?? (game.CanLaunch ? "Available" : "Launch unavailable"), game.CanLaunch ? Ink : Amber);
        Row(canvas, 283, "Performance profile", game.ProfileName is { } profile
            ? profile + " / " + game.ProfilePolicy : "No profile associated");
        if (library.IsAvailable(DashboardControl.LibraryLaunch))
            DrawButton(canvas, state, DashboardControl.LibraryLaunch, "LAUNCH GAME", tile);
        DrawButton(canvas, state, DashboardControl.LibraryFavorite, game.Favorite ? "UNFAVORITE" : "FAVORITE", tile, game.Favorite);
        DrawButton(canvas, state, DashboardControl.LibraryProfiles, "PROFILES", tile);
        DrawGameStatus(canvas, state, tile);
    }

    private static void DrawGameProfiles(OverlaySurface canvas, DashboardState state, uint tile)
    {
        var library = state.Library;
        DrawButton(canvas, state, DashboardControl.LibraryBack, "BACK", tile);
        canvas.Text(350, 130, "ASSOCIATE PERFORMANCE PROFILE", Ink, 2, 382);
        if (library.Snapshot is not { } games)
        {
            canvas.Text(234, 188, "LOADING PROFILES", Muted);
            return;
        }
        if (games.Profiles.Count == 0)
            canvas.Text(234, 188, "NO SAVED PROFILES", Muted);
        for (var i = 0; i < games.Profiles.Count && i < DashboardWire.ProfilePageSize; i++)
        {
            var profile = games.Profiles[i];
            DrawButton(canvas, state, DashboardControl.LibraryProfile1 + i, profile.Name, tile, profile.Id == library.Selected?.ProfileId);
        }

        DrawLibraryPager(canvas, state, tile, DashboardControl.LibraryProfilePrevious, DashboardControl.LibraryProfileNext,
            library.Query.ProfilePage, games.ProfilePageCount);
        if (library.IsAvailable(DashboardControl.LibraryClearProfile))
            DrawButton(canvas, state, DashboardControl.LibraryClearProfile, "REMOVE PROFILE", tile);
    }

    private static void DrawGameConfirmation(OverlaySurface canvas, DashboardState state, uint tile)
    {
        var library = state.Library;
        DrawButton(canvas, state, DashboardControl.LibraryBack, "BACK", tile);
        if (library.Mode == DashboardLibraryMode.ConfirmCancel)
        {
            canvas.Text(350, 130, "CANCEL PENDING LAUNCH?", Ink, 2, 382);
            if (library.Snapshot?.Session is { } session)
                canvas.Text(234, 198, session.GameName, Ink, 2, 498);
            DrawWrapped(canvas, 228, "PureFusion VR will stop launch preparation and restore any session settings.", Muted);
            DrawButton(canvas, state, DashboardControl.LibraryConfirmPrimary, "CONFIRM CANCEL", tile);
            return;
        }

        if (library.Selected is not { } game)
            return;
        canvas.Text(350, 130, "LAUNCH GAME?", Ink, 2, 382);
        Row(canvas, 183, game.Storefront, game.Name);
        if (library.AsksAboutProfile)
        {
            DrawWrapped(canvas, 234, "Apply " + game.ProfileName + " to this session?", Muted);
            DrawButton(canvas, state, DashboardControl.LibraryConfirmPrimary, "WITH PROFILE", tile);
            DrawButton(canvas, state, DashboardControl.LibraryConfirmSecondary, "WITHOUT PROFILE", tile);
        }
        else
        {
            var profileNotice = game.ProfilePolicy == DashboardGameProfilePolicy.Automatic && game.ProfileName is { } profile
                ? "Session profile: " + profile : "Launch without changing performance settings.";
            DrawWrapped(canvas, 234, profileNotice, Muted);
            DrawButton(canvas, state, DashboardControl.LibraryConfirmPrimary, "CONFIRM LAUNCH", tile);
        }
    }

    private static void DrawGameStatus(OverlaySurface canvas, DashboardState state, uint tile)
    {
        if (state.Library.Snapshot?.Session is not { } session)
            return;
        var canCancel = state.Library.IsAvailable(DashboardControl.LibraryCancelLaunch);
        var width = canCancel ? 295 : 498;
        canvas.Text(234, 386, session.Status + " / " + session.GameName, Ink, 2, width);
        if (session.Detail is { } detail)
            DrawWrapped(canvas, 402, detail, Muted, width);
        if (canCancel)
            DrawButton(canvas, state, DashboardControl.LibraryCancelLaunch, "CANCEL LAUNCH", tile);
    }

    private static void DrawLibraryPager(OverlaySurface canvas, DashboardState state, uint tile, DashboardControl previous,
        DashboardControl next, int page, int pageCount)
    {
        if (state.Library.IsAvailable(previous))
            DrawButton(canvas, state, previous, "PREV", tile);
        if (pageCount > 1)
            canvas.Text(386, 350, $"PAGE {page + 1} OF {pageCount}", Muted, 2, 232);
        if (state.Library.IsAvailable(next))
            DrawButton(canvas, state, next, "NEXT", tile);
    }

    private static void DrawWrapped(OverlaySurface canvas, int y, string text, uint color, int width = 498, int lines = 2)
    {
        var chars = width / 12;
        for (var line = 0; line < lines && text.Length > 0; line++)
        {
            var end = Math.Min(text.Length, chars);
            if (end < text.Length && line + 1 < lines)
            {
                var space = text.LastIndexOf(' ', end - 1, end);
                if (space > 0)
                    end = space;
            }
            var label = line + 1 == lines && end < text.Length ? text[..(end - 3)] + "..." : text[..end];
            canvas.Text(234, y + line * 17, label, color, 2, width);
            text = text[end..].TrimStart();
        }
    }
}
