using System.Diagnostics;
using System.Text;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// scripts/Test-Coverage.ps1 is the CI gate for test coverage. Coverlet skips a module it cannot instrument with only a
/// diagnostic message, so a floor alone would quietly measure whatever assemblies remain (that happened once on
/// experimental: the main application dropped out and the reported coverage rose). These tests run the real script
/// against synthetic reports in a private folder.
/// </summary>
public sealed class CoverageGateTests : IDisposable
{
    private readonly string _work = Path.Combine(Path.GetTempPath(), "mqtt-coverage-gate-" + Guid.NewGuid().ToString("N"));

    public CoverageGateTests() => Directory.CreateDirectory(_work);

    public void Dispose()
    {
        try { Directory.Delete(_work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void ByDefaultEveryProjectUnderSrcIsRequired()
    {
        var source = Path.Combine(RepositoryRoot(), "src");
        var projects = Directory.GetDirectories(source)
            .SelectMany(d => Directory.GetFiles(d, "*.csproj"))
            .Select(Path.GetFileNameWithoutExtension)
            .ToArray();
        Assert.Contains("MetaQuestTrayTool", projects);

        WriteReport(0.30, projects!);
        var all = Run();
        Assert.True(all.ExitCode == 0, all.Output);
        foreach (var project in projects)
        {
            Assert.Contains(project!, all.Output);
        }

        // Each project, when it is the one coverlet skipped, fails the gate and is named.
        foreach (var skipped in projects)
        {
            WriteReport(0.90, projects.Where(p => p != skipped).ToArray()!);
            var run = Run();
            Assert.True(run.ExitCode != 0, $"The gate accepted a report without {skipped}:\n{run.Output}");
            Assert.Contains($"Coverage did not measure {skipped}", run.Output);
        }
    }

    [Fact]
    public void TheFloorStillApplies()
    {
        WriteReport(0.05, "MetaQuestTrayTool");
        var run = Run("-RequiredPackages MetaQuestTrayTool");
        Assert.True(run.ExitCode != 0, run.Output);
        Assert.Contains("fell below the baseline floor", run.Output);
    }

    [Fact]
    public void AnExplicitListReplacesTheDefault()
    {
        WriteReport(0.30, "MetaQuestTrayTool");
        var run = Run("-RequiredPackages MetaQuestTrayTool");
        Assert.True(run.ExitCode == 0, run.Output);

        var missing = Run("-RequiredPackages MetaQuestTrayTool,Some.Other.Assembly");
        Assert.True(missing.ExitCode != 0, missing.Output);
        Assert.Contains("Coverage did not measure Some.Other.Assembly", missing.Output);
    }

    [Fact]
    public void AnEmptySourceFolderIsAnErrorNotAnEmptyRequirement()
    {
        var empty = Path.Combine(_work, "empty-src");
        Directory.CreateDirectory(empty);
        WriteReport(0.30, "MetaQuestTrayTool");
        var run = Run($"-SourceRoot '{empty}'");
        Assert.True(run.ExitCode != 0, run.Output);
        Assert.Contains("No projects found", run.Output);
    }

    [Fact]
    public void NoReportIsAnError()
    {
        var run = Run();
        Assert.True(run.ExitCode != 0, run.Output);
        Assert.Contains("No coverage report was produced", run.Output);
    }

    [Fact]
    public void NoProductionCodeIsExcludedFromCoverage()
    {
        // Excluding code would raise the reported figure without testing anything.
        var root = RepositoryRoot();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                                 !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            Assert.DoesNotContain("ExcludeFromCodeCoverage", File.ReadAllText(file));
        }

        var testProject = File.ReadAllText(Path.Combine(root, "tests", "MetaQuestTrayTool.Tests", "MetaQuestTrayTool.Tests.csproj"));
        Assert.DoesNotContain("ExcludeByAttribute", testProject);
        Assert.DoesNotContain("ExcludeByFile", testProject);
        Assert.Empty(Directory.GetFiles(root, "*.runsettings", SearchOption.TopDirectoryOnly));
    }

    private void WriteReport(double lineRate, params string[] packages)
    {
        var folder = Path.Combine(_work, "results", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var rate = lineRate.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var body = new StringBuilder();
        body.Append($"<?xml version=\"1.0\" encoding=\"utf-8\"?><coverage line-rate=\"{rate}\" branch-rate=\"0\" version=\"1.9\"><packages>");
        foreach (var package in packages)
        {
            body.Append($"<package name=\"{package}\" line-rate=\"{rate}\" branch-rate=\"0\" complexity=\"1\"><classes /></package>");
        }

        body.Append("</packages></coverage>");
        File.WriteAllText(Path.Combine(folder, "coverage.cobertura.xml"), body.ToString());
        // The gate reads the newest report; keep the order deterministic on fast file systems.
        File.SetLastWriteTimeUtc(Path.Combine(folder, "coverage.cobertura.xml"), DateTime.UtcNow.AddSeconds(Directory.GetDirectories(Path.Combine(_work, "results")).Length));
    }

    private (int ExitCode, string Output) Run(string arguments = "")
    {
        var script = Path.Combine(RepositoryRoot(), "scripts", "Test-Coverage.ps1");
        var results = Path.Combine(_work, "results");
        Directory.CreateDirectory(results);
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = _work
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command",
                     $"& '{script}' -ResultsDirectory '{results}' {arguments}" })
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(60_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("PowerShell did not finish.");
        }

        return (process.ExitCode, stdout.Result + stderr.Result);
    }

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
