using System.Reflection;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.Updates;

/// <summary>
/// Identity of the running build, read from its own informational version. This is independent of the update
/// channel the user selected: an Experimental build with Stable selected still reports itself as Experimental.
/// <para>
/// Official release builds carry exactly the release version (<c>1.3.0-beta.1</c>). Every other build carries
/// SemVer build metadata after a <c>+</c> (<c>1.2.2+dev</c>, set by Directory.Build.props unless the Release
/// workflow passes <c>-p:OfficialRelease=true</c>), so a local or CI build cannot pass for a published release.
/// </para>
/// </summary>
public sealed class InstalledBuild
{
    private static readonly Lazy<InstalledBuild> CurrentBuild = new(() => FromInformationalVersion(
        typeof(InstalledBuild).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
        typeof(InstalledBuild).Assembly.GetName().Version));

    private InstalledBuild(string label, ReleaseVersion? version, ReleaseVersion? comparable, string? buildMetadata)
    {
        Label = label;
        Version = version;
        ComparableVersion = comparable;
        BuildMetadata = buildMetadata;
    }

    public static InstalledBuild Current => CurrentBuild.Value;

    /// <summary>Version text without build metadata, as AppInfo.Version shows it.</summary>
    public string Label { get; }

    /// <summary>The parsed release identity; null when the label is not one of the three supported forms.</summary>
    public ReleaseVersion? Version { get; }

    /// <summary>
    /// The version used to decide whether a release is newer. Equal to <see cref="Version"/> for a supported label.
    /// An unrecognized prerelease label with a numeric base (for example a hand-built 1.3.0-rc.1) compares as the
    /// lowest supported prerelease of that base (1.3.0-experimental.1). Null when there is no numeric base at all.
    /// </summary>
    public ReleaseVersion? ComparableVersion { get; }

    /// <summary>Text after '+' in the informational version (dev, dev.experimental.abc1234), or null for an official build.</summary>
    public string? BuildMetadata { get; }

    /// <summary>The installed build's own channel, from its version. Null when the label is not recognized.</summary>
    public ReleaseChannel? Channel => Version?.Channel;

    /// <summary>True for any build that is not an official release build (it has build metadata).</summary>
    public bool IsDevelopmentBuild => BuildMetadata is not null;

    public bool IsPrivateCandidate => BuildMetadata?.StartsWith("private.", StringComparison.Ordinal) == true;

    public string ChannelName => Channel is { } channel ? ReleaseChannels.DisplayName(channel) : "Unrecognized";

    public string BuildLabel => IsPrivateCandidate ? "private testing build" : "development build";

    /// <summary>One line for the UI, logs and support bundles, e.g. "v1.2.2 Stable" or "v1.2.2 Stable · development build (dev)".</summary>
    public string Describe()
    {
        var text = $"v{Label} {ChannelName}";
        return IsDevelopmentBuild
            ? text + $" · {BuildLabel} ({BuildMetadata}), not an official release"
            : text;
    }

    public static InstalledBuild FromInformationalVersion(string? informationalVersion, Version? assemblyVersion = null)
    {
        var text = informationalVersion?.Trim();
        string? metadata = null;
        if (!string.IsNullOrEmpty(text))
        {
            var plus = text.IndexOf('+', StringComparison.Ordinal);
            if (plus >= 0)
            {
                metadata = text[(plus + 1)..].Trim();
                text = text[..plus].Trim();
                if (metadata.Length == 0)
                {
                    metadata = "unlabelled";
                }
            }
        }

        if (string.IsNullOrEmpty(text))
        {
            text = assemblyVersion?.ToString(3) ?? "0.0.0";
        }

        if (ReleaseVersion.TryParse(text, out var parsed))
        {
            return new InstalledBuild(text, parsed, parsed, metadata);
        }

        return new InstalledBuild(text, null, ComparableFromNumericBase(text), metadata);
    }

    private static ReleaseVersion? ComparableFromNumericBase(string label)
    {
        var dash = label.IndexOf('-', StringComparison.Ordinal);
        var core = dash >= 0 ? label[..dash] : label;
        if (!ReleaseVersion.TryParse(core, out var numeric))
        {
            return null;
        }

        // No suffix at all would already have parsed as Stable above, so this is an unknown prerelease label.
        return new ReleaseVersion(numeric.Major, numeric.Minor, numeric.Patch, ReleaseChannel.Experimental, 1);
    }
}
