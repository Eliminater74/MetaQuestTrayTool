using System.Globalization;
using System.Text;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// Display metadata for installed Steam apps, resolved only from files Steam already keeps on this PC.
/// <para>
/// Steam sometimes writes a placeholder such as <c>"name" "appid_227300"</c> into <c>appmanifest_*.acf</c> (seen when
/// its <c>appcache\appinfo.vdf</c> cache is empty). The library must never show that placeholder when a better local
/// name exists: the SteamVR manifest's registered name, then the install folder name, then a neutral
/// "Steam app N" label. No network lookup is made for names.
/// </para>
/// </summary>
internal static class SteamAppMetadata
{
    internal const int MaxNameLength = 200;

    /// <summary>
    /// Steam runtime and redistributable packages that Steam installs as apps. They are never games, so they are
    /// left out of the game inventory entirely (the SteamVR runtime is detected separately by SteamVrInstallService).
    /// </summary>
    private static readonly HashSet<string> RuntimeComponentIds = new(StringComparer.Ordinal)
    {
        "228980",  // Steamworks Common Redistributables
        SteamVrInstallService.SteamVrAppId, // SteamVR runtime (250820)
        "1070560", // Steam Linux Runtime 1.0 (scout)
        "1391110", // Steam Linux Runtime 2.0 (soldier)
        "1628350", // Steam Linux Runtime 3.0 (sniper)
        "1493710", // Proton Experimental
        "2180100", // Proton Hotfix
        "1826330", // Proton EasyAntiCheat Runtime
        "1161040"  // Proton BattlEye Runtime
    };

    internal static bool IsRuntimeComponent(string? appId) => appId is not null && RuntimeComponentIds.Contains(appId);

    /// <summary>True for an empty name, the bare app ID, or Steam's <c>appid_N</c> placeholder.</summary>
    internal static bool IsPlaceholderName(string? name, string? appId = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            return true;

        var trimmed = name.Trim();
        if (appId is not null && string.Equals(trimmed, appId, StringComparison.Ordinal))
            return true;

        const string prefix = "appid_";
        return trimmed.Length > prefix.Length
            && trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && trimmed.AsSpan(prefix.Length).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    /// <summary>
    /// The name shown for a Steam app: the manifest name unless it is a placeholder, then the SteamVR-registered name,
    /// then the humanized install folder, then "Steam app N".
    /// </summary>
    internal static string ResolveName(string appId, string? manifestName, string? installDir, string? steamVrName)
    {
        if (!IsPlaceholderName(manifestName, appId) && CleanDisplayName(manifestName) is { } manifest)
            return manifest;
        if (!IsPlaceholderName(steamVrName, appId) && CleanDisplayName(steamVrName) is { } registered)
            return registered;
        if (!IsPlaceholderName(installDir, appId) && HumanizeInstallFolder(installDir) is { } folder)
            return folder;
        return "Steam app " + appId;
    }

    /// <summary>"Cities_Skylines" → "Cities Skylines"; "Euro Truck Simulator 2" is returned unchanged.</summary>
    internal static string? HumanizeInstallFolder(string? installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir))
            return null;

        var text = installDir.Replace('_', ' ');
        return CleanDisplayName(text);
    }

    /// <summary>Removes control characters, collapses whitespace and bounds the length of untrusted display text.</summary>
    internal static string? CleanDisplayName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var builder = new StringBuilder(Math.Min(value.Length, MaxNameLength));
        var pendingSpace = false;
        foreach (var rune in value.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (Rune.IsWhiteSpace(rune) || category is UnicodeCategory.Control or UnicodeCategory.Format
                    or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            if (builder.Length + rune.Utf16SequenceLength > MaxNameLength)
                break;
            builder.Append(rune.ToString());
        }

        return builder.Length == 0 ? null : builder.ToString();
    }
}
