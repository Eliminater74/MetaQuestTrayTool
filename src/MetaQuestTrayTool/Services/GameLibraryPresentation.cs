using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

/// <summary>How an inventory entry is classified. Only the VR kinds are offered by the in-headset game library.</summary>
internal enum LibraryTitleKind
{
    /// <summary>Steam registered a verified SteamVR or SteamVR OpenXR launch for it.</summary>
    SteamVrGame,

    /// <summary>A first-party Meta Horizon Link (Oculus store) title.</summary>
    MetaVrTitle,

    /// <summary>A SteamVR dashboard overlay or utility (OVR Advanced Settings, XSOverlay, Desktop+…).</summary>
    SteamVrTool,

    /// <summary>A user-authored custom profile entry.</summary>
    Custom,

    /// <summary>A desktop title, a third-party shortcut or anything Steam did not confirm as a VR game.</summary>
    Unverified
}

/// <summary>
/// Shared presentation rules for the one authoritative game inventory (PcvrGameLibrary). The desktop
/// "Steam &amp; Meta library" window and the in-headset PureFusion VR library both read the same entries; these rules
/// decide what each row says and which rows the headset library offers.
/// </summary>
internal static class GameLibraryPresentation
{
    internal static LibraryTitleKind Classify(LibraryGame game) => game.Platform switch
    {
        GamePlatform.Steam when game.IsVrOverlay => LibraryTitleKind.SteamVrTool,
        GamePlatform.Steam when game.SteamVrMode is not null => LibraryTitleKind.SteamVrGame,
        GamePlatform.Meta when !game.IsThirdParty => LibraryTitleKind.MetaVrTitle,
        GamePlatform.Custom => LibraryTitleKind.Custom,
        _ => LibraryTitleKind.Unverified
    };

    /// <summary>
    /// The in-headset library lists confirmed VR titles and the user's own custom entries. Desktop Steam titles,
    /// SteamVR overlays and unverified entries stay in the desktop library, where they are shown without a VR label.
    /// </summary>
    internal static bool BelongsInHeadsetLibrary(LibraryGame game) =>
        Classify(game) is LibraryTitleKind.SteamVrGame or LibraryTitleKind.MetaVrTitle or LibraryTitleKind.Custom;

    /// <summary>
    /// The row subtitle of the original Steam &amp; Meta library ("Steam · amtrucks"), with the SteamVR label added only
    /// when Steam confirmed it.
    /// </summary>
    internal static string Detail(LibraryGame game, string? processName = null)
    {
        var parts = new List<string>(3) { game.PlatformLabel };
        var process = string.IsNullOrWhiteSpace(game.ProcessName) ? processName : game.ProcessName;
        if (!string.IsNullOrWhiteSpace(process))
            parts.Add(process);
        switch (Classify(game))
        {
            case LibraryTitleKind.SteamVrGame:
                parts.Add(game.SteamVrMode == SteamVrMode.OpenXr ? "SteamVR (OpenXR)" : "SteamVR");
                break;
            case LibraryTitleKind.SteamVrTool:
                parts.Add("SteamVR overlay");
                break;
        }

        return string.Join(" · ", parts);
    }

    /// <summary>The original library status line: "24 Steam · 7 Meta", plus custom entries when there are any.</summary>
    internal static string Summary(IEnumerable<LibraryGame> games)
    {
        int steam = 0, meta = 0, custom = 0;
        foreach (var game in games)
        {
            switch (game.Platform)
            {
                case GamePlatform.Steam: steam++; break;
                case GamePlatform.Meta: meta++; break;
                default: custom++; break;
            }
        }

        return $"{steam} Steam · {meta} Meta" + (custom > 0 ? $" · {custom} Custom" : string.Empty);
    }
}
