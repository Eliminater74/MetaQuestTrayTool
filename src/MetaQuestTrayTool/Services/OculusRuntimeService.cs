using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;

namespace MetaQuestTrayTool.Services;

public sealed class OculusRuntimeService
{
    public const string ServiceName = "OVRService";
    private const int SwRestore = 9;

    public bool IsInstalled { get; private set; }
    public string? InstallPath { get; private set; }
    public string ServiceStatus { get; private set; } = "Unknown";
    public bool ServiceExists { get; private set; }
    public bool IsServiceRunning => ServiceStatus.Equals("Running", StringComparison.OrdinalIgnoreCase);
    private DateTime _lastServiceRefreshUtc = DateTime.MinValue;
    private static readonly TimeSpan ServiceStatusCache = TimeSpan.FromSeconds(1.5);
    private ServiceStartMode? _cachedStartMode;

    public string? DebugToolCliPath =>
        string.IsNullOrWhiteSpace(InstallPath)
            ? null
            : Path.Combine(InstallPath, "Support", "oculus-diagnostics", "OculusDebugToolCLI.exe");

    public string? DebugToolGuiPath =>
        string.IsNullOrWhiteSpace(InstallPath)
            ? null
            : Path.Combine(InstallPath, "Support", "oculus-diagnostics", "OculusDebugTool.exe");

    public string? MirrorPath =>
        string.IsNullOrWhiteSpace(InstallPath)
            ? null
            : Path.Combine(InstallPath, "Support", "oculus-diagnostics", "OculusMirror.exe");

    public string? RuntimeServerPath =>
        string.IsNullOrWhiteSpace(InstallPath)
            ? null
            : Path.Combine(InstallPath, "Support", "oculus-runtime", "OVRServer_x64.exe");

    public void Refresh(bool force = false)
    {
        if (string.IsNullOrWhiteSpace(InstallPath) || force)
        {
            InstallPath = DetectInstallPath();
            IsInstalled = !string.IsNullOrWhiteSpace(InstallPath) && Directory.Exists(InstallPath);
        }
        else
        {
            IsInstalled = Directory.Exists(InstallPath);
        }

        if (!force && DateTime.UtcNow - _lastServiceRefreshUtc < ServiceStatusCache)
        {
            return;
        }

        try
        {
            using var controller = new ServiceController(ServiceName);
            controller.Refresh();
            ServiceExists = true;
            ServiceStatus = controller.Status.ToString();
            _cachedStartMode = controller.StartType;
        }
        catch
        {
            ServiceExists = false;
            ServiceStatus = "Not found";
            _cachedStartMode = null;
        }

        _lastServiceRefreshUtc = DateTime.UtcNow;
    }

    public string DescribeStatus()
    {
        var install = IsInstalled ? InstallPath : "not found";
        return $"Oculus install: {install}. {ServiceName}: {ServiceStatus}. {DescribeBootStartMode()}.";
    }

    /// <summary>True when Windows will start OVRService at boot (Automatic / Boot).</summary>
    public bool IsBootStartEnabled()
    {
        Refresh();
        return _cachedStartMode is ServiceStartMode.Automatic or ServiceStartMode.Boot;
    }

    public string DescribeBootStartMode()
    {
        Refresh();
        if (!ServiceExists || _cachedStartMode is null)
        {
            return "Boot policy: unknown";
        }

        var label = _cachedStartMode.Value switch
        {
            ServiceStartMode.Automatic => "Automatic (starts at Windows boot — Meta default)",
            ServiceStartMode.Boot => "Boot (starts early at Windows boot)",
            ServiceStartMode.Manual => "Manual (starts only when you or an app requests it)",
            ServiceStartMode.Disabled => "Disabled (service cannot start until re-enabled)",
            ServiceStartMode.System => "System",
            _ => _cachedStartMode.Value.ToString()
        };
        return $"Boot policy: {label}";
    }

    /// <summary>
    /// Sets OVRService Windows startup type to Automatic (boot) or Manual (on demand). Needs Administrator.
    /// </summary>
    public string SetBootStartEnabled(bool startAtBoot)
    {
        Refresh(force: true);
        if (!ServiceExists)
        {
            return $"{ServiceName} was not found. Is the Meta Quest / Oculus PC software installed?";
        }

        var desired = startAtBoot ? ServiceStartMode.Automatic : ServiceStartMode.Manual;
        if (_cachedStartMode == desired)
        {
            return startAtBoot
                ? $"{ServiceName} is already set to start automatically at Windows boot."
                : $"{ServiceName} is already set to Manual (will not start at Windows boot).";
        }

        var scArg = startAtBoot ? "auto" : "demand";
        try
        {
            var psi = new ProcessStartInfo
            {
                // Full System32 path (SEC-013): an elevated tray must never resolve a bare name through its current
                // directory, which CreateProcess searches before System32.
                FileName = Path.Combine(Environment.SystemDirectory, "sc.exe"),
                Arguments = $"config {ServiceName} start= {scArg}",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("Could not run sc.exe.");
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromSeconds(15)))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Timed-out service-control command; return a useful error below.
                }

                return $"Could not change {ServiceName} boot policy: sc.exe timed out.";
            }

            if (!Task.WaitAll([stdoutTask, stderrTask], 3_000))
            {
                return $"Could not change {ServiceName} boot policy: sc.exe output read timed out.";
            }

            var stdout = stdoutTask.Result;
            var stderr = stderrTask.Result;
            if (process.ExitCode != 0)
            {
                var detail = string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : stderr.Trim();
                if (detail.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)
                    || detail.Contains("5", StringComparison.Ordinal))
                {
                    return "Access denied — enable Run with Administrator rights at logon on this page, then try again.";
                }

                return $"Could not change {ServiceName} boot policy: {detail}";
            }

            Refresh(force: true);
            return startAtBoot
                ? $"{ServiceName} is now Automatic — Windows will start it at boot (Meta default). {DescribeBootStartMode()}"
                : $"{ServiceName} is now Manual — it will not start at Windows boot. "
                  + "Use Start / Open Meta Horizon Link before Quest Link, or enable “Start Oculus service when tool starts” below. "
                  + DescribeBootStartMode();
        }
        catch (Exception ex)
        {
            return $"Could not change {ServiceName} boot policy: {ex.Message}";
        }
    }

    /// <summary>If the user prefers Manual-at-boot, re-apply when Meta updates reset the service to Automatic.</summary>
    public string EnsurePreferredBootStartMode(bool preferManualAtBoot)
    {
        if (!preferManualAtBoot)
        {
            return string.Empty;
        }

        Refresh(force: true);
        if (!ServiceExists || _cachedStartMode is not ServiceStartMode.Automatic and not ServiceStartMode.Boot)
        {
            return string.Empty;
        }

        var result = SetBootStartEnabled(startAtBoot: false);
        return "Meta reset OVRService to Automatic — re-applied Manual-at-boot preference. " + result;
    }

    /// <summary>
    /// One OVRService mutation at a time (start, stop, restart, link-drop recovery). Callers that find another
    /// mutation running get a "busy" answer instead of an overlapping stop/start cycle.
    /// </summary>
    private readonly ServiceMutationGate _mutation = new();
    private static readonly TimeSpan MutationQueueWait = TimeSpan.FromSeconds(2);

    /// <summary>True while a start, stop, restart or link-drop recovery is running.</summary>
    public bool IsMutationInProgress => _mutation.IsBusy;

    /// <summary>OVRService's Windows startup type, read fresh (null when the service does not exist).</summary>
    public ServiceStartMode? StartMode
    {
        get
        {
            Refresh(force: true);
            return ServiceExists ? _cachedStartMode : null;
        }
    }

    public string Start() => Gated("start", () => ChangeState(start: true, TimeSpan.FromSeconds(30)));
    public string Stop() => Stop(TimeSpan.FromSeconds(30));

    /// <summary>Exit uses a shorter wait so a stuck service cannot hold the tray open for the full control timeout.</summary>
    public string Stop(TimeSpan wait) => Gated("stop", () => ChangeState(start: false, wait));

    public string Restart() => Gated("restart", RestartCore);

    /// <summary>
    /// Automatic restart (sleep resume): restarts OVRService only if it is running. A service that is stopped — by the
    /// user, by Windows or by an earlier failure — is left stopped (Phase 4, SVC-003).
    /// </summary>
    public string RestartIfRunning(string reason) => Gated("restart", () =>
    {
        Refresh(force: true);
        if (!ServiceExists)
        {
            return $"{ServiceName} was not found.";
        }

        if (!IsServiceRunning)
        {
            SessionFlightRecorder.State("ovrservice", "RestartSkipped", $"reason={reason} status={ServiceStatus}", nameof(OculusRuntimeService));
            return $"{ServiceName} is {ServiceStatus}; the automatic restart ({reason}) leaves it as it is.";
        }

        return RestartCore();
    });

    private string RestartCore()
    {
        Refresh();
        if (!ServiceExists)
        {
            return $"{ServiceName} was not found.";
        }

        if (IsServiceRunning)
        {
            var stopResult = ChangeState(start: false, TimeSpan.FromSeconds(30));
            if (IsServiceActionFailure(stopResult))
            {
                return stopResult;
            }

            Refresh(force: true);
            if (IsServiceRunning)
            {
                return $"{ServiceName} did not stop; restart cancelled. {stopResult}";
            }
        }

        return ChangeState(start: true, TimeSpan.FromSeconds(30));
    }

    private string Gated(string operation, Func<string> action)
    {
        if (_mutation.TryRun(action, MutationQueueWait, out var result))
        {
            return result;
        }

        SessionFlightRecorder.State("ovrservice", "Busy", $"operation={operation}", nameof(OculusRuntimeService));
        return $"{ServiceName} {operation} skipped: another {ServiceName} operation (for example a SteamVR exit "
               + "recovery) is still running. Try again in a few seconds.";
    }

    /// <summary>
    /// Stop OVRService, hold it down so Air Link / wired Link fully drops, then start again.
    /// Used after SteamVR exits under PreventDashLaunch (no Dash) so the headset can return to Quest Home
    /// instead of a black void. See <see cref="OvrLinkDropSequence"/> for the ownership rules.
    /// </summary>
    public string RestartForLinkDrop(TimeSpan? settleDelay = null, CancellationToken cancellationToken = default) =>
        RunLinkDrop(settleDelay.GetValueOrDefault(OvrLinkDropSequence.MinimumHold), cancellationToken).Summary;

    public OvrLinkDropResult RunLinkDrop(TimeSpan hold, CancellationToken cancellationToken)
    {
        Refresh();
        if (!ServiceExists)
        {
            return new OvrLinkDropResult(OvrLinkDropOutcome.NotInstalled, $"{ServiceName} was not found.");
        }

        if (!_mutation.TryRun(() => RunLinkDropCore(hold, cancellationToken), TimeSpan.Zero, out var result))
        {
            SessionFlightRecorder.State("ovrservice", "Busy", "operation=RestartForLinkDrop", nameof(OculusRuntimeService));
            return new OvrLinkDropResult(OvrLinkDropOutcome.Busy,
                $"Another {ServiceName} operation is running; the link-drop recovery was skipped.");
        }

        return result;
    }

    private OvrLinkDropResult RunLinkDropCore(TimeSpan hold, CancellationToken cancellationToken)
    {
        SessionFlightRecorder.Mutation(
            "ovrservice",
            "RestartForLinkDrop",
            $"holdSeconds={(int)Math.Max(hold.TotalSeconds, OvrLinkDropSequence.MinimumHold.TotalSeconds)}",
            nameof(OculusRuntimeService));
        var clock = Stopwatch.StartNew();
        var result = OvrLinkDropSequence.Run(
            new ServiceControl(this),
            hold,
            cancellationToken,
            () => clock.Elapsed,
            static (duration, token) => token.WaitHandle.WaitOne(duration));
        SessionFlightRecorder.Mutation(
            "ovrservice",
            "RestartForLinkDrop.Result",
            $"outcome={result.Outcome} stop={result.StopDuration.TotalSeconds:0.0}s hold={result.HoldDuration.TotalSeconds:0.0}s "
            + $"start={result.StartDuration.TotalSeconds:0.0}s",
            nameof(OculusRuntimeService));
        return result;
    }

    /// <summary>Ungated control for the link-drop sequence (the caller holds the mutation gate).</summary>
    private sealed class ServiceControl(OculusRuntimeService owner) : IOvrServiceControl
    {
        public bool IsRunning()
        {
            owner.Refresh(force: true);
            return owner.IsServiceRunning;
        }

        public string Stop(TimeSpan wait) => owner.ChangeState(start: false, wait);

        public string Start(TimeSpan wait) => owner.ChangeState(start: true, wait);
    }

    /// <summary>
    /// Opens Meta Horizon Link (oculus-client). If it is already in the tray, starting
    /// Client.exe again normally restores the full window.
    /// </summary>
    public string ShowMetaHorizonLink()
    {
        Refresh();
        var clientPath = ResolveClientExePath();
        if (clientPath is null)
        {
            return "Meta Horizon Link client was not found (expected Support\\oculus-client\\Client.exe).";
        }

        if (TryActivateExistingClient(clientPath))
        {
            return "Brought Meta Horizon Link to the foreground.";
        }

        if (SessionHelperClient.TryLaunchExe(
                clientPath,
                arguments: null,
                Path.GetDirectoryName(clientPath) ?? InstallPath ?? Environment.CurrentDirectory,
                out var detail))
        {
            return $"Opened Meta Horizon Link ({Path.GetFileName(clientPath)}). {detail}";
        }

        return $"Could not open Meta Horizon Link: {detail}";
    }

    /// <summary>
    /// Opens the official Oculus Debug Tool GUI (same as classic OTT). Must run from
    /// Support\oculus-diagnostics so it matches the installed Meta runtime.
    /// </summary>
    public string ShowOculusDebugTool()
    {
        Refresh();
        var guiPath = DebugToolGuiPath;
        if (string.IsNullOrWhiteSpace(guiPath) || !File.Exists(guiPath))
        {
            return "Oculus Debug Tool was not found (expected Support\\oculus-diagnostics\\OculusDebugTool.exe).";
        }

        if (TryActivateExistingDebugTool(guiPath))
        {
            return "Brought Oculus Debug Tool to the foreground.";
        }

        if (SessionHelperClient.TryLaunchExe(
                guiPath,
                arguments: null,
                Path.GetDirectoryName(guiPath) ?? InstallPath ?? Environment.CurrentDirectory,
                out var detail))
        {
            return $"Opened Oculus Debug Tool ({Path.GetFileName(guiPath)}). {detail}";
        }

        return $"Could not open Oculus Debug Tool: {detail}";
    }

    public string? ResolveClientExePath()
    {
        if (string.IsNullOrWhiteSpace(InstallPath))
        {
            return null;
        }

        string[] candidates =
        [
            Path.Combine(InstallPath, "Support", "oculus-client", "Client.exe"),
            Path.Combine(InstallPath, "Support", "oculus-client", "OculusClient.exe"),
            Path.Combine(InstallPath, "OculusClient.exe"),
            Path.Combine(InstallPath, "Client.exe")
        ];

        return candidates.FirstOrDefault(File.Exists);
    }

    internal static bool IsServiceActionFailure(string? summary)
    {
        if (string.IsNullOrWhiteSpace(summary))
        {
            return false;
        }

        return summary.Contains("Access denied", StringComparison.OrdinalIgnoreCase)
               || summary.Contains("Could not", StringComparison.OrdinalIgnoreCase)
               || summary.Contains("was not found", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryActivateExistingClient(string clientPath)
    {
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                using (process)
                {
                    string? path = null;
                    try
                    {
                        path = process.MainModule?.FileName;
                    }
                    catch
                    {
                        // Access denied for some processes — fall back to name check below.
                    }

                    var isExactPath = path is not null
                                      && string.Equals(path, clientPath, StringComparison.OrdinalIgnoreCase);
                    if (!isExactPath)
                    {
                        var name = process.ProcessName;
                        if (!name.Equals("Client", StringComparison.OrdinalIgnoreCase)
                            && !name.Equals("OculusClient", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        // "Client" is common — only trust if path matches oculus-client.
                        if (path is null || !path.Contains("oculus-client", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                    }

                    var hwnd = process.MainWindowHandle;
                    if (hwnd == IntPtr.Zero)
                    {
                        return false;
                    }

                    ShowWindow(hwnd, SwRestore);
                    SetForegroundWindow(hwnd);
                    return true;
                }
            }
            catch
            {
                // Ignore processes we cannot inspect.
            }
        }

        return false;
    }

    private static bool TryActivateExistingDebugTool(string guiPath)
    {
        foreach (var process in Process.GetProcessesByName("OculusDebugTool"))
        {
            try
            {
                using (process)
                {
                    try
                    {
                        var path = process.MainModule?.FileName;
                        if (path is not null
                            && !string.Equals(path, guiPath, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                    }
                    catch
                    {
                        // Access denied — still try to restore by process name.
                    }

                    var hwnd = process.MainWindowHandle;
                    if (hwnd == IntPtr.Zero)
                    {
                        continue;
                    }

                    ShowWindow(hwnd, SwRestore);
                    SetForegroundWindow(hwnd);
                    return true;
                }
            }
            catch
            {
                // Ignore processes we cannot inspect.
            }
        }

        return false;
    }

    private string ChangeState(bool start, TimeSpan wait)
    {
        Refresh();
        if (!ServiceExists)
        {
            return $"{ServiceName} was not found. Is the Meta Quest / Oculus PC software installed?";
        }

        try
        {
            using var controller = new ServiceController(ServiceName);
            controller.Refresh();

            if (start)
            {
                if (controller.Status == ServiceControllerStatus.Running)
                {
                    return $"{ServiceName} is already running.";
                }

                controller.Start();
                controller.WaitForStatus(ServiceControllerStatus.Running, wait);
            }
            else
            {
                if (controller.Status == ServiceControllerStatus.Stopped)
                {
                    return $"{ServiceName} is already stopped.";
                }

                controller.Stop();
                controller.WaitForStatus(ServiceControllerStatus.Stopped, wait);
            }

            Refresh(force: true);
            var summary = $"{ServiceName} is now {ServiceStatus}.";
            SessionFlightRecorder.Mutation(
                "ovrservice",
                start ? "Start" : "Stop",
                summary,
                nameof(OculusRuntimeService));
            return summary;
        }
        catch (InvalidOperationException ex) when (ex.InnerException is System.ComponentModel.Win32Exception win32
                                                   && win32.NativeErrorCode is 5)
        {
            return $"Access denied while changing {ServiceName}. The tray must already be running as Administrator "
                   + "(automatic at logon) — you cannot approve UAC with the headset on.";
        }
        catch (System.ServiceProcess.TimeoutException)
        {
            return $"Could not change {ServiceName}: the wait timed out.";
        }
        catch (Exception ex)
        {
            return $"Could not change {ServiceName}: {ex.Message}";
        }
    }

    private static string? DetectInstallPath()
    {
        string[] registryPaths =
        [
            @"SOFTWARE\Oculus VR, LLC\Oculus",
            @"SOFTWARE\WOW6432Node\Oculus VR, LLC\Oculus"
        ];

        foreach (var path in registryPaths)
        {
            using var key = Registry.LocalMachine.OpenSubKey(path);
            var value = key?.GetValue("Base") as string ?? key?.GetValue("InitialInstallDir") as string;
            if (!string.IsNullOrWhiteSpace(value) && Directory.Exists(value))
            {
                return value.TrimEnd('\\', '/');
            }
        }

        var defaultPath = @"C:\Program Files\Oculus";
        return Directory.Exists(defaultPath) ? defaultPath : null;
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}

/// <summary>Single-flight gate: one mutation at a time; a caller that cannot enter within the wait gets <c>false</c>.</summary>
internal sealed class ServiceMutationGate
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool IsBusy => _gate.CurrentCount == 0;

    public bool TryRun<T>(Func<T> action, TimeSpan wait, out T result)
    {
        if (!_gate.Wait(wait))
        {
            result = default!;
            return false;
        }

        try
        {
            result = action();
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }
}
