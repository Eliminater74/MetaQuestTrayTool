using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

public class UpdateInstallerTrustTests
{
    [Theory]
    [InlineData("v1.2.0-beta.1", "1.2.0", "MetaQuestTrayTool-Setup-1.2.0-beta.1.exe")]
    [InlineData("v1.2.0-beta.2", "1.2.0", "MetaQuestTrayTool-Setup-1.2.0-beta.2.exe")]
    [InlineData("v1.2.0-rc.1", "1.2.0", "MetaQuestTrayTool-Setup-1.2.0-rc.1.exe")]
    [InlineData("v1.2.0", "1.2.0", "MetaQuestTrayTool-Setup-1.2.0.exe")]
    [InlineData("v1.1.37", "1.1.37", "MetaQuestTrayTool-Setup-1.1.37.exe")]
    public void ReleaseWorkflowInstallerNamesAreTrusted(string tag, string version, string fileName)
    {
        // The update check selects this exact asset name for the tag. The download step must accept it.
        Assert.Equal(fileName, UpdateService.InstallerFileNameForTag(tag));
        Assert.True(UpdateService.IsTrustedInstallerAsset(Result(tag, version, fileName)));
    }

    [Fact]
    public void BetaTagDoesNotAcceptTheNumericOnlyInstallerName()
    {
        // A file without the beta suffix is not the asset published for the beta tag.
        Assert.False(UpdateService.IsTrustedInstallerAsset(Result("v1.2.0-beta.1", "1.2.0", "MetaQuestTrayTool-Setup-1.2.0.exe")));
    }

    [Theory]
    [InlineData("http://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.0/MetaQuestTrayTool-Setup-1.2.0.exe")]
    [InlineData("https://example.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.0/MetaQuestTrayTool-Setup-1.2.0.exe")]
    [InlineData("https://github.com/SomeoneElse/MetaQuestTrayTool/releases/download/v1.2.0/MetaQuestTrayTool-Setup-1.2.0.exe")]
    [InlineData("https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.1.0/MetaQuestTrayTool-Setup-1.2.0.exe")]
    [InlineData("https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.0/other.exe")]
    [InlineData("https://github.com/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.0/MetaQuestTrayTool-Setup-1.2.0.exe?redirect=1")]
    [InlineData("https://github.com:8443/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.0/MetaQuestTrayTool-Setup-1.2.0.exe")]
    [InlineData("https://github.com/x/Eliminater74/MetaQuestTrayTool/releases/download/v1.2.0/MetaQuestTrayTool-Setup-1.2.0.exe")]
    public void UntrustedLocationsAreRefused(string url)
    {
        var result = Result("v1.2.0", "1.2.0", "MetaQuestTrayTool-Setup-1.2.0.exe", new Uri(url));
        Assert.False(UpdateService.IsTrustedInstallerAsset(result));
    }

    [Theory]
    [InlineData("v1.2.0", "1.2.1", "MetaQuestTrayTool-Setup-1.2.0.exe")]
    [InlineData("1.2.0", "1.2.0", "MetaQuestTrayTool-Setup-1.2.0.exe")]
    [InlineData("v1.2.0", "1.2.0", "..\\MetaQuestTrayTool-Setup-1.2.0.exe")]
    [InlineData(null, "1.2.0", "MetaQuestTrayTool-Setup-1.2.0.exe")]
    public void MismatchedTagVersionOrNameIsRefused(string? tag, string version, string fileName)
    {
        var url = new Uri($"https://github.com/{UpdateService.Owner}/{UpdateService.Repo}/releases/download/v1.2.0/MetaQuestTrayTool-Setup-1.2.0.exe");
        Assert.False(UpdateService.IsTrustedInstallerAsset(Result(tag, version, fileName, url)));
    }

    private static UpdateCheckResult Result(string? tag, string version, string fileName, Uri? url = null) => new()
    {
        CurrentVersion = new Version(1, 1, 37),
        CurrentDisplayVersion = "1.1.37",
        LatestVersion = Version.Parse(version),
        TagName = tag,
        InstallerFileName = fileName,
        InstallerDownloadUrl = url ?? new Uri($"https://github.com/{UpdateService.Owner}/{UpdateService.Repo}/releases/download/{tag}/{fileName}"),
        InstallerSha256 = new string('a', 64),
        InstallerSize = 1024
    };
}
