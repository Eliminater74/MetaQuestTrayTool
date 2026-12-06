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
    private static readonly Regex NameRegex = new("\"name\"\\s*\"([^\"]+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);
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

        var vrEntries = SteamVrLibraryManifest.Read(root);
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
                    if (ReadAppManifest(manifest) is not { } app)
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
                        Name = app.Name,
                        Platform = GamePlatform.Steam,
                        AppId = app.Id,
                        InstallPath = installPath,
                        LaunchFile = launchFile,
                        ProcessName = process ?? string.Empty,
                        ArtworkPath = artwork,
                        ArtworkUrl = includeArtwork && artwork is null ? _artwork.SteamCdnUrl(app.Id) : null,
                        ProviderManifestPath = manifest,
                        ProviderExecutablePath = executable,
                        SteamVrMode = vrEntry?.Mode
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
            return PcvrLaunchProviders.IsSteamAppId(appId) && !string.IsNullOrWhiteSpace(name)
                && PcvrProviderPaths.ValidSegment(folder)
                && Path.GetFileName(path).Equals($"appmanifest_{appId}.acf", StringComparison.OrdinalIgnoreCase)
                ? new(appId, name, Path.Combine(Path.GetDirectoryName(path)!, "common", folder), state == "4")
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private sealed record AppManifest(string Id, string Name, string InstallPath, bool FullyInstalled);

    private static string? GuessProcessName(string installPath)
    {
        if (!Directory.Exists(installPath))
        {
            return null;
        }

        try
        {
            var exe = Directory.GetFiles(installPath, "*.exe", SearchOption.TopDirectoryOnly)
                .Select(System.IO.Path.GetFileNameWithoutExtension)
                .FirstOrDefault(name =>
                    !string.IsNullOrWhiteSpace(name)
                    && !name.Contains("UnityCrash", StringComparison.OrdinalIgnoreCase)
                    && !name.Contains("CrashReport", StringComparison.OrdinalIgnoreCase)
                    && !name.Equals("installscript", StringComparison.OrdinalIgnoreCase));

            if (exe is not null)
            {
                return exe;
            }

            return Directory.GetFiles(installPath, "*.exe", SearchOption.AllDirectories)
                .Select(System.IO.Path.GetFileNameWithoutExtension)
                .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name));
        }
        catch
        {
            return null;
        }
    }
}
