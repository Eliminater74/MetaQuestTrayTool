using MetaQuestTrayTool.Services.VrDesktop;

namespace MetaQuestTrayTool.Tests;

public sealed class DesktopInteractionTests
{
    [Fact]
    public void OnlyExplicitlySelectedUserDesktopCanStartCapture()
    {
        var fixture = new Fixture();
        using var interaction = new DesktopInteraction(fixture, fixture);
        Assert.Single(interaction.Enumerate(DesktopTargetKind.Display));
        Assert.Single(interaction.Enumerate(DesktopTargetKind.Window));
        Assert.False(interaction.Select(DesktopTargetKind.Window, fixture.Restricted.Id));
        Assert.False(interaction.StartCapture(true));
        Assert.True(interaction.Select(DesktopTargetKind.Window, fixture.Window.Id));
        Assert.False(interaction.StartCapture(false));
        Assert.True(interaction.StartCapture(true));
        Assert.Equal(4, interaction.ReadNextFrame(true)!.Bgra.Length);
        Assert.Equal(1, fixture.Opens);
    }

    [Fact]
    public void FocusLossRevokesPointerAndHiddenCaptureReleasesResources()
    {
        var fixture = new Fixture();
        using var interaction = new DesktopInteraction(fixture, fixture);
        Assert.True(interaction.Select(DesktopTargetKind.Display, fixture.Display.Id));
        Assert.True(interaction.StartCapture(true));
        Assert.Null(interaction.AuthorizePointer(false, true));
        var grant = Assert.IsType<Guid>(interaction.AuthorizePointer(true, true));
        var bounds = new DesktopRect(50, 100, 200, 100);
        Assert.Equal(new DesktopPoint(640, 360), interaction.MapPointer(grant, true, bounds, 150, 150, 1280, 720));
        Assert.Null(interaction.MapPointer(grant, true, bounds, 49, 150, 1280, 720));
        Assert.Null(interaction.MapPointer(grant, false, bounds, 150, 150, 1280, 720));
        Assert.Null(interaction.MapPointer(grant, true, bounds, 150, 150, 1280, 720));
        Assert.Null(interaction.ReadNextFrame(false));
        Assert.True(fixture.Session!.Disposed);
        Assert.True(fixture.Session.Token.IsCancellationRequested);
    }

    [Fact]
    public void RechecksSelectionBeforeOpeningAndStopsOnCancellation()
    {
        var fixture = new Fixture();
        using var interaction = new DesktopInteraction(fixture, fixture);
        Assert.True(interaction.Select(DesktopTargetKind.Display, fixture.Display.Id));
        fixture.DenyDisplay = true;
        Assert.False(interaction.StartCapture(true));
        fixture.DenyDisplay = false;
        using var cancel = new CancellationTokenSource();
        Assert.True(interaction.StartCapture(true, cancel.Token));
        cancel.Cancel();
        Assert.Null(interaction.ReadNextFrame(true));
        Assert.True(fixture.Session!.Disposed);
    }

    private sealed class Fixture : IDesktopTargets, IDesktopCaptureSource
    {
        public DesktopTarget Display { get; } = new(Guid.NewGuid(), DesktopTargetKind.Display, "Display", DesktopTargetAccess.UserDesktop);
        public DesktopTarget Window { get; } = new(Guid.NewGuid(), DesktopTargetKind.Window, "Window", DesktopTargetAccess.UserDesktop);
        public DesktopTarget Restricted { get; } = new(Guid.NewGuid(), DesktopTargetKind.Window, "Restricted", DesktopTargetAccess.Restricted);
        public bool DenyDisplay { get; set; }
        public int Opens { get; private set; }
        public FixtureSession? Session { get; private set; }

        public IReadOnlyList<DesktopTarget> Enumerate(DesktopTargetKind kind) =>
            kind == DesktopTargetKind.Display ? [DenyDisplay ? Display with { Access = DesktopTargetAccess.Unknown } : Display] : [Window, Restricted];

        public IDesktopCaptureSession Open(DesktopTarget target, CancellationToken cancellationToken)
        {
            Opens++;
            return Session = new(cancellationToken);
        }
    }

    private sealed class FixtureSession(CancellationToken token) : IDesktopCaptureSession
    {
        public CancellationToken Token => token;
        public bool Disposed { get; private set; }
        public DesktopFrame ReadNextFrame(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(1, 1, new byte[4]);
        }
        public void Dispose() => Disposed = true;
    }
}
