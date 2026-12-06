using System.IO;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

/// <summary>Legacy, desktop-only launch for user-authored custom profiles.</summary>
public sealed class GameLaunchService(App app)
{
    public string LaunchProfile(GameProfile profile, bool applyNow = true)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Platform != GamePlatform.Custom)
            throw new InvalidOperationException("Open the Steam & Meta library to launch a storefront title.");

        if (app.GameSessions.Active || app.GameSessions.HasPendingRecovery)
            throw new InvalidOperationException("The Steam & Meta library has an active session or pending restoration.");
        if (!TryResolveLaunchExecutable(profile.InstallPath, profile.LaunchFile, out var executable, out var pathError))
            throw new InvalidOperationException(pathError);

        var process = ProfileService.NormalizeProcessName(profile.ProcessName);
        if (process.Length == 0 || app.ProcessWatcher?.ArmActiveProfile(profile, process) != true)
            throw new InvalidOperationException($"Could not arm the custom profile '{profile.Name}'.");

        app.ExperimentalMsfsVr.CancelScheduledToggle();
        try
        {
            if (applyNow)
            {
                var result = app.ApplyProfile(profile);
                app.Log.Info(result.Summary);
                if (result.Status == ProfileApplyStatus.Failed)
                    throw new InvalidOperationException(result.Summary);
                if (result.Status == ProfileApplyStatus.PartialSuccess)
                {
                    app.TrayNotify(result.Title, result.Summary);
                    app.HeadsetAnnouncer.AnnounceProfileResult(profile.Name, result);
                }
            }

            if (profile.ExperimentalMsfsVr)
            {
                var preparation = app.ExperimentalMsfsVr.Prepare(profile);
                if (!preparation.Succeeded)
                    throw new InvalidOperationException(preparation.Summary);
            }

            var arguments = (profile.LaunchArguments ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (arguments.Length == 0 && profile.ExperimentalMsfsVr)
                arguments = "-FastLaunch";
            if (!SessionHelperClient.TryLaunchExe(executable, arguments, profile.InstallPath!, out var detail))
                throw new InvalidOperationException("Could not start custom game: " + detail);

            app.HeadsetAnnouncer.AnnounceGameLaunch(profile.Name, profile.Name, "Custom");
            app.ExperimentalMsfsVr.ScheduleToggle(profile);
            return $"Started {profile.Name}. Custom profile armed.";
        }
        catch
        {
            app.ProcessWatcher?.CancelArmedProfile();
            app.HeadsetAnnouncer.AnnounceGameLaunchFailed(profile.Name, profile.Name);
            throw;
        }
    }

    private static bool TryResolveLaunchExecutable(
        string? installPath,
        string? launchFile,
        out string executable,
        out string error)
    {
        executable = string.Empty;
        error = "Install path and launch file are required.";
        if (string.IsNullOrWhiteSpace(installPath) || string.IsNullOrWhiteSpace(launchFile))
        {
            return false;
        }

        var relativeFile = launchFile.Trim();
        if (Path.IsPathRooted(relativeFile))
        {
            error = "Launch file must be a relative .exe under the install path.";
            return false;
        }

        try
        {
            var root = Path.GetFullPath(installPath.Trim())
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var candidate = Path.GetFullPath(Path.Combine(root, relativeFile));
            if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                error = "Launch file must stay inside the install path.";
                return false;
            }

            if (!string.Equals(Path.GetExtension(candidate), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                error = "Launch file must be an .exe under the install path.";
                return false;
            }

            if (!File.Exists(candidate))
            {
                error = $"Launch file not found: {candidate}";
                return false;
            }

            executable = candidate;
            error = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            error = "Launch file path is invalid: " + ex.Message;
            return false;
        }
    }
}
