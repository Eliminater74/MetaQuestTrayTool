namespace MetaQuestTrayTool.Models;

/// <summary>
/// Release channel of a published build, and the update channel a user can select. The numeric order is the
/// order of inclusiveness used for update eligibility (Stable ⊂ Beta ⊂ Experimental). It is not the version
/// order: for one base version the maturity order is Experimental → Beta → Stable (see
/// <see cref="Services.Updates.ReleaseVersion"/> and docs/RELEASE-CHANNELS.md).
/// </summary>
public enum ReleaseChannel
{
    Stable = 0,
    Beta = 1,
    Experimental = 2
}

public static class ReleaseChannels
{
    public const ReleaseChannel Default = ReleaseChannel.Stable;

    public static IReadOnlyList<ReleaseChannel> All { get; } =
        [ReleaseChannel.Stable, ReleaseChannel.Beta, ReleaseChannel.Experimental];

    /// <summary>
    /// Cumulative eligibility: Stable users get Stable only, Beta users get Stable and Beta, Experimental users
    /// get all three.
    /// </summary>
    public static bool IsEligible(ReleaseChannel selected, ReleaseChannel release) =>
        IsDefined(selected) && IsDefined(release) && (int)release <= (int)selected;

    public static bool IsDefined(ReleaseChannel channel) =>
        channel is ReleaseChannel.Stable or ReleaseChannel.Beta or ReleaseChannel.Experimental;

    public static bool IsPrerelease(ReleaseChannel channel) => channel != ReleaseChannel.Stable;

    /// <summary>
    /// Reads a stored channel name. Missing, empty, numeric or unknown text is not a channel; callers fall back
    /// to <see cref="Default"/>. Only the exact names (any letter case, surrounding spaces ignored) are accepted.
    /// </summary>
    public static bool TryParse(string? text, out ReleaseChannel channel)
    {
        channel = Default;
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        foreach (var candidate in All)
        {
            if (string.Equals(trimmed, candidate.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                channel = candidate;
                return true;
            }
        }

        return false;
    }

    public static ReleaseChannel ParseOrDefault(string? text) =>
        TryParse(text, out var channel) ? channel : Default;

    /// <summary>The prerelease label used in tags and versions (beta, experimental); Stable has none.</summary>
    public static string? Label(ReleaseChannel channel) => channel switch
    {
        ReleaseChannel.Beta => "beta",
        ReleaseChannel.Experimental => "experimental",
        _ => null
    };

    /// <summary>The permanent Git branch whose history a release of this channel must come from.</summary>
    public static string Branch(ReleaseChannel channel) => channel switch
    {
        ReleaseChannel.Beta => "beta",
        ReleaseChannel.Experimental => "experimental",
        _ => "main"
    };

    public static string DisplayName(ReleaseChannel channel) => channel switch
    {
        ReleaseChannel.Stable => "Stable",
        ReleaseChannel.Beta => "Beta",
        ReleaseChannel.Experimental => "Experimental",
        _ => "Unknown"
    };

    /// <summary>Indefinite article for a channel name in a sentence: "an Experimental build", "a Beta build".</summary>
    public static string Article(ReleaseChannel channel) => channel == ReleaseChannel.Experimental ? "an" : "a";

    /// <summary>Label shown in the update channel selector.</summary>
    public static string OptionLabel(ReleaseChannel channel) => channel == ReleaseChannel.Stable
        ? "Stable (Recommended)"
        : DisplayName(channel);

    public static string Description(ReleaseChannel channel) => channel switch
    {
        ReleaseChannel.Stable => "Receive official production releases only. Recommended for most users.",
        ReleaseChannel.Beta => "Receive upcoming releases before they become Stable. Beta builds may contain unresolved issues.",
        ReleaseChannel.Experimental => "Receive the latest experimental development releases. Features may be incomplete, unstable or subject to change.",
        _ => string.Empty
    };
}
