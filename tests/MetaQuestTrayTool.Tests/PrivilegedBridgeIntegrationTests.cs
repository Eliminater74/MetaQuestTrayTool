using System.Text.RegularExpressions;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Bridge;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// SEC-010: settings ownership and how the tray hosts the bridge. The source checks pin decisions that a runtime test
/// cannot reach without starting the whole tray (and must not: tests never launch the app or touch real services).
/// </summary>
public class PrivilegedBridgeIntegrationTests
{
    [Fact]
    public void TheBridgeServesStatusByDefaultButAcceptsNoChanges()
    {
        var settings = new AppSettings();
        Assert.True(settings.Bridge.Enabled);
        Assert.False(settings.Bridge.AllowChanges);
    }

    [Fact]
    public void ANullBridgeSectionLoadsAsDefaults()
    {
        var loaded = SettingsService.ParseImport("""{"Bridge":null}""");
        Assert.NotNull(loaded.Bridge);
        Assert.False(loaded.Bridge.AllowChanges);
    }

    [Fact]
    public void ABackupCannotTurnOnChangesForThisPc()
    {
        var current = new AppSettings();
        var imported = SettingsService.ParseImport("""{"Bridge":{"Enabled":true,"AllowChanges":true}}""");

        var review = SettingsService.SanitizeImported(imported, current);

        Assert.False(imported.Bridge.AllowChanges);
        Assert.Contains(review.KeptLocal, line => line.Contains("privileged bridge"));
    }

    [Fact]
    public void ABackupCannotTurnOffThisPcsChoiceEither()
    {
        var current = new AppSettings { Bridge = new PrivilegedBridgeSettings { Enabled = true, AllowChanges = true } };
        var imported = SettingsService.ParseImport("""{"Bridge":{"Enabled":false,"AllowChanges":false}}""");

        SettingsService.SanitizeImported(imported, current);

        Assert.True(imported.Bridge.Enabled);
        Assert.True(imported.Bridge.AllowChanges);
    }

    [Fact]
    public void WithoutLocalSettingsAnImportStillCannotAllowChanges()
    {
        var imported = SettingsService.ParseImport("""{"Bridge":{"Enabled":true,"AllowChanges":true}}""");

        var review = SettingsService.SanitizeImported(imported);

        Assert.False(imported.Bridge.AllowChanges);
        Assert.Contains(review.DisabledExperimental, line => line.Contains("privileged bridge"));
    }

    [Fact]
    public void TheClientSwitchIsRecognizedExactly()
    {
        Assert.True(BridgeClientMode.IsClientProcess(["--bridge-client"]));
        Assert.True(BridgeClientMode.IsClientProcess(["--BRIDGE-CLIENT"]));
        Assert.False(BridgeClientMode.IsClientProcess(["--bridge-client-x"]));
        Assert.False(BridgeClientMode.IsClientProcess(["--session-helper"]));
    }

    [Fact]
    public void TheClientTrustsOnlyABackendRunningFromItsOwnExecutable()
    {
        var options = BridgeClientMode.CreateOptions();
        Assert.Equal(Environment.ProcessPath, options.ExpectedBackendImagePath);
        Assert.Equal(MetaQuestTrayTool.Bridge.Protocol.BridgeProtocol.PipeName, options.PipeName);
        Assert.NotNull(options.BackendProcessRunning);
    }

    [Fact]
    public void OnlyOneBridgeControlWindowRunsPerSession()
    {
        var name = @"Local\MetaQuestTrayTool.BridgeControl.test-" + Guid.NewGuid().ToString("N");
        Assert.True(BridgeClientMode.TryTakeClientSlot(name, out var first));
        try
        {
            // The mutex belongs to this thread, so the second attempt runs on another one (as a second process would).
            var taken = true;
            Mutex? other = null;
            var thread = new Thread(() => taken = BridgeClientMode.TryTakeClientSlot(name, out other));
            thread.Start();
            thread.Join();
            Assert.False(taken);
            Assert.Null(other);
        }
        finally
        {
            first!.ReleaseMutex();
            first.Dispose();
        }
    }

    private static string Source(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MetaQuestTrayTool.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine([dir!.FullName, .. parts]));
    }

    [Fact]
    public void OnlyTheMainTrayStartsTheBridgeAndItStopsFirstAtExit()
    {
        var app = Source("src", "MetaQuestTrayTool", "App.xaml.cs");
        var helperBranch = app.IndexOf("SessionHelperHost.Attach(this, e.Args);", StringComparison.Ordinal);
        var clientBranch = app.IndexOf("BridgeClientMode.IsClientProcess(e.Args)", StringComparison.Ordinal);
        var singleInstance = app.IndexOf("TryTakeSingleInstance(restarting", StringComparison.Ordinal);
        var handsFree = app.IndexOf("StartupRegistration.TryEnterHandsFreeMode(", StringComparison.Ordinal);
        var start = app.IndexOf("Log.Info(Bridge.Start());", StringComparison.Ordinal);
        Assert.True(helperBranch > 0 && clientBranch > helperBranch && singleInstance > clientBranch, "helper and client return before the tray starts");
        Assert.True(start > handsFree, "the bridge starts only in the process that stays (after the hands-free elevation hand-over)");
        Assert.Single(Regex.Matches(app, @"Bridge\.Start\(\)"));

        var exit = app[app.IndexOf("protected override void OnExit", StringComparison.Ordinal)..];
        var stop = exit.IndexOf("Bridge.Stop(", StringComparison.Ordinal);
        Assert.True(stop > 0 && stop < exit.IndexOf("ShutdownAndDrain", StringComparison.Ordinal), "the bridge stops before any restore step");
        Assert.True(exit.IndexOf("_isBridgeClient", StringComparison.Ordinal) < exit.IndexOf("IsShuttingDown = true", StringComparison.Ordinal),
            "a Bridge Control window exits without the tray's cleanup");
    }

    [Fact]
    public void BridgeControlIsLaunchedUnelevatedThroughTheSessionHelper()
    {
        var mode = Source("src", "MetaQuestTrayTool", "Services", "Bridge", "BridgeClientMode.cs");
        Assert.Contains("SessionHelperClient.TryLaunchExe(exe, Switch", mode);
        Assert.DoesNotContain("runas", mode, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Verb", mode);
    }

    [Fact]
    public void TheBridgeLibraryHasNoUiOrRuntimeDependency()
    {
        var project = Source("src", "MetaQuestTrayTool.Bridge", "MetaQuestTrayTool.Bridge.csproj");
        Assert.DoesNotContain("UseWPF", project);
        Assert.DoesNotContain("UseWindowsForms", project);
        Assert.DoesNotContain("PackageReference", project);
        Assert.DoesNotContain("ProjectReference", project);
        var assembly = typeof(MetaQuestTrayTool.Bridge.Client.BridgeClient).Assembly;
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(), name =>
            name.Name is "PresentationFramework" or "WindowsBase" or "System.Windows.Forms" or "MetaQuestTrayTool" or "MetaQuestTrayTool.Overlay");
    }

    [Fact]
    public void TheBackendHasNoGenericExecutionPath()
    {
        foreach (var file in new[]
                 {
                     Source("src", "MetaQuestTrayTool", "Services", "Bridge", "PrivilegedBridgeBackend.cs"),
                     Source("src", "MetaQuestTrayTool", "Services", "Bridge", "AppBridgeBackendServices.cs"),
                     Source("src", "MetaQuestTrayTool.Bridge", "Server", "BridgeServer.cs")
                 })
        {
            Assert.DoesNotContain("Process.Start", file);
            Assert.DoesNotContain("ProcessStartInfo", file);
            Assert.DoesNotContain("Registry.", file);
            Assert.DoesNotContain("ServiceController", file);
            Assert.DoesNotContain("Assembly.Load", file);
            Assert.DoesNotContain("Type.GetType", file);
            Assert.DoesNotContain("Activator.CreateInstance", file);
            Assert.DoesNotContain("TypeNameHandling", file);
        }
    }
}
