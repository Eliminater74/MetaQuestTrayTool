using System.Text.Json.Serialization;

namespace MetaQuestTrayTool.Models;

/// <summary>App behaviour settings from the old OTT "Tray Tool" tab.</summary>
public sealed class TrayToolSettings
{
    public bool StartMinimized { get; set; } = true;

    /// <summary>
    /// When true, startup opens or activates Meta Horizon Link once.
    /// False by default so an upgrade does not launch the Meta client.
    /// </summary>
    public bool OpenMetaLinkOnStart { get; set; }

    /// <summary>
    /// When true, startup turns Windows HDR off on displays where it is currently on,
    /// and exit restores only those displays. False by default.
    /// </summary>
    public bool DisableWindowsHdrWhileRunning { get; set; }
    public bool MinimizeOnClose { get; set; } = true;
    public bool HideFromAltTab { get; set; }
    public bool CheckForUpdatesOnStart { get; set; } = true;

    /// <summary>Periodic background check while the tray is running.</summary>
    public UpdateCheckInterval AutoUpdateCheckInterval { get; set; } = UpdateCheckInterval.Weekly;

    /// <summary>UTC time of the last successful GitHub release check.</summary>
    public DateTimeOffset? LastUpdateCheckUtc { get; set; }

    /// <summary>
    /// Update channel the user selected: Stable, Beta or Experimental. Stored as text so a value this build does not
    /// know (a newer build, a hand edit, a number) cannot make settings.json unreadable; settings.json from v1.2.2
    /// and earlier has no value, which means Stable. Read it through <see cref="SelectedUpdateChannel"/>. This is
    /// the user's preference only; the installed build's own channel comes from its version.
    /// </summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string? UpdateChannel { get; set; } = nameof(ReleaseChannel.Stable);

    /// <summary>
    /// Installed version (for example 1.3.0-beta.1) for which the tray already offered to switch the update channel to
    /// that build's own channel. The offer appears once per installed prerelease and never changes the channel without
    /// the user's Yes. Per PC; an import keeps this PC's value.
    /// </summary>
    [JsonConverter(typeof(LenientStringJsonConverter))]
    public string? InstalledChannelOfferShownFor { get; set; }

    /// <summary>The selected channel; anything missing or unrecognized is Stable.</summary>
    [JsonIgnore]
    public ReleaseChannel SelectedUpdateChannel
    {
        get => ReleaseChannels.ParseOrDefault(UpdateChannel);
        set => UpdateChannel = (ReleaseChannels.IsDefined(value) ? value : ReleaseChannels.Default).ToString();
    }

    /// <summary>
    /// Rewrites a missing or unrecognized stored channel as Stable. Returns the original text when it had to be
    /// replaced (for the log), or null when it was already valid.
    /// </summary>
    public string? NormalizeUpdateChannel()
    {
        if (ReleaseChannels.TryParse(UpdateChannel, out var channel))
        {
            UpdateChannel = channel.ToString();
            return null;
        }

        var original = UpdateChannel ?? "(missing)";
        UpdateChannel = ReleaseChannels.Default.ToString();
        return original;
    }

    public bool EnableHotKeys { get; set; }
    public AppTheme Theme { get; set; } = AppTheme.Black;
}
