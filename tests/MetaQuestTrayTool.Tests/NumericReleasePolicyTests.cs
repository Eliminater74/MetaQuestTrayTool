using System.Text.RegularExpressions;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// REL-002 / REL-007: the next public release is v1.2.1 (numeric, no suffix). The released v1.2.0-beta.1 rules
/// below were read from tag v1.2.0-beta.1 (UpdateService.cs): it skips any prerelease-flagged or suffixed tag as
/// "up to date", accepts only ^v\d+\.\d+\.\d+$, compares numbers after dropping its own suffix, and requires the
/// asset MetaQuestTrayTool-Setup-{Major}.{Minor}.{Build}.exe with a GitHub sha256 digest.
/// </summary>
public class NumericReleasePolicyTests
{
    private static bool ReleasedBetaAcceptsTag(string tag) => Regex.IsMatch(tag, @"^v\d+\.\d+\.\d+$");

    private static bool ReleasedBetaSeesNewer(string tag) =>
        ReleasedBetaAcceptsTag(tag) && Version.Parse(tag[1..]) > new Version(1, 2, 0);

    [Theory]
    [InlineData("v1.2.1", true)]
    [InlineData("v1.3.0", true)]
    [InlineData("v1.2.0", false)]
    [InlineData("v1.2.0-beta.2", false)]
    [InlineData("v1.2.1-rc.1", false)]
    public void ReleasedBetaOneReachesANumericV121ButNotASameNumberOrSuffixedTag(string tag, bool reaches)
    {
        Assert.Equal(reaches, ReleasedBetaSeesNewer(tag));
    }

    [Fact]
    public void TheCurrentUpdaterOffersV121ToBetaOneAndNamesTheSameAssetTheReleasedBetaExpects()
    {
        Assert.True(UpdateService.IsNewerRelease("1.2.0-beta.1", "v1.2.1"));
        Assert.True(UpdateService.IsReleaseTag("v1.2.1"));
        Assert.True(UpdateService.IsStableReleaseTag("v1.2.1"));
        Assert.Equal("MetaQuestTrayTool-Setup-1.2.1.exe", UpdateService.InstallerFileNameForTag("v1.2.1"));
        var v = Version.Parse("1.2.1");
        Assert.Equal($"MetaQuestTrayTool-Setup-{v.Major}.{v.Minor}.{v.Build}.exe", UpdateService.InstallerFileNameForTag("v1.2.1"));

        UpdateCheckResult Make(string fileName, string url) => new()
        {
            CurrentVersion = new Version(1, 2, 0),
            CurrentDisplayVersion = "1.2.0-beta.1",
            LatestVersion = v,
            TagName = "v1.2.1",
            InstallerFileName = fileName,
            InstallerDownloadUrl = new Uri(url),
            InstallerSha256 = new string('a', 64),
            InstallerSize = 1024
        };
        var release = $"https://github.com/{UpdateService.Owner}/{UpdateService.Repo}/releases/download/v1.2.1/";
        Assert.True(UpdateService.IsTrustedInstallerAsset(Make("MetaQuestTrayTool-Setup-1.2.1.exe", release + "MetaQuestTrayTool-Setup-1.2.1.exe")));
        Assert.False(UpdateService.IsTrustedInstallerAsset(Make("MetaQuestTrayTool-Setup-1.2.1-beta.exe", release + "MetaQuestTrayTool-Setup-1.2.1-beta.exe")));
        Assert.False(UpdateService.IsTrustedInstallerAsset(Make("MetaQuestTrayTool-Setup-1.2.1.exe", "https://github.com/someone/fork/releases/download/v1.2.1/MetaQuestTrayTool-Setup-1.2.1.exe")));
        Assert.False(UpdateService.IsTrustedInstallerAsset(Make("MetaQuestTrayTool-Setup-1.2.1.exe", "https://objects.githubusercontent.com/v1.2.1/MetaQuestTrayTool-Setup-1.2.1.exe")));
    }

    [Theory]
    [InlineData("1.2.1", "v1.2.1", false)]
    [InlineData("1.2.1", "v1.2.1-rc.1", false)]
    [InlineData("1.2.1-rc.1", "v1.2.1", true)]
    [InlineData("1.2.1-rc.1", "v1.2.1-rc.2", true)]
    [InlineData("1.2.1", "v1.2.0", false)]
    [InlineData("1.2.1", "v1.10.0", true)]
    [InlineData("1.2.1", "1.2.2", true)]
    [InlineData("1.2.1", "v1.2", false)]
    [InlineData("1.2.1", "latest", false)]
    [InlineData("garbage", "v9.9.9", false)]
    public void NumericVersionsStillHandleReleaseCandidatesAndMalformedTags(string installed, string published, bool newer)
    {
        Assert.Equal(newer, UpdateService.IsNewerRelease(installed, published));
    }
}
