using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Overlay;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.VrDesktop;
using DesktopGeometry = MetaQuestTrayTool.Services.VrDesktop.DesktopGeometry;
using DesktopRect = MetaQuestTrayTool.Services.VrDesktop.DesktopRect;
using DesktopPoint = MetaQuestTrayTool.Services.VrDesktop.DesktopPoint;
using WindowCatalog = MetaQuestTrayTool.Services.VrDesktop.DesktopWindowCatalog;
using System.Security.Principal;

namespace MetaQuestTrayTool.Tests;

public sealed class VrDesktopTests
{
    private static readonly DesktopWindowKey Window = new(0x1234, 20, 21, 100);

    [Fact]
    public void TrayGrantRequiresExplicitStartAndVisibleFreshRuntime()
    {
        var now = 1L;
        var host = new DesktopViewingHost(() => now);
        var runtime = Guid.NewGuid();

        Assert.False(host.Start(Window, DesktopQuality.Balanced));
        Assert.Null(host.Observe(new(runtime, default)));
        Assert.True(host.Start(Window, DesktopQuality.Balanced));
        var grant = Assert.IsType<DesktopGrant>(host.Observe(new(runtime, default)));
        Assert.Equal(Window, grant.Window);

        now += DesktopViewingHost.LeaseMilliseconds + 1;
        Assert.Null(host.Observe(new(runtime, default)));
        Assert.Equal(DesktopCaptureState.Disconnected, host.Status.State);
        Assert.False(host.Start(default, DesktopQuality.Balanced));
    }

    [Fact]
    public void StaleRuntimeAndStaleStopCannotActOnNewGrant()
    {
        var host = new DesktopViewingHost(() => 0);
        var first = Guid.NewGuid();
        var next = Guid.NewGuid();
        host.Observe(new(first, default));
        Assert.True(host.Start(Window, DesktopQuality.Low));
        var oldGrant = host.Observe(new(first, default))!;
        Assert.Null(host.Observe(new(next, default)));
        Assert.True(host.Start(Window, DesktopQuality.High));
        var grant = host.Observe(new(next, new(oldGrant.Id, DesktopCaptureState.Stopped)))!;
        Assert.Equal(DesktopQuality.High, grant.Quality);
        host.Leave();
        Assert.Null(host.Observe(new(next, default)));
    }

    [Fact]
    public void MetadataIsBoundedAndOnlyAcceptedAfterAuthentication()
    {
        var runtime = Guid.NewGuid();
        var request = new DesktopRequest(runtime, new(Guid.NewGuid(), DesktopCaptureState.Viewing, 1280, 720, 200, 4));
        var line = DashboardWire.WriteDesktopRequest(request);
        Assert.Equal(request, DashboardWire.ReadDesktopRequest(line));
        Assert.Null(DashboardWire.ReadDesktopRequest(line + " bogus"));
        Assert.Null(DashboardWire.ReadDesktopRequest(line.Replace("1280", "50000", StringComparison.Ordinal)));
        Assert.Null(DashboardWire.ReadDesktopRequest(line.Replace(" 200 ", " -1 ", StringComparison.Ordinal)));
        Assert.Equal("ERR auth rejected", OverlayCommands.Handle("auth wrong " + line, expectedToken: "correct"));
    }

    [Fact]
    public void OnlyAuthenticatedVisibleDesktopHeartbeatsCanReadAHostGrant()
    {
        var host = new DesktopViewingHost(() => 0);
        var runtime = Guid.NewGuid();
        var request = DashboardWire.WriteDesktopRequest(new(runtime, default));
        string Send(string command) => OverlayCommands.Handle("auth correct " + command, expectedToken: "correct",
            dashboard: _ => new(), desktop: host);

        Assert.Null(DashboardWire.ReadReply(Send(request))!.Desktop);
        Assert.True(host.Start(Window, DesktopQuality.Low));
        Assert.Equal(Window, DashboardWire.ReadReply(Send(request))!.Desktop!.Window);
        Assert.Null(DashboardWire.ReadReply(Send(DashboardWire.WriteRequest(DashboardDemand.Home)))!.Desktop);
        Assert.Null(DashboardWire.ReadReply(Send(request))!.Desktop);
        Assert.Equal("ERR unsupported command", Send("desktop input click 100 300"));
        var malformed = DashboardWire.WriteReply(new(Desktop: new(Guid.Empty, Window, DesktopQuality.Low)));
        Assert.Null(DashboardWire.ReadReply(malformed));
    }

    [Fact]
    public void TargetPolicyDeniesCredentialSystemAndForeignProcessIdentities()
    {
        var user = new SecurityIdentifier("S-1-5-21-1-2-3-1001");
        var self = new BridgeTokenIdentity { User = user, SessionId = 1, Elevated = false, IntegrityRid = IntegrityLevels.Medium };
        Assert.True(WindowCatalog.IsEligibleProcess(self, self, "browser.exe"));
        Assert.False(WindowCatalog.IsEligibleProcess(self, self, "CredentialUIBroker.exe"));
        Assert.False(WindowCatalog.IsEligibleProcess(self, self, "consent.exe"));
        Assert.False(WindowCatalog.IsEligibleProcess(self with { Elevated = true }, self, "browser.exe"));
        Assert.False(WindowCatalog.IsEligibleProcess(self with { SessionId = 2 }, self, "browser.exe"));
        Assert.False(WindowCatalog.IsEligibleProcess(self with { User = new SecurityIdentifier("S-1-5-18") }, self, "browser.exe"));
        Assert.False(WindowCatalog.IsEligibleProcess(self with { AppContainer = true }, self, "browser.exe"));
        Assert.Equal("Local title", WindowCatalog.CleanTitle("Local \u202etitle\r\n"));
    }

    [Fact]
    public void PresentationDropsObsoleteFramesAndBoundsEachDrain()
    {
        var frames = Enumerable.Range(0, 5).Select(_ => new Fixture()).ToArray();
        var queue = new Queue<Fixture>(frames);
        using (var newest = DesktopCaptureQueue.Latest(() => queue.TryDequeue(out var frame) ? frame : null))
        {
            Assert.Same(frames[1], newest);
            Assert.Equal(1, frames[0].Disposals);
            Assert.Equal(3, queue.Count);
        }
        Assert.Equal(1, frames[1].Disposals);
        Assert.All(frames.Skip(2), frame => Assert.Equal(0, frame.Disposals));
    }

    [Fact]
    public void DashboardPointerClearsOnFocusLossControllerDisconnectScaleAndNavigation()
    {
        var state = new DashboardState();
        state.SetActive(true);
        Click(DashboardControl.Desktop);
        Assert.Equal(DashboardDemand.Desktop, state.Demand);
        state.SetDesktop(new(Guid.NewGuid(), DesktopCaptureState.Viewing, 1920, 1080), true);
        var x = (float)(state.DesktopImage.X + state.DesktopImage.Width / 2);
        var y = (float)(state.DesktopImage.Y + state.DesktopImage.Height / 2);
        state.Apply(new(DashboardInputKind.Move, 0, 17, x, y));
        Assert.NotNull(state.DesktopHover);
        var source = state.MapDesktopPointer(x, y)!.Value;
        Assert.InRange(source.X, 959, 960);
        Assert.InRange(source.Y, 539, 540);
        state.Apply(new(DashboardInputKind.Leave, 0, 17));
        Assert.Null(state.DesktopHover);
        state.Apply(new(DashboardInputKind.Move, 0, 17, x, y));
        state.Apply(new(DashboardInputKind.Disconnect, 0, 17));
        Assert.Null(state.DesktopHover);
        state.Apply(new(DashboardInputKind.Move, 0, 17, x, y));
        Click(DashboardControl.DesktopSmaller);
        Assert.Equal(75, state.DesktopScale);
        Assert.Null(state.DesktopHover);
        Click(DashboardControl.DesktopFloat);
        Assert.True(state.DesktopFloating);
        Click(DashboardControl.DesktopStop);
        Assert.True(state.TakeDesktopStop());
        Click(DashboardControl.Home);
        Assert.True(state.TakeDesktopLeave());
        Assert.False(state.DesktopFloating);
        Assert.Null(state.MapDesktopPointer(x, y));

        void Click(DashboardControl control)
        {
            var bounds = DashboardLayout.Bounds(control);
            state.Apply(new(DashboardInputKind.Down, 0, 17, bounds.X + 2, bounds.Y + 2));
            state.Apply(new(DashboardInputKind.Up, 0, 17, bounds.X + 2, bounds.Y + 2));
        }
    }

    [Fact]
    public void SteamVrRestartDisposesSessionAndAnExpiredLeaseCannotAuthorizeCapture()
    {
        var fixture = new Fixture();
        var grant = new DesktopGrant(Guid.NewGuid(), Window, DesktopQuality.Low);
        var runtimeId = Guid.NewGuid();
        var lease = new DashboardPipePump.DesktopLease(runtimeId, grant, 100);
        var opens = 0;
        using var runtime = new DashboardRuntimeConnection<DesktopPlayer>(() =>
            new DesktopPlayer((_, _) => { opens++; return fixture; }, () => { }));
        var first = runtime.Update(100)!;
        Assert.True(lease.IsCurrent(runtimeId, 100));
        first.Tick(true, lease.Grant, 100);
        runtime.Disconnect(110);
        Assert.Equal(1, fixture.Disposals);
        Assert.Null(runtime.Update(120));
        Assert.False(lease.IsCurrent(runtimeId, 2110));
        Assert.False(lease.IsCurrent(Guid.NewGuid(), 111));
        runtime.Update(2110)!.Tick(true, null, 2110);
        Assert.Equal(1, opens);
    }

    [Fact]
    public void PresentationCadenceDoesNotSlipToTheNextFullRenderTick()
    {
        var pacer = new DesktopFramePacer();
        var frames = 0;
        for (var now = 0L; now < 1600; now += 16)
        {
            if (now < pacer.Due)
                continue;
            pacer.Advance(now, 30);
            frames++;
        }
        Assert.Equal(48, frames);
    }

    [Fact]
    public void HiddenPlayerCreatesNoResourcesAndAllocatesNothingPerTick()
    {
        var opens = 0;
        var clears = 0;
        using var player = new DesktopPlayer((_, _) => { opens++; return new Fixture(); }, () => clears++);
        var cached = new DesktopGrant(Guid.NewGuid(), Window, DesktopQuality.Low);
        player.Tick(false, cached, 0);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10000; i++)
            player.Tick(false, cached, i);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(0, opens);
        Assert.Equal(0, clears);
    }

    [Fact]
    public void PlayerFitsAndMapsSourceCoordinatesWithoutGrantingInput()
    {
        var box = DesktopGeometry.Fit(new(0, 0, 800, 600), 1920, 1080, .75);
        Assert.Equal(new DesktopRect(100, 131.25, 600, 337.5), box);
        Assert.Equal(new DesktopPoint(960, 540), DesktopGeometry.Map(box, 400, 300, 1920, 1080));
        Assert.Null(DesktopGeometry.Map(box, 400, 130, 1920, 1080));
        Assert.Null(DesktopGeometry.Map(box, double.NaN, 300, 1920, 1080));
    }

    [Fact]
    public void HiddenOrRevokedGrantIsDisposedAndCannotReopenFromStaleReply()
    {
        var opens = 0;
        var fixture = new Fixture();
        using var player = new DesktopPlayer((_, _) => { opens++; return fixture; }, () => { });
        var grant = new DesktopGrant(Guid.NewGuid(), Window, DesktopQuality.Low);
        player.Tick(true, grant, 100);
        player.Tick(false, grant, 101);
        player.Tick(true, grant, 102);
        Assert.Equal(1, opens);
        Assert.Equal(1, fixture.Disposals);
    }

    [Theory]
    [InlineData(DesktopCaptureState.Minimized)]
    [InlineData(DesktopCaptureState.Closed)]
    [InlineData(DesktopCaptureState.GraphicsChanged)]
    [InlineData(DesktopCaptureState.Restricted)]
    public void TerminalStateClearsImageAndReleasesResources(DesktopCaptureState terminal)
    {
        var cleared = 0;
        var fixture = new Fixture { Next = new(terminal) };
        using var player = new DesktopPlayer((_, _) => fixture, () => cleared++);
        var grant = new DesktopGrant(Guid.NewGuid(), Window, DesktopQuality.Low);
        player.Tick(true, grant, 100);
        Assert.Equal(terminal, player.Report.State);
        Assert.Equal(grant.Id, player.Report.Grant);
        Assert.Equal(1, fixture.Disposals);
        Assert.Equal(1, cleared);
    }

    [Fact]
    public void CapturePacingAndResizeDiscardImageUntilFreshFrame()
    {
        var cleared = 0;
        var fixture = new Fixture { Next = new(DesktopCaptureState.Viewing, 1280, 720) };
        using var player = new DesktopPlayer((_, _) => fixture, () => cleared++);
        var grant = new DesktopGrant(Guid.NewGuid(), Window, DesktopQuality.Low);
        player.Tick(true, grant, 100);
        player.Tick(true, grant, 110);
        Assert.Equal(1, fixture.Reads);
        fixture.Next = new(DesktopCaptureState.Waiting);
        player.Tick(true, grant, 200);
        Assert.Equal(1, cleared);
        Assert.Equal(0, player.Report.SourceWidth);
        Assert.Equal(0, fixture.Disposals);
        fixture.Next = new(DesktopCaptureState.Viewing, 640, 480);
        player.Tick(true, grant, 300);
        Assert.Equal(640, player.Report.SourceWidth);
        Assert.Equal(3, fixture.Reads);
    }

    private sealed class Fixture : IDesktopWindowSession
    {
        public DesktopSample Next { get; set; } = new(DesktopCaptureState.Waiting);
        public int Disposals { get; private set; }
        public int Reads { get; private set; }
        public DesktopCaptureState Validate() => DesktopCaptureState.Waiting;
        public DesktopSample? ReadLatest() { Reads++; return Next; }
        public void Dispose() => Disposals++;
    }
}
