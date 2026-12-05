using System.Text.RegularExpressions;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// SEC-015: the elevated tray and the elevated Setup start programs only by their full path. CreateProcess also looks
/// for a bare program name in the current directory (often Downloads, or a user folder the tray was started from)
/// before System32, and nvidia-smi could fall through to PATH, which can hold user folders.
/// </summary>
public sealed class ProgramPathTests
{
    private static readonly string Root = RepositoryRoot();

    [Fact]
    public void ProgramsStartedByAFixedNameUseTheirFullPath()
    {
        var bare = new Regex(@"(?:FileName\s*=\s*|new\s+ProcessStartInfo\(\s*|Process\.Start\(\s*)""([^""\\/:]+\.(?:exe|cmd|bat|com))""", RegexOptions.IgnoreCase);
        foreach (var project in new[] { "MetaQuestTrayTool", "MetaQuestTrayTool.Overlay" })
        {
            foreach (var file in SourceFiles(project))
            {
                var match = bare.Match(File.ReadAllText(file));
                Assert.False(match.Success, $"{Path.GetFileName(file)} starts {match.Groups[1].Value} by a bare name (SEC-015).");
            }
        }

        var runtime = Read("src", "MetaQuestTrayTool", "Services", "OculusRuntimeService.cs");
        Assert.Contains("Path.Combine(Environment.SystemDirectory, \"sc.exe\")", runtime);
        var power = Read("src", "MetaQuestTrayTool", "Services", "PowerPlanService.cs");
        Assert.Contains("Path.Combine(Environment.SystemDirectory, \"powercfg.exe\")", power);
    }

    [Fact]
    public void TheGpuProbeRunsOnlyTheDriversOwnNvidiaSmi()
    {
        Assert.Throws<InvalidOperationException>(() => PcTelemetry.TryQueryNvidiaSmi("nvidia-smi"));
        Assert.Throws<InvalidOperationException>(() => PcTelemetry.TryQueryNvidiaSmi(@"tools\nvidia-smi.exe"));

        var root = Path.Combine(TestIsolation.DataDirectory, "nvsmi-" + Guid.NewGuid().ToString("N"));
        var system = Path.Combine(root, "System32");
        var programFiles = Path.Combine(root, "Program Files");
        var legacy = Path.Combine(programFiles, "NVIDIA Corporation", "NVSMI");
        Directory.CreateDirectory(system);
        Directory.CreateDirectory(legacy);
        try
        {
            Assert.Null(PcTelemetry.ResolveNvidiaSmi(system, programFiles));
            File.WriteAllText(Path.Combine(legacy, "nvidia-smi.exe"), "MZ");
            Assert.Equal(Path.Combine(legacy, "nvidia-smi.exe"), PcTelemetry.ResolveNvidiaSmi(system, programFiles));
            File.WriteAllText(Path.Combine(system, "nvidia-smi.exe"), "MZ");
            Assert.Equal(Path.Combine(system, "nvidia-smi.exe"), PcTelemetry.ResolveNvidiaSmi(system, programFiles));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void NoCallerStartsTheGpuProbeByName()
    {
        // The default resolves the driver's copy; nobody passes a bare "nvidia-smi" back in.
        foreach (var file in SourceFiles("MetaQuestTrayTool"))
        {
            Assert.DoesNotMatch(@"TryQueryNvidiaSmi\(\s*""", File.ReadAllText(file));
        }
    }

    private static IEnumerable<string> SourceFiles(string project) =>
        Directory.EnumerateFiles(Path.Combine(Root, "src", project), "*.cs", SearchOption.AllDirectories)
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
