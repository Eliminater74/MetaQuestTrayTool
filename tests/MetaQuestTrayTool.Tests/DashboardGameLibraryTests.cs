using System.Text;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Overlay;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

public sealed class DashboardGameLibraryTests
{
    private static readonly Guid Game = Guid.Parse("aadb0000-0000-0000-0000-000000000001");
    private static readonly Guid Profile = Guid.NewGuid();
    private static readonly Guid Session = Guid.NewGuid();
    private static readonly DashboardGame Row = new(Game, "Fixture game", "Steam", true, true, null,
        false, Profile, "Fixture profile", DashboardGameProfilePolicy.Ask);

    [Fact]
    public void OverlayActionsRequireAuthenticationAFreshLibraryRequestAndIssuedTargets()
    {
        var now = DateTimeOffset.UtcNow;
        var access = new DashboardLibraryAccess(Query, _ => true, () => now);
        const string auth = "auth fixture ";
        string Call(string line) => OverlayCommands.Handle(line, expectedToken: "fixture", dashboard: _ => new(), library: access);
        var request = DashboardWire.WriteLibraryRequest(new());
        var launch = DashboardWire.WriteLibraryCommand(new(DashboardLibraryOperation.LaunchWithProfile, Game, Profile));
        Assert.StartsWith("ERR", Call(launch));
        Assert.StartsWith("ERR", Call(auth + launch));
        Assert.StartsWith("ERR", Call("auth bogus " + request));
        Assert.StartsWith("ERR", Call(auth + launch));
        Assert.NotNull(DashboardWire.ReadReply(Call(auth + request))?.Library);
        Assert.StartsWith("ERR", Call(auth + DashboardWire.WriteLibraryCommand(
            new(DashboardLibraryOperation.LaunchWithProfile, Game, Guid.NewGuid()))));
        Assert.StartsWith("ERR", Call(auth + DashboardWire.WriteLibraryCommand(
            new(DashboardLibraryOperation.SetFavorite, Guid.NewGuid()))));
        Assert.StartsWith("ERR", Call(auth + DashboardWire.WriteLibraryCommand(
            new(DashboardLibraryOperation.Launch, Game))));
        Assert.StartsWith("OK", Call(auth + launch));
        Call(auth + DashboardWire.WriteRequest(DashboardDemand.Hidden));
        Assert.StartsWith("ERR", Call(auth + launch));
        Call(auth + request);
        now += TimeSpan.FromMinutes(1);
        Assert.StartsWith("ERR", Call(auth + launch));
    }

    [Theory]
    [InlineData("dashboard v1 library-exec launch anything.exe")]
    [InlineData("dashboard v1 library-exec set-profile 01234567890123456789012345678901 shell")]
    [InlineData("dashboard v1 library-exec choose-provider 01234567890123456789012345678901")]
    [InlineData("dashboard v1 library-exec select 01234567890123456789012345678901 01234567890123456789012345678901")]
    [InlineData("dashboard v1 library-exec launch 00000000000000000000000000000000")]
    [InlineData("dashboard v1 library-exec launch 01234567890123456789012345678901 extra")]
    public void LibraryCommandGrammarAcceptsOnlyClosedOperationsAndExactOpaqueIds(string line)
    {
        Assert.Null(DashboardWire.ReadLibraryCommand(line));
    }

    [Fact]
    public void LibraryWireEnforcesTheReplyBudgetForUntrustedDisplayText()
    {
        var huge = new string('\u262f', 6000);
        var access = new DashboardLibraryAccess(query => new(query, 500_000, 500_000,
            Enumerable.Repeat(Row with { Name = huge, Storefront = huge, LaunchDetail = huge, ProfileName = huge }, 20).ToArray(),
            Enumerable.Repeat(new DashboardGameProfile(Profile, huge), 20).ToArray(),
            new(Session, huge, huge, huge, true, true), huge), _ => true);
        var reply = OverlayCommands.Handle("auth fixture " + DashboardWire.WriteLibraryRequest(new()),
            expectedToken: "fixture", dashboard: _ => new(), library: access);
        var snapshot = Assert.IsType<DashboardLibrarySnapshot>(DashboardWire.ReadReply(reply)?.Library);
        Assert.Equal(DashboardWire.LibraryPageSize, snapshot.Games.Count);
        Assert.Equal(DashboardWire.ProfilePageSize, snapshot.Profiles.Count);
        Assert.InRange(Encoding.UTF8.GetByteCount(reply), 0, OverlayPipeClient.MaxReplyBytes);
    }

    [Theory]
    [InlineData("steam.app.620", 620u)]
    [InlineData("steam.app.4294967295", uint.MaxValue)]
    [InlineData("steam.app.4294967296", 0u)]
    [InlineData("steam.app.0620", 0u)]
    [InlineData("steam.app.0", 0u)]
    [InlineData("steam.app.620x", 0u)]
    [InlineData("steam.app.620\0", 0u)]
    [InlineData("steam.overlay.620", 0u)]
    [InlineData("openvr.tool.steamvr_environments", 0u)]
    public void SceneKeysAcceptOnlyCanonicalSteamApplicationIdentities(string appKey, uint expected)
    {
        Assert.Equal(expected == 0 ? null : new DashboardSteamScene(expected, 21_600), DashboardWire.ReadSteamScene(21_600, appKey));
        Assert.Null(DashboardWire.ReadSteamScene(uint.MaxValue, appKey));
    }

    [Fact]
    public void SceneHeartbeatRequiresAuthenticationAndRecognizedDemandEvenWhenDashboardIsHidden()
    {
        var observations = new List<(DashboardSteamScene? Scene, DashboardSteamSceneState State)>();
        string Call(string line) => OverlayCommands.Handle(line, expectedToken: "fixture", dashboard: _ => new(),
            observeSteamScene: (scene, available) => observations.Add((scene, available)));
        var hidden = DashboardWire.WriteRequest(DashboardDemand.Hidden);
        var running = new DashboardSteamScene(620, 21_600);
        var heartbeat = DashboardWire.WriteStatusScene(hidden, running, DashboardSteamSceneState.Game);
        Assert.StartsWith("ERR", Call("auth invalid " + heartbeat));
        Assert.StartsWith("ERR", Call("auth fixture dashboard v1 hidden scene 0001 2"));
        Assert.StartsWith("ERR", Call("auth fixture snapshot scene 1 2"));
        Assert.StartsWith("OK", Call("auth fixture " + hidden));
        Assert.Empty(observations);
        Assert.StartsWith("OK", Call("auth fixture " + heartbeat));
        Assert.StartsWith("OK", Call("auth fixture " + DashboardWire.WriteStatusScene(hidden, null, DashboardSteamSceneState.Uncertain)));
        Assert.StartsWith("OK", Call("auth fixture " + DashboardWire.WriteStatusScene(hidden, null, DashboardSteamSceneState.Idle)));
        Assert.StartsWith("OK", Call("auth fixture " + DashboardWire.WriteStatusScene(hidden, null, DashboardSteamSceneState.Offline)));
        Assert.Equal([(running, DashboardSteamSceneState.Game), (null, DashboardSteamSceneState.Uncertain),
            (null, DashboardSteamSceneState.Idle), (null, DashboardSteamSceneState.Offline)], observations);
    }

    [Fact]
    public void OnlyCurrentLibraryPageAuthorizesActionsAndHiddenDemandDoesNotReadInventory()
    {
        var reads = 0;
        var secondGame = Guid.NewGuid();
        var access = new DashboardLibraryAccess(query =>
        {
            reads++;
            return Query(query) with { PageCount = 2, Games = query.Page == 0 ? [Row] : [Row with { Id = secondGame }] };
        }, _ => true);

        string Call(string line) => OverlayCommands.Handle("auth fixture " + line, expectedToken: "fixture", dashboard: _ => new(), library: access);
        var launch = DashboardWire.WriteLibraryCommand(new(DashboardLibraryOperation.LaunchWithoutProfile, Game, Profile));
        Call(DashboardWire.WriteLibraryRequest(new()));
        Assert.StartsWith("OK", Call(launch));
        Call(DashboardWire.WriteLibraryRequest(new(Page: 1)));
        Assert.StartsWith("ERR", Call(launch));
        Call(DashboardWire.WriteRequest(DashboardDemand.Hidden));
        Assert.Equal(2, reads);
    }

    [Fact]
    public void HiddenGameLibraryDropsItsSnapshotAndTextureWithoutRedrawing()
    {
        var state = OpenLibrary();
        using var surface = new DashboardSurface();
        var uploads = 0;
        Action<byte[]> submit = _ => uploads++;
        var view = new DashboardView();
        surface.Draw(state, view, submit);
        surface.Draw(state, view, submit);
        Assert.Equal(1, uploads);
        state.SetActive(false);
        var snapshot = Query(new());
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++)
        {
            state.SetLibrary(snapshot);
            surface.Draw(state, view, submit);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(1, uploads);
        Assert.Equal(0, surface.BufferBytes);
        Assert.Null(state.Library.Snapshot);
    }

    [Fact]
    public void ControllerClickSelectsButLaunchRequiresConfirmationAndExplicitAskChoice()
    {
        var state = OpenLibrary();
        Click(state, 0, DashboardControl.LibraryGame1);
        Assert.Equal(new DashboardLibraryCommand(DashboardLibraryOperation.SelectGame, Game), state.Library.TakeCommand());
        Click(state, 0, DashboardControl.LibraryLaunch);
        Assert.Null(state.Library.TakeCommand());
        Point(state, DashboardInputKind.Down, 0, DashboardControl.LibraryConfirmPrimary);
        Point(state, DashboardInputKind.Up, 1, DashboardControl.LibraryConfirmPrimary);
        Assert.Null(state.Library.TakeCommand());
        Point(state, DashboardInputKind.Up, 0, DashboardControl.LibraryConfirmPrimary);
        Assert.Equal(new DashboardLibraryCommand(DashboardLibraryOperation.LaunchWithProfile, Game, Profile), state.Library.TakeCommand());
        Click(state, 0, DashboardControl.LibraryLaunch);
        Click(state, 0, DashboardControl.LibraryConfirmSecondary);
        Assert.Equal(new DashboardLibraryCommand(DashboardLibraryOperation.LaunchWithoutProfile, Game, Profile), state.Library.TakeCommand());
    }

    [Fact]
    public void LosingFocusOrReplacingAGameCannotConfirmAnOldControllerPress()
    {
        var state = OpenLibrary();
        Click(state, 0, DashboardControl.LibraryGame1);
        state.Library.TakeCommand();
        Click(state, 0, DashboardControl.LibraryLaunch);
        Point(state, DashboardInputKind.Down, 0, DashboardControl.LibraryConfirmPrimary);
        state.SetActive(false);
        state.SetActive(true);
        state.SetLibrary(Query(new()));
        Point(state, DashboardInputKind.Up, 0, DashboardControl.LibraryConfirmPrimary);
        Assert.Null(state.Library.TakeCommand());
        Click(state, 0, DashboardControl.LibraryGame1);
        state.Library.TakeCommand();
        Click(state, 0, DashboardControl.LibraryLaunch);
        Point(state, DashboardInputKind.Down, 0, DashboardControl.LibraryConfirmPrimary);
        var snapshot = Query(new()) with { Games = [Row with { ProfileId = Guid.NewGuid() }] };
        state.SetLibrary(snapshot);
        Point(state, DashboardInputKind.Up, 0, DashboardControl.LibraryConfirmPrimary);
        Assert.Null(state.Library.TakeCommand());
    }

    [Fact]
    public void ControllerCanBrowseFavoritesChooseProfileAndConfirmPendingCancellation()
    {
        var state = OpenLibrary();
        Click(state, 0, DashboardControl.LibraryFavorites);
        Assert.Equal(DashboardLibraryFilter.Favorites, state.Library.Query.Filter);
        state.SetLibrary(Query(state.Library.Query));
        Click(state, 0, DashboardControl.LibraryGame1);
        state.Library.TakeCommand();
        Click(state, 0, DashboardControl.LibraryFavorite);
        Assert.Equal(new DashboardLibraryCommand(DashboardLibraryOperation.SetFavorite, Game), state.Library.TakeCommand());
        Click(state, 0, DashboardControl.LibraryProfiles);
        Click(state, 0, DashboardControl.LibraryProfile1);
        Assert.Equal(new DashboardLibraryCommand(DashboardLibraryOperation.SetProfile, Game, Profile), state.Library.TakeCommand());
        Click(state, 0, DashboardControl.LibraryBack);
        Click(state, 0, DashboardControl.LibraryCancelLaunch);
        Assert.Null(state.Library.TakeCommand());
        Click(state, 0, DashboardControl.LibraryConfirmPrimary);
        Assert.Equal(new DashboardLibraryCommand(DashboardLibraryOperation.CancelLaunch, Session), state.Library.TakeCommand());
    }

    private static DashboardState OpenLibrary()
    {
        var state = new DashboardState();
        state.SetActive(true);
        Click(state, 0, DashboardControl.GameLibrary);
        state.SetLibrary(Query(new()));
        return state;
    }

    private static DashboardLibrarySnapshot Query(DashboardLibraryQuery query) => new(query, 1, 1,
        [Row], [new(Profile, "Fixture profile")], new(Session, Row.Name, "Preparing", null, true, false));

    private static void Click(DashboardState state, uint cursor, DashboardControl control)
    {
        Point(state, DashboardInputKind.Down, cursor, control);
        Point(state, DashboardInputKind.Up, cursor, control);
    }

    private static void Point(DashboardState state, DashboardInputKind kind, uint cursor, DashboardControl control)
    {
        var rect = DashboardLayout.Bounds(control);
        state.Apply(new(kind, cursor, 7 + cursor, rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
    }
}
