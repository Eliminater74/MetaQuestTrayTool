using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.Updates;

public enum UpdateDecisionKind
{
    /// <summary>An eligible release is newer than the installed build.</summary>
    UpdateAvailable,

    /// <summary>The newest eligible release is the installed version.</summary>
    UpToDate,

    /// <summary>
    /// The installed build is newer than every release on the selected channel (for example Experimental installed,
    /// Stable selected). Nothing is offered; the installed build is never downgraded automatically.
    /// </summary>
    InstalledNewerThanChannel,

    /// <summary>No valid release exists on the selected channel.</summary>
    NoEligibleRelease,

    /// <summary>The installed version text has no numeric base, so no comparison is possible.</summary>
    InstalledVersionUnrecognized
}

public sealed record UpdateDecision
{
    public required UpdateDecisionKind Kind { get; init; }
    public required ReleaseChannel SelectedChannel { get; init; }

    /// <summary>The highest eligible release, whether or not it is newer than the installed build.</summary>
    public ReleaseCandidate? NewestEligible { get; init; }

    /// <summary>The release to offer; set only for <see cref="UpdateDecisionKind.UpdateAvailable"/>.</summary>
    public ReleaseCandidate? Offer { get; init; }

    public int EligibleCount { get; init; }

    /// <summary>Valid releases skipped because they are newer but on a channel the user did not select.</summary>
    public int NewerOnOtherChannels { get; init; }

    /// <summary>Releases with the same version as an earlier one in the list (kept the first).</summary>
    public IReadOnlyList<RejectedRelease> Duplicates { get; init; } = [];

    /// <summary>
    /// CompareTo of the newest eligible release against the installed build: &gt; 0 newer, 0 same, &lt; 0 older;
    /// null when there was nothing to compare.
    /// </summary>
    public int? Comparison { get; init; }
}

/// <summary>
/// Chooses the update to offer. Pure: no network, settings or UI, so every channel transition is testable.
/// <list type="bullet">
/// <item>Only releases whose channel is eligible for the selected channel are considered
/// (<see cref="ReleaseChannels.IsEligible"/>).</item>
/// <item>The highest by <see cref="ReleaseVersion"/> order wins (base version, then Experimental → Beta → Stable,
/// then iteration).</item>
/// <item>It is offered only when strictly newer than the installed build. An older or equal release is never
/// offered, so switching channel never downgrades and an older Stable is not advertised as an upgrade.</item>
/// </list>
/// </summary>
public static class UpdateSelector
{
    public static UpdateDecision Decide(InstalledBuild installed, ReleaseChannel selected, IEnumerable<ReleaseCandidate> releases)
    {
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(releases);
        if (!ReleaseChannels.IsDefined(selected))
        {
            selected = ReleaseChannels.Default;
        }

        var seen = new HashSet<ReleaseVersion>();
        var duplicates = new List<RejectedRelease>();
        var unique = new List<ReleaseCandidate>();
        foreach (var release in releases)
        {
            if (seen.Add(release.Version))
            {
                unique.Add(release);
            }
            else
            {
                duplicates.Add(new RejectedRelease(release.Tag, "duplicate of an earlier release with the same version"));
            }
        }

        var eligible = unique.Where(release => ReleaseChannels.IsEligible(selected, release.Channel)).ToList();
        var newest = eligible.Count == 0 ? null : eligible.MaxBy(release => release.Version);
        if (installed.ComparableVersion is not { } current)
        {
            return new UpdateDecision
            {
                Kind = UpdateDecisionKind.InstalledVersionUnrecognized,
                SelectedChannel = selected,
                NewestEligible = newest,
                EligibleCount = eligible.Count,
                Duplicates = duplicates
            };
        }

        var newerElsewhere = unique.Count(release =>
            !ReleaseChannels.IsEligible(selected, release.Channel) && release.Version > current);
        if (newest is null)
        {
            return new UpdateDecision
            {
                Kind = UpdateDecisionKind.NoEligibleRelease,
                SelectedChannel = selected,
                NewerOnOtherChannels = newerElsewhere,
                Duplicates = duplicates
            };
        }

        var comparison = newest.Version.CompareTo(current);
        var kind = comparison switch
        {
            > 0 => UpdateDecisionKind.UpdateAvailable,
            0 => UpdateDecisionKind.UpToDate,
            _ => UpdateDecisionKind.InstalledNewerThanChannel
        };

        return new UpdateDecision
        {
            Kind = kind,
            SelectedChannel = selected,
            NewestEligible = newest,
            Offer = kind == UpdateDecisionKind.UpdateAvailable ? newest : null,
            EligibleCount = eligible.Count,
            NewerOnOtherChannels = newerElsewhere,
            Duplicates = duplicates,
            Comparison = comparison
        };
    }

    /// <summary>
    /// Whether a release that was offered (or downloaded) may still be installed now: its channel must be eligible
    /// for the channel selected at this moment, and it must still be newer than the installed build.
    /// </summary>
    public static bool MayInstall(InstalledBuild installed, ReleaseChannel selectedNow, ReleaseVersion release, out string reason)
    {
        ArgumentNullException.ThrowIfNull(installed);
        if (!ReleaseChannels.IsEligible(selectedNow, release.Channel))
        {
            reason = $"Your update channel is now {ReleaseChannels.DisplayName(selectedNow)}, and {release.Tag} is "
                     + $"{ReleaseChannels.Article(release.Channel)} {ReleaseChannels.DisplayName(release.Channel)} build, so it was not installed.";
            return false;
        }

        if (installed.ComparableVersion is not { } current || release <= current)
        {
            reason = $"{release.Tag} is not newer than the installed v{installed.Label}, so it was not installed. "
                     + "Meta Quest Tray Tool never downgrades automatically.";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>
    /// Explanation shown when the selected channel no longer offers anything newer than the installed build, for
    /// example after switching from Experimental back to Stable.
    /// </summary>
    public static string DescribeNoDowngrade(InstalledBuild installed, ReleaseChannel selected, ReleaseVersion? newestOnChannel)
    {
        ArgumentNullException.ThrowIfNull(installed);
        var channel = ReleaseChannels.DisplayName(selected);
        var build = installed.Channel is { } installedChannel ? ReleaseChannels.DisplayName(installedChannel) : "installed";
        var newest = newestOnChannel is { } version
            ? $"the newest {channel} release ({version.Tag})"
            : $"any published {channel} release";
        return $"Your update channel is {channel}. Your currently installed {build} version (v{installed.Label}) is newer "
               + $"than {newest}. Automatic downgrading will not occur. You will be offered the next {channel} release "
               + "that is newer than this build.";
    }
}
