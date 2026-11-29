using System.Globalization;
using System.Text.RegularExpressions;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.Updates;

/// <summary>
/// A release identifier in the project's three supported forms:
/// <c>1.3.0</c> (Stable), <c>1.3.0-beta.N</c> (Beta) and <c>1.3.0-experimental.N</c> (Experimental), N ≥ 1.
/// Tags add a lower-case <c>v</c> prefix.
/// <para>
/// Ordering is the project's promotion order, not generic SemVer prerelease ordering: the numeric base version
/// decides first; for the same base the maturity order is Experimental &lt; Beta &lt; Stable; within one channel
/// the iteration is compared as a number (experimental.10 is newer than experimental.9). Generic SemVer would
/// compare the labels "beta" and "experimental" as text and rank 1.3.0-experimental.1 above 1.3.0-beta.1, which
/// is the wrong way round for this project (docs/RELEASE-CHANNELS.md).
/// </para>
/// <para>
/// Parsing is deliberately conservative: no leading zeros, no other labels (alpha, rc, preview, …), no build
/// metadata, no surrounding text. Anything else is not a supported release and never enters a channel.
/// </para>
/// </summary>
public readonly record struct ReleaseVersion : IComparable<ReleaseVersion>
{
    public const string InstallerPrefix = "MetaQuestTrayTool-Setup-";
    public const string InstallerExtension = ".exe";
    public const string ChecksumSuffix = ".sha256.txt";

    /// <summary>Largest major / minor / patch number (a Windows file version field holds at most 65534 here).</summary>
    public const int MaxComponent = 65534;

    // Numbers: 0 or a non-zero digit followed by at most eight more (fits an int, no leading zeros).
    private const string Number = "(0|[1-9][0-9]{0,8})";
    private const string IterationPattern = "([1-9][0-9]{0,8})";

    private static readonly Regex Pattern = new(
        // \z, not $: $ would also accept a trailing newline.
        $"^{Number}\\.{Number}\\.{Number}(?:-(beta|experimental)\\.{IterationPattern})?\\z",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    public ReleaseVersion(int major, int minor, int patch, ReleaseChannel channel = ReleaseChannel.Stable, int iteration = 0)
    {
        if (major < 0 || minor < 0 || patch < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(major), "Version numbers cannot be negative.");
        }

        if (!ReleaseChannels.IsDefined(channel))
        {
            throw new ArgumentOutOfRangeException(nameof(channel), "Unknown release channel.");
        }

        if (channel == ReleaseChannel.Stable ? iteration != 0 : iteration < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(iteration), "Stable has no iteration; Beta and Experimental start at 1.");
        }

        Major = major;
        Minor = minor;
        Patch = patch;
        Channel = channel;
        Iteration = iteration;
    }

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public ReleaseChannel Channel { get; }

    /// <summary>The N of beta.N / experimental.N; 0 for Stable.</summary>
    public int Iteration { get; }

    public bool IsPrerelease => Channel != ReleaseChannel.Stable;

    /// <summary>The numeric base, for Windows file and assembly versions (always numeric).</summary>
    public Version BaseVersion => new(Major, Minor, Patch);

    /// <summary>Windows FileVersion / AssemblyVersion form: <c>1.3.0.0</c> for 1.3.0, 1.3.0-beta.1 and 1.3.0-experimental.1.</summary>
    public string NumericFileVersion => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}.0");

    public string Tag => "v" + ToString();

    public string InstallerFileName => InstallerPrefix + ToString() + InstallerExtension;

    public string ChecksumFileName => InstallerFileName + ChecksumSuffix;

    public override string ToString()
    {
        var core = string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");
        return Channel == ReleaseChannel.Stable
            ? core
            : string.Create(CultureInfo.InvariantCulture, $"{core}-{ReleaseChannels.Label(Channel)}.{Iteration}");
    }

    /// <summary>Display form with the channel, e.g. <c>v1.3.0-beta.1 (Beta)</c>.</summary>
    public string ToDisplayString() => $"{Tag} ({ReleaseChannels.DisplayName(Channel)})";

    /// <summary>Parses a version without a prefix (<c>1.3.0-beta.1</c>), as Directory.Build.props and the assembly carry it.</summary>
    public static bool TryParse(string? text, out ReleaseVersion version)
    {
        version = default;
        if (text is null || text.Length is 0 or > 64)
        {
            return false;
        }

        Match match;
        try
        {
            match = Pattern.Match(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }

        if (!match.Success
            || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            || !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            || !int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
        {
            return false;
        }

        // Same limit as scripts/Resolve-ReleaseChannel.ps1: a Windows file version field cannot hold more.
        if (major > MaxComponent || minor > MaxComponent || patch > MaxComponent)
        {
            return false;
        }

        var channel = ReleaseChannel.Stable;
        var iteration = 0;
        if (match.Groups[4].Success)
        {
            channel = match.Groups[4].Value == "beta" ? ReleaseChannel.Beta : ReleaseChannel.Experimental;
            if (!int.TryParse(match.Groups[5].Value, NumberStyles.None, CultureInfo.InvariantCulture, out iteration))
            {
                return false;
            }
        }

        version = new ReleaseVersion(major, minor, patch, channel, iteration);
        return true;
    }

    /// <summary>Parses a release tag. The tag must be exactly <c>v</c> + a supported version (lower-case v).</summary>
    public static bool TryParseTag(string? tag, out ReleaseVersion version)
    {
        version = default;
        return tag is { Length: > 1 } && tag[0] == 'v' && TryParse(tag[1..], out version);
    }

    public int CompareTo(ReleaseVersion other)
    {
        var compared = Major.CompareTo(other.Major);
        if (compared != 0)
        {
            return compared;
        }

        compared = Minor.CompareTo(other.Minor);
        if (compared != 0)
        {
            return compared;
        }

        compared = Patch.CompareTo(other.Patch);
        if (compared != 0)
        {
            return compared;
        }

        compared = MaturityRank(Channel).CompareTo(MaturityRank(other.Channel));
        return compared != 0 ? compared : Iteration.CompareTo(other.Iteration);
    }

    /// <summary>Promotion order for one base version: Experimental, then Beta, then Stable.</summary>
    public static int MaturityRank(ReleaseChannel channel) => channel switch
    {
        ReleaseChannel.Experimental => 0,
        ReleaseChannel.Beta => 1,
        ReleaseChannel.Stable => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(channel))
    };

    public static bool operator <(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) < 0;
    public static bool operator >(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) > 0;
    public static bool operator <=(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) <= 0;
    public static bool operator >=(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) >= 0;
}
