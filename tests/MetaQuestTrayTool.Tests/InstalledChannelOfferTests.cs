using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Updates;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// A prerelease installed by hand (for example a Beta Setup run over a Stable install) may offer, once, to switch the
/// update channel to that build's own channel. It never switches without a Yes, never asks for Stable or development
/// builds, and never asks twice for the same version.
/// </summary>
public class InstalledChannelOfferTests
{
    private static InstalledBuild Build(string version) => InstalledBuild.FromInformationalVersion(version);

    [Theory]
    [InlineData("1.3.0-beta.1", ReleaseChannel.Stable, null, ReleaseChannel.Beta)]
    [InlineData("1.3.0-experimental.2", ReleaseChannel.Stable, null, ReleaseChannel.Experimental)]
    [InlineData("1.3.0-experimental.2", ReleaseChannel.Beta, null, ReleaseChannel.Experimental)]
    [InlineData("1.3.0-experimental.3", ReleaseChannel.Stable, "1.3.0-experimental.2", ReleaseChannel.Experimental)] // a newer build asks again
    public void APrereleaseOnAMoreConservativeChannelIsOfferedItsChannel(string installed, ReleaseChannel selected, string? offeredFor, ReleaseChannel expected)
    {
        Assert.Equal(expected, UpdateChannelPresenter.InstalledChannelToOffer(Build(installed), selected, offeredFor));
    }

    [Theory]
    [InlineData("1.2.2", ReleaseChannel.Stable, null)]                       // Stable build
    [InlineData("1.3.0", ReleaseChannel.Stable, null)]
    [InlineData("1.3.0-beta.1", ReleaseChannel.Beta, null)]                  // already on its channel
    [InlineData("1.3.0-beta.1", ReleaseChannel.Experimental, null)]          // Experimental already receives Beta
    [InlineData("1.3.0-experimental.1", ReleaseChannel.Experimental, null)]
    [InlineData("1.3.0-beta.1", ReleaseChannel.Stable, "1.3.0-beta.1")]      // asked once already
    [InlineData("1.3.0-beta.1", ReleaseChannel.Stable, " 1.3.0-beta.1 ")]
    [InlineData("1.3.0-beta.1+dev.experimental.abc1234", ReleaseChannel.Stable, null)] // development build, not a release
    [InlineData("1.3.0-rc.1", ReleaseChannel.Stable, null)]                  // unrecognized label
    public void NothingIsOfferedOtherwise(string installed, ReleaseChannel selected, string? offeredFor)
    {
        Assert.Null(UpdateChannelPresenter.InstalledChannelToOffer(Build(installed), selected, offeredFor));
    }

    [Fact]
    public void TheOfferExplainsTheConsequenceAndThatNoKeepsTheChannel()
    {
        var text = UpdateChannelPresenter.OfferInstalledChannel(Build("1.3.0-beta.1"), ReleaseChannel.Stable, ReleaseChannel.Beta);
        Assert.StartsWith("This PC runs Meta Quest Tray Tool v1.3.0-beta.1, a Beta build, but your update channel is Stable.", text);
        Assert.Contains("will not offer newer Beta builds", text);
        Assert.Contains("(v1.3.0 or later)", text);
        Assert.Contains("Switch the update channel to Beta?", text);
        Assert.Contains(ReleaseChannels.Description(ReleaseChannel.Beta), text);
        Assert.Contains("No keeps Stable", text);
        Assert.Contains("Nothing is installed either way", text);
        Assert.Contains("asked once for this version", text);

        var fromBeta = UpdateChannelPresenter.OfferInstalledChannel(Build("1.3.0-experimental.2"), ReleaseChannel.Beta, ReleaseChannel.Experimental);
        Assert.Contains("(v1.3.0-beta.1 or later)", fromBeta);
        Assert.Contains("v1.3.0-experimental.2, an Experimental build,", fromBeta);
    }

    [Fact]
    public void TheOfferMarkerIsStoredTolerantlyAndKeptFromThisPcOnImport()
    {
        var settings = new AppSettings();
        settings.Tray.InstalledChannelOfferShownFor = "1.3.0-beta.1";
        var reloaded = SettingsService.DeserializeSettings(SettingsService.SerializeSettings(settings))!;
        Assert.Equal("1.3.0-beta.1", reloaded.Tray.InstalledChannelOfferShownFor);

        var odd = SettingsService.DeserializeSettings("""{ "Tray": { "InstalledChannelOfferShownFor": 7, "Theme": "Dark" }, "Profiles": [] }""")!;
        Assert.Equal("7", odd.Tray.InstalledChannelOfferShownFor);
        Assert.Equal(AppTheme.Dark, odd.Tray.Theme);

        var current = new AppSettings();
        current.Tray.InstalledChannelOfferShownFor = "1.3.0-experimental.4";
        var imported = new AppSettings();
        imported.Tray.InstalledChannelOfferShownFor = "1.3.0-beta.1";
        SettingsService.SanitizeImported(imported, current);
        Assert.Equal("1.3.0-experimental.4", imported.Tray.InstalledChannelOfferShownFor);
    }

    [Fact]
    public void ASettingsFileWithoutTheMarkerMeansNothingWasOfferedYet()
    {
        var settings = SettingsService.DeserializeSettings("""{ "Tray": { "Theme": "Light" }, "Profiles": [] }""")!;
        Assert.Null(settings.Tray.InstalledChannelOfferShownFor);
        Assert.Equal(ReleaseChannel.Stable, settings.Tray.SelectedUpdateChannel);
    }
}
