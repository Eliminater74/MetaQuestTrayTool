using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services.Updates;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// The project's release identifiers and their order (docs/RELEASE-CHANNELS.md): numeric base first, then
/// Experimental → Beta → Stable for one base, then the iteration as a number. Generic SemVer would order the labels
/// "beta" &lt; "experimental" as text, which is the wrong way round here.
/// </summary>
public class ReleaseVersionTests
{
    [Theory]
    [InlineData("1.2.2", 1, 2, 2, ReleaseChannel.Stable, 0)]
    [InlineData("0.0.0", 0, 0, 0, ReleaseChannel.Stable, 0)]
    [InlineData("1.3.0-beta.1", 1, 3, 0, ReleaseChannel.Beta, 1)]
    [InlineData("1.3.0-beta.12", 1, 3, 0, ReleaseChannel.Beta, 12)]
    [InlineData("1.3.0-experimental.1", 1, 3, 0, ReleaseChannel.Experimental, 1)]
    [InlineData("2.10.300-experimental.999", 2, 10, 300, ReleaseChannel.Experimental, 999)]
    [InlineData("65534.65534.65534", 65534, 65534, 65534, ReleaseChannel.Stable, 0)]
    public void SupportedVersionsParse(string text, int major, int minor, int patch, ReleaseChannel channel, int iteration)
    {
        Assert.True(ReleaseVersion.TryParse(text, out var version));
        Assert.Equal((major, minor, patch, channel, iteration), (version.Major, version.Minor, version.Patch, version.Channel, version.Iteration));
        Assert.Equal(text, version.ToString());
        Assert.Equal("v" + text, version.Tag);
        Assert.Equal(channel != ReleaseChannel.Stable, version.IsPrerelease);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("v1.2.3")] // a version has no prefix; tags are parsed with TryParseTag
    [InlineData("01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.2.03")]
    [InlineData("1.3.0-beta")]
    [InlineData("1.3.0-beta.0")]
    [InlineData("1.3.0-beta.01")]
    [InlineData("1.3.0-Beta.1")]
    [InlineData("1.3.0-BETA.1")]
    [InlineData("1.3.0-rc.1")]
    [InlineData("1.3.0-alpha.1")]
    [InlineData("1.3.0-preview.1")]
    [InlineData("1.3.0-beta.1.1")]
    [InlineData("1.3.0-beta-1")]
    [InlineData("1.3.0-experimental")]
    [InlineData("1.3.0+dev")]
    [InlineData("1.3.0-beta.1+build.5")]
    [InlineData(" 1.3.0")]
    [InlineData("1.3.0 ")]
    [InlineData("1.3.0\n")]
    [InlineData("1.3.0-beta.1\n")]
    [InlineData("１.３.０")] // full-width digits
    [InlineData("65535.0.0")]
    [InlineData("1.3.0-beta.9999999999")]
    public void UnsupportedVersionsAreRefused(string? text)
    {
        Assert.False(ReleaseVersion.TryParse(text, out _));
    }

    [Theory]
    [InlineData("v1.2.2", true)]
    [InlineData("v1.3.0-beta.1", true)]
    [InlineData("v1.3.0-experimental.4", true)]
    [InlineData("V1.2.2", false)]
    [InlineData("1.2.2", false)]
    [InlineData("vv1.2.2", false)]
    [InlineData("v", false)]
    [InlineData("release-1.2.2", false)]
    [InlineData("v1.2.0-rc.1", false)]
    public void TagsNeedALowerCaseVAndASupportedVersion(string tag, bool valid)
    {
        Assert.Equal(valid, ReleaseVersion.TryParseTag(tag, out _));
    }

    [Theory]
    // Different base versions: the number decides.
    [InlineData("1.2.2", "1.2.3")]
    [InlineData("1.2.9", "1.2.10")]
    [InlineData("1.9.0", "1.10.0")]
    [InlineData("1.99.99", "2.0.0")]
    [InlineData("1.2.2", "1.3.0-experimental.1")]
    [InlineData("1.2.2-beta.9", "1.2.3-experimental.1")]
    // Same base: Experimental < Beta < Stable (promotion order).
    [InlineData("1.3.0-experimental.1", "1.3.0-beta.1")]
    [InlineData("1.3.0-experimental.99", "1.3.0-beta.1")]
    [InlineData("1.3.0-beta.1", "1.3.0")]
    [InlineData("1.3.0-beta.99", "1.3.0")]
    [InlineData("1.3.0-experimental.5", "1.3.0")]
    // Same channel: the iteration is a number, so 10 > 9.
    [InlineData("1.3.0-beta.9", "1.3.0-beta.10")]
    [InlineData("1.3.0-experimental.9", "1.3.0-experimental.10")]
    [InlineData("1.3.0-experimental.2", "1.3.0-experimental.11")]
    public void OlderSortsBeforeNewer(string older, string newer)
    {
        Assert.True(ReleaseVersion.TryParse(older, out var a));
        Assert.True(ReleaseVersion.TryParse(newer, out var b));
        Assert.True(a < b, $"{older} should be older than {newer}");
        Assert.True(b > a);
        Assert.True(a.CompareTo(b) < 0);
        Assert.True(b.CompareTo(a) > 0);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void MaturityOrderIsNotGenericSemVerLabelOrder()
    {
        // Generic SemVer compares prerelease labels as text: "beta" < "experimental".
        Assert.True(string.CompareOrdinal("beta", "experimental") < 0);
        ReleaseVersion.TryParse("1.3.0-beta.1", out var beta);
        ReleaseVersion.TryParse("1.3.0-experimental.1", out var experimental);
        // This project promotes Experimental → Beta, so the Beta build is the newer one.
        Assert.True(beta > experimental);
        Assert.True(ReleaseVersion.MaturityRank(ReleaseChannel.Experimental) < ReleaseVersion.MaturityRank(ReleaseChannel.Beta));
        Assert.True(ReleaseVersion.MaturityRank(ReleaseChannel.Beta) < ReleaseVersion.MaturityRank(ReleaseChannel.Stable));
    }

    [Fact]
    public void EqualVersionsCompareEqual()
    {
        ReleaseVersion.TryParse("1.3.0-beta.2", out var a);
        ReleaseVersion.TryParse("1.3.0-beta.2", out var b);
        Assert.Equal(a, b);
        Assert.Equal(0, a.CompareTo(b));
        Assert.True(a <= b && a >= b);
    }

    [Fact]
    public void SortingAMixedListFollowsThePromotionOrder()
    {
        var shuffled = new[]
        {
            "1.3.0", "1.2.2", "1.3.0-beta.10", "1.3.0-experimental.1", "1.3.0-beta.2", "1.3.1-experimental.1",
            "1.3.0-experimental.10", "1.3.0-experimental.9", "1.2.10"
        };
        var sorted = shuffled.Select(text => { ReleaseVersion.TryParse(text, out var v); return v; }).Order().Select(v => v.ToString());
        Assert.Equal(
            ["1.2.2", "1.2.10", "1.3.0-experimental.1", "1.3.0-experimental.9", "1.3.0-experimental.10", "1.3.0-beta.2", "1.3.0-beta.10", "1.3.0", "1.3.1-experimental.1"],
            sorted);
    }

    [Theory]
    [InlineData("1.3.0", "MetaQuestTrayTool-Setup-1.3.0.exe", "1.3.0.0")]
    [InlineData("1.3.0-beta.1", "MetaQuestTrayTool-Setup-1.3.0-beta.1.exe", "1.3.0.0")]
    [InlineData("1.3.0-experimental.1", "MetaQuestTrayTool-Setup-1.3.0-experimental.1.exe", "1.3.0.0")]
    public void InstallerNamesKeepTheLabelAndFileVersionsStayNumeric(string text, string installer, string fileVersion)
    {
        ReleaseVersion.TryParse(text, out var version);
        Assert.Equal(installer, version.InstallerFileName);
        Assert.Equal(installer + ".sha256.txt", version.ChecksumFileName);
        Assert.Equal(fileVersion, version.NumericFileVersion);
        Assert.True(Version.TryParse(version.NumericFileVersion, out _));
    }

    [Fact]
    public void TheConstructorRefusesInconsistentIdentifiers()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReleaseVersion(1, 2, 3, ReleaseChannel.Stable, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReleaseVersion(1, 2, 3, ReleaseChannel.Beta, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReleaseVersion(1, 2, 3, (ReleaseChannel)7, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReleaseVersion(-1, 2, 3));
    }

    [Theory]
    [InlineData("1.2.2", "1.2.2", ReleaseChannel.Stable, false, null)]
    [InlineData("1.2.2+dev", "1.2.2", ReleaseChannel.Stable, true, "dev")]
    [InlineData("1.3.0-experimental.2+dev.experimental.abc1234", "1.3.0-experimental.2", ReleaseChannel.Experimental, true, "dev.experimental.abc1234")]
    [InlineData("1.3.0-beta.1", "1.3.0-beta.1", ReleaseChannel.Beta, false, null)]
    public void InstalledBuildReadsItsOwnChannelAndDevelopmentMarker(string informational, string label, ReleaseChannel channel, bool development, string? metadata)
    {
        var build = InstalledBuild.FromInformationalVersion(informational);
        Assert.Equal(label, build.Label);
        Assert.Equal(channel, build.Channel);
        Assert.Equal(development, build.IsDevelopmentBuild);
        Assert.Equal(metadata, build.BuildMetadata);
        Assert.Equal(build.Version, build.ComparableVersion);
        Assert.Contains(ReleaseChannels.DisplayName(channel), build.Describe());
        Assert.Equal(development, build.Describe().Contains("development build", StringComparison.Ordinal));
    }

    [Fact]
    public void AnUnrecognizedInstalledLabelComparesAsTheLowestPrereleaseOfItsBase()
    {
        var build = InstalledBuild.FromInformationalVersion("1.3.0-rc.1");
        Assert.Null(build.Channel);
        Assert.Equal("Unrecognized", build.ChannelName);
        Assert.Equal("1.3.0-experimental.1", build.ComparableVersion?.ToString());

        var garbage = InstalledBuild.FromInformationalVersion("not-a-version");
        Assert.Null(garbage.ComparableVersion);

        var fromAssembly = InstalledBuild.FromInformationalVersion(null, new Version(1, 2, 2, 0));
        Assert.Equal("1.2.2", fromAssembly.Label);
        Assert.False(fromAssembly.IsDevelopmentBuild);
    }

    [Fact]
    public void TheTestedAssemblyIsADevelopmentBuild()
    {
        // dotnet build / test never set OfficialRelease, so the build under test must not pass for a release.
        Assert.True(InstalledBuild.Current.IsDevelopmentBuild);
        Assert.Equal(AppInfo.Version, InstalledBuild.Current.Label);
        Assert.NotNull(InstalledBuild.Current.Channel);
    }
}
