using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

public sealed class MetaLibraryService
{
    private readonly LibraryArtworkService _artwork = new();
    private static readonly string DefaultRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Oculus");

    public IReadOnlyList<string> GetLibraryRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Oculus VR, LLC\Oculus\Libraries");
            if (key is not null)
            {
                foreach (var name in key.GetSubKeyNames())
                {
                    using var sub = key.OpenSubKey(name);
                    if (PcvrProviderPaths.LocalPath(sub?.GetValue("OriginalPath") as string) is { } path
                        && Directory.Exists(path))
                    {
                        roots.Add(path);
                    }
                }
            }
        }
        catch
        {
            // Fall through to defaults.
        }

        if (Directory.Exists(DefaultRoot))
        {
            roots.Add(DefaultRoot);
        }

        return roots.ToList();
    }

    public IReadOnlyList<LibraryGame> GetInstalledGames(bool includeArtwork = true) =>
        GetInstalledGames(GetLibraryRoots(), includeArtwork);

    internal IReadOnlyList<LibraryGame> GetInstalledGames(IReadOnlyList<string> roots, bool includeArtwork)
    {
        var games = new Dictionary<string, LibraryGame>(StringComparer.OrdinalIgnoreCase);
        var storeAssets = includeArtwork ? GetStoreAssetRoots(roots) : [];

        foreach (var root in roots)
        {
            var manifests = Path.Combine(root, "Manifests");
            if (!Directory.Exists(manifests))
            {
                continue;
            }

            string[] files;
            try { files = Directory.GetFiles(manifests, "*.json"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var file in files)
            {
                if (Path.GetFileNameWithoutExtension(file).EndsWith("_assets", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (stream.Length > 2 * 1024 * 1024)
                        continue;
                    using var doc = JsonDocument.Parse(stream);
                    var rootElement = doc.RootElement;
                    if (!rootElement.TryGetProperty("packageType", out var packageType)
                        || !string.Equals(packageType.GetString(), "APP", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var canonical = rootElement.TryGetProperty("canonicalName", out var canonicalName)
                        ? canonicalName.GetString()
                        : null;
                    var launchFile = rootElement.TryGetProperty("launchFile", out var launch)
                        ? launch.GetString()
                        : null;
                    if (canonical is null || !PcvrProviderPaths.ValidPackageName(canonical)
                        || string.IsNullOrWhiteSpace(launchFile))
                    {
                        continue;
                    }

                    // Skip obvious non-VR desktop shortcuts that sometimes appear in CoreData.
                    if (canonical.StartsWith("C_ProgramFiles_", StringComparison.OrdinalIgnoreCase)
                        || canonical.StartsWith("C_Users_", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var appId = rootElement.TryGetProperty("appId", out var id) ? id.ValueKind switch
                    {
                        JsonValueKind.String => id.GetString(),
                        JsonValueKind.Number => id.GetRawText(),
                        _ => null
                    } : null;
                    if (!PcvrLaunchProviders.IsMetaAppId(appId))
                        appId = null;
                    var thirdParty = rootElement.TryGetProperty("thirdParty", out var third) && third.ValueKind is JsonValueKind.True;
                    var packagePath = Path.Combine(root, "Software", canonical);
                    var installPath = Directory.Exists(packagePath) ? packagePath : null;
                    var executable = PcvrProviderPaths.ExistingExecutable(installPath, launchFile, relativeOnly: true);
                    var process = executable is null ? string.Empty : Path.GetFileNameWithoutExtension(executable);
                    var relativeExecutable = executable is null ? null : Path.GetRelativePath(packagePath, executable);
                    var display = rootElement.TryGetProperty("displayName", out var displayName)
                                  && !string.IsNullOrWhiteSpace(displayName.GetString())
                        ? displayName.GetString()!
                        : HumanizeCanonicalName(canonical);
                    var artwork = includeArtwork ? _artwork.FindMetaLocal(canonical, storeAssets)
                        ?? _artwork.FindExeIcon(installPath, relativeExecutable, $"meta_{appId ?? canonical}") : null;

                    var game = new LibraryGame
                    {
                        Name = display,
                        Platform = GamePlatform.Meta,
                        AppId = appId,
                        InstallPath = installPath,
                        LaunchFile = relativeExecutable,
                        ProcessName = process,
                        IsThirdParty = thirdParty,
                        CanonicalName = canonical,
                        ArtworkPath = artwork,
                        ProviderManifestPath = file,
                        ProviderExecutablePath = executable
                    };

                    var key = PcvrLaunchProviders.Key(game)!;
                    if (!games.TryGetValue(key, out var existing) || existing.InstallPath is null)
                        games[key] = game;
                }
                catch
                {
                    // Skip bad manifests.
                }
            }
        }

        return games.Values
            .OrderBy(game => game.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<string> GetStoreAssetRoots() => GetStoreAssetRoots(GetLibraryRoots());

    private static IReadOnlyList<string> GetStoreAssetRoots(IReadOnlyList<string> libraries)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.Combine(DefaultRoot, "CoreData", "Software", "StoreAssets")
        };

        foreach (var library in libraries)
        {
            roots.Add(System.IO.Path.Combine(library, "Software", "StoreAssets"));
            roots.Add(System.IO.Path.Combine(library, "CoreData", "Software", "StoreAssets"));
        }

        return roots.ToList();
    }

    private static string HumanizeCanonicalName(string canonical)
    {
        var name = canonical;
        var dash = canonical.IndexOf('-');
        if (dash > 0 && dash < canonical.Length - 1)
        {
            name = canonical[(dash + 1)..];
        }

        return name.Replace('-', ' ').Replace('_', ' ');
    }
}
