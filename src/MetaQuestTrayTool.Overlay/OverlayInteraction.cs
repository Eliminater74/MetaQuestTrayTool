#nullable enable
using System.ComponentModel;
using System.Diagnostics;

namespace MetaQuestTrayTool.Overlay;

public static class OverlayInteraction
{
    public const string PipeName = "MetaQuestTrayTool.PerformanceOverlay";

    public static string AuthLine(string token, string command)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException("The overlay token is missing or contains whitespace.");
        }

        if (string.IsNullOrWhiteSpace(command) || command.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            throw new ArgumentException("The overlay command is empty or contains a line break.");
        }

        return "auth " + token.Trim() + " " + command.Trim();
    }

    internal static Process? FindRunningSteamVr()
    {
        using var self = Process.GetCurrentProcess();
        var session = self.SessionId;
        var processes = Process.GetProcessesByName("vrserver");
        Process? server = null;
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    if (process.SessionId == session && !process.HasExited)
                        return server = process;
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // The process can disappear while enumerating the runtime.
                }
            }

            return null;
        }
        finally
        {
            foreach (var process in processes)
            {
                if (process != server)
                    process.Dispose();
            }
        }
    }

    internal static string? FindSteamVrApi(Process server)
    {
        try
        {
            // Reuse the already running SteamVR install, including a non-default Steam library.
            if (server.MainModule?.FileName is { } executable && Path.IsPathFullyQualified(executable))
            {
                var runningInstall = Path.Combine(Path.GetDirectoryName(executable)!, "openvr_api.dll");
                if (File.Exists(runningInstall))
                    return runningInstall;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Fall back to the standard Steam installation locations.
        }

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
        };
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var candidate = Path.Combine(root, "Steam", "steamapps", "common", "SteamVR", "bin", "win64", "openvr_api.dll");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
