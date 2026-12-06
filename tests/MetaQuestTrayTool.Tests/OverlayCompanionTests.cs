using MetaQuestTrayTool.Overlay;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

public class OverlayCompanionTests
{
    [Fact]
    public void PackagedOverlayMustMatchTheFullHostBuildIdentity()
    {
        var executable = OverlayProcessHost.FindExecutable();
        Assert.NotNull(executable);
        var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(executable).ProductVersion;
        Assert.False(string.IsNullOrWhiteSpace(version));
        Assert.Null(OverlayProcessHost.CheckCompanion(executable, version));
        Assert.Contains("different or unrecognized build", OverlayProcessHost.CheckCompanion(executable, version + ".stale"));
    }

    [Fact]
    public void TrayAssemblyDoesNotReferenceTheOverlayOrOpenVr()
    {
        var names = typeof(OverlayProcessHost).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToList();
        Assert.DoesNotContain(names, name => name is "MetaQuestTrayTool.Overlay" or "Valve.VR" or "openvr_api");
    }

    [Fact]
    public void CompanionStartInfoDoesNotPutTheTokenOnTheCommandLine()
    {
        var info = OverlayProcessHost.CreateStartInfo(@"C:\overlay\MetaQuestTrayTool.Overlay.exe");
        Assert.True(string.IsNullOrEmpty(info.Arguments));
        Assert.True(info.RedirectStandardInput);
        Assert.False(info.UseShellExecute);
        var line = OverlayInteraction.AuthLine("abc123", "snapshot");
        Assert.Equal("auth abc123 snapshot", line);
        Assert.DoesNotContain(line, info.Arguments ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal("unelevated-stdin", OverlayProcessHost.LaunchPlan(trayElevated: true));
        Assert.Equal("inherited-stdin", OverlayProcessHost.LaunchPlan(trayElevated: false));
        var security = OverlayIpcServer.CreatePipeSecurity();
        var sddl = security.GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);
        var current = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var rules = security.GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier));
        // SEC-012 added a deny entry for NETWORK; every allow entry is still the current user only.
        var identities = rules.Cast<System.IO.Pipes.PipeAccessRule>()
            .Where(rule => rule.AccessControlType == System.Security.AccessControl.AccessControlType.Allow)
            .Select(rule => rule.IdentityReference)
            .Cast<System.Security.Principal.SecurityIdentifier>()
            .ToList();
        Assert.Contains(current, identities);
        Assert.All(identities, identity => Assert.Equal(current, identity));
        Assert.Equal("S:(ML;;NWNR;;;ME)", OverlayIpcServer.MediumIntegrityLabel);
        Assert.DoesNotContain("WD", sddl, StringComparison.Ordinal);
        Assert.DoesNotContain("BA", sddl, StringComparison.Ordinal);
    }

    [Fact]
    public void BenchmarkCancellationRequiresAnActiveBenchmarkAndAConfirmedClick()
    {
        var state = new DashboardState();
        state.SetActive(true);
        var settings = DashboardLayout.Bounds(DashboardControl.QuickSettings);
        state.Apply(new(DashboardInputKind.Down, 0, 5, settings.X + 4, settings.Y + 4));
        state.Apply(new(DashboardInputKind.Up, 0, 5, settings.X + 4, settings.Y + 4));
        var cancel = DashboardLayout.Bounds(DashboardControl.CancelBenchmark);
        var click = new DashboardInput(DashboardInputKind.Down, 0, 5, cancel.X + 4, cancel.Y + 4);
        Assert.False(state.Apply(click));
        Assert.False(state.Apply(click with { Kind = DashboardInputKind.Up }));
        state.SetBenchmark(Guid.NewGuid());
        Assert.False(state.Apply(click));
        Assert.True(state.Apply(click with { Kind = DashboardInputKind.Up }));
        Assert.False(state.Apply(click));
        state.SetBenchmark(Guid.NewGuid());
        Assert.False(state.Apply(click with { Kind = DashboardInputKind.Up }));
    }

    [Fact]
    public void DashboardRendersDistinctPagesInTheSameRgbaBuffer()
    {
        var state = new DashboardState();
        using var surface = new DashboardSurface();
        state.SetActive(true);
        byte[]? first = null;
        surface.Draw(state, new(), pixels => first = pixels.ToArray());
        var performance = DashboardLayout.Bounds(DashboardControl.Performance);
        state.Apply(new(DashboardInputKind.Down, 0, 5, performance.X + 4, performance.Y + 4));
        state.Apply(new(DashboardInputKind.Up, 0, 5, performance.X + 4, performance.Y + 4));
        surface.Draw(state, new(), pixels =>
        {
            Assert.Equal(768 * 480 * 4, pixels.Length);
            Assert.Equal(255, pixels[3]);
            Assert.False(pixels.AsSpan().SequenceEqual(first));
        });
    }
}
