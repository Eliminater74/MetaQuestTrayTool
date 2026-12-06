using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.Updates;

/// <summary>Text for the update channel selector and its dialogs. Pure so the wording and rules are testable.</summary>
public static class UpdateChannelPresenter
{
    public static string InstalledText(InstalledBuild installed)
    {
        ArgumentNullException.ThrowIfNull(installed);
        var text = $"Installed version: v{installed.Label} · {installed.ChannelName}";
        return installed.IsDevelopmentBuild
            ? text + $" · {installed.BuildLabel} ({installed.BuildMetadata}), not an official release"
            : text;
    }

    public static string SelectedText(ReleaseChannel selected) =>
        $"Selected update channel: {ReleaseChannels.DisplayName(selected)}";

    /// <summary>Confirmation before opting into a prerelease channel. The user must answer Yes.</summary>
    public static string ConfirmOptIn(ReleaseChannel target)
    {
        var name = ReleaseChannels.DisplayName(target);
        var scope = target == ReleaseChannel.Experimental
            ? "Experimental also receives Beta and Stable releases."
            : "Beta also receives Stable releases, but never Experimental builds.";
        return $"Switch the update channel to {name}?\n\n"
               + ReleaseChannels.Description(target) + "\n\n"
               + $"{name} builds are for testing and are not recommended for everyday use. {scope}\n\n"
               + "Changing the channel installs nothing. Check for updates offers a build only when it is newer than "
               + "the version you have, and installs it only if you choose Yes. You can switch back to Stable at any "
               + "time; that does not downgrade a build you already installed.";
    }

    /// <summary>
    /// The channel to offer once after a prerelease was installed by hand (for example a Beta Setup run over a Stable
    /// install) while the selected channel would not offer that channel's later builds. Null when there is nothing to
    /// offer: Stable builds, development builds (not releases), builds already on an eligible channel, or a version
    /// that was already offered.
    /// </summary>
    public static ReleaseChannel? InstalledChannelToOffer(InstalledBuild installed, ReleaseChannel selected, string? offeredFor)
    {
        ArgumentNullException.ThrowIfNull(installed);
        if (installed.IsDevelopmentBuild
            || installed.Channel is not { } build
            || !ReleaseChannels.IsPrerelease(build)
            || ReleaseChannels.IsEligible(selected, build)
            || string.Equals(offeredFor?.Trim(), installed.Label, StringComparison.Ordinal))
        {
            return null;
        }

        return build;
    }

    /// <summary>The one-time offer; the user must answer Yes (default No) to change the channel.</summary>
    public static string OfferInstalledChannel(InstalledBuild installed, ReleaseChannel selected, ReleaseChannel offered)
    {
        ArgumentNullException.ThrowIfNull(installed);
        var name = ReleaseChannels.DisplayName(offered);
        var current = ReleaseChannels.DisplayName(selected);
        var next = installed.Version is { } version
            ? new ReleaseVersion(version.Major, version.Minor, version.Patch, selected, selected == ReleaseChannel.Stable ? 0 : 1).Tag
            : "the next release";
        return $"This PC runs Meta Quest Tray Tool v{installed.Label}, {ReleaseChannels.Article(offered)} {name} build, but your update channel is {current}.\n\n"
               + $"On {current}, Check for updates will not offer newer {name} builds; it offers only the next {current} release "
               + $"that is newer than this one ({next} or later).\n\n"
               + $"Switch the update channel to {name}?\n\n"
               + ReleaseChannels.Description(offered) + "\n\n"
               + $"No keeps {current}. Nothing is installed either way, and you can change the channel at any time on "
               + "Tray Tool → Update channel. This question is asked once for this version.";
    }

    /// <summary>
    /// Shown after the selection changed when the installed build is not on the new channel (for example an
    /// Experimental build with Stable selected). Null when the installed build is eligible on the new channel.
    /// </summary>
    public static string? SwitchNotice(InstalledBuild installed, ReleaseChannel selected)
    {
        ArgumentNullException.ThrowIfNull(installed);
        if (installed.Channel is not { } build || ReleaseChannels.IsEligible(selected, build))
        {
            return null;
        }

        var name = ReleaseChannels.DisplayName(selected);
        // The first release on the new channel that is newer than this prerelease has the same base version:
        // 1.3.0 for Stable, 1.3.0-beta.1 for Beta (only reachable from an Experimental build).
        var next = installed.Version is { } version
            ? $" ({new ReleaseVersion(version.Major, version.Minor, version.Patch, selected, selected == ReleaseChannel.Stable ? 0 : 1).Tag} or later)"
            : string.Empty;
        return $"Your update channel has been changed to {name}. Your currently installed {ReleaseChannels.DisplayName(build)} "
               + $"version (v{installed.Label}) stays installed: automatic downgrading will not occur. You will be offered "
               + $"the next {name} release that is newer than this build{next}.";
    }
}
