using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace MetaQuestTrayTool.Services;

public sealed class StartupApplyResult
{
    public bool StartWithWindows { get; init; }
    public bool AsAdministrator { get; init; }
    public bool RecommendRestartElevated { get; init; }
}

/// <summary>
/// HKCU Run for normal logon start, or a logon scheduled task with highest
/// privileges so the tray process itself is elevated (OTT-style). A Windows
/// Service cannot own a tray icon because of Session 0 isolation.
/// </summary>
public sealed class StartupRegistrationService
{
    public const string TaskName = "MetaQuestTrayTool";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MetaQuestTrayTool";

    /// <summary>
    /// Passed to the unelevated copy an elevated start from an unprotected folder hands over to (SEC-013). If that copy
    /// is still elevated, there is no lower token to step down to (for example with UAC turned off, where every program
    /// of this account already runs as Administrator); it then keeps running instead of handing over again.
    /// </summary>
    public const string SteppedDownArgument = "--unelevated-restart";

    private readonly Func<ElevationLocationResult> _evaluateLocation;
    private ElevationLocationResult? _location;

    public StartupRegistrationService()
        : this(() => EvaluateLocation(Environment.ProcessPath, Environment.GetCommandLineArgs()))
    {
    }

    internal StartupRegistrationService(Func<ElevationLocationResult> evaluateLocation)
    {
        _evaluateLocation = evaluateLocation;
    }

    /// <summary>
    /// SEC-013: whether this installation may run as Administrator. Checked once per process (about 0.1 s for a
    /// published tray) and again immediately before the elevated logon task is created.
    /// </summary>
    public ElevationLocationResult InstallLocation => _location ??= _evaluateLocation();

    public ElevationLocationResult RefreshInstallLocation() => _location = _evaluateLocation();

    internal static ElevationLocationResult EvaluateLocation(string? processPath, IEnumerable<string> arguments)
    {
        var folder = string.IsNullOrWhiteSpace(processPath) ? AppContext.BaseDirectory : Path.GetDirectoryName(processPath)!;
        var inspection = InstallLocationTrustPolicy.Inspect(folder, new WindowsInstallLocationEnvironment());
        return ElevationLocationGate.Evaluate(inspection, Updates.InstalledBuild.Current.IsDevelopmentBuild, arguments);
    }

    public bool IsProcessElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public bool IsRunKeyEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(ValueName) is string;
    }

    public bool IsAdministratorTaskRegistered()
    {
        return RunSchtasks($"/Query /TN \"{TaskName}\"", elevate: false) == 0;
    }

    public string DescribeStatus()
    {
        var rights = IsProcessElevated
            ? "Running with Administrator rights."
            : "Running without Administrator rights.";

        var location = InstallLocation.Decision == ElevationLocationDecision.Allowed ? string.Empty : " " + InstallLocation.Explanation;
        if (IsAdministratorTaskRegistered())
        {
            return rights + " Logon start is an elevated scheduled task (no UAC after the one-time install)." + location;
        }

        if (IsRunKeyEnabled())
        {
            return rights + " Logon start is the standard user Startup entry." + location;
        }

        return rights + " Not set to start with Windows." + location;
    }

    /// <summary>
    /// Read-only view of Windows startup registration. Does not mutate saved settings.
    /// </summary>
    public (bool StartWithWindows, bool ElevatedTask) ReadSystemStartupState()
    {
        if (IsAdministratorTaskRegistered())
        {
            return (true, true);
        }

        return (IsRunKeyEnabled(), false);
    }

    /// <summary>
    /// If already elevated, silently install the logon task. If not, relaunch
    /// with one UAC so the rest of this session (and every future logon) is
    /// hands-free. Returns true when this process is shutting down for a relaunch.
    /// </summary>
    public bool TryEnterHandsFreeMode(Models.AppSettings settings, Action<string> log, Action<string, Exception?> logError)
    {
        if (!settings.AutomaticElevation)
        {
            return false;
        }

        var location = InstallLocation;
        if (IsProcessElevated)
        {
            if (!location.MayRegisterElevatedTask)
            {
                // SEC-013: never make Administrator start persistent from a folder standard users can change. An elevated
                // start from such a folder is handled by the caller (it hands over to an unelevated copy).
                log("Elevated logon task not registered. " + location.Explanation);
                return false;
            }

            try
            {
                var result = Apply(startWithWindows: true, asAdministrator: true);
                settings.StartWithWindows = result.StartWithWindows;
                settings.StartWithWindowsAsAdministrator = result.AsAdministrator;
                log("Hands-free Administrator start is active. OpenXR, OVRService, and profiles will not prompt in VR.");
            }
            catch (Exception ex)
            {
                logError("Could not install the elevated logon task.", ex);
            }

            return false;
        }

        if (Debugger.IsAttached
            || Environment.GetCommandLineArgs().Any(arg =>
                string.Equals(arg, "--no-elevate", StringComparison.OrdinalIgnoreCase)))
        {
            log("Automatic elevation skipped (debugger or --no-elevate). Admin actions will fail while the headset is on.");
            return false;
        }

        if (!location.MayElevate)
        {
            log("Automatic elevation skipped (SEC-013). " + location.Explanation);
            return false;
        }

        log("Requesting Administrator once so the tray can run hands-free after the headset is on.");
        log("The non-elevated copy will close in a moment — an elevated copy will take over (this is normal, not a crash).");
        try
        {
            RestartElevated();
            return true;
        }
        catch (OperationCanceledException)
        {
            log("Administrator approval was cancelled. Enable it from Service & Startup before putting the headset on.");
            return false;
        }
        catch (Exception ex)
        {
            logError("Could not restart as Administrator.", ex);
            return false;
        }
    }

    /// <summary>
    /// Installs or removes the chosen startup mode. Enabling administrator
    /// start implies Start with Windows. Administrator mode replaces the
    /// HKCU Run entry so the app does not launch twice.
    /// </summary>
    public StartupApplyResult Apply(bool startWithWindows, bool asAdministrator)
    {
        if (asAdministrator)
        {
            startWithWindows = true;
        }

        if (!startWithWindows)
        {
            asAdministrator = false;
        }

        if (asAdministrator && !RefreshInstallLocation().MayRegisterElevatedTask)
        {
            throw new ElevationRefusedException(InstallLocation.Explanation);
        }

        var wasElevatedTask = IsAdministratorTaskRegistered();

        if (asAdministrator)
        {
            CreateAdministratorTask();
            SetRunKey(false);
        }
        else
        {
            DeleteAdministratorTask();
            SetRunKey(startWithWindows);
        }

        return new StartupApplyResult
        {
            StartWithWindows = startWithWindows,
            AsAdministrator = asAdministrator,
            RecommendRestartElevated = asAdministrator && !wasElevatedTask && !IsProcessElevated
        };
    }

    public void RestartElevated()
    {
        if (!InstallLocation.MayElevate)
        {
            throw new ElevationRefusedException(InstallLocation.Explanation);
        }

        var exePath = RequireExePath();
        // A development run allowed by the override keeps it in the elevated copy (development builds only).
        var arguments = InstallLocation.Decision == ElevationLocationDecision.AllowedForDevelopmentRun
            ? "--restart " + ElevationLocationGate.DevelopmentOverrideArgument
            : "--restart";
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
                // SEC-013: the elevated copy starts in its own folder, never in a user folder it would otherwise inherit.
                WorkingDirectory = Path.GetDirectoryName(exePath)!
            });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new OperationCanceledException("Administrator approval was cancelled.", ex);
        }

        System.Windows.Application.Current.Shutdown();
    }

    /// <summary>
    /// SEC-013, for an elevated process whose folder is not protected: removes the elevated logon task if it starts
    /// <b>this</b> executable (a task that starts another installation, such as the Program Files one beside a
    /// development build, is left alone) and keeps Start with Windows as the standard Startup entry. The caller then
    /// hands over to an unelevated copy. Returns what it did, for the log.
    /// </summary>
    public string RetireElevatedStartForThisExecutable(Models.AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var command = ReadAdministratorTaskCommand();
        if (command is null)
        {
            settings.StartWithWindowsAsAdministrator = false;
            return "No elevated logon task to remove.";
        }

        if (!IsSameExecutable(command, RequireExePath()))
        {
            return "The elevated logon task starts another installation; it was left unchanged.";
        }

        DeleteAdministratorTask();
        settings.StartWithWindowsAsAdministrator = false;
        if (settings.StartWithWindows)
        {
            SetRunKey(true);
            return "Removed the elevated logon task for this unprotected folder; Start with Windows now uses the standard (unelevated) Startup entry.";
        }

        return "Removed the elevated logon task for this unprotected folder.";
    }

    internal static bool IsSameExecutable(string taskCommand, string executable)
    {
        var command = taskCommand.Trim().Trim('"');
        try
        {
            return string.Equals(Path.GetFullPath(command), Path.GetFullPath(executable), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>The executable the elevated logon task starts; null when there is no task or it cannot be read.</summary>
    private static string? ReadAdministratorTaskCommand()
    {
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
            Arguments = $"/Query /TN \"{TaskName}\" /XML",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return null;
            }

            var stdout = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(15_000) || process.ExitCode != 0 || !stdout.Wait(3_000))
            {
                return null;
            }

            return ParseTaskCommand(stdout.Result);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    internal static string? ParseTaskCommand(string taskXml)
    {
        try
        {
            var document = System.Xml.Linq.XDocument.Parse(taskXml);
            var command = document.Descendants().FirstOrDefault(e => e.Name.LocalName == "Command")?.Value;
            return string.IsNullOrWhiteSpace(command) ? null : Environment.ExpandEnvironmentVariables(command.Trim());
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    private void SetRunKey(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                        ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);

        if (enabled)
        {
            key.SetValue(ValueName, $"\"{RequireExePath()}\"");
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    private void CreateAdministratorTask()
    {
        var xmlPath = Path.Combine(Path.GetTempPath(), "MetaQuestTrayTool.startup.xml");
        File.WriteAllText(xmlPath, BuildTaskXml(), Encoding.Unicode);
        try
        {
            var code = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{xmlPath}\" /F", elevate: !IsProcessElevated);
            if (code != 0)
            {
                throw new InvalidOperationException(
                    "Could not create the elevated logon task. Approve the UAC prompt if it appears.");
            }
        }
        finally
        {
            try
            {
                File.Delete(xmlPath);
            }
            catch
            {
                // temp file is best-effort
            }
        }
    }

    private void DeleteAdministratorTask()
    {
        if (!IsAdministratorTaskRegistered())
        {
            return;
        }

        var code = RunSchtasks($"/Delete /TN \"{TaskName}\" /F", elevate: !IsProcessElevated);
        if (code != 0 && IsAdministratorTaskRegistered())
        {
            throw new InvalidOperationException(
                "Could not remove the elevated logon task. Approve the UAC prompt if it appears.");
        }
    }

    private string BuildTaskXml()
    {
        var userId = WindowsIdentity.GetCurrent().Name;
        if (string.IsNullOrWhiteSpace(userId))
        {
            userId = $@"{Environment.UserDomainName}\{Environment.UserName}";
        }

        var exe = SecurityElement.Escape(RequireExePath()) ?? RequireExePath();
        var user = SecurityElement.Escape(userId) ?? userId;

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Author>Meta Quest Tray Tool</Author>
                <Description>Starts Meta Quest Tray Tool at logon with Administrator rights so OpenXR, OVRService, and similar tasks do not prompt every time.</Description>
                <URI>\{TaskName}</URI>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{user}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>false</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{exe}</Command>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private static string RequireExePath()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            throw new InvalidOperationException("Could not determine the application path.");
        }

        return exePath;
    }

    private static int RunSchtasks(string arguments, bool elevate)
    {
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
            Arguments = arguments,
            UseShellExecute = elevate,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        if (elevate)
        {
            start.Verb = "runas";
        }
        else
        {
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
        }

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return -1;
            }

            Task<string>? stdoutTask = null;
            Task<string>? stderrTask = null;
            if (!elevate)
            {
                stdoutTask = process.StandardOutput.ReadToEndAsync();
                stderrTask = process.StandardError.ReadToEndAsync();
            }

            if (!process.WaitForExit(30_000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Timed-out schtasks command; return failure below.
                }

                return -1;
            }

            if (stdoutTask is not null
                && stderrTask is not null
                && !Task.WaitAll([stdoutTask, stderrTask], 3_000))
            {
                return -1;
            }

            return process.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new OperationCanceledException("Administrator approval was cancelled.", ex);
        }
    }
}

/// <summary>SEC-013: Administrator start refused because the installation folder is not protected. The message says why and what to do.</summary>
public sealed class ElevationRefusedException(string message) : InvalidOperationException(message);
