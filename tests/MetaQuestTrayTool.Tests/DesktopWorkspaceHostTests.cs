using System.IO;
using System.Text;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Services.VrDesktop;

namespace MetaQuestTrayTool.Tests;

public sealed class DesktopWorkspaceHostTests
{
    [Fact]
    public void FourPanelsAreIndependentAndLimited()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        var lease = fixture.Begin();
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Switch,
            host.Snapshot.Layouts.Single(layout => layout.Slots == 4).Id)));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.RefreshWindows)));
        foreach (var candidate in host.Snapshot.Candidates)
            Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Add, candidate.Id)));

        var four = host.Snapshot.Panels;
        Assert.Equal(4, four.Length);
        Assert.Equal(4, four.Select(panel => panel.Id).Distinct().Count());
        Assert.Equal(4, four.Select(panel => panel.Capture!.Id).Distinct().Count());
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.Add, host.Snapshot.Candidates[0].Id)));
        var closed = four[1];
        var reply = host.Observe(new(lease, [new(closed.Capture!.Id, DesktopCaptureState.Closed)]));
        Assert.Null(reply.Panels.Single(panel => panel.Id == closed.Id).Capture);
        Assert.Equal(3, reply.Panels.Count(panel => panel.Capture is not null));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Close, closed.Id)));
        Assert.Equal(3, host.Snapshot.Panels.Length);
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Options,
            Options: new DesktopWorkspaceOptions(2))));
        Assert.Equal(2, host.Snapshot.Panels.Length);
    }

    [Fact]
    public void OnePanelOwnsInteractionAndOnlyLocalConsentCanAuthorize()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        var lease = fixture.Begin();
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Switch,
            host.Snapshot.Layouts.Single(layout => layout.Slots == 2).Id)));
        var first = fixture.Start(0);
        var second = fixture.Start(1);
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Select, first.Id)));
        host.Observe(new(lease, [Viewing(first), Viewing(second)]));
        var unauthorized = host.Observe(new(lease, [],
            new(DesktopWorkspaceOperation.Authorize, first.Id)));
        Assert.All(unauthorized.Panels, panel => Assert.Null(panel.Capture!.Interaction));

        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Authorize, first.Id)));
        Assert.NotNull(host.Snapshot.Panels.Single(panel => panel.Id == first.Id).Capture!.Interaction);
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Select, second.Id)));
        Assert.All(host.Snapshot.Panels, panel => Assert.Null(panel.Capture!.Interaction));
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.Authorize, first.Id)));
    }

    [Fact]
    public void ShowAndRuntimeReplacementRequireFreshValidatedGrants()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        var original = fixture.Begin();
        var first = fixture.Start(0);
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Hide, first.Id)));
        Assert.Null(host.Snapshot.Panels[0].Capture);
        fixture.CaptureEligibility = DesktopCaptureState.Restricted;
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.Show, first.Id)));
        fixture.CaptureEligibility = DesktopCaptureState.Waiting;
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Show, first.Id)));
        var next = host.Snapshot.Panels[0].Capture!;
        Assert.NotEqual(first.Capture!.Id, next.Id);
        host.Observe(new(original, [new(first.Capture.Id, DesktopCaptureState.Closed)]));
        Assert.Equal(next.Id, host.Snapshot.Panels[0].Capture!.Id);

        var restarted = host.Observe(new(Guid.NewGuid(), []));
        Assert.Null(restarted.Panels[0].Capture);
        Assert.False(restarted.Panels[0].Visible);
        host.Leave();
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.Show, first.Id)));
    }

    [Fact]
    public void SavedLayoutRestoresOnlyPresentationPreferences()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        fixture.Begin();
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Create, Value: 2, Name: "Session layout")));
        var panel = fixture.Start(0);
        var pose = new DesktopPlacement(25, 15, 120, 70, 45, 5, 0);
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Place, panel.Id, Placement: pose)));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Quality, panel.Id, (int)DesktopQuality.High)));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Options,
            Options: new(2, DesktopWorkspacePreset.Productivity, false))));
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Save)));
        var json = File.ReadAllText(fixture.Storage);
        Assert.DoesNotContain("Private test title", json);
        Assert.DoesNotContain(panel.Capture!.Id.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(panel.Capture.Window.Handle.ToString(), json, StringComparison.Ordinal);

        var restored = fixture.NewHost();
        Assert.Empty(restored.Snapshot.Panels);
        Assert.Equal(DesktopWorkspacePreset.Productivity, restored.Snapshot.Options.Preset);
        Assert.Equal("Session layout", restored.Snapshot.Layouts.Single(row => row.Id == restored.Snapshot.Layout).Name);
        fixture.Begin(restored);
        var replacement = fixture.Start(1, restored);
        Assert.Equal(pose, replacement.Placement);
        Assert.Equal(DesktopQuality.High, replacement.Quality);
        Assert.Null(replacement.Capture!.Interaction);
    }

    [Fact]
    public void InvalidOrOversizedSettingsFallBackToSafePresets()
    {
        using var fixture = new Fixture();
        File.WriteAllText(fixture.Storage, "{\"Version\":1,\"Active\":\"00000000-0000-0000-0000-000000000000\",\"Layouts\":null}");
        var state = fixture.Host.Snapshot;
        Assert.Equal(new[] { 1, 2, 3, 4 }, state.Layouts.Select(row => row.Slots));
        Assert.Empty(state.Panels);
        Assert.False(fixture.Host.Dispatch(new(DesktopWorkspaceOperation.Options, Options: new(8))));
        Assert.False(fixture.Host.Dispatch(new(DesktopWorkspaceOperation.Create, Value: 5, Name: "Bad")));

        File.WriteAllText(fixture.Storage, new string('x', 70_000));
        Assert.Equal(4, fixture.NewHost().Snapshot.Layouts.Length);
    }

    [Fact]
    public void CandidatePagesAreBoundedAndLeaseExpirySuspendsEverything()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        fixture.Begin();
        var panel = fixture.Start(0);
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.NextWindows)));
        Assert.Equal(1, host.Snapshot.CandidatePage);
        Assert.True(host.Snapshot.Candidates.Length <= 4);
        fixture.Clock += DashboardWire.DesktopLeaseMilliseconds;
        Assert.False(host.Ready);
        Assert.Null(host.Snapshot.Panels[0].Capture);
        Assert.Equal(DesktopCaptureState.Disconnected, host.Snapshot.Panels[0].Report.State);
        Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.Show, panel.Id)));
    }

    [Fact]
    public void ResourcePressureFromCurrentVisitClearsWhenRuntimeChanges()
    {
        using var fixture = new Fixture();
        var lease = fixture.Begin();
        Assert.True(fixture.Host.Observe(new(lease, [], Pressure: true)).Pressure);
        Assert.False(fixture.Host.Observe(new(Guid.NewGuid(), [])).Pressure);
    }

    [Fact]
    public void ReloadingTheActiveLayoutDropsLiveGrantsAndRestoresSavedPlacement()
    {
        using var fixture = new Fixture();
        var host = fixture.Host;
        fixture.Begin();
        var panel = fixture.Start(0);
        var original = panel.Placement;
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Place, panel.Id,
            Placement: original with { X = original.X + 15 })));
        Assert.NotEqual(original, host.Snapshot.Panels[0].Placement);
        Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Switch, host.Snapshot.Layout)));
        Assert.Empty(host.Snapshot.Panels);
        Assert.Equal(original, fixture.Start(0).Placement);
    }

    [Fact]
    public void FailedWorkspaceWriteDoesNotChangeSelectedLayoutOrPanels()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"blocked-workspace-{Guid.NewGuid():N}.json");
        Directory.CreateDirectory(folder);
        try
        {
            var window = new DesktopWindow(new(1234567, 41, 51, 99), "Fixture", "Fixture", DesktopCaptureState.Waiting);
            var host = new DesktopWorkspaceHost(() => 5, () => [window], _ => DesktopCaptureState.Waiting, folder);
            host.Observe(new(Guid.NewGuid(), []));
            Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.RefreshWindows)));
            Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Add, host.Snapshot.Candidates[0].Id)));
            var before = host.Snapshot;
            var dual = before.Layouts.Single(layout => layout.Slots == 2);

            Assert.False(host.Dispatch(new(DesktopWorkspaceOperation.Switch, dual.Id)));
            var after = host.Snapshot;
            Assert.Equal(before.Layout, after.Layout);
            Assert.Equal(before.Panels[0], after.Panels[0]);
            Assert.Contains("could not be saved", after.Notice);
        }
        finally { Directory.Delete(folder); }
    }

    [Fact]
    public void LargestWorkspaceReplyFitsAuthenticatedPipeLimitWithEscapedUnicode()
    {
        var app = new string('界', 48);
        var title = new string('界', 96);
        var layouts = Enumerable.Range(0, 16).Select(_ => new DesktopWorkspaceLayout(Guid.NewGuid(), new string('界', 32), 4)).ToArray();
        var candidates = Enumerable.Range(0, 4).Select(_ => new DesktopWorkspaceCandidate(Guid.NewGuid(), app, title, true)).ToArray();
        var panels = Enumerable.Range(0, 4).Select(index =>
        {
            var grant = new DesktopGrant(Guid.NewGuid(), new(long.MaxValue - index, int.MaxValue, uint.MaxValue, long.MaxValue),
                DesktopQuality.High, index == 0 ? Guid.NewGuid() : null);
            return new DesktopWorkspacePanel(Guid.NewGuid(), app, title, true, DesktopQuality.High,
                new(-350, -150, 500, 220, 160, -90, -55, DesktopPlacementMode.Standing), grant,
                new(grant.Id, DesktopCaptureState.Viewing, 4096, 2160, 300, 192));
        }).ToArray();
        var state = new DesktopWorkspaceSnapshot(layouts[0].Id, panels[0].Id, new(), layouts, candidates, panels, 31, 32, new string('界', 140));
        Assert.True(state.IsValid);
        var reply = DashboardWire.WriteReply(new(Workspace: state));
        Assert.InRange(Encoding.UTF8.GetByteCount(reply) + 1, 1, Overlay.OverlayPipeClient.MaxReplyBytes);
        Assert.NotNull(DashboardWire.ReadReply(reply)?.Workspace);
    }

    private static DesktopReport Viewing(DesktopWorkspacePanel panel) =>
        new(panel.Capture!.Id, DesktopCaptureState.Viewing, 640, 480, 120, 8);

    private sealed class Fixture : IDisposable
    {
        private readonly DesktopWindow[] _windows = Enumerable.Range(0, 6).Select(index => new DesktopWindow(
            new(1234567 + index, 41, 51, 99), "Fixture", $"Private test title {index}", DesktopCaptureState.Waiting)).ToArray();
        public long Clock { get; set; } = 5;
        public DesktopCaptureState CaptureEligibility { get; set; } = DesktopCaptureState.Waiting;
        public string Storage { get; } = Path.Combine(Path.GetTempPath(), $"desktop-workspace-{Guid.NewGuid():N}.json");
        public DesktopWorkspaceHost Host { get; }

        public Fixture() => Host = NewHost();
        public DesktopWorkspaceHost NewHost() => new(() => Clock, () => _windows, _ => CaptureEligibility, Storage);

        public Guid Begin(DesktopWorkspaceHost? host = null)
        {
            host ??= Host;
            var runtime = Guid.NewGuid();
            host.Observe(new(runtime, []));
            Assert.True(host.Ready);
            return runtime;
        }

        public DesktopWorkspacePanel Start(int candidate, DesktopWorkspaceHost? host = null)
        {
            host ??= Host;
            Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.RefreshWindows)));
            Assert.True(host.Dispatch(new(DesktopWorkspaceOperation.Add, host.Snapshot.Candidates[candidate].Id)));
            return host.Snapshot.Panels.Single(panel => panel.Id == host.Snapshot.Selected);
        }

        public void Dispose() => File.Delete(Storage);
    }
}
