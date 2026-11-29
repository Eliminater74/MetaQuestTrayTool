using System.Globalization;
using System.Text;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.Updates;

/// <summary>
/// What the last update check saw, for the log and support bundles. Contains versions, counts and reasons only:
/// no tokens (the updater never sends any), no paths outside %TEMP%, no release notes.
/// </summary>
public sealed record UpdateCheckDiagnostics
{
    public const int RejectedSampleLimit = 12;

    public required DateTimeOffset CheckedAtUtc { get; init; }
    public required string Installed { get; init; }
    public required ReleaseChannel SelectedChannel { get; init; }
    public required string Outcome { get; init; }
    public string? NewestEligible { get; init; }
    public string? Offered { get; init; }
    public int? Comparison { get; init; }
    public int ReleasesRead { get; init; }
    public int ValidReleases { get; init; }
    public int RejectedReleases { get; init; }
    public int PagesRead { get; init; }
    public bool Truncated { get; init; }
    public bool UsedCachedPages { get; init; }
    public DateTimeOffset? RateLimitResetUtc { get; init; }
    public string? Error { get; init; }
    public IReadOnlyList<RejectedRelease> RejectedSample { get; init; } = [];

    public static UpdateCheckDiagnostics From(
        DateTimeOffset checkedAtUtc,
        InstalledBuild installed,
        ReleaseChannel selected,
        ReleaseDiscoveryResult discovery,
        UpdateDecision? decision)
    {
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(discovery);
        var rejected = discovery.Rejected.Concat(decision?.Duplicates ?? []).ToList();
        return new UpdateCheckDiagnostics
        {
            CheckedAtUtc = checkedAtUtc,
            Installed = installed.Describe(),
            SelectedChannel = selected,
            Outcome = discovery.Succeeded
                ? decision?.Kind.ToString() ?? "NotDecided"
                : "CheckFailed:" + discovery.Status,
            NewestEligible = decision?.NewestEligible?.Version.ToDisplayString(),
            Offered = decision?.Offer?.Version.ToDisplayString(),
            Comparison = decision?.Comparison,
            ReleasesRead = discovery.ReleasesRead,
            ValidReleases = discovery.Releases.Count,
            RejectedReleases = rejected.Count,
            PagesRead = discovery.PagesRead,
            Truncated = discovery.Truncated,
            UsedCachedPages = discovery.UsedCachedPages,
            RateLimitResetUtc = discovery.RateLimitResetUtc,
            Error = discovery.Error,
            RejectedSample = rejected.Take(RejectedSampleLimit).ToList()
        };
    }

    /// <summary>One line for ordinary (scheduled) polling: counts, not per-release detail.</summary>
    public string DescribeOneLine()
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Update check: installed {Installed}; channel {ReleaseChannels.DisplayName(SelectedChannel)}; ");
        if (Error is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $"failed ({Outcome}): {Error}");
            return text.ToString();
        }

        text.Append(CultureInfo.InvariantCulture, $"{ReleasesRead} release(s) read on {PagesRead} page(s), {ValidReleases} valid, {RejectedReleases} skipped; ");
        text.Append(CultureInfo.InvariantCulture, $"newest eligible {NewestEligible ?? "none"}; result {Outcome}");
        if (Offered is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $" → {Offered}");
        }

        if (Truncated)
        {
            text.Append("; release list truncated at the page limit");
        }

        if (UsedCachedPages)
        {
            text.Append("; unchanged since the last check (conditional request)");
        }

        return text.ToString();
    }

    /// <summary>Full text for support bundles and interactive checks, including why releases were skipped.</summary>
    public string Describe()
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Checked: {CheckedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss zzz}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Installed build: {Installed}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Selected update channel: {ReleaseChannels.DisplayName(SelectedChannel)}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Result: {Outcome}");
        if (Error is not null)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Error: {Error}");
        }

        if (RateLimitResetUtc is { } reset)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"GitHub rate limit resets: {reset.ToLocalTime():yyyy-MM-dd HH:mm zzz}");
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"Newest eligible release: {NewestEligible ?? "none"}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Offered: {Offered ?? "nothing"}");
        if (Comparison is { } comparison)
        {
            var word = comparison > 0 ? "newer than" : comparison == 0 ? "the same as" : "older than";
            text.AppendLine(CultureInfo.InvariantCulture, $"Version comparison: newest eligible is {word} the installed build");
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"Releases read: {ReleasesRead} on {PagesRead} page(s); valid {ValidReleases}; skipped {RejectedReleases}{(Truncated ? "; truncated at the page limit" : string.Empty)}");
        foreach (var rejected in RejectedSample)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  skipped {rejected.Tag ?? "(no tag)"}: {rejected.Reason}");
        }

        if (RejectedReleases > RejectedSample.Count)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  … and {RejectedReleases - RejectedSample.Count} more");
        }

        return text.ToString().TrimEnd();
    }
}
