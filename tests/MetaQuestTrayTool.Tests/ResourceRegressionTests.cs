using System.Text.RegularExpressions;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Deterministic resource rules from docs/RESOURCE-EFFICIENCY.md that can be checked without measuring a running tray
/// (measurements are hardware acceptance, HW-037). Runtime behaviour of modules is in ModuleLifecycleTests.
/// </summary>
public sealed class ResourceRegressionTests
{
    private static readonly string Root = RepositoryRoot();

    [Fact]
    public void TheShowWindowListenerWaitsWithoutPolling()
    {
        var app = Read("src", "MetaQuestTrayTool", "App.xaml.cs");
        Assert.Contains("ThreadPool.RegisterWaitForSingleObject(", app);
        Assert.Contains("_showShellWait?.Unregister(null);", app);
        Assert.DoesNotMatch(@"WaitOne\(\s*[1-9]\d*\s*\)", app); // a timed wait in a loop is polling; WaitOne(0) is a probe
    }

    [Fact]
    public void NothingForcesGarbageCollectionOrTrimsTheWorkingSet()
    {
        // Lower Task Manager numbers by force are not a resource improvement; owned resources must be released instead.
        var forbidden = new Regex(@"GC\.Collect\(|SetProcessWorkingSetSize|EmptyWorkingSet|GCSettings\.LargeObjectHeapCompactionMode");
        foreach (var file in SourceFiles())
        {
            var match = forbidden.Match(File.ReadAllText(file));
            Assert.False(match.Success, $"{Path.GetFileName(file)} uses {match.Value}.");
        }
    }

    [Fact]
    public void BackgroundTimersAreNotSubSecondExceptReviewedOnes()
    {
        // Sub-second timers wake the process constantly. The allowed ones run only while something visible needs them.
        var allowed = new[]
        {
            "HeadsetAnnouncerService.cs", // gap between two spoken messages, only while speaking
            "NotificationWindows.cs"      // a toast's own lifetime
        };
        var subSecond = new Regex(@"new DispatcherTimer[^;]*FromMilliseconds|Interval\s*=\s*TimeSpan\.FromMilliseconds\(");
        foreach (var file in SourceFiles().Where(f => !allowed.Contains(Path.GetFileName(f))))
        {
            Assert.False(subSecond.IsMatch(File.ReadAllText(file)), $"{Path.GetFileName(file)} creates a sub-second timer.");
        }
    }

    [Fact]
    public void IdleWatchersUseTheSharedCadences()
    {
        // Watchers that run all day start at a quiet cadence and speed up only while a session or feature needs it.
        foreach (var watcher in new[] { "AudioSwitchWatcher.cs", "PowerWatchService.cs", "ProcessWatcherService.cs", "HeadsetWatchService.cs", "LinkSessionWatchService.cs", "SteamLinkAssistService.cs" })
        {
            var text = Read("src", "MetaQuestTrayTool", "Services", watcher);
            Assert.Matches(@"Interval\s*=\s*IdleCadence\.(Quiet|HeavyIdle)", text);
        }

        var cadence = Read("src", "MetaQuestTrayTool", "Services", "IdleCadence.cs");
        Assert.Contains("Quiet = TimeSpan.FromSeconds(30)", cadence);
        Assert.Contains("HeavyIdle = TimeSpan.FromSeconds(45)", cadence);
    }

    [Fact]
    public void TheCoreDoesNotReferenceAiOrVrRenderingPackages()
    {
        // The always-running tray stays free of AI SDKs and VR renderers; those belong in optional modules or companion
        // processes (docs/RESOURCE-EFFICIENCY.md). The overlay companion is the only OpenVR user.
        var project = Read("src", "MetaQuestTrayTool", "MetaQuestTrayTool.csproj");
        foreach (var name in new[] { "OpenAI", "Anthropic", "Google.GenAI", "Azure.AI", "OllamaSharp", "LLamaSharp", "Microsoft.ML", "OpenVR", "SharpDX", "Vortice", "Silk.NET" })
        {
            Assert.DoesNotContain(name, project, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root, .. parts]));

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MetaQuestTrayTool.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
