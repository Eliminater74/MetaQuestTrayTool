using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services.Updates;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Cumulative channel eligibility, the choice of the update to offer, and every channel transition. An update is
/// offered only when it is eligible and strictly newer than the installed build, so no transition downgrades.
/// </summary>
public class ReleaseChannelEligibilityTests
{
    [Theory]
    [InlineData(ReleaseChannel.Stable, ReleaseChannel.Stable, true)]
    [InlineData(ReleaseChannel.Stable, ReleaseChannel.Beta, false)]
    [InlineData(ReleaseChannel.Stable, ReleaseChannel.Experimental, false)]
    [InlineData(ReleaseChannel.Beta, ReleaseChannel.Stable, true)]
    [InlineData(ReleaseChannel.Beta, ReleaseChannel.Beta, true)]
    [InlineData(ReleaseChannel.Beta, ReleaseChannel.Experimental, false)]
    [InlineData(ReleaseChannel.Experimental, ReleaseChannel.Stable, true)]
    [InlineData(ReleaseChannel.Experimental, ReleaseChannel.Beta, true)]
    [InlineData(ReleaseChannel.Experimental, ReleaseChannel.Experimental, true)]
    public void EligibilityMatrix(ReleaseChannel selected, ReleaseChannel release, bool eligible)
    {
        Assert.Equal(eligible, ReleaseChannels.IsEligible(selected, release));
    }

    [Fact]
    public void UndefinedChannelsAreNeverEligible()
    {
        Assert.False(ReleaseChannels.IsEligible((ReleaseChannel)9, ReleaseChannel.Stable));
        Assert.False(ReleaseChannels.IsEligible(ReleaseChannel.Experimental, (ReleaseChannel)9));
    }

    [Theory]
    [InlineData("Stable", ReleaseChannel.Stable, true)]
    [InlineData("beta", ReleaseChannel.Beta, true)]
    [InlineData("  EXPERIMENTAL ", ReleaseChannel.Experimental, true)]
    [InlineData("", ReleaseChannel.Stable, false)]
    [InlineData(null, ReleaseChannel.Stable, false)]
    [InlineData("1", ReleaseChannel.Stable, false)]
    [InlineData("Nightly", ReleaseChannel.Stable, false)]
    [InlineData("Preview", ReleaseChannel.Stable, false)]
    [InlineData("Stable;Beta", ReleaseChannel.Stable, false)]
    public void StoredChannelTextIsParsedStrictlyAndDefaultsToStable(string? text, ReleaseChannel expected, bool valid)
    {
        Assert.Equal(valid, ReleaseChannels.TryParse(text, out var parsed));
        Assert.Equal(expected, parsed);
        Assert.Equal(expected, ReleaseChannels.ParseOrDefault(text));
    }

    private static readonly string[] Published =
    [
        "v1.2.1", "v1.2.2", "v1.3.0-experimental.1", "v1.3.0-experimental.2", "v1.3.0-beta.1"
    ];

    private static IReadOnlyList<ReleaseCandidate> Releases(params string[] tags) =>
        (tags.Length == 0 ? Published : tags).Select(FakeGitHub.Candidate).ToList();

    private static InstalledBuild Installed(string version) => InstalledBuild.FromInformationalVersion(version);

    [Theory]
    // Stable users only ever see Stable.
    [InlineData("1.2.2", ReleaseChannel.Stable, UpdateDecisionKind.UpToDate, null)]
    [InlineData("1.2.1", ReleaseChannel.Stable, UpdateDecisionKind.UpdateAvailable, "v1.2.2")]
    // Beta users get Beta and Stable, never Experimental.
    [InlineData("1.2.2", ReleaseChannel.Beta, UpdateDecisionKind.UpdateAvailable, "v1.3.0-beta.1")]
    // Experimental users get the highest of all three.
    [InlineData("1.2.2", ReleaseChannel.Experimental, UpdateDecisionKind.UpdateAvailable, "v1.3.0-beta.1")]
    [InlineData("1.3.0-experimental.1", ReleaseChannel.Experimental, UpdateDecisionKind.UpdateAvailable, "v1.3.0-beta.1")]
    [InlineData("1.3.0-beta.1", ReleaseChannel.Experimental, UpdateDecisionKind.UpToDate, null)]
    public void TheHighestEligibleNewerReleaseIsOffered(string installed, ReleaseChannel selected, UpdateDecisionKind kind, string? offer)
    {
        var decision = UpdateSelector.Decide(Installed(installed), selected, Releases());
        Assert.Equal(kind, decision.Kind);
        Assert.Equal(offer, decision.Offer?.Tag);
        if (decision.Offer is { } offered)
        {
            Assert.True(ReleaseChannels.IsEligible(selected, offered.Channel));
        }
    }

    [Fact]
    public void StableUsersNeverReceiveBetaOrExperimentalEvenWhenTheyAreNewer()
    {
        var decision = UpdateSelector.Decide(Installed("1.2.2"), ReleaseChannel.Stable,
            Releases("v1.2.2", "v1.4.0-beta.3", "v1.5.0-experimental.1"));
        Assert.Equal(UpdateDecisionKind.UpToDate, decision.Kind);
        Assert.Null(decision.Offer);
        Assert.Equal(2, decision.NewerOnOtherChannels);
    }

    [Fact]
    public void BetaUsersNeverReceiveExperimental()
    {
        var decision = UpdateSelector.Decide(Installed("1.3.0-beta.1"), ReleaseChannel.Beta,
            Releases("v1.2.2", "v1.3.0-beta.1", "v1.3.0-experimental.9", "v1.4.0-experimental.1"));
        Assert.Equal(UpdateDecisionKind.UpToDate, decision.Kind);
        Assert.Equal("v1.3.0-beta.1", decision.NewestEligible?.Tag);
    }

    [Fact]
    public void ExperimentalPromotionToBetaIsOffered()
    {
        // Installed v1.3.0-experimental.2, available v1.3.0-beta.1: the Beta build is the promotion of that work.
        var decision = UpdateSelector.Decide(Installed("1.3.0-experimental.2"), ReleaseChannel.Experimental,
            Releases("v1.3.0-experimental.2", "v1.3.0-beta.1"));
        Assert.Equal("v1.3.0-beta.1", decision.Offer?.Tag);
        Assert.True(decision.Comparison > 0);
    }

    [Fact]
    public void BetaUsersReceiveTheFinalStableRelease()
    {
        var decision = UpdateSelector.Decide(Installed("1.3.0-beta.5"), ReleaseChannel.Beta,
            Releases("v1.3.0-beta.5", "v1.3.0"));
        Assert.Equal("v1.3.0", decision.Offer?.Tag);
    }

    [Fact]
    public void MultiDigitIterationsAreComparedAsNumbers()
    {
        var decision = UpdateSelector.Decide(Installed("1.3.0-experimental.9"), ReleaseChannel.Experimental,
            Releases("v1.3.0-experimental.9", "v1.3.0-experimental.10", "v1.3.0-experimental.2"));
        Assert.Equal("v1.3.0-experimental.10", decision.Offer?.Tag);
    }

    [Fact]
    public void DuplicateVersionsAreReportedAndOnlyTheFirstIsUsed()
    {
        var first = FakeGitHub.Candidate("v1.3.0");
        var duplicate = first with { Notes = "second copy" };
        var decision = UpdateSelector.Decide(Installed("1.2.2"), ReleaseChannel.Stable, [first, duplicate]);
        Assert.Same(first, decision.Offer);
        Assert.Single(decision.Duplicates);
    }

    [Fact]
    public void EmptyAndIneligibleListsOfferNothing()
    {
        Assert.Equal(UpdateDecisionKind.NoEligibleRelease, UpdateSelector.Decide(Installed("1.2.2"), ReleaseChannel.Stable, []).Kind);
        var onlyExperimental = UpdateSelector.Decide(Installed("1.2.2"), ReleaseChannel.Beta, Releases("v1.3.0-experimental.1"));
        Assert.Equal(UpdateDecisionKind.NoEligibleRelease, onlyExperimental.Kind);
        Assert.Equal(1, onlyExperimental.NewerOnOtherChannels);
        Assert.Null(onlyExperimental.Offer);
    }

    [Fact]
    public void AnInstalledVersionWithoutANumericBaseIsNotCompared()
    {
        var decision = UpdateSelector.Decide(InstalledBuild.FromInformationalVersion("garbage"), ReleaseChannel.Stable, Releases());
        Assert.Equal(UpdateDecisionKind.InstalledVersionUnrecognized, decision.Kind);
        Assert.Null(decision.Offer);
    }

    [Fact]
    public void AnOlderStableIsNeverAdvertisedAsAnUpgrade()
    {
        var decision = UpdateSelector.Decide(Installed("1.3.0-experimental.2"), ReleaseChannel.Stable, Releases());
        Assert.Equal(UpdateDecisionKind.InstalledNewerThanChannel, decision.Kind);
        Assert.Null(decision.Offer);
        Assert.Equal("v1.2.2", decision.NewestEligible?.Tag);
        Assert.True(decision.Comparison < 0);
    }

    // ---- Channel transitions -------------------------------------------------------------------------

    public static TheoryData<string, ReleaseChannel, ReleaseChannel, string?> Transitions => new()
    {
        // installed, from, to, offer after switching (catalog: Published)
        { "1.2.2", ReleaseChannel.Stable, ReleaseChannel.Beta, "v1.3.0-beta.1" },
        { "1.2.2", ReleaseChannel.Stable, ReleaseChannel.Experimental, "v1.3.0-beta.1" },
        { "1.3.0-beta.1", ReleaseChannel.Beta, ReleaseChannel.Stable, null },
        { "1.3.0-beta.1", ReleaseChannel.Beta, ReleaseChannel.Experimental, null },
        { "1.3.0-experimental.2", ReleaseChannel.Experimental, ReleaseChannel.Beta, "v1.3.0-beta.1" },
        { "1.3.0-experimental.2", ReleaseChannel.Experimental, ReleaseChannel.Stable, null },
        { "1.3.0-experimental.1", ReleaseChannel.Experimental, ReleaseChannel.Experimental, "v1.3.0-beta.1" },
    };

    [Theory]
    [MemberData(nameof(Transitions))]
    public void SwitchingChannelsNeverDowngrades(string installed, ReleaseChannel from, ReleaseChannel to, string? offer)
    {
        _ = from;
        var build = Installed(installed);
        var decision = UpdateSelector.Decide(build, to, Releases());
        Assert.Equal(offer, decision.Offer?.Tag);
        if (decision.Offer is { } offered)
        {
            Assert.True(offered.Version > build.ComparableVersion!.Value, "an offer must be newer than the installed build");
        }
        else
        {
            Assert.NotEqual(UpdateDecisionKind.UpdateAvailable, decision.Kind);
        }
    }

    [Fact]
    public void ADownloadIsReCheckedAgainstTheChannelSelectedAtInstallTime()
    {
        var build = Installed("1.2.2");
        ReleaseVersion.TryParse("1.3.0-beta.1", out var beta);
        Assert.True(UpdateSelector.MayInstall(build, ReleaseChannel.Beta, beta, out _));
        // The user switched back to Stable while the Beta installer downloaded.
        Assert.False(UpdateSelector.MayInstall(build, ReleaseChannel.Stable, beta, out var reason));
        Assert.Contains("Stable", reason);
        Assert.Contains("v1.3.0-beta.1 is a Beta build", reason);
        ReleaseVersion.TryParse("1.3.0-experimental.1", out var experimental);
        Assert.False(UpdateSelector.MayInstall(build, ReleaseChannel.Beta, experimental, out var experimentalReason));
        Assert.Contains("v1.3.0-experimental.1 is an Experimental build", experimentalReason);
    }

    [Fact]
    public void InstallIsRefusedForAnEqualOrOlderRelease()
    {
        var build = Installed("1.3.0-beta.2");
        ReleaseVersion.TryParse("1.3.0-beta.2", out var same);
        ReleaseVersion.TryParse("1.3.0-beta.1", out var older);
        ReleaseVersion.TryParse("1.2.2", out var stable);
        Assert.False(UpdateSelector.MayInstall(build, ReleaseChannel.Experimental, same, out _));
        Assert.False(UpdateSelector.MayInstall(build, ReleaseChannel.Experimental, older, out var reason));
        Assert.Contains("never downgrades", reason);
        Assert.False(UpdateSelector.MayInstall(build, ReleaseChannel.Stable, stable, out _));
    }

    [Fact]
    public void APrivateCandidateCanOnlyBeReplacedByAStrictlyNewerEligibleRelease()
    {
        var build = Installed("1.3.0-experimental.1+private.345ed8e");
        ReleaseVersion.TryParse("1.3.0-experimental.1", out var same);
        ReleaseVersion.TryParse("1.2.2", out var older);
        ReleaseVersion.TryParse("1.3.0-experimental.2", out var later);
        Assert.True(build.IsPrivateCandidate);
        Assert.Contains("private testing build", UpdateChannelPresenter.InstalledText(build));
        Assert.False(UpdateSelector.MayInstall(build, ReleaseChannel.Experimental, same, out _));
        Assert.False(UpdateSelector.MayInstall(build, ReleaseChannel.Experimental, older, out _));
        Assert.False(UpdateSelector.MayInstall(build, ReleaseChannel.Stable, later, out _));
        Assert.True(UpdateSelector.MayInstall(build, ReleaseChannel.Experimental, later, out _));
    }

    [Fact]
    public void TheDowngradeExplanationSaysNothingIsDowngraded()
    {
        ReleaseVersion.TryParse("1.2.2", out var stable);
        var text = UpdateSelector.DescribeNoDowngrade(Installed("1.3.0-experimental.2"), ReleaseChannel.Stable, stable);
        Assert.Contains("Your update channel is Stable", text);
        Assert.Contains("Experimental version (v1.3.0-experimental.2) is newer than the newest Stable release (v1.2.2)", text);
        Assert.Contains("Automatic downgrading will not occur", text);
    }

    // ---- Channel selector text -----------------------------------------------------------------------

    [Fact]
    public void SelectorOptionsMatchTheAgreedWording()
    {
        Assert.Equal(["Stable (Recommended)", "Beta", "Experimental"], ReleaseChannels.All.Select(ReleaseChannels.OptionLabel));
        Assert.Equal("Receive official production releases only. Recommended for most users.", ReleaseChannels.Description(ReleaseChannel.Stable));
        Assert.Equal("Receive upcoming releases before they become Stable. Beta builds may contain unresolved issues.", ReleaseChannels.Description(ReleaseChannel.Beta));
        Assert.Equal("Receive the latest experimental development releases. Features may be incomplete, unstable or subject to change.", ReleaseChannels.Description(ReleaseChannel.Experimental));
        Assert.Equal(ReleaseChannel.Stable, ReleaseChannels.Default);
        Assert.Equal(ReleaseChannel.Stable, ReleaseChannels.All[0]);
    }

    [Theory]
    [InlineData(ReleaseChannel.Beta)]
    [InlineData(ReleaseChannel.Experimental)]
    public void PrereleaseOptInConfirmationExplainsTheRisk(ReleaseChannel channel)
    {
        var text = UpdateChannelPresenter.ConfirmOptIn(channel);
        Assert.StartsWith($"Switch the update channel to {ReleaseChannels.DisplayName(channel)}?", text);
        Assert.Contains(ReleaseChannels.Description(channel), text);
        Assert.Contains("installs nothing", text);
        Assert.Contains("does not downgrade", text);
    }

    [Fact]
    public void InstalledAndSelectedChannelsAreShownSeparately()
    {
        var build = Installed("1.3.0-experimental.2+dev");
        Assert.Equal("Installed version: v1.3.0-experimental.2 · Experimental · development build (dev), not an official release", UpdateChannelPresenter.InstalledText(build));
        Assert.Equal("Selected update channel: Stable", UpdateChannelPresenter.SelectedText(ReleaseChannel.Stable));
        Assert.Equal("Installed version: v1.2.2 · Stable", UpdateChannelPresenter.InstalledText(Installed("1.2.2")));
    }

    [Theory]
    [InlineData("1.3.0-experimental.2", ReleaseChannel.Stable, "v1.3.0 or later")]
    [InlineData("1.3.0-experimental.2", ReleaseChannel.Beta, "v1.3.0-beta.1 or later")]
    [InlineData("1.3.0-beta.4", ReleaseChannel.Stable, "v1.3.0 or later")]
    public void SwitchingToAChannelBelowTheInstalledBuildExplainsThereIsNoDowngrade(string installed, ReleaseChannel selected, string next)
    {
        var notice = UpdateChannelPresenter.SwitchNotice(Installed(installed), selected);
        Assert.NotNull(notice);
        Assert.StartsWith($"Your update channel has been changed to {ReleaseChannels.DisplayName(selected)}.", notice);
        Assert.Contains("automatic downgrading will not occur", notice);
        Assert.Contains(next, notice);
    }

    [Theory]
    [InlineData("1.2.2", ReleaseChannel.Stable)]
    [InlineData("1.2.2", ReleaseChannel.Beta)]
    [InlineData("1.3.0-beta.1", ReleaseChannel.Beta)]
    [InlineData("1.3.0-beta.1", ReleaseChannel.Experimental)]
    [InlineData("1.3.0-experimental.1", ReleaseChannel.Experimental)]
    public void NoNoticeWhenTheInstalledBuildIsOnTheSelectedChannel(string installed, ReleaseChannel selected)
    {
        Assert.Null(UpdateChannelPresenter.SwitchNotice(Installed(installed), selected));
    }

    // ---- Active-session safeguard --------------------------------------------------------------------

    [Fact]
    public void UpdatesAreNotInstalledDuringAPcvrSessionOrAProfiledGame()
    {
        Assert.False(UpdateInstallGuard.CanInstallNow(new UpdateInstallContext { PcvrSessionActive = true, SessionDescription = "Meta Air Link" }, out var session));
        Assert.Contains("Meta Air Link", session);
        Assert.Contains("not installed", session);

        Assert.False(UpdateInstallGuard.CanInstallNow(new UpdateInstallContext { GameProfileActive = true, GameProfileName = "Half-Life: Alyx" }, out var game));
        Assert.Contains("Half-Life: Alyx", game);

        Assert.True(UpdateInstallGuard.CanInstallNow(new UpdateInstallContext(), out var none));
        Assert.Empty(none);
    }
}
