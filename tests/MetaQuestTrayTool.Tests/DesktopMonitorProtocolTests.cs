using System.Text;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Overlay;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

public sealed class DesktopMonitorProtocolTests
{
    private static readonly DesktopMonitorInfo Info = new("Generated monitor", -1440, -100, 1440, 2560, 59940, 90, 125, false);
    private static readonly DesktopMonitorKey Monitor = new(13, Guid.NewGuid(), Guid.NewGuid(), -1440, -100, 1440, 2560, 90);

    [Fact]
    public void AMonitorGrantCannotCarryAppIdentityOrInteractionAuthority()
    {
        var grant = new DesktopGrant(Guid.NewGuid(), default, DesktopQuality.High, Monitor: Monitor);
        Assert.True(grant.IsValid);
        Assert.False((grant with { Interaction = Guid.NewGuid() }).IsValid);
        Assert.False((grant with { Window = new(1, 2, 3, 4) }).IsValid);
        Assert.False((grant with { Monitor = Monitor with { Rotation = 10 } }).IsValid);
        Assert.False((grant with { Monitor = Monitor with { Topology = Guid.Empty } }).IsValid);
    }

    [Fact]
    public void MonitorConsentIsTypedAndAlwaysRequiresExistingAuthentication()
    {
        var request = new DesktopWorkspaceRequest(Guid.NewGuid(), [], new(DesktopWorkspaceOperation.ConfirmMonitor, Guid.NewGuid()));
        var line = DashboardWire.WriteWorkspaceRequest(request);
        Assert.Equal(request.Command, DashboardWire.ReadWorkspaceRequest(line)!.Command);
        Assert.Equal("ERR auth rejected", OverlayCommands.Handle("auth wrong " + line, expectedToken: "right"));
        Assert.False(new DesktopWorkspaceCommand(DesktopWorkspaceOperation.ConfirmMonitor).IsValid);
        Assert.False(new DesktopWorkspaceCommand(DesktopWorkspaceOperation.ConfirmMonitor, Guid.NewGuid(), Name: "Display 1").IsValid);
        Assert.False((request with { Command = new(DesktopWorkspaceOperation.Duplicate, Guid.NewGuid(), Name: "Copy") }).IsValid);
    }

    [Fact]
    public void MixedReplyRetainsNegativePortraitCoordinatesAndRejectsMismatchedGrants()
    {
        var layout = new DesktopWorkspaceLayout(Guid.NewGuid(), "Generated", 2);
        var window = new DesktopGrant(Guid.NewGuid(), new(1, 2, 3, 4), DesktopQuality.Low);
        var monitor = new DesktopGrant(Guid.NewGuid(), default, DesktopQuality.High, Monitor: Monitor);
        var panel = new DesktopWorkspacePanel(Guid.NewGuid(), "Monitor", "Generated", true, monitor.Quality, new(),
            monitor, new(monitor.Id, DesktopCaptureState.Viewing, 1440, 2560), Info, DesktopSourceKind.Monitor);
        var app = new DesktopWorkspacePanel(Guid.NewGuid(), "App", "Generated window", true, window.Quality, new(),
            window, new(window.Id, DesktopCaptureState.Viewing, 1920, 1080));
        var snapshot = new DesktopWorkspaceSnapshot(layout.Id, panel.Id, new(), [layout], [], [panel, app],
            Monitors: [new(Guid.NewGuid(), Info, true)], MonitorPages: 1, MonitorConsent: new(Guid.NewGuid(), Info));
        var reply = DashboardWire.WriteReply(new(Workspace: snapshot));
        Assert.True(Encoding.UTF8.GetByteCount(reply) < OverlayPipeClient.MaxReplyBytes);
        var result = Assert.IsType<DesktopWorkspaceSnapshot>(DashboardWire.ReadReply(reply)?.Workspace);
        Assert.Equal(Monitor, result.Panels[0].Capture!.Monitor);
        Assert.Equal(Info, result.Monitors![0].Info);
        Assert.False((snapshot with { Panels = [panel with { Source = DesktopSourceKind.Application }, app] }).IsValid);
        Assert.False((snapshot with { Panels = [panel with { Monitor = Info with { X = 100 } }, app] }).IsValid);
    }

    [Fact]
    public void HeadsetAddAndConfirmAreSeparateActions()
    {
        var layout = new DesktopWorkspaceLayout(Guid.NewGuid(), "Generated", 2);
        var option = new DesktopMonitorCandidate(Guid.NewGuid(), Info, true);
        var view = new DashboardWorkspaceState();
        var start = new DesktopWorkspaceSnapshot(layout.Id, null, new(), [layout], [], [],
            Monitors: [option], MonitorPages: 1);
        view.Set(start, out _);
        Assert.True(view.Activate(DashboardControl.WsMonitors, false));
        Assert.True(view.Activate(DashboardControl.WsRow1, false));
        Assert.Equal(new DesktopWorkspaceCommand(DesktopWorkspaceOperation.RequestMonitor, option.Id), view.TakeCommand());
        Assert.Null(view.MonitorPrompt);
        var consent = new DesktopMonitorConsent(Guid.NewGuid(), Info);
        view.Set(start with { MonitorConsent = consent }, out var changed);
        Assert.True(changed);
        Assert.Null(view.Label(DashboardControl.WsRow1));
        Assert.Equal("VIEW MONITOR", view.Label(DashboardControl.WsBottomRight));
        Assert.True(view.Activate(DashboardControl.WsBottomRight, false));
        Assert.Equal(new DesktopWorkspaceCommand(DesktopWorkspaceOperation.ConfirmMonitor, consent.Id), view.TakeCommand());
        Assert.Null(view.MonitorPrompt);
    }

    [Fact]
    public void ClosingAllQueuesAheadOfAnyFurtherCaptureWhileConfirmationIsInFlight()
    {
        var runtime = Guid.NewGuid();
        var layout = new DesktopWorkspaceLayout(Guid.NewGuid(), "Generated", 4);
        var reply = DashboardWire.WriteReply(new(Workspace: new(layout.Id, null, new(), [layout], [], [])));
        using var confirmationEntered = new ManualResetEventSlim();
        using var confirmationReleased = new ManualResetEventSlim();
        using var closeReceived = new ManualResetEventSlim();
        using var pump = new DashboardPipePump((line, token) =>
        {
            DashboardWire.TryReadStatusScene(line, out var status, out _, out _);
            if (DashboardWire.ReadWorkspaceRequest(status)?.Command is { } command)
            {
                if (command.Operation == DesktopWorkspaceOperation.ConfirmMonitor)
                {
                    confirmationEntered.Set();
                    confirmationReleased.Wait(token);
                }
                if (command.Operation == DesktopWorkspaceOperation.CloseAll)
                    closeReceived.Set();
            }
            return new(OverlayPipeOutcome.Ok, reply, "");
        });
        pump.SetDemand(DashboardDemand.Desktop, workspace: new(runtime, []));
        Assert.True(SpinWait.SpinUntil(() => pump.CurrentWorkspace is not null, TimeSpan.FromSeconds(4)));
        Assert.True(pump.QueueWorkspaceCommand(new(DesktopWorkspaceOperation.ConfirmMonitor, Guid.NewGuid())));
        try
        {
            Assert.True(confirmationEntered.Wait(TimeSpan.FromSeconds(4)));
            Assert.True(pump.QueueWorkspaceCommand(new(DesktopWorkspaceOperation.CloseAll)));
            Assert.False(pump.QueueWorkspaceCommand(new(DesktopWorkspaceOperation.RequestMonitor, Guid.NewGuid())));
        }
        finally { confirmationReleased.Set(); }
        Assert.True(closeReceived.Wait(TimeSpan.FromSeconds(4)));
    }

    [Fact]
    public void LargeMonitorSourcesStaySeparateFromLegacyWindowLimits()
    {
        Assert.True(DesktopReport.FitsSource(7680, 4320));
        Assert.True(DesktopReport.FitsSource(1440, 5120));
        Assert.False(DesktopReport.FitsSource(8192, 8192));
        Assert.False(DesktopReport.FitsWindowSource(5120, 1440));
        Assert.True(new DesktopReport(Guid.NewGuid(), DesktopCaptureState.Viewing, 7680, 4320, 90, 383).IsValid);
    }

    [Fact]
    public void ImmediateStopBlocksUnopenedAndInflightMonitorGrants()
    {
        var layout = new DesktopWorkspaceLayout(Guid.NewGuid(), "Generated", 4);
        var id = Guid.NewGuid();
        var grant = new DesktopGrant(Guid.NewGuid(), default, DesktopQuality.Balanced, Monitor: Monitor);
        var panel = new DesktopWorkspacePanel(id, "Monitor", "Generated", true, grant.Quality, new(), grant,
            new(grant.Id, DesktopCaptureState.Starting), Info, DesktopSourceKind.Monitor);
        var empty = new DesktopWorkspaceSnapshot(layout.Id, null, new(), [layout], [], []);
        var incoming = empty with { Panels = [panel], Selected = id };
        var fence = new WorkspaceStopFence();
        fence.Stop(new(DesktopWorkspaceOperation.Hide, id), incoming, 100);
        Assert.Null(fence.Filter(incoming, null)!.Panels[0].Capture);
        var restarted = incoming with { Panels = [panel with { Capture = grant with { Id = Guid.NewGuid() } }] };
        Assert.NotNull(fence.Filter(restarted, null)!.Panels[0].Capture);

        fence.Stop(new(DesktopWorkspaceOperation.CloseAll), empty, 150);
        Assert.Empty(fence.Filter(empty, null, 150)!.Panels);
        Assert.Null(fence.Filter(incoming, DesktopWorkspaceOperation.CloseAll, 150)!.Panels[0].Capture);
        Assert.NotNull(fence.Filter(restarted, DesktopWorkspaceOperation.CloseAll, 151)!.Panels[0].Capture);
    }

    [Fact]
    public void MixedWorkspaceReplyStaysBoundedWithWorstCaseLocalizedNames()
    {
        var layouts = Enumerable.Range(0, 16).Select(i => new DesktopWorkspaceLayout(Guid.NewGuid(),
            new string((char)(0x7100 + i), 32), 4)).ToArray();
        var metadata = Info with { Name = new string('顯', 48) };
        var monitors = Enumerable.Range(0, 4).Select(_ => new DesktopMonitorCandidate(Guid.NewGuid(), metadata, true)).ToArray();
        var windows = Enumerable.Range(0, 4).Select(_ => new DesktopWorkspaceCandidate(Guid.NewGuid(),
            new string('應', 48), new string('窗', 96), true)).ToArray();
        var panels = Enumerable.Range(0, 4).Select(i =>
        {
            var grant = new DesktopGrant(Guid.NewGuid(), default, DesktopQuality.High, Monitor: Monitor with
            {
                Handle = i + 1, Identity = Guid.NewGuid()
            });
            return new DesktopWorkspacePanel(Guid.NewGuid(), "Monitor", new string('顯', 96), true, grant.Quality,
                new(), grant, new(grant.Id, DesktopCaptureState.Starting), metadata, DesktopSourceKind.Monitor);
        }).ToArray();
        var snapshot = new DesktopWorkspaceSnapshot(layouts[0].Id, panels[0].Id, new(), layouts, windows, panels,
            CandidatePages: 1, Notice: new string('資', 140), Monitors: monitors, MonitorPages: 1,
            MonitorConsent: new(Guid.NewGuid(), metadata));
        Assert.True(snapshot.IsValid);
        Assert.InRange(Encoding.UTF8.GetByteCount(DashboardWire.WriteReply(new(Workspace: snapshot))) + 1,
            1, OverlayPipeClient.MaxReplyBytes);
    }
}
