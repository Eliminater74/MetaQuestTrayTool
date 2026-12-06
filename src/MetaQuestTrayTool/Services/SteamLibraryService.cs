using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

public sealed class SteamLibraryService
{
    private readonly LibraryArtworkService _artwork = new();

    private static readonly Regex PathRegex = new("\"path\"\\s*\"([^\"]+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex AppIdRegex = new("\"appid\"\\s*\"(\\d+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex NameRegex = new("\"name\"\\s*\"([^\"]*)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex InstallDirRegex = new("\"installdir\"\\s*\"([^\"]+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex StateFlagsRegex = new("\"StateFlags\"\\s*\"([0-9]+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public string? DetectSteamRoot()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (PcvrProviderPaths.LocalPath(key?.GetValue("SteamPath") as string) is { } steamPath
                && Directory.Exists(steamPath))
            {
                return steamPath;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { }

        foreach (var path in new[]
                 {
                     @"C:\Program Files (x86)\Steam",
                     @"C:\Program Files\Steam"
                 })
        {
            if (Directory.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    public IReadOnlyList<LibraryGame> GetInstalledGames(bool includeArtwork = true)
    {
        var root = DetectSteamRoot();
        return root is null ? [] : GetInstalledGames(root, includeArtwork);
    }

    internal IReadOnlyList<LibraryGame> GetInstalledGames(string root, bool includeArtwork)
    {
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
        var libraryFolders = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (File.Exists(libraryFolders))
        {
            try
            {
                foreach (Match match in PathRegex.Matches(File.ReadAllText(libraryFolders)))
                {
                    var folder = PcvrProviderPaths.LocalPath(match.Groups[1].Value.Replace(@"\\", @"\"));
                    if (folder is not null && Directory.Exists(folder))
                        libraries.Add(folder);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        var catalog = SteamVrLibraryManifest.ReadCatalog(root);
        var vrEntries = catalog.Entries;
        var games = new List<LibraryGame>();
        foreach (var library in libraries)
        {
            var steamApps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(steamApps))
            {
                continue;
            }

            string[] manifests;
            try { manifests = Directory.GetFiles(steamApps, "appmanifest_*.acf"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var manifest in manifests)
            {
                try
                {
                    if (ReadAppManifest(manifest) is not { } app || SteamAppMetadata.IsRuntimeComponent(app.Id))
                        continue;

                    var installPath = Directory.Exists(app.InstallPath) ? app.InstallPath : null;
                    var vrEntry = vrEntries.GetValueOrDefault(app.Id);
                    var executable = PcvrProviderPaths.ExistingExecutable(installPath, vrEntry?.Executable);
                    var process = executable is not null ? Path.GetFileNameWithoutExtension(executable)
                        : includeArtwork ? GuessProcessName(app.InstallPath) : null;
                    var launchFile = executable is not null ? Path.GetRelativePath(app.InstallPath, executable)
                        : process is null ? null : process + ".exe";
                    var artwork = includeArtwork ? _artwork.FindSteamLocal(root, app.Id)
                        ?? _artwork.FindExeIcon(installPath, launchFile, $"steam_{app.Id}") : null;
                    games.Add(new LibraryGame
                    {
                        Name = SteamAppMetadata.ResolveName(app.Id, app.Name, app.InstallDir, catalog.Names.GetValueOrDefault(app.Id)),
                        Platform = GamePlatform.Steam,
                        AppId = app.Id,
                        InstallPath = installPath,
                        LaunchFile = launchFile,
                        ProcessName = process ?? string.Empty,
                        ArtworkPath = artwork,
                        ArtworkUrl = includeArtwork && artwork is null ? _artwork.SteamCdnUrl(app.Id) : null,
                        ProviderManifestPath = manifest,
                        ProviderExecutablePath = executable,
                        SteamVrMode = vrEntry?.Mode,
                        IsVrOverlay = catalog.Overlays.Contains(app.Id)
                    });
                }
                catch
                {
                    // Skip bad manifests.
                }
            }
        }

        return games
            .GroupBy(game => game.AppId ?? game.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.FirstOrDefault(game => game.InstallPath is not null) ?? group.First())
            .OrderBy(game => game.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static bool IsStillInstalled(LibraryGame game) => game.ProviderManifestPath is { } manifest
        && ReadAppManifest(manifest) is { FullyInstalled: true } app
        && app.Id.Equals(game.AppId, StringComparison.Ordinal)
        && app.InstallPath.Equals(game.InstallPath, StringComparison.OrdinalIgnoreCase)
        && Directory.Exists(app.InstallPath);

    private static AppManifest? ReadAppManifest(string path)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 1024 * 1024)
                return null;

            using var reader = new StreamReader(stream);
            var content = reader.ReadToEnd();
            var appId = AppIdRegex.Match(content).Groups[1].Value;
            var name = NameRegex.Match(content).Groups[1].Value;
            var folder = InstallDirRegex.Match(content).Groups[1].Value;
            var state = StateFlagsRegex.Match(content).Groups[1].Value;
            // The name may be empty or Steam's "appid_N" placeholder; SteamAppMetadata.ResolveName replaces it.
            return PcvrLaunchProviders.IsSteamAppId(appId)
                && PcvrProviderPaths.ValidSegment(folder)
                && Path.GetFileName(path).Equals($"appmanifest_{appId}.acf", StringComparison.OrdinalIgnoreCase)
                ? new(appId, name, folder, Path.Combine(Path.GetDirectoryName(path)!, "common", folder), state == "4")
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private sealed record AppManifest(string Id, string Name, string InstallDir, string InstallPath, bool FullyInstalled);

    /// <summary>
    /// Best guess at a Steam title's process name, shown beside the storefront in the library list. With
    /// <paramref name="topDirectoryOnly"/> it reads one folder listing and never walks the installation.
    /// </summary>
    /// <summary>Crash reporters, installers and redistributables shipped beside a game's executable.</summary>
    private static readonly string[] HelperExecutableFragments =
        ["UnityCrash", "CrashReport", "crashpad", "CrashHandler", "crash_handler", "installscript", "unins0", "vc_redist",
         "vcredist", "PrereqSetup", "dxsetup", "dxwebsetup", "dotnetfx"];

    internal static bool IsGameExecutableName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && !HelperExecutableFragments.Any(fragment => name.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    internal const int ProcessSearchDepth = 4;
    internal const int ProcessSearchDirectories = 256;

    private static readonly EnumerationOptions ProcessSearchOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    /// <summary>
    /// The original library's process guess ("Steam · process"): the first game executable at the top of the
    /// installation, otherwise the shallowest one below it (for example bin\win_x64\eurotrucks2.exe). The walk is
    /// breadth-first, skips junctions and stops after <see cref="ProcessSearchDepth"/> levels or
    /// <see cref="ProcessSearchDirectories"/> folders, so very large installations are never enumerated in full.
    /// </summary>
    internal static string? GuessProcessName(string? installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath) || !Directory.Exists(installPath))
        {
            return null;
        }

        var pending = new Queue<(string Directory, int Depth)>();
        pending.Enqueue((installPath, 0));
        for (var visited = 0; pending.Count > 0 && visited < ProcessSearchDirectories; visited++)
        {
            var (directory, depth) = pending.Dequeue();
            try
            {
                var exe = Directory.EnumerateFiles(directory, "*.exe", ProcessSearchOptions)
                    .Select(System.IO.Path.GetFileNameWithoutExtension)
                    .Where(IsGameExecutableName)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (exe is not null)
                {
                    return exe;
                }

                if (depth < ProcessSearchDepth)
                {
                    foreach (var child in Directory.EnumerateDirectories(directory, "*", ProcessSearchOptions).Order(StringComparer.OrdinalIgnoreCase))
                        pending.Enqueue((child, depth + 1));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Skip unreadable folders.
            }
        }

        return null;
    }
}
