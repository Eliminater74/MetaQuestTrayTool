using System.IO;
using System.Text.Json;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

internal sealed record SteamVrLibraryEntry(SteamVrMode Mode, string? Executable);

/// <summary>
/// What Steam's <c>config\steamapps.vrmanifest</c> says about installed titles: the verified VR launch entries, the
/// display names Steam registered with SteamVR, and which app IDs are SteamVR dashboard overlays (tools, not games).
/// </summary>
internal sealed record SteamVrLibraryCatalog(
    Dictionary<string, SteamVrLibraryEntry> Entries,
    Dictionary<string, string> Names,
    HashSet<string> Overlays)
{
    internal static SteamVrLibraryCatalog Empty() => new(new(StringComparer.Ordinal), new(StringComparer.Ordinal),
        new(StringComparer.Ordinal));
}

internal static class SteamVrLibraryManifest
{
    private const string AppPrefix = "steam.app.";
    private const string OverlayPrefix = "steam.overlay.";

    internal static string LaunchUri(string id, SteamVrMode mode) =>
        $"steam://launch/{id}/{(mode == SteamVrMode.OpenXr ? "openxr" : "VR")}";

    internal static Dictionary<string, SteamVrLibraryEntry> Read(string root) => ReadCatalog(root).Entries;

    internal static SteamVrLibraryCatalog ReadCatalog(string root)
    {
        var catalog = SteamVrLibraryCatalog.Empty();
        var entries = catalog.Entries;
        var conflictingIds = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            using var stream = File.Open(Path.Combine(root, "config", "steamapps.vrmanifest"),
                FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 16 * 1024 * 1024)
                return catalog;

            using var document = JsonDocument.Parse(stream);
            var manifest = document.RootElement;
            if (Text(manifest, "source") != "steam" || !manifest.TryGetProperty("applications", out var applications)
                || applications.ValueKind != JsonValueKind.Array)
                return catalog;

            foreach (var item in applications.EnumerateArray())
            {
                var appKey = Text(item, "app_key");
                if (appKey is null)
                    continue;

                var overlay = appKey.StartsWith(OverlayPrefix, StringComparison.Ordinal);
                var keyId = overlay ? appKey[OverlayPrefix.Length..]
                    : appKey.StartsWith(AppPrefix, StringComparison.Ordinal) ? appKey[AppPrefix.Length..] : null;
                if (keyId is null || !PcvrLaunchProviders.IsSteamAppId(keyId))
                    continue;

                if (SteamAppMetadata.CleanDisplayName(EnglishName(item)) is { } name && !catalog.Names.ContainsKey(keyId))
                    catalog.Names[keyId] = name;
                if (overlay || IsDashboardOverlay(item))
                {
                    catalog.Overlays.Add(keyId);
                    continue;
                }

                if (Text(item, "launch_type") != "url" || IsNonGame(item))
                    continue;

                var appId = keyId;
                if (conflictingIds.Contains(appId))
                    continue;

                var uri = Text(item, "url");
                SteamVrMode mode;
                if (string.Equals(uri, LaunchUri(appId, SteamVrMode.OpenVr), StringComparison.OrdinalIgnoreCase))
                    mode = SteamVrMode.OpenVr;
                else if (string.Equals(uri, LaunchUri(appId, SteamVrMode.OpenXr), StringComparison.OrdinalIgnoreCase))
                    mode = SteamVrMode.OpenXr;
                else
                    continue;

                var entry = new SteamVrLibraryEntry(mode, Text(item, "binary_path_windows"));
                if (entries.TryGetValue(appId, out var previous) && previous != entry)
                {
                    entries.Remove(appId);
                    conflictingIds.Add(appId);
                }
                else
                {
                    entries[appId] = entry;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return SteamVrLibraryCatalog.Empty();
        }

        return catalog;
    }

    private static string? Text(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? EnglishName(JsonElement item) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty("strings", out var strings)
        && strings.ValueKind == JsonValueKind.Object && strings.TryGetProperty("en_us", out var english)
            ? Text(english, "name") : null;

    private static bool IsDashboardOverlay(JsonElement item) =>
        item.TryGetProperty("is_dashboard_overlay", out var overlay) && overlay.ValueKind != JsonValueKind.False;

    private static bool IsNonGame(JsonElement item)
    {
        if (IsDashboardOverlay(item))
            return true;

        return item.TryGetProperty("mime_types", out var types) && (types.ValueKind != JsonValueKind.Array
            || types.EnumerateArray().Any(type => type.ValueKind == JsonValueKind.String
                && string.Equals(type.GetString(), "vr/game_theater", StringComparison.OrdinalIgnoreCase)));
    }
}
