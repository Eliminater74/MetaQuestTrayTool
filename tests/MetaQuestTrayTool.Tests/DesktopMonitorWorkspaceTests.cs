using System.IO;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Services.VrDesktop;

namespace MetaQuestTrayTool.Tests;

public sealed class DesktopMonitorWorkspaceTests
{
    [Fact]
    public void SeparateOneShotConfirmationIsRequiredAndCannotAuthorizeInput()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        var runtime = fixture.Join();
        var candidate = fixture.Refresh();
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.Add, candidate.Id)));
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.ConfirmMonitor, candidate.Id)));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.RequestMonitor, candidate.Id)));
        var consent = Assert.IsType<DesktopMonitorConsent>(host.Snapshot.MonitorConsent);
        Assert.Equal(candidate.Info, consent.Info);
        Assert.Empty(host.Snapshot.Panels);
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.ConfirmMonitor, consent.Id)));
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.ConfirmMonitor, consent.Id)));

        var monitor = Assert.Single(host.Snapshot.Panels);
        Assert.Equal(DesktopSourceKind.Monitor, monitor.Source);
        var capture = Assert.IsType<DesktopGrant>(monitor.Capture);
        Assert.Equal(default(DesktopWindowKey), capture.Window);
        Assert.Equal(fixture.Target, capture.Monitor);
        Assert.Null(capture.Interaction);
        host.Observe(new(runtime, [new(capture.Id, DesktopCaptureState.Viewing, 1920, 1080)]));
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.Authorize, monitor.Id)));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Hide, monitor.Id)));
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.Show, monitor.Id)));
        Assert.Null(host.Snapshot.Panels.Single().Capture);
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.RequestMonitor, monitor.Id)));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.ConfirmMonitor, host.Snapshot.MonitorConsent!.Id)));
        Assert.NotEqual(capture.Id, host.Snapshot.Panels.Single().Capture!.Id);
    }

    [Fact]
    public void OnlyTheOriginatingInterfaceAndRuntimeCanSeeOrConsumeConsent()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        var runtime = fixture.Join();
        var candidate = fixture.Refresh();
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.RequestMonitor, candidate.Id)));
        var trayConsent = host.Snapshot.MonitorConsent!;
        var headset = host.Observe(new(runtime, [], new(DesktopWorkspaceOperation.ConfirmMonitor, trayConsent.Id)));
        Assert.Null(headset.MonitorConsent);
        Assert.Empty(headset.Panels);
        Assert.Equal(trayConsent.Id, host.Snapshot.MonitorConsent!.Id);
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.CancelMonitor, trayConsent.Id)));

        headset = host.Observe(new(runtime, [], new(DesktopWorkspaceOperation.RequestMonitor, candidate.Id)));
        var headsetConsent = Assert.IsType<DesktopMonitorConsent>(headset.MonitorConsent);
        Assert.Null(host.Snapshot.MonitorConsent);
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.ConfirmMonitor, headsetConsent.Id)));
        Assert.Empty(host.Observe(new(Guid.NewGuid(), [], new(DesktopWorkspaceOperation.ConfirmMonitor, headsetConsent.Id))).Panels);
    }

    [Fact]
    public void TopologyChangeAndTimeLimitInvalidatePendingConsent()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        var runtime = fixture.Join();
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.RequestMonitor, fixture.Refresh().Id)));
        var stale = host.Snapshot.MonitorConsent!.Id;
        fixture.Target = fixture.Target with { Topology = Guid.NewGuid() };
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.ConfirmMonitor, stale)));
        Assert.Empty(host.Snapshot.Panels);
        Assert.Null(host.Snapshot.MonitorConsent);

        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.RequestMonitor, fixture.Refresh().Id)));
        var expired = host.Snapshot.MonitorConsent!.Id;
        for (var i = 0; i < 21; i++)
        {
            fixture.Now += 1000;
            host.Observe(new(runtime, []));
        }

        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.ConfirmMonitor, expired)));
        Assert.Empty(host.Snapshot.Panels);
    }

    [Fact]
    public void CompetingOrStaleCandidatesCannotBypassTheMonitorFlow()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        var runtime = fixture.Join();
        var oldCandidate = fixture.Refresh();
        var active = host.Observe(new(runtime, [], new(DesktopWorkspaceOperation.RefreshMonitors)));
        var newCandidate = Assert.Single(active.Monitors!);
        Assert.NotEqual(oldCandidate.Id, newCandidate.Id);
        active = host.Observe(new(runtime, [], new(DesktopWorkspaceOperation.RequestMonitor, oldCandidate.Id)));
        Assert.Null(active.MonitorConsent);
        Assert.Empty(active.Panels);

        active = host.Observe(new(runtime, [], new(DesktopWorkspaceOperation.RequestMonitor, newCandidate.Id)));
        var challenge = Assert.IsType<DesktopMonitorConsent>(active.MonitorConsent);
        Assert.True(active.IsValid);
        var viewer = host.Observe(new(runtime, [], new(DesktopWorkspaceOperation.ConfirmMonitor, challenge.Id)));
        Assert.True(viewer.IsValid);
        Assert.NotNull(Assert.Single(viewer.Panels).Capture?.Monitor);
        Assert.Null(viewer.MonitorConsent);
    }

    [Fact]
    public void MismatchedFrameDimensionsAndMonitorDisconnectionRevokeCapture()
    {
        using var fixture = new Fixture();
        var runtime = fixture.Join();
        var panel = fixture.StartMonitor(fixture.Refresh().Id);
        var view = fixture.Host.Observe(new(runtime,
            [new(panel.Capture!.Id, DesktopCaptureState.Viewing, 1919, 1080)]));
        Assert.Null(view.Panels[0].Capture);
        Assert.Equal(DesktopCaptureState.TopologyChanged, view.Panels[0].Report.State);

        fixture.StartMonitor(panel.Id);
        fixture.Connected = false;
        Assert.True(fixture.Host.Dispatch(new(DesktopWorkspaceOperation.RefreshMonitors)));
        var disconnected = Assert.Single(fixture.Host.Snapshot.Panels);
        Assert.Equal(DesktopCaptureState.Unavailable, disconnected.Report.State);
        Assert.Null(disconnected.Capture);
        Assert.False(fixture.Host.Dispatch(new(DesktopWorkspaceOperation.RequestMonitor, panel.Id)));
    }

    [Fact]
    public void ASlowVerificationCannotIssueAGrantAfterTheWorkspaceLeaseExpires()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        fixture.Join();
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.RequestMonitor, fixture.Refresh().Id)));
        var consent = host.Snapshot.MonitorConsent!;
        fixture.WhileVerifying = () => fixture.Now += DashboardWire.DesktopLeaseMilliseconds;
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.ConfirmMonitor, consent.Id)));
        Assert.False(host.Ready);
        Assert.Empty(host.Snapshot.Panels);
    }

    [Fact]
    public void MixedPanelsShareTheLimitAndTopologyLossReleasesOnlyTheMonitor()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        fixture.Join();
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Switch, host.Snapshot.Layouts.Single(layout => layout.Slots == 2).Id)));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.RefreshWindows)));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Add, host.Snapshot.Candidates[0].Id)));
        var window = Assert.Single(host.Snapshot.Panels);
        var monitor = fixture.StartMonitor(fixture.Refresh().Id);
        Assert.Equal(2, host.Snapshot.Panels.Length);
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.Add, host.Snapshot.Candidates[1].Id)));

        fixture.Target = fixture.Target with { Topology = Guid.NewGuid() };
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.RefreshMonitors)));
        var panels = host.Snapshot.Panels;
        Assert.Equal(window.Capture!.Id, panels.Single(panel => panel.Id == window.Id).Capture!.Id);
        var retired = panels.Single(panel => panel.Id == monitor.Id);
        Assert.Null(retired.Capture);
        Assert.Equal(DesktopCaptureState.TopologyChanged, retired.Report.State);
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.RequestMonitor, monitor.Id)));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.ConfirmMonitor, host.Snapshot.MonitorConsent!.Id)));
        Assert.NotEqual(monitor.Capture!.Id, host.Snapshot.Panels.Single(panel => panel.Id == monitor.Id).Capture!.Id);
    }

    [Fact]
    public void DuplicatingOrRestoringALayoutNeverGrantsCaptureOrSubstitutesASameNameDisplay()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        fixture.Join();
        var candidate = fixture.Refresh();
        var monitor = fixture.StartMonitor(candidate.Id);
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Place, monitor.Id, Placement: new(45, 30, 190))));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Quality, monitor.Id, (int)DesktopQuality.High)));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Save)));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Duplicate, host.Snapshot.Layout, Name: "Monitor copy")));

        var dormant = Assert.Single(host.Snapshot.Panels);
        Assert.Null(dormant.Capture);
        Assert.Equal(45, dormant.Placement.X);
        Assert.Equal(DesktopQuality.High, dormant.Quality);
        var json = File.ReadAllText(fixture.Path);
        Assert.DoesNotContain(fixture.Target.Handle.ToString(), json);
        Assert.DoesNotContain(fixture.Target.Topology.ToString(), json);
        Assert.DoesNotContain(monitor.Capture!.Id.ToString(), json);

        fixture.Target = fixture.Target with { Identity = Guid.NewGuid(), Handle = 6666 };
        var restored = fixture.NewHost();
        var missing = Assert.Single(restored.Snapshot.Panels);
        Assert.Equal(DesktopSourceKind.Monitor, missing.Source);
        Assert.Equal(DesktopCaptureState.Unavailable, missing.Report.State);
        Assert.Equal(candidate.Info.Name, missing.Title);
        Assert.Null(missing.Capture);
        fixture.Join(restored);
        Assert.False(restored.Dispatch(new(DesktopWorkspaceOperation.RequestMonitor, missing.Id)));
        Assert.Null(restored.Snapshot.MonitorConsent);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly DesktopMonitorInfo _info = new("Secondary fixture", -1920, 10, 1920, 1080, 60000, 0, 125, false);
        public DesktopMonitorKey Target { get; set; } = new(876543219, Guid.NewGuid(), Guid.NewGuid(), -1920, 10, 1920, 1080, 0);
        public bool Connected { get; set; } = true;
        public Action? WhileVerifying { get; set; }
        public long Now { get; set; } = 100;
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vr-monitor-{Guid.NewGuid():N}.json");
        public DesktopWorkspaceHost Host { get; }

        public Fixture() => Host = NewHost();

        public DesktopWorkspaceHost NewHost() => new(() => Now,
            () => [
                new(new(87654, 431, 55, 11), "Generated", "Window one", DesktopCaptureState.Waiting),
                new(new(87655, 432, 56, 12), "Generated", "Window two", DesktopCaptureState.Waiting)
            ], _ => DesktopCaptureState.Waiting, Path, () => Connected ? [(Target, _info, true)] : [], Verify);

        private DesktopCaptureState Verify(DesktopMonitorKey key)
        {
            WhileVerifying?.Invoke();
            return Connected && key == Target ? DesktopCaptureState.Waiting : DesktopCaptureState.TopologyChanged;
        }

        public Guid Join(DesktopWorkspaceHost? host = null)
        {
            var runtime = Guid.NewGuid();
            (host ?? Host).Observe(new(runtime, []));
            return runtime;
        }

        public DesktopMonitorCandidate Refresh()
        {
            Assert.True(Host.Dispatch(new(DesktopWorkspaceOperation.RefreshMonitors)));
            return Assert.Single(Host.Snapshot.Monitors!);
        }

        public DesktopWorkspacePanel StartMonitor(Guid candidate)
        {
            Assert.True(Host.Dispatch(new(DesktopWorkspaceOperation.RequestMonitor, candidate)));
            Assert.True(Host.Dispatch(new(DesktopWorkspaceOperation.ConfirmMonitor, Host.Snapshot.MonitorConsent!.Id)));
            return Host.Snapshot.Panels.Single(panel => panel.Source == DesktopSourceKind.Monitor);
        }

        public void Dispose() => File.Delete(Path);
    }
}
