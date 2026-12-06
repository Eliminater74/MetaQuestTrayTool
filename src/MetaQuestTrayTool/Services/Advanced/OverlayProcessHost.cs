using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;

namespace MetaQuestTrayTool.Services;

public static class OverlayProcessHost
{
    private static readonly object Gate = new();
    private static Process? _process;
    private static StreamWriter? _input;

    public static string LaunchPlan(bool trayElevated) => trayElevated ? "unelevated-stdin" : "inherited-stdin";

    public static ProcessStartInfo CreateStartInfo(string executable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        return new ProcessStartInfo(executable)
        {
            Arguments = string.Empty,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
    }

    public static string? FindExecutable()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "overlay", "MetaQuestTrayTool.Overlay.exe");
        if (File.Exists(beside))
        {
            return beside;
        }

        var flat = Path.Combine(AppContext.BaseDirectory, "MetaQuestTrayTool.Overlay.exe");
        return File.Exists(flat) ? flat : null;
    }

    public static bool IsRunning
    {
        get
        {
            lock (Gate)
                return _process is { HasExited: false };
        }
    }

    internal static string? CheckCompanion(string executable, string? hostBuild)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(hostBuild)
                && string.Equals(FileVersionInfo.GetVersionInfo(executable).ProductVersion, hostBuild, StringComparison.Ordinal)
                ? null
                : "The PureFusion VR companion is from a different or unrecognized build. Reinstall the matching package.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return "The PureFusion VR companion build could not be verified. Reinstall the matching package.";
        }
    }

    public static string TryStart(string token, Action? onExited = null)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace))
        {
            return "Overlay companion was not started because the pipe token was missing. OpenVR was not loaded in the tray.";
        }

        var executable = FindExecutable();
        if (executable is null)
        {
            return "The PureFusion VR companion is missing. Reinstall the matching package.";
        }
        var hostBuild = typeof(OverlayProcessHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (CheckCompanion(executable, hostBuild) is { } mismatch)
            return mismatch;

        lock (Gate)
        {
            StopHoldingLock();
            try
            {
                if (LaunchPlan(UnelevatedProcessLauncher.IsCurrentProcessElevated()) == "unelevated-stdin")
                {
                    return StartUnelevated(executable, token, onExited);
                }

                var process = Process.Start(CreateStartInfo(executable));
                if (process is null)
                {
                    return "Overlay companion did not start. The tray is still running and did not load OpenVR.";
                }

                return Track(process, process.StandardInput, token, onExited, readStandardError: true);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
            {
                return "Overlay companion failed to start (" + ex.GetType().Name + "). The tray is still running and did not load OpenVR.";
            }
        }
    }

    public static void Stop()
    {
        lock (Gate)
        {
            StopHoldingLock();
        }
    }

    private static void StopHoldingLock()
    {
        var process = _process;
        var input = _input;
        _process = null;
        _input = null;
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                try
                {
                    input?.WriteLine("quit");
                    input?.Flush();
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException)
                {
                }

                if (!process.WaitForExit(1500))
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(1000);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
        finally
        {
            try
            {
                input?.Dispose();
            }
            catch (IOException)
            {
            }
            process.Dispose();
        }
    }

    private static string StartUnelevated(string executable, string token, Action? onExited)
    {
        var pipe = new AnonymousPipeServerStream(PipeDirection.Out, System.IO.HandleInheritability.Inheritable);
        try
        {
            var started = UnelevatedProcessLauncher.TryStartHiddenWithStandardInput(
                executable,
                Path.GetDirectoryName(executable),
                pipe.ClientSafePipeHandle,
                out var processId,
                out var detail);
            pipe.DisposeLocalCopyOfClientHandle();
            if (!started || processId <= 0)
            {
                return "Overlay companion was not started unelevated (" + detail + "). The elevated tray did not fall back to an elevated companion and did not load OpenVR.";
            }

            var process = Process.GetProcessById(processId);
            var writer = new StreamWriter(pipe) { AutoFlush = true };
            pipe = null;
            return Track(process, writer, token, onExited, readStandardError: false);
        }
        finally
        {
            pipe?.Dispose();
        }
    }

    private static string Track(Process process, StreamWriter input, string token, Action? onExited, bool readStandardError)
    {
        _process = process;
        _input = input;
        try
        {
            input.WriteLine(token);
            input.Flush();
            if (process.WaitForExit(500))
            {
                var detail = readStandardError ? process.StandardError.ReadToEnd().Trim() : string.Empty;
                StopHoldingLock();
                return "PureFusion VR companion exited during startup. " + detail;
            }

            if (readStandardError)
            {
                process.ErrorDataReceived += (_, e) => Debug.WriteLine(e.Data);
                process.BeginErrorReadLine();
                process.BeginOutputReadLine();
            }

            if (onExited is not null)
            {
                process.Exited += (_, _) => onExited();
                process.EnableRaisingEvents = true;
            }

            return "PureFusion VR enabled. In your headset, open the SteamVR dashboard and select PureFusion VR.";
        }
        catch
        {
            StopHoldingLock();
            throw;
        }
    }
}
