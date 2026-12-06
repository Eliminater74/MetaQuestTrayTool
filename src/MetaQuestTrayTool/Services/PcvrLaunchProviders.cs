using System.Globalization;
using System.IO;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

internal sealed record PcvrLaunchCapability(bool Available, string Detail, bool Desktop = false);
internal sealed record PcvrGameIdentity(string ProcessName, string ExecutablePath);

internal sealed class PcvrLaunchProviders
{
    private readonly Func<string?> _steamRoot;
    private readonly Func<SteamVrMode, string?> _runtimeIssue;
    private readonly SteamClientLaunch _steamClient;

    internal PcvrLaunchProviders() : this(new SteamLibraryService().DetectSteamRoot,
        CreateRuntimeCheck(), new SteamClientLaunch())
    {
    }

    internal PcvrLaunchProviders(Func<string?> steamRoot, Func<SteamVrMode, string?> runtimeIssue,
        SteamClientLaunch steamClient)
    {
        _steamRoot = steamRoot;
        _runtimeIssue = runtimeIssue;
        _steamClient = steamClient;
    }

    internal PcvrLaunchCapability Check(LibraryGame game, bool steamSceneAvailable = false)
    {
        var issue = Prepare(game, steamSceneAvailable, out var root, out var mode);
        if (issue is not null)
            return new(false, issue);

        issue = _steamClient.Check(root!);
        return issue is null
            ? new(true, mode == SteamVrMode.OpenXr ? "Ready through Steam (SteamVR OpenXR)." : "Ready through SteamVR.")
            : new(false, issue);
    }

    internal void Dispatch(LibraryGame game, bool steamSceneAvailable = false, Action? beforeStart = null)
    {
        var issue = Prepare(game, steamSceneAvailable, out var root, out var mode);
        if (issue is not null)
            throw new InvalidOperationException(issue);

        var appId = game.AppId!;
        var current = SteamVrLibraryManifest.Read(root!).GetValueOrDefault(appId);
        if (current?.Mode != mode || !steamSceneAvailable &&
            !string.Equals(game.ProviderExecutablePath,
                PcvrProviderPaths.ExistingExecutable(game.InstallPath, current?.Executable), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Steam's VR launch information has changed. Refresh the library and try again.");

        _steamClient.Dispatch(root!, appId, mode, beforeStart);
    }

    /// <summary>
    /// A Steam title without a verified VR launch mode. The library starts it through Steam's own run request, as the
    /// original library did, without a game session or session profile.
    /// </summary>
    internal const string DesktopReadyDetail = "Ready through Steam as a desktop game, without a game-session profile.";

    internal static bool IsDesktopSteamTitle(LibraryGame game) => game.Platform == GamePlatform.Steam
        && IsSteamAppId(game.AppId) && game.AppId != SteamVrInstallService.SteamVrAppId && game.SteamVrMode is null;

    internal PcvrLaunchCapability CheckDesktop(LibraryGame game)
    {
        var issue = PrepareDesktop(game, out var root) ?? _steamClient.Check(root!);
        return new(issue is null, issue ?? DesktopReadyDetail, Desktop: true);
    }

    internal void DispatchDesktop(LibraryGame game, Action? beforeStart = null)
    {
        if (PrepareDesktop(game, out var root) is { } issue)
            throw new InvalidOperationException(issue);
        if (SteamVrLibraryManifest.Read(root!).ContainsKey(game.AppId!))
            throw new InvalidOperationException("Steam now lists a VR launch for this title. Refresh the library and try again.");

        _steamClient.DispatchRun(root!, game.AppId!, beforeStart);
    }

    internal PcvrGameIdentity? Identity(LibraryGame game)
    {
        if (Key(game) is null || game.Platform == GamePlatform.Steam && game.SteamVrMode is null
            || game.Platform == GamePlatform.Meta && game.IsThirdParty)
            return null;

        var file = PcvrProviderPaths.ExistingExecutable(game.InstallPath, game.ProviderExecutablePath);
        return file is null ? null : new(Path.GetFileNameWithoutExtension(file), file);
    }

    internal static string? Key(LibraryGame game) => game.Platform switch
    {
        GamePlatform.Steam when IsSteamAppId(game.AppId) => "steam:" + game.AppId,
        GamePlatform.Meta when IsMetaAppId(game.AppId) && !game.IsThirdParty => "meta:" + game.AppId,
        GamePlatform.Meta when PcvrProviderPaths.ValidPackageName(game.CanonicalName) =>
            "meta:package:" + game.CanonicalName!.ToLowerInvariant(),
        _ => null
    };

    internal static bool IsSteamAppId(string? value) =>
        value is { Length: > 0 and <= 10 } && value[0] != '0' && value.All(char.IsAsciiDigit)
        && uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    internal static bool IsMetaAppId(string? value) =>
        value is { Length: > 0 and <= 20 } && value[0] != '0' && value.All(char.IsAsciiDigit)
        && ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    private string? Prepare(LibraryGame game, bool steamSceneAvailable, out string? root, out SteamVrMode mode)
    {
        root = null;
        mode = default;
        if (game.Platform == GamePlatform.Meta)
            return Directory.Exists(game.InstallPath)
                ? "Launch this title from Meta Horizon Link. An entitlement-preserving launch method is unavailable here."
                : "This Meta Horizon Link title's installation could not be verified.";
        if (game.Platform != GamePlatform.Steam || !IsSteamAppId(game.AppId) || game.AppId == SteamVrInstallService.SteamVrAppId)
            return "This entry has no supported PCVR game launch provider.";
        if (game.SteamVrMode is not { } confirmedMode)
            return "Steam did not provide a verified VR launch mode for this title.";
        if (!SteamLibraryService.IsStillInstalled(game))
            return "Steam reports this installation missing or incomplete. Refresh the library after Steam finishes installing it.";

        mode = confirmedMode;
        var runtimeIssue = _runtimeIssue(mode);
        if (runtimeIssue is not null)
            return runtimeIssue;
        if (!steamSceneAvailable && (mode == SteamVrMode.OpenXr || Identity(game) is null))
            return "Start the PureFusion VR SteamVR dashboard so this title's running state can be verified.";

        root = _steamRoot();
        return root is null ? "The Steam client could not be located." : null;
    }

    private string? PrepareDesktop(LibraryGame game, out string? root)
    {
        root = null;
        if (!IsDesktopSteamTitle(game))
            return "This entry has no supported desktop launch provider.";
        if (!SteamLibraryService.IsStillInstalled(game))
            return "Steam reports this installation missing or incomplete. Refresh the library after Steam finishes installing it.";

        root = _steamRoot();
        return root is null ? "The Steam client could not be located." : null;
    }

    private static Func<SteamVrMode, string?> CreateRuntimeCheck()
    {
        var steamVr = new SteamVrInstallService();
        var openXr = new OpenXrRuntimeService();
        return mode =>
        {
            var installed = steamVr.Probe();
            if (!installed.IsInstalled || installed.InstallPath is not { } root
                || !File.Exists(Path.Combine(root, "bin", "win64", "vrserver.exe")))
                return "A complete SteamVR runtime installation is required.";

            if (mode == SteamVrMode.OpenXr)
            {
                var registered = PcvrProviderPaths.LocalPath(openXr.ReadActivePath());
                var manifest = PcvrProviderPaths.LocalPath(Path.Combine(root, "steamxr_win64.json"));
                if (registered is null || manifest is null || !File.Exists(manifest)
                    || !registered.Equals(manifest, StringComparison.OrdinalIgnoreCase))
                    return "This title requires the installed SteamVR runtime to be active for 64-bit OpenXR.";
            }

            return null;
        };
    }
}

internal static class PcvrProviderPaths
{
    internal static bool ValidPackageName(string? value) => value is { Length: > 0 and <= 200 }
        && char.IsAsciiLetterOrDigit(value[0]) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')
        && ValidSegment(value);

    internal static bool ValidSegment(string? part) => !string.IsNullOrWhiteSpace(part)
        && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !part.EndsWith('.') && !part.EndsWith(' ');

    internal static string? LocalPath(string? path)
    {
        if (path is null || path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':'
            || path[2] is not ('\\' or '/') || path.AsSpan(2).Contains(':'))
            return null;

        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return null; }
    }

    internal static string? ExistingExecutable(string? installPath, string? executable, bool relativeOnly = false)
    {
        var root = LocalPath(installPath);
        if (root is null || string.IsNullOrWhiteSpace(executable)
            || !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return null;

        var full = LocalPath(executable);
        if (full is null)
        {
            if (!executable.Split(['/', '\\']).All(ValidSegment))
                return null;

            full = LocalPath(Path.Combine(root, executable));
        }
        else if (relativeOnly)
        {
            return null;
        }

        if (full is null || !full.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + '\\',
                StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            return null;

        return IsUnredirected(full, root) ? full : null;
    }

    internal static bool IsUnredirected(string path, string stopAt)
    {
        try
        {
            for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    return false;
                if (current.Equals(stopAt, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        return false;
    }
}
