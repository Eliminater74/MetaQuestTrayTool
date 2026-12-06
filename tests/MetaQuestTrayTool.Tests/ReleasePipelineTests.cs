using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MetaQuestTrayTool.Services.Updates;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// The shared three-channel packaging pipeline, exercised without building or publishing anything:
/// build-installer.ps1 -PlanOnly (channel, branch, clean-tree and version rules; per-channel output folders; installer
/// names), New-ReleaseNotes.ps1 (one changelog section per version, prerelease notices, Known issues rule) and
/// Test-BranchReadme.ps1 (each permanent branch's README names its own channel). The scripts run in a temporary copy
/// of the repository layout with its own Directory.Build.props, so the real version file is never changed.
/// </summary>
public sealed class ReleasePipelineTests : IDisposable
{
    private static readonly string Root = FindRoot();
    private readonly string _work = Path.Combine(TestIsolation.DataDirectory, "pipeline-" + Guid.NewGuid().ToString("N"));

    public ReleasePipelineTests()
    {
        Directory.CreateDirectory(Path.Combine(_work, "scripts"));
        foreach (var script in new[] { "build-installer.ps1", "Resolve-ReleaseChannel.ps1", "New-ReleaseNotes.ps1", "Extract-Changelog.ps1", "Test-BranchReadme.ps1" })
        {
            File.Copy(Path.Combine(Root, "scripts", script), Path.Combine(_work, "scripts", script));
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_work, recursive: true);
        }
        catch
        {
            // isolated test folder
        }
    }

    private void WriteProps(string version)
    {
        ReleaseVersion.TryParse(version, out var parsed);
        File.WriteAllText(Path.Combine(_work, "Directory.Build.props"),
            $"<Project><PropertyGroup><Version>{version}</Version><AssemblyVersion>{parsed.NumericFileVersion}</AssemblyVersion><FileVersion>{parsed.NumericFileVersion}</FileVersion></PropertyGroup></Project>");
    }

    // ---- build-installer.ps1 -PlanOnly ------------------------------------------------------------------

    private sealed record PlanCase(string Name, string Arguments);

    private Dictionary<string, JsonElement?> Plans(params PlanCase[] cases)
    {
        var script = new StringBuilder("$ErrorActionPreference = 'Stop'; $results = @{}; ");
        foreach (var item in cases)
        {
            script.Append(System.Globalization.CultureInfo.InvariantCulture,
                $"try {{ $results['{item.Name}'] = (& '{Path.Combine(_work, "scripts", "build-installer.ps1")}' -PlanOnly {item.Arguments} | ConvertFrom-Json) }} catch {{ $results['{item.Name}'] = 'REFUSED: ' + $_.Exception.Message }}; ");
        }

        script.Append("ConvertTo-Json -InputObject $results -Compress -Depth 4");
        var run = PowerShell(script.ToString());
        Assert.True(run.ExitCode == 0, run.Output);
        using var document = JsonDocument.Parse(run.StandardOutput.Trim());
        return document.RootElement.EnumerateObject().ToDictionary(
            p => p.Name,
            p => p.Value.ValueKind == JsonValueKind.Object ? p.Value.Clone() : (JsonElement?)null);
    }

    private string RefusalText(PlanCase item)
    {
        var run = PowerShell($"& '{Path.Combine(_work, "scripts", "build-installer.ps1")}' -PlanOnly {item.Arguments}");
        Assert.NotEqual(0, run.ExitCode);
        return run.Output;
    }

    [Theory]
    [InlineData("1.3.0", "Stable", "main", "stable")]
    [InlineData("1.3.0-beta.1", "Beta", "beta", "beta")]
    [InlineData("1.3.0-experimental.12", "Experimental", "experimental", "experimental")]
    public void OfficialBuildsOfEachChannelGoToTheirOwnFolderWithTheCanonicalName(string version, string channel, string branch, string folder)
    {
        WriteProps(version);
        var plans = Plans(
            new("onBranch", $"-Channel {channel} -OfficialRelease -AssumeBranch {branch} -AssumeCommit abc1234 -AssumeClean"),
            new("detached", $"-Channel {channel} -OfficialRelease -AssumeBranch HEAD -AssumeReachableFrom {branch} -AssumeCommit abc1234 -AssumeClean"));

        foreach (var plan in plans.Values)
        {
            Assert.NotNull(plan);
            var p = plan!.Value;
            Assert.Equal("official", p.GetProperty("Kind").GetString());
            Assert.Equal(channel, p.GetProperty("Channel").GetString());
            Assert.Equal(version, p.GetProperty("ProductVersion").GetString()); // no build metadata
            Assert.Equal("Release", p.GetProperty("Configuration").GetString());
            Assert.Equal($"MetaQuestTrayTool-Setup-{version}.exe", p.GetProperty("InstallerName").GetString());
            Assert.Equal($"MetaQuestTrayTool-Setup-{version}.exe.sha256.txt", p.GetProperty("ChecksumName").GetString());
            Assert.EndsWith(Path.Combine("dist", folder), p.GetProperty("DistDir").GetString());
            Assert.EndsWith(Path.Combine("publish", folder), p.GetProperty("PublishDir").GetString());
            // The name is exactly what the in-app updater looks for on that tag.
            ReleaseVersion.TryParse(version, out var parsed);
            Assert.Equal(parsed.InstallerFileName, p.GetProperty("InstallerName").GetString());
        }
    }

    [Fact]
    public void OfficialBuildsRefuseTheWrongBranchADirtyTreeAndLooseOptions()
    {
        WriteProps("1.3.0-beta.2");
        var ok = "-Channel Beta -OfficialRelease -AssumeCommit abc1234";
        var plans = Plans(
            new("onMain", $"{ok} -AssumeBranch main -AssumeClean"),
            new("onExperimental", $"{ok} -AssumeBranch experimental -AssumeClean"),
            new("onFeature", $"{ok} -AssumeBranch feature/beta -AssumeClean"),
            new("detachedElsewhere", $"{ok} -AssumeBranch HEAD -AssumeReachableFrom main,experimental -AssumeClean"),
            new("dirty", $"{ok} -AssumeBranch beta -AssumeDirty"),
            new("noChannel", "-OfficialRelease -AssumeBranch beta -AssumeCommit abc1234 -AssumeClean"),
            new("wrongChannel", "-Channel Experimental -OfficialRelease -AssumeBranch beta -AssumeCommit abc1234 -AssumeClean"),
            new("debug", $"{ok} -AssumeBranch beta -AssumeClean -Configuration Debug"),
            new("versionNotProps", "-Channel Beta -Version 1.3.0-beta.3 -OfficialRelease -AssumeBranch beta -AssumeCommit abc1234 -AssumeClean"),
            new("devLabel", $"{ok} -AssumeBranch beta -AssumeClean -DevelopmentBuildLabel dev.x"),
            new("good", $"{ok} -AssumeBranch beta -AssumeClean"));

        Assert.NotNull(plans["good"]);
        foreach (var refused in plans.Where(p => p.Key != "good"))
        {
            Assert.True(refused.Value is null, $"{refused.Key} should have been refused.");
        }

        Assert.Contains("must be built from branch 'beta'", RefusalText(new("x", $"{ok} -AssumeBranch main -AssumeClean")));
        Assert.Contains("clean working tree", RefusalText(new("x", $"{ok} -AssumeBranch beta -AssumeDirty")));
        Assert.Contains("optimized Release builds", RefusalText(new("x", $"{ok} -AssumeBranch beta -AssumeClean -Configuration Debug")));
    }

    [Fact]
    public void AStableReleaseIsNotPackagedFromAHotfixBranch()
    {
        WriteProps("1.2.3");
        var plans = Plans(
            new("hotfix", "-Channel Stable -OfficialRelease -AssumeBranch hotfix/adb -AssumeCommit abc1234 -AssumeClean"),
            new("main", "-Channel Stable -OfficialRelease -AssumeBranch main -AssumeCommit abc1234 -AssumeClean"));
        Assert.Null(plans["hotfix"]);
        Assert.NotNull(plans["main"]);
    }

    [Fact]
    public void DevelopmentBuildsAreLabelledAndKeptApartFromOfficialOutput()
    {
        WriteProps("1.2.2");
        var plans = Plans(
            new("default", "-AssumeBranch experimental -AssumeCommit 0512be8 -AssumeClean"),
            new("dirty", "-AssumeBranch experimental -AssumeCommit 0512be8 -AssumeDirty"),
            new("feature", "-AssumeBranch feature/vr-menus -AssumeCommit 1234567 -AssumeClean"),
            new("betaTest", "-Version 1.3.0-beta.1 -AssumeBranch experimental -AssumeCommit 0512be8 -AssumeClean"),
            new("experimentalTest", "-Version 1.3.0-experimental.1 -Channel Experimental -AssumeBranch experimental -AssumeCommit 0512be8 -AssumeClean"),
            new("named", "-DevelopmentBuildLabel dev.ci.42 -AssumeBranch main -AssumeCommit 1f24c53 -AssumeClean"),
            new("official", "-Channel Stable -OfficialRelease -AssumeBranch main -AssumeCommit 1f24c53 -AssumeClean"));

        string Get(string name, string property) => plans[name]!.Value.GetProperty(property).GetString()!;
        Assert.Equal("1.2.2+dev.experimental.0512be8", Get("default", "ProductVersion"));
        Assert.Equal("1.2.2+dev.experimental.0512be8.dirty", Get("dirty", "ProductVersion"));
        Assert.Equal("1.2.2+dev.feature-vr-menus.1234567", Get("feature", "ProductVersion"));
        Assert.Equal("1.3.0-beta.1+dev.experimental.0512be8", Get("betaTest", "ProductVersion"));
        Assert.Equal("Beta", Get("betaTest", "Channel"));
        Assert.Equal("1.2.2+dev.ci.42", Get("named", "ProductVersion"));
        Assert.Equal("MetaQuestTrayTool-Setup-1.2.2-dev.exe", Get("default", "InstallerName"));
        Assert.Equal("MetaQuestTrayTool-Setup-1.3.0-experimental.1-dev.exe", Get("experimentalTest", "InstallerName"));

        foreach (var dev in new[] { "default", "dirty", "feature", "betaTest", "experimentalTest", "named" })
        {
            Assert.Equal("development", Get(dev, "Kind"));
            Assert.EndsWith(Path.Combine("dist", "development"), Get(dev, "DistDir"));
            Assert.Contains(Path.Combine("publish", "development"), Get(dev, "PublishDir"));
            Assert.EndsWith("-dev.exe", Get(dev, "InstallerName"));
        }

        // Development and official output never share a publish folder, a dist folder or an installer name.
        Assert.NotEqual(Get("official", "DistDir"), Get("default", "DistDir"));
        Assert.NotEqual(Get("official", "PublishDir"), Get("default", "PublishDir"));
        Assert.NotEqual(Get("official", "InstallerName"), Get("default", "InstallerName"));
        Assert.NotEqual(Get("betaTest", "PublishDir"), Get("experimentalTest", "PublishDir"));
    }

    [Fact]
    public void PrivateCandidateUsesTheCleanExperimentalPropsVersionAndItsOwnName()
    {
        WriteProps("1.3.0-experimental.1");
        const string privatePlan = "-PrivateCandidate -AssumeCommit 345ed8e";
        var plans = Plans(
            new("private", $"{privatePlan} -AssumeBranch experimental -AssumeClean"),
            new("public", $"{privatePlan} -AssumeBranch experimental -AssumeClean -OfficialRelease -Channel Experimental"),
            new("dirty", $"{privatePlan} -AssumeBranch experimental -AssumeDirty"),
            new("wrongBranch", $"{privatePlan} -AssumeBranch beta -AssumeClean"),
            new("debug", $"{privatePlan} -AssumeBranch experimental -AssumeClean -Configuration Debug"),
            new("override", $"{privatePlan} -AssumeBranch experimental -AssumeClean -Version 1.3.0-experimental.2"),
            new("skip", $"{privatePlan} -AssumeBranch experimental -AssumeClean -SkipPublish"));

        var plan = plans["private"]!.Value;
        Assert.Equal("private", plan.GetProperty("Kind").GetString());
        Assert.Equal("1.3.0-experimental.1+private.345ed8e", plan.GetProperty("ProductVersion").GetString());
        Assert.Equal("MetaQuestTrayTool-Setup-1.3.0-experimental.1-private.345ed8e.exe", plan.GetProperty("InstallerName").GetString());
        Assert.EndsWith(Path.Combine("dist", "private"), plan.GetProperty("DistDir").GetString());
        Assert.All(plans.Where(item => item.Key != "private"), item => Assert.Null(item.Value));
    }

    [Fact]
    public void MalformedVersionsLabelsAndHooksAreRefused()
    {
        WriteProps("1.2.2");
        var plans = Plans(
            new("rc", "-Version 1.3.0-rc.1 -AssumeClean"),
            new("leadingZero", "-Version 01.3.0 -AssumeClean"),
            new("betaZero", "-Version 1.3.0-beta.0 -AssumeClean"),
            new("upper", "-Version 1.3.0-Beta.1 -AssumeClean"),
            new("mismatch", "-Channel Beta -AssumeClean"),
            new("badLabel", "-DevelopmentBuildLabel 'dev label' -AssumeClean"),
            new("doubleDot", "-DevelopmentBuildLabel dev..x -AssumeClean"));
        Assert.All(plans, item => Assert.True(item.Value is null, $"{item.Key} should have been refused."));

        // The -Assume* test hooks never work outside -PlanOnly.
        var run = PowerShell($"& '{Path.Combine(_work, "scripts", "build-installer.ps1")}' -AssumeClean -AssumeBranch main");
        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("test hooks", run.Output);
    }

    [Fact]
    public void TheRealRepositoryPlansMatchItsOwnVersionFile()
    {
        var props = System.Xml.Linq.XDocument.Load(Path.Combine(Root, "Directory.Build.props"));
        var version = props.Descendants("Version").Single().Value.Trim();
        var run = PowerShell($"& '{Path.Combine(Root, "scripts", "build-installer.ps1")}' -PlanOnly -DevelopmentBuildLabel dev.test");
        Assert.True(run.ExitCode == 0, run.Output);
        using var plan = JsonDocument.Parse(run.StandardOutput.Trim());
        Assert.Equal(version + "+dev.test", plan.RootElement.GetProperty("ProductVersion").GetString());
        Assert.Equal("development", plan.RootElement.GetProperty("Kind").GetString());
    }

    // ---- New-ReleaseNotes.ps1 ---------------------------------------------------------------------------

    private const string Changelog = """
        # Changelog

        ## [Unreleased]

        ### Added
        - Unreleased monitor work.

        ## [1.3.0] - 2026-12-20

        ### Added
        - Stable feature A.

        ## [1.3.0-beta.1] - 2026-12-10

        ### Added
        - Beta feature A under validation.

        ### Known issues
        - HW-040 not yet run.

        ## [1.3.0-beta.2] - 2026-12-12

        ### Added
        - Beta feature B without the required heading.

        ## [1.3.0-experimental.1] - 2026-12-01

        ### Added
        - Early implementation of feature A.

        ### Known issues
        - Incomplete: settings page only.
        """;

    private (int ExitCode, string Output, string StandardOutput) Notes(string arguments)
    {
        var changelog = Path.Combine(_work, "CHANGELOG.md");
        File.WriteAllText(changelog, Changelog.Replace("\n", "\r\n", StringComparison.Ordinal));
        return PowerShell($"& '{Path.Combine(_work, "scripts", "New-ReleaseNotes.ps1")}' -ChangelogPath '{changelog}' {arguments}");
    }

    [Fact]
    public void StableNotesContainOnlyTheirOwnSectionAndNoPrereleaseNotice()
    {
        var run = Notes($"-Version 1.3.0 -Format Markdown -Sha256 {new string('a', 64)}");
        Assert.True(run.ExitCode == 0, run.Output);
        var text = run.StandardOutput;
        Assert.Contains("## Meta Quest Tray Tool 1.3.0 — Stable", text);
        Assert.Contains("Stable feature A.", text);
        Assert.DoesNotContain("Beta feature", text);
        Assert.DoesNotContain("Early implementation", text);
        Assert.DoesNotContain("Unreleased monitor work", text);
        Assert.DoesNotContain("prerelease", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MetaQuestTrayTool-Setup-1.3.0.exe", text);
        Assert.Contains($"SHA-256: `{new string('a', 64)}`", text);
        Assert.Contains("not code-signed", text);
        Assert.Contains("/blob/main/CHANGELOG.md", text);
        Assert.Contains("`%AppData%\\MetaQuestTrayTool\\`", text);
    }

    [Theory]
    [InlineData("1.3.0-beta.1", "Beta", "Beta or Experimental", "/blob/beta/CHANGELOG.md", "Beta feature A under validation.")]
    [InlineData("1.3.0-experimental.1", "Experimental", "the Experimental update channel", "/blob/experimental/CHANGELOG.md", "Early implementation of feature A.")]
    public void PrereleaseNotesCarryTheNoticeKnownIssuesAndReturnPath(string version, string channel, string offered, string history, string content)
    {
        var run = Notes($"-Version {version} -Format Markdown");
        Assert.True(run.ExitCode == 0, run.Output);
        var text = run.StandardOutput;
        Assert.Contains($"## Meta Quest Tray Tool {version} — {channel}", text);
        Assert.Contains($"**{channel} prerelease — not for ordinary users.**", text);
        Assert.Contains(offered, text);
        Assert.Contains("never GitHub's Latest release", text);
        Assert.Contains("Stable (Recommended)", text);
        Assert.Contains("### Known issues", text);
        Assert.Contains(content, text);
        Assert.Contains(history, text);
        Assert.Contains($"MetaQuestTrayTool-Setup-{version}.exe", text);
    }

    [Fact]
    public void APrereleaseSectionWithoutKnownIssuesIsRefused()
    {
        var run = Notes("-Version 1.3.0-beta.2 -Format Markdown");
        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("Known issues", run.Output);
    }

    [Theory]
    [InlineData("1.3.1")]
    [InlineData("1.3.0-beta.3")]
    [InlineData("1.3.0-rc.1")]
    public void AVersionWithoutItsOwnSectionOrNotAReleaseIsRefused(string version)
    {
        Assert.NotEqual(0, Notes($"-Version {version} -Format Markdown").ExitCode);
    }

    [Fact]
    public void InstallerWhatsNewIsPlainTextWithTheSameContentAndABom()
    {
        var file = Path.Combine(_work, "notes", "WHATSNEW.txt");
        var run = Notes($"-Version 1.3.0-experimental.1 -Format PlainText -OutFile '{file}'");
        Assert.True(run.ExitCode == 0, run.Output);
        var bytes = File.ReadAllBytes(file);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]); // Inno Setup reads UTF-8 only with a BOM
        var text = Encoding.UTF8.GetString(bytes);
        Assert.StartsWith("\uFEFFMeta Quest Tray Tool 1.3.0-experimental.1 (Experimental) - What's new", text);
        Assert.Contains("THIS IS AN EXPERIMENTAL PRERELEASE, NOT A STABLE RELEASE.", text);
        Assert.Contains("Your update channel is not changed by installing it.", text);
        Assert.Contains("Early implementation of feature A.", text);
        Assert.DoesNotContain("**", text);
        Assert.DoesNotContain("###", text);

        var markdown = Path.Combine(_work, "notes", "notes.md");
        Assert.Equal(0, Notes($"-Version 1.3.0 -Format Markdown -OutFile '{markdown}'").ExitCode);
        Assert.NotEqual(0xEF, File.ReadAllBytes(markdown)[0]); // GitHub release body: UTF-8 without a BOM
    }

    [Fact]
    public void DevelopmentNotesUseTheUnreleasedSectionAndSaySoBuild()
    {
        var run = Notes("-Version 1.3.0-beta.9 -Format PlainText -Development");
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("DEVELOPMENT BUILD - NOT AN OFFICIAL RELEASE.", run.StandardOutput);
        Assert.Contains("Unreleased monitor work.", run.StandardOutput);
        Assert.DoesNotContain("Beta feature A", run.StandardOutput);
    }

    [Fact]
    public void AnInvalidChecksumOrBranchIsRefused()
    {
        Assert.NotEqual(0, Notes("-Version 1.3.0 -Sha256 xyz").ExitCode);
        Assert.NotEqual(0, Notes("-Version 1.3.0 -Branch 'main; rm'").ExitCode);
    }

    // ---- Test-BranchReadme.ps1 --------------------------------------------------------------------------

    private (int ExitCode, string Output, string StandardOutput) Readme(string branch, string content)
    {
        var readme = Path.Combine(_work, "README-" + Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(readme, content);
        return PowerShell($"& '{Path.Combine(_work, "scripts", "Test-BranchReadme.ps1")}' -Branch '{branch}' -ReadmePath '{readme}'");
    }

    private static string Banner(string branch, string channel) =>
        $"# Meta Quest Tray Tool\n\n<!-- release-channel-banner: {branch} -->\n> {channel} channel.\n<!-- /release-channel-banner -->\n\nShared text.\n";

    [Theory]
    [InlineData("main", "Stable")]
    [InlineData("beta", "Beta")]
    [InlineData("experimental", "Experimental")]
    public void EachPermanentBranchNeedsItsOwnBanner(string branch, string channel)
    {
        Assert.Equal(0, Readme(branch, Banner(branch, channel)).ExitCode);
        var other = branch == "experimental" ? ("beta", "Beta") : ("experimental", "Experimental");
        var promoted = Readme(branch, Banner(other.Item1, other.Item2));
        Assert.NotEqual(0, promoted.ExitCode);
        Assert.Contains($"carries the '{other.Item1}' banner", promoted.Output);
    }

    [Fact]
    public void MissingDuplicateOrWrongChannelBannersFail()
    {
        Assert.NotEqual(0, Readme("main", "# Meta Quest Tray Tool\n").ExitCode);
        Assert.NotEqual(0, Readme("main", Banner("main", "Stable") + Banner("main", "Stable")).ExitCode);
        Assert.NotEqual(0, Readme("beta", Banner("beta", "Experimental")).ExitCode);
        Assert.Equal(0, Readme("feature/x", "# No banner needed\n").ExitCode);
    }

    [Fact]
    public void TheRealReadmeNamesOnePermanentBranch()
    {
        var text = File.ReadAllText(Path.Combine(Root, "README.md"));
        var banners = System.Text.RegularExpressions.Regex.Matches(text, @"<!--\s*release-channel-banner:\s*(main|beta|experimental)\s*-->");
        Assert.Single(banners);
        var branch = banners[0].Groups[1].Value;
        var run = PowerShell($"& '{Path.Combine(Root, "scripts", "Test-BranchReadme.ps1")}' -Branch {branch}");
        Assert.True(run.ExitCode == 0, run.Output);
    }

    // ---- helpers ----------------------------------------------------------------------------------------

    private (int ExitCode, string Output, string StandardOutput) PowerShell(string command)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = _work
        };
        // Release headers contain an em dash: make the child write UTF-8, as it is read here.
        command = "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " + command;
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", command })
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(120_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("PowerShell did not finish.");
        }

        return (process.ExitCode, stdout.Result + stderr.Result, stdout.Result);
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MetaQuestTrayTool.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
