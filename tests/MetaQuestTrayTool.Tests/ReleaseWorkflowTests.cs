using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services.Updates;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Release tooling and workflows, checked without publishing anything: the tag rules in
/// scripts/Resolve-ReleaseChannel.ps1 agree with the in-app parser, the Release workflow validates channel and branch
/// ancestry, marks prereleases and never lets them become GitHub Latest, CI and CodeQL cover all three permanent
/// branches, and development builds cannot pass for official releases.
/// </summary>
public class ReleaseWorkflowTests
{
    private static readonly string Root = RepositoryRoot();
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root, .. parts]));

    private static readonly string[] TagCases =
    [
        "v1.2.2", "v1.3.0", "v2.0.0", "v0.0.0", "v1.3.0-beta.1", "v1.3.0-beta.10", "v1.3.0-experimental.1",
        "v1.3.0-experimental.12", "v65534.0.0",
        "v1.3.0-rc.1", "v1.3.0-alpha.1", "v1.3.0-preview.1", "V1.3.0", "1.3.0", "v1.3", "v1.3.0.0", "v01.3.0",
        "v1.3.0-beta.0", "v1.3.0-beta.01", "v1.3.0-Beta.1", "v1.3.0-beta", "v1.3.0-beta.1+meta", "v1.3.0 ",
        "v1.3.0\n", "v65535.0.0", "vv1.3.0", "v", "", "v1.3.0-experimental.1.2", "v1.3.0-beta-1"
    ];

    private static readonly Lazy<Dictionary<string, JsonElement>> ScriptResults = new(RunResolveScript);

    [Fact]
    public void TheWorkflowTagRulesMatchTheInAppParserExactly()
    {
        foreach (var tag in TagCases)
        {
            var script = ScriptResults.Value[tag];
            var accepted = script.GetProperty("Ok").GetBoolean();
            var parsed = ReleaseVersion.TryParseTag(tag, out var version);
            Assert.True(accepted == parsed, $"Resolve-ReleaseChannel.ps1 {(accepted ? "accepts" : "refuses")} '{tag}' but ReleaseVersion {(parsed ? "accepts" : "refuses")} it.");
            if (!parsed)
            {
                continue;
            }

            Assert.Equal(version.ToString(), script.GetProperty("Version").GetString());
            Assert.Equal(version.Channel.ToString(), script.GetProperty("Channel").GetString());
            Assert.Equal(ReleaseChannels.Branch(version.Channel), script.GetProperty("Branch").GetString());
            Assert.Equal(version.IsPrerelease, script.GetProperty("Prerelease").GetBoolean());
            Assert.Equal(!version.IsPrerelease, script.GetProperty("MakeLatest").GetBoolean());
            Assert.Equal(version.InstallerFileName, script.GetProperty("InstallerName").GetString());
            Assert.Equal(version.NumericFileVersion, script.GetProperty("FileVersion").GetString());
        }
    }

    [Theory]
    [InlineData("v1.3.0", "Stable", "main", false, true)]
    [InlineData("v1.3.0-beta.1", "Beta", "beta", true, false)]
    [InlineData("v1.3.0-experimental.1", "Experimental", "experimental", true, false)]
    public void EachChannelPublishesFromItsBranchAndOnlyStableBecomesLatest(string tag, string channel, string branch, bool prerelease, bool latest)
    {
        var result = ScriptResults.Value[tag];
        Assert.True(result.GetProperty("Ok").GetBoolean());
        Assert.Equal(channel, result.GetProperty("Channel").GetString());
        Assert.Equal(branch, result.GetProperty("Branch").GetString());
        Assert.Equal(prerelease, result.GetProperty("Prerelease").GetBoolean());
        Assert.Equal(latest, result.GetProperty("MakeLatest").GetBoolean());
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.3.0")]
    [InlineData("2.0.0")]
    public void StableAssetsKeepTheNameTheInstalledUpdatersExpect(string version)
    {
        // v1.1.37 and v1.2.0-beta.1 read only /releases/latest, accept only ^v\d+\.\d+\.\d+$ and expect
        // MetaQuestTrayTool-Setup-{Major}.{Minor}.{Build}.exe; v1.2.1 and v1.2.2 derive the same name from the tag.
        Assert.True(ReleaseVersion.TryParse(version, out var parsed));
        var v = parsed.BaseVersion;
        Assert.Equal($"MetaQuestTrayTool-Setup-{v.Major}.{v.Minor}.{v.Build}.exe", parsed.InstallerFileName);
        Assert.Equal(parsed.InstallerFileName, MetaQuestTrayTool.Services.UpdateService.InstallerFileNameForTag(parsed.Tag));
        Assert.Matches(@"^v\d+\.\d+\.\d+$", parsed.Tag);
        Assert.True(MetaQuestTrayTool.Services.UpdateService.IsNewerRelease("1.2.2", parsed.Tag) || version == "1.2.2");
    }

    [Fact]
    public void ReleaseWorkflowPublishesOnlyFromTagsAndValidatesAncestry()
    {
        var release = Read(".github", "workflows", "release.yml");
        var on = Section(release, "on");
        Assert.Contains("tags:", on);
        Assert.Contains("\"v*\"", on);
        Assert.DoesNotContain("branches:", on); // a branch push never publishes
        Assert.Contains("workflow_dispatch:", on);

        Assert.Contains("./scripts/Resolve-ReleaseChannel.ps1 -Tag $tag", release);
        Assert.Contains("git merge-base --is-ancestor $sha $branchRef", release);
        Assert.Contains("refs/remotes/origin/$($info.Branch)", release);
        Assert.Contains("fetch-depth: 0", release);
        Assert.Contains("This workflow never creates tags", release);
        Assert.DoesNotMatch(@"(?m)^\s*(git\s+tag|git\s+push)\b", release);
        Assert.Contains("gh release view $tag", release); // refuses an existing release
        Assert.Contains("Directory.Build.props Version", release);
    }

    [Fact]
    public void ReleaseWorkflowMarksPrereleasesAndProtectsGitHubLatest()
    {
        var release = Read(".github", "workflows", "release.yml");
        Assert.Contains("prerelease: ${{ needs.validate.outputs.prerelease == 'true' }}", release);
        Assert.Contains("RELEASE_MAKE_LATEST: ${{ needs.validate.outputs.make_latest }}", release);
        Assert.Contains("A prerelease must never change GitHub Latest", release);
        Assert.Contains("releases/latest", release);
        Assert.Contains(".\\scripts\\build-installer.ps1 -Channel $env:RELEASE_CHANNEL -OfficialRelease", release);
        Assert.DoesNotContain("make_latest: true", release);
        Assert.DoesNotContain("make_latest: \"true\"", release);
        Assert.DoesNotContain("draft: false", release);
    }

    [Fact]
    public void ReleaseWorkflowUsesLeastPrivilegeAndSerializesReleases()
    {
        var release = Read(".github", "workflows", "release.yml");
        Assert.Matches(@"(?m)^permissions:\s*\r?\n\s+contents: read\s*$", release);
        Assert.Single(Regex.Matches(release, @"contents: write"));
        Assert.Contains("publish:", Section(release, "jobs")[..Section(release, "jobs").IndexOf("contents: write", StringComparison.Ordinal)]);
        Assert.Contains("concurrency:", release);
        Assert.Contains("cancel-in-progress: false", release);
        Assert.Contains("persist-credentials: false", release);
        // The manual input reaches scripts only through environment variables (no expression injection).
        foreach (Match use in Regex.Matches(release, @"(?m)^.*inputs\.tag.*$"))
        {
            Assert.Matches(@"INPUT_TAG:|ref:|group:|description:|inputs\.tag \|\|", use.Value);
        }
    }

    [Fact]
    public void ReleasesAreCreatedAsDraftsAndPublishedOnlyAfterTheirAssetsAreVerified()
    {
        var release = Read(".github", "workflows", "release.yml");
        var publish = release[release.IndexOf("  publish:", StringComparison.Ordinal)..];
        var draft = publish.IndexOf("draft: true", StringComparison.Ordinal);
        var verify = publish.IndexOf("Verify the draft's assets, then publish it", StringComparison.Ordinal);
        var patch = publish.IndexOf("gh api -X PATCH", StringComparison.Ordinal);
        Assert.True(draft > 0 && verify > draft && patch > verify, "draft → verify assets → publish, in that order");
        Assert.Contains("make_latest: false", publish);                       // a draft never touches Latest
        Assert.Contains("-F draft=false -F \"prerelease=$env:RELEASE_PRERELEASE\" -f \"make_latest=$env:RELEASE_MAKE_LATEST\"", publish);
        Assert.Contains("if (-not $draft.draft) { throw", publish);           // never edits a published release
        Assert.Contains("$asset.digest -ne \"sha256:$digest\"", publish);    // GitHub's digest equals the built file
        Assert.Contains("the installed updaters require it", publish);       // digest present for old updaters
        Assert.Contains("A draft release for $env:RELEASE_TAG already exists", publish);
        Assert.Contains("visible with both assets in the public release list", publish);
        Assert.Contains("Invoke-RestMethod \"https://api.github.com/repos/$env:REPOSITORY/releases?per_page=30\"", publish);
    }

    [Fact]
    public void ReleaseNotesAndTheInstallerComeFromTheSharedScripts()
    {
        var release = Read(".github", "workflows", "release.yml");
        Assert.Contains("./scripts/New-ReleaseNotes.ps1 -Version $info.Version -Format Markdown -Branch $info.Branch", release); // validate
        Assert.Contains("./scripts/New-ReleaseNotes.ps1 -Version $version -Format Markdown -Sha256 $sha256 -Branch $env:RELEASE_BRANCH", release);
        Assert.DoesNotContain("Extract-Changelog.ps1", release);
        Assert.DoesNotContain("StringBuilder", release);                     // no second notes implementation
        var build = release[release.IndexOf("  build:", StringComparison.Ordinal)..release.IndexOf("  publish:", StringComparison.Ordinal)];
        Assert.Contains("fetch-depth: 0", build);                            // build-installer re-checks ancestry
        Assert.Contains("dist/$folder/$($info.InstallerName)", build);
        Assert.Contains("publish/$folder/overlay/MetaQuestTrayTool.Overlay.exe", build);
        Assert.Contains("contains other files", build);

        var installer = Read("scripts", "build-installer.ps1");
        Assert.Contains("New-ReleaseNotes.ps1", installer);
        Assert.Contains("\"/DWhatsNewFile=$($plan.WhatsNewFile)\"", installer);
        Assert.Contains("\"/DSetupOutputDir=$distDir\"", installer);
        Assert.DoesNotContain("installer\\WHATSNEW.txt", installer);         // no tracked file is rewritten by a build
    }

    [Fact]
    public void CiChecksTheBranchReadmeAndPlansEveryChannel()
    {
        var ci = Read(".github", "workflows", "ci.yml");
        Assert.Contains("./scripts/Test-BranchReadme.ps1 -Branch $env:TARGET_BRANCH", ci);
        Assert.Contains("github.event_name == 'pull_request' && github.base_ref || github.ref_name", ci);
        Assert.Contains("./scripts/build-installer.ps1 -Version $test.V -PlanOnly", ci);
        foreach (var version in new[] { "9.9.9'", "9.9.9-beta.1'", "9.9.9-experimental.1'" })
        {
            Assert.Contains(version, ci);
        }
    }

    [Theory]
    [InlineData("ci.yml")]
    [InlineData("codeql.yml")]
    [InlineData("release.yml")]
    [InlineData("cleanup-workflow-runs.yml")]
    public void NoNativeCommandArgumentCarriesEmbeddedQuotes(string workflow)
    {
        // v1.3.0-experimental.1's first publish run failed: pwsh on the Linux runner passed `"…`" inside an argument to
        // gh as \"…\", so the jq filter did not parse. Filter JSON in PowerShell instead of quoting jq expressions.
        var text = Read(".github", "workflows", workflow);
        Assert.DoesNotContain("\\`\"", text);
        foreach (Match jq in Regex.Matches(text, @"--jq\s+(\S+)"))
        {
            Assert.DoesNotContain("\"", jq.Groups[1].Value.Trim('"'));
            Assert.DoesNotContain("'", jq.Groups[1].Value);
        }

        var release = Read(".github", "workflows", "release.yml");
        Assert.Contains("Where-Object { $_.draft -and $_.tag_name -ceq $env:RELEASE_TAG }", release);
    }

    [Theory]
    [InlineData("ci.yml")]
    [InlineData("codeql.yml")]
    [InlineData("release.yml")]
    [InlineData("cleanup-workflow-runs.yml")]
    public void EveryActionIsPinnedToACommit(string workflow)
    {
        var text = Read(".github", "workflows", workflow);
        foreach (Match use in Regex.Matches(text, @"(?m)^\s*-?\s*uses:\s*(\S+)"))
        {
            Assert.Matches(@"@[0-9a-f]{40}$", use.Groups[1].Value);
        }
    }

    [Theory]
    [InlineData("ci.yml")]
    [InlineData("codeql.yml")]
    public void ValidationCoversAllThreePermanentBranches(string workflow)
    {
        var on = Section(Read(".github", "workflows", workflow), "on");
        Assert.Equal(2, Regex.Matches(on, @"branches: \[main, beta, experimental\]").Count);
        Assert.Contains("push:", on);
        Assert.Contains("pull_request:", on);
        Assert.DoesNotContain("tags:", on);
    }

    [Fact]
    public void CiKeepsLockedRestoreCoverageAndVulnerabilityChecks()
    {
        var ci = Read(".github", "workflows", "ci.yml");
        Assert.Contains("dotnet restore MetaQuestTrayTool.sln -r win-x64 --locked-mode", ci);
        Assert.Contains(".\\scripts\\Test-Coverage.ps1", ci);
        Assert.Contains("--vulnerable --include-transitive", ci);
        Assert.Contains("Resolve-ReleaseChannel.ps1", ci);
        Assert.Contains("is not marked as a development build", ci);
        Assert.DoesNotContain("contents: write", ci);
        var codeql = Read(".github", "workflows", "codeql.yml");
        Assert.Contains("schedule:", codeql);
        Assert.Contains("security-events: write", codeql);
    }

    [Fact]
    public void BuildPropsHoldASupportedVersionWithMatchingNumericVersions()
    {
        var props = System.Xml.Linq.XDocument.Parse(Read("Directory.Build.props"));
        string Value(string name) => props.Descendants(name).Single().Value.Trim();
        Assert.True(ReleaseVersion.TryParse(Value("Version"), out var version), "Directory.Build.props Version must be a supported release version.");
        Assert.Equal(version.NumericFileVersion, Value("AssemblyVersion"));
        Assert.Equal(version.NumericFileVersion, Value("FileVersion"));
        // Development builds carry build metadata unless the Release workflow sets OfficialRelease.
        Assert.Contains("<OfficialRelease Condition=\"'$(OfficialRelease)' == ''\">false</OfficialRelease>", Read("Directory.Build.props"));
        Assert.Contains("<InformationalVersion Condition=\"'$(OfficialRelease)' != 'true'\">$(Version)+$(DevelopmentBuildLabel)</InformationalVersion>", Read("Directory.Build.props"));
    }

    [Fact]
    public void InstallerBuildLabelsChannelAndDevelopmentBuilds()
    {
        var script = Read("scripts", "build-installer.ps1");
        Assert.Contains("Resolve-ReleaseChannel.ps1\") -Version $Version", script);
        Assert.Contains("[switch] $OfficialRelease", script);
        Assert.Contains("-p:OfficialRelease=$official", script);
        Assert.Contains("\"/DMyAppChannel=$($release.Channel)\"", script);
        Assert.Contains("\"/DMyAppDevelopmentBuild=1\"", script);
        Assert.Contains("overlay\\MetaQuestTrayTool.Overlay.exe", script);
        Assert.Contains("$expectedProductVersion", script);

        var iss = Read("installer", "MetaQuestTrayTool.iss");
        Assert.Contains("OutputBaseFilename=MetaQuestTrayTool-Setup-{#MyAppVersion}{#MyAppOutputSuffix}", iss);
        Assert.Contains("AppVerName={#MyAppName} {#MyAppVersion}{#MyAppChannelLabel}{#MyAppBuildLabel}", iss);
        Assert.Contains("#define MyAppOutputSuffix \"-dev\"", iss);
        Assert.Contains("#define MyAppBuildLabel \" (development build)\"", iss);
        Assert.Contains("#define MyAppChannelLabel \" (\" + MyAppChannel + \")\"", iss); // every channel, Stable included
        Assert.Contains("#error MyAppChannel must be Stable, Beta or Experimental", iss);
        Assert.Contains("InfoBeforeFile={#WhatsNewFile}", iss);
        Assert.Contains("VersionInfoProductTextVersion={#MyAppVersion}{#MyAppProductTextSuffix}", iss); // fits Windows' 50 characters
        Assert.Contains("$expectedSetupProduct = if ($kind -eq \"official\") { $Version } else { \"$Version+dev\" }", Read("scripts", "build-installer.ps1"));
        Assert.Contains("OutputDir={#SetupOutputDir}", iss);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(iss, @"(?m)^AppId="));
        Assert.Contains("VersionInfoVersion={#MyAppFileVersion}", iss); // numeric Windows field
        Assert.Contains("AppId={#MyAppId}", iss); // same AppId: upgrades keep the install and %AppData% settings
    }

    [Fact]
    public void SetReleaseVersionWritesAllThreeFieldsAndRespectsTheBranch()
    {
        var folder = Path.Combine(TestIsolation.DataDirectory, "props-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var props = Path.Combine(folder, "Directory.Build.props");
        File.Copy(Path.Combine(Root, "Directory.Build.props"), props);
        try
        {
            var ok = RunPowerShell($"& '{Script("Set-ReleaseVersion.ps1")}' -Version 1.3.0-beta.2 -PropsPath '{props}' -Branch beta | Out-Null; 'done'");
            Assert.Equal(0, ok.ExitCode);
            var text = File.ReadAllText(props);
            Assert.Contains("<Version>1.3.0-beta.2</Version>", text);
            Assert.Contains("<AssemblyVersion>1.3.0.0</AssemblyVersion>", text);
            Assert.Contains("<FileVersion>1.3.0.0</FileVersion>", text);

            var wrongBranch = RunPowerShell($"& '{Script("Set-ReleaseVersion.ps1")}' -Version 1.3.0-experimental.1 -PropsPath '{props}' -Branch beta");
            Assert.NotEqual(0, wrongBranch.ExitCode);
            Assert.Contains("belongs on branch 'experimental'", wrongBranch.Output);

            var stableOnHotfix = RunPowerShell($"& '{Script("Set-ReleaseVersion.ps1")}' -Version 1.2.3 -PropsPath '{props}' -Branch hotfix/adb | Out-Null; 'done'");
            Assert.Equal(0, stableOnHotfix.ExitCode);

            var unsupported = RunPowerShell($"& '{Script("Set-ReleaseVersion.ps1")}' -Version 1.3.0-rc.1 -PropsPath '{props}' -AllowBranchMismatch");
            Assert.NotEqual(0, unsupported.ExitCode);
            Assert.Contains("<Version>1.2.3</Version>", File.ReadAllText(props));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static string Script(string name) => Path.Combine(Root, "scripts", name);

    private static Dictionary<string, JsonElement> RunResolveScript()
    {
        var input = Path.Combine(TestIsolation.DataDirectory, "tags-" + Guid.NewGuid().ToString("N") + ".json");
        Directory.CreateDirectory(TestIsolation.DataDirectory);
        File.WriteAllText(input, JsonSerializer.Serialize(TagCases));
        try
        {
            var command =
                "$ErrorActionPreference = 'Stop'; " +
                $"$tags = Get-Content -Raw -LiteralPath '{input}' | ConvertFrom-Json; " +
                "$results = foreach ($t in $tags) { " +
                $"  try {{ $r = & '{Script("Resolve-ReleaseChannel.ps1")}' -Tag $t; " +
                "    [pscustomobject]@{ Tag = $t; Ok = $true; Version = $r.Version; Channel = $r.Channel; Branch = $r.Branch; " +
                "      Prerelease = $r.Prerelease; MakeLatest = $r.MakeLatest; InstallerName = $r.InstallerName; FileVersion = $r.FileVersion } } " +
                "  catch { [pscustomobject]@{ Tag = $t; Ok = $false } } }; " +
                "ConvertTo-Json -InputObject @($results) -Compress";
            var run = RunPowerShell(command);
            Assert.True(run.ExitCode == 0, run.Output);
            using var document = JsonDocument.Parse(run.StandardOutput.Trim());
            return document.RootElement.EnumerateArray().ToDictionary(item => item.GetProperty("Tag").GetString()!, item => item.Clone());
        }
        finally
        {
            File.Delete(input);
        }
    }

    private static (int ExitCode, string Output, string StandardOutput) RunPowerShell(string command)
    {
        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var info = new ProcessStartInfo(powershell)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Root
        };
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

    /// <summary>Text of a top-level YAML key up to the next top-level key.</summary>
    private static string Section(string yaml, string key)
    {
        var match = Regex.Match(yaml, $@"(?ms)^{Regex.Escape(key)}:\s*$(.*?)(?=^\S|\z)");
        Assert.True(match.Success, $"Top-level '{key}:' not found.");
        return match.Groups[1].Value;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MetaQuestTrayTool.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
