using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.Updates;

/// <summary>One file attached to a GitHub release, after its name and download location were validated.</summary>
public sealed record ReleaseAsset(string Name, Uri DownloadUrl, long Size, string? GitHubSha256);

/// <summary>
/// A published GitHub release that passed every check in <see cref="GitHubReleaseClient.Validate"/>: supported tag,
/// not a draft, GitHub prerelease flag consistent with the tag's channel, and exactly one x64 installer plus its
/// SHA-256 checksum file, both served from this repository's release-download path for that tag.
/// </summary>
public sealed record ReleaseCandidate
{
    public required ReleaseVersion Version { get; init; }
    public required ReleaseAsset Installer { get; init; }
    public required ReleaseAsset Checksum { get; init; }
    public Uri? HtmlUrl { get; init; }
    public string? Notes { get; init; }
    public DateTimeOffset? PublishedAt { get; init; }

    public string Tag => Version.Tag;
    public ReleaseChannel Channel => Version.Channel;
}

/// <summary>A release the discovery skipped, with the reason (for diagnostics; never shown as an update).</summary>
public sealed record RejectedRelease(string? Tag, string Reason);

public enum ReleaseDiscoveryStatus
{
    Succeeded,
    NetworkError,
    RateLimited,
    HttpError,
    MalformedResponse,
    UnsupportedPlatform
}

/// <summary>
/// Outcome of reading the release list. A failure is never reported as "no update": <see cref="Succeeded"/> is
/// false and <see cref="Error"/> explains why, so the caller shows "could not check" instead of "up to date".
/// </summary>
public sealed class ReleaseDiscoveryResult
{
    public required ReleaseDiscoveryStatus Status { get; init; }
    public IReadOnlyList<ReleaseCandidate> Releases { get; init; } = [];
    public IReadOnlyList<RejectedRelease> Rejected { get; init; } = [];
    public int ReleasesRead { get; init; }
    public int PagesRead { get; init; }

    /// <summary>The page limit was reached while GitHub still reported more pages.</summary>
    public bool Truncated { get; init; }

    /// <summary>At least one page was answered 304 Not Modified and served from the in-memory copy.</summary>
    public bool UsedCachedPages { get; init; }

    public DateTimeOffset? RateLimitResetUtc { get; init; }
    public string? Error { get; init; }

    public bool Succeeded => Status == ReleaseDiscoveryStatus.Succeeded;

    public static ReleaseDiscoveryResult Failed(ReleaseDiscoveryStatus status, string error, DateTimeOffset? resetUtc = null) =>
        new() { Status = status, Error = error, RateLimitResetUtc = resetUtc };
}

/// <summary>An installer that was downloaded to a private folder and matched its release checksum.</summary>
public sealed record VerifiedInstaller(string Path, string Sha256, long Size, ReleaseCandidate Release);
