using System.IO;
using System.Text.Json;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

internal sealed record SteamVrLibraryEntry(SteamVrMode Mode, string? Executable);

internal static class SteamVrLibraryManifest
{
    private const string AppPrefix = "steam.app.";

    internal static string LaunchUri(string id, SteamVrMode mode) =>
        $"steam://launch/{id}/{(mode == SteamVrMode.OpenXr ? "openxr" : "VR")}";

    internal static Dictionary<string, SteamVrLibraryEntry> Read(string root)
    {
        var entries = new Dictionary<string, SteamVrLibraryEntry>(StringComparer.Ordinal);
        var conflictingIds = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            using var stream = File.Open(Path.Combine(root, "config", "steamapps.vrmanifest"),
                FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 16 * 1024 * 1024)
                return entries;

            using var document = JsonDocument.Parse(stream);
            var manifest = document.RootElement;
            if (Text(manifest, "source") != "steam" || !manifest.TryGetProperty("applications", out var applications)
                || applications.ValueKind != JsonValueKind.Array)
                return entries;

            foreach (var item in applications.EnumerateArray())
            {
                var appKey = Text(item, "app_key");
                if (appKey is null || !appKey.StartsWith(AppPrefix, StringComparison.Ordinal)
                    || Text(item, "launch_type") != "url" || IsNonGame(item))
                    continue;

                var appId = appKey[AppPrefix.Length..];
                if (!PcvrLaunchProviders.IsSteamAppId(appId) || conflictingIds.Contains(appId))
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
            entries.Clear();
        }

        return entries;
    }

    private static string? Text(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool IsNonGame(JsonElement item)
    {
        if (item.TryGetProperty("is_dashboard_overlay", out var overlay) && overlay.ValueKind != JsonValueKind.False)
            return true;

        return item.TryGetProperty("mime_types", out var types) && (types.ValueKind != JsonValueKind.Array
            || types.EnumerateArray().Any(type => type.ValueKind == JsonValueKind.String
                && string.Equals(type.GetString(), "vr/game_theater", StringComparison.OrdinalIgnoreCase)));
    }
}
