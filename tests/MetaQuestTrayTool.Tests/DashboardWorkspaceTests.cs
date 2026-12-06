using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Overlay;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

public sealed class DashboardWorkspaceTests
{
    [Fact]
    public void FourReportsAndPlacementRoundTripWithinAuthenticatedLineLimit()
    {
        var reports = Enumerable.Range(0, 4).Select(_ =>
            new DesktopReport(Guid.NewGuid(), DesktopCaptureState.Viewing, 4096, 2160, 300, 128)).ToArray();
        var runtime = Guid.NewGuid();
        var request = new DesktopWorkspaceRequest(runtime, reports,
            new(DesktopWorkspaceOperation.Place, Guid.NewGuid(), Placement: new(-350, 250, 500, 220, 160, -90, 55, DesktopPlacementMode.Standing)));
        var wire = DashboardWire.WriteWorkspaceRequest(request);
        var authenticated = "auth " + OverlayCommands.CreateToken() + " " + DashboardWire.WriteStatusScene(wire, null, DashboardSteamSceneState.Offline);
        Assert.InRange(authenticated.Length, 1, OverlayCommands.MaxLineLength);
        var decoded = Assert.IsType<DesktopWorkspaceRequest>(DashboardWire.ReadWorkspaceRequest(wire));
        Assert.Equal(request.Runtime, decoded.Runtime);
        Assert.Equal(request.Reports, decoded.Reports);
        Assert.Equal(request.Command, decoded.Command);
        Assert.Null(DashboardWire.ReadWorkspaceRequest(wire + " extra"));
        Assert.Null(DashboardWire.ReadWorkspaceRequest(wire.Replace("4096", "9000", StringComparison.Ordinal)));
        Assert.Equal("ERR auth rejected", OverlayCommands.Handle(authenticated, expectedToken: "different"));
    }

    [Fact]
    public void WorkspaceSerializationRefusesRemoteAuthorityAndInvalidPlacement()
    {
        var runtime = Guid.NewGuid();
        var id = Guid.NewGuid();
        Assert.False(new DesktopWorkspaceRequest(runtime, [], new(DesktopWorkspaceOperation.Authorize, id)).IsValid);
        Assert.False(new DesktopWorkspaceRequest(runtime, [], new(DesktopWorkspaceOperation.ViewOnly, id)).IsValid);
        Assert.False(new DesktopWorkspaceRequest(runtime, [], new(DesktopWorkspaceOperation.Place, id, Placement: new(351))).IsValid);
        Assert.False(new DesktopWorkspaceRequest(runtime, [], new(DesktopWorkspaceOperation.Options, Options: new(5))).IsValid);
        Assert.False(new DesktopWorkspaceRequest(runtime, [], new(DesktopWorkspaceOperation.Add, id, Name: "private")).IsValid);
        var options = new DesktopWorkspaceRequest(runtime, [], new(DesktopWorkspaceOperation.Options,
            Options: new DesktopWorkspaceOptions(Adaptive: false)), Pressure: true);
        var decoded = DashboardWire.ReadWorkspaceRequest(DashboardWire.WriteWorkspaceRequest(options));
        Assert.Equal(options.Command, decoded!.Command);
        Assert.True(decoded.Pressure);
    }

    [Fact]
    public void DashboardControlsUseCurrentWorkspaceIdsAndForgetCommandsOnNavigation()
    {
        var screen = new DashboardState();
        screen.Workspace.Enabled = true;
        screen.SetActive(true);
        Click(DashboardControl.Desktop);
        var layout = new DesktopWorkspaceLayout(Guid.NewGuid(), "Test", 4);
        var app = new DesktopWorkspaceCandidate(Guid.NewGuid(), "Test app", "Disposable", true);
        screen.SetWorkspace(new(layout.Id, null, new(), [layout], [app], [], 0, 1));
        Click(DashboardControl.WsWindows);
        Click(DashboardControl.WsRow1);
        Assert.Equal(new DesktopWorkspaceCommand(DesktopWorkspaceOperation.Add, app.Id), screen.Workspace.TakeCommand());
        Click(DashboardControl.WsRow1);
        Click(DashboardControl.Home);
        Assert.Null(screen.Workspace.TakeCommand());
        Assert.Equal(WorkspaceScreen.Panels, screen.Workspace.Screen);

        void Click(DashboardControl control)
        {
            var box = control == DashboardControl.Home || control == DashboardControl.Desktop
                ? DashboardLayout.Bounds(control) : DashboardWorkspaceState.Bounds(control);
            screen.Apply(new(DashboardInputKind.Down, 0, 1, box.X + 2, box.Y + 2));
            screen.Apply(new(DashboardInputKind.Up, 0, 1, box.X + 2, box.Y + 2));
        }
    }

    [Fact]
    public void APressedHideControlCannotBecomeShowWhenTheTrayHidesThePanel()
    {
        var state = new DashboardState();
        state.Workspace.Enabled = true;
        state.SetActive(true);
        var desktop = DashboardLayout.Bounds(DashboardControl.Desktop);
        state.Apply(new(DashboardInputKind.Down, 0, 1, desktop.X + 2, desktop.Y + 2));
        state.Apply(new(DashboardInputKind.Up, 0, 1, desktop.X + 2, desktop.Y + 2));
        var layout = new DesktopWorkspaceLayout(Guid.NewGuid(), "Test", 1);
        var grant = new DesktopGrant(Guid.NewGuid(), new(5, 10, 20, 50), DesktopQuality.Low);
        var panel = new DesktopWorkspacePanel(Guid.NewGuid(), "Test", "Disposable", true, DesktopQuality.Low, new(),
            grant, new(grant.Id, DesktopCaptureState.Viewing, 800, 600));
        var snapshot = new DesktopWorkspaceSnapshot(layout.Id, panel.Id, new(), [layout], [], [panel]);
        state.SetWorkspace(snapshot);
        var toggle = DashboardWorkspaceState.Bounds(DashboardControl.WsLeft);
        state.Apply(new(DashboardInputKind.Down, 0, 1, toggle.X + 2, toggle.Y + 2));
        state.SetWorkspace(snapshot with { Panels = [panel with { Visible = false, Capture = null,
            Report = new(grant.Id, DesktopCaptureState.Stopped) }] });
        state.Apply(new(DashboardInputKind.Up, 0, 1, toggle.X + 2, toggle.Y + 2));
        Assert.Null(state.Workspace.TakeCommand());
    }

    [Fact]
    public void UnchangedWorkspaceUpdatesAllocateNothingOnTheRenderThread()
    {
        var workspace = new DashboardWorkspaceState();
        var layout = new DesktopWorkspaceLayout(Guid.NewGuid(), "Test", 1);
        var model = new DesktopWorkspaceSnapshot(layout.Id, null, new(), [layout], [], []);
        workspace.Set(model, out _);
        workspace.Set(model, out _);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10000; i++)
            _ = workspace.Set(model, out _);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
