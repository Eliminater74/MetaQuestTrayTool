using System.Diagnostics;
using System.Windows.Threading;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// Polls running processes and applies the matching game profile.
/// When the game exits, global defaults are restored and the user is notified.
/// Idle: slow full-process scans; Active profile: cheap exit check only.
/// </summary>
public sealed class ProcessWatcherService : IDisposable
{
    private readonly App _app;
    private readonly DispatcherTimer _timer;
    private string? _activeProcess;
    private string? _activeProfileName;
    private bool _awaitingLaunchProcess;
    private DateTime _armedAwaitingProcessUtc;
    private int _pollGate;
    private int _wakeQueued;
    private bool _disposed;
    private static readonly TimeSpan LaunchProcessGrace = TimeSpan.FromSeconds(90);

    public ProcessWatcherService(App app)
    {
        _app = app;
        _timer = new DispatcherTimer
        {
            Interval = IdleCadence.HeavyIdle
        };
        _timer.Tick += (_, _) => BeginPoll();
    }

    public string? ActiveProfileName => _activeProfileName;
    public string? ActiveProcessName => _activeProcess;
    public bool IsProfileActive => _activeProcess is not null;

    public GameProfile? GetActiveProfile()
    {
        if (_activeProcess is null)
        {
            return null;
        }

        return _app.Profiles.FindByProcess(_activeProcess)
               ?? _app.Profiles.All.FirstOrDefault(p =>
                   string.Equals(p.Name, _activeProfileName, StringComparison.OrdinalIgnoreCase));
    }

    public void Start()
    {
        ApplyCadence();
    }

    public void Stop()
    {
        ApplyCadence();
    }

    /// <summary>
    /// Keep this profile latched until the launched process exits (Steam may take a while to spawn).
    /// </summary>
    public bool ArmActiveProfile(GameProfile profile, string processName)
    {
        var name = ProfileService.NormalizeProcessName(processName);
        if (name.Length == 0)
        {
            return false;
        }

        if (_activeProcess is not null)
        {
            if (_awaitingLaunchProcess
                && string.Equals(_activeProcess, name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(_activeProfileName, profile.Name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (_awaitingLaunchProcess
                || string.Equals(_activeProcess, name, StringComparison.OrdinalIgnoreCase)
                || IsProcessRunning(_activeProcess))
            {
                _app.Log.Warn(
                    $"Cannot arm profile '{profile.Name}' for {name}.exe while '{_activeProfileName ?? _activeProcess}' is active.");
                return false;
            }

            // The previous process ended between polls. Restore its baseline before
            // replacing the stale watcher state with this launch.
            try
            {
                _app.RestoreGlobalDefaults();
            }
            catch (Exception ex)
            {
                _app.Log.Warn($"Could not restore stale profile before a new launch: {ex.Message}");
            }

            _activeProcess = null;
            _activeProfileName = null;
        }

        _activeProcess = name;
        _activeProfileName = profile.Name;
        _awaitingLaunchProcess = true;
        _armedAwaitingProcessUtc = DateTime.UtcNow;
        Start();
        ApplyCadence();
        _app.Log.Info($"Library launch armed profile '{profile.Name}' for {name}.exe until it exits.");
        return true;
    }

    /// <summary>
    /// Cancel a profile armed for a launch that failed before its process appeared.
    /// This prevents a failed launch from leaving profile settings active for the
    /// full launch grace period.
    /// </summary>
    public string CancelArmedProfile()
    {
        if (!_awaitingLaunchProcess || _activeProcess is null)
        {
            return string.Empty;
        }

        var processName = _activeProcess;
        var profileName = _activeProfileName ?? "profile";
        _activeProcess = null;
        _activeProfileName = null;
        _awaitingLaunchProcess = false;

        string summary;
        try
        {
            summary = _app.RestoreGlobalDefaults();
        }
        catch (Exception ex)
        {
            _app.Log.Error(
                $"Launch of {processName}.exe failed before process start — cancelled profile '{profileName}', but global restore failed.",
                ex);
            ApplyCadence();
            return "Profile launch was cancelled, but global defaults could not be restored.";
        }

        _app.Log.Info(
            $"Launch of {processName}.exe failed before process start — cancelled profile '{profileName}' and restored globals. {summary}");
        ApplyCadence();
        return summary;
    }

    internal void Wake()
    {
        if (Interlocked.Exchange(ref _wakeQueued, 1) != 0)
            return;
        _app.Dispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref _wakeQueued, 0);
            ApplyCadence();
            BeginPoll();
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
    }

    private void BeginPoll()
    {
        if (_disposed || Interlocked.Exchange(ref _pollGate, 1) != 0)
        {
            return;
        }

        Task.Run(() =>
        {
            try
            {
                Poll();
            }
            catch (Exception ex)
            {
                _app.Dispatcher.BeginInvoke(() =>
                    _app.Log.Error("Profile watcher failed while scanning processes.", ex));
            }
            finally
            {
                Interlocked.Exchange(ref _pollGate, 0);
                _app.Dispatcher.BeginInvoke(ApplyCadence);
            }
        });
    }

    private void ApplyCadence()
    {
        if (_disposed)
            return;
        var library = _app.GameSessions;
        if (!_app.Settings.Current.AutoApplyProfiles && !library.ShouldObserve && _activeProcess is null)
        {
            _timer.Stop();
            return;
        }
        IdleCadence.Set(_timer, _activeProcess is not null || library.Active || library.HasPendingRecovery
            ? IdleCadence.Active : IdleCadence.HeavyIdle);
        _timer.Start();
    }

    /// <remarks>
    /// Personal profiles of every storefront (Steam, Meta and custom) apply when their game process starts and restore
    /// the global defaults when it exits, however the game was started, as before PCVR game sessions were added. They
    /// write the Debug Tool, Link, OpenXR, headset and process-priority settings and never the Windows power plan. A
    /// PCVR game session's profile writes only the Windows power plan (<see cref="PcvrGameProfileTransaction"/>) and
    /// restores only that. The two never write or restore the same setting, so a game session does not stop a personal
    /// profile from applying or restoring. A managed launch is still refused while a personal profile is active, one
    /// profiled game at a time as before.
    /// </remarks>
    private void Poll()
    {
        var library = _app.GameSessions;
        var legacyEnabled = _app.Settings.Current.AutoApplyProfiles;
        var legacyActive = _activeProcess is not null;
        var sharedNames = library.ShouldObserve
            ? library.Poll(legacyActive || legacyEnabled, legacyActive)
            : null;
        if (!legacyEnabled && !legacyActive)
        {
            return;
        }

        if (_activeProcess is not null)
        {
            if (sharedNames?.Contains(_activeProcess) ?? IsProcessRunning(_activeProcess))
            {
                _awaitingLaunchProcess = false;
                return;
            }

            if (_awaitingLaunchProcess
                && DateTime.UtcNow - _armedAwaitingProcessUtc < LaunchProcessGrace)
            {
                return;
            }

            _app.Dispatcher.Invoke(() => RestoreDefaults(_activeProcess!));
            return;
        }

        var profiles = _app.Profiles.All;
        if (profiles.Count == 0)
        {
            return;
        }

        // One process snapshot for all profile names — cheaper than GetProcessesByName × N.
        HashSet<string> running;
        try
        {
            running = sharedNames ?? Process.GetProcesses()
                .Select(process =>
                {
                    try
                    {
                        return process.ProcessName;
                    }
                    finally
                    {
                        process.Dispose();
                    }
                })
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return;
        }

        if (FindRunningProfile(profiles, running, IsIgnored) is not { } match)
        {
            return;
        }

        if (!_app.Automation.Allows(AutomaticAction.ProfileMutation, $"apply the game profile for {match.ProcessName}"))
        {
            return;
        }

        _app.Dispatcher.Invoke(() =>
        {
            if (!_disposed && _activeProcess is null && _app.Settings.Current.AutoApplyProfiles)
                ApplyProfile(match.Profile, match.ProcessName);
        });
    }

    /// <summary>
    /// The first personal profile, of any storefront, whose process is running and not on the ignore list.
    /// </summary>
    internal static (GameProfile Profile, string ProcessName)? FindRunningProfile(
        IEnumerable<GameProfile> profiles, IReadOnlySet<string> running, Func<string, bool> isIgnored)
    {
        foreach (var profile in profiles)
        {
            var processName = ProfileService.NormalizeProcessName(profile.ProcessName);
            if (processName.Length != 0 && running.Contains(processName) && !isIgnored(processName))
                return (profile, processName);
        }

        return null;
    }

    private bool IsIgnored(string processName)
    {
        var ignored = _app.Settings.Current.ProfileIgnoreProcesses;
        if (ignored is null || ignored.Count == 0)
        {
            return false;
        }

        var normalized = ProfileService.NormalizeProcessName(processName);
        return ignored.Any(entry =>
            string.Equals(ProfileService.NormalizeProcessName(entry), normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsProcessRunning(string processName)
    {
        try
        {
            var processes = Process.GetProcessesByName(processName);
            try
            {
                return processes.Length > 0;
            }
            finally
            {
                foreach (var process in processes)
                {
                    process.Dispose();
                }
            }
        }
        catch
        {
            return false;
        }
    }

    private void ApplyProfile(GameProfile profile, string processName)
    {
        var result = _app.ApplyProfile(profile);
        // Latch even a failed attempt until process exit: do not retry writes every poll,
        // and restore the baseline after any partially completed operation.
        _activeProcess = processName;
        _activeProfileName = profile.Name;
        if (result.Status != ProfileApplyStatus.Failed)
            TrySetPriority(processName, profile.CpuPriority);
        _app.Log.Info($"Detected {processName}.exe — profile '{profile.Name}': {result.Summary}");
        Notify(result.Title, $"{profile.Name}: {result.Summary}\nGlobal defaults will return when you close the game.");
        _app.HeadsetAnnouncer.AnnounceProfileResult(profile.Name, result);
        ApplyCadence();
    }

    private void RestoreDefaults(string processName)
    {
        var profileName = _activeProfileName ?? "profile";
        _activeProcess = null;
        _activeProfileName = null;
        _awaitingLaunchProcess = false;
        string summary;
        try
        {
            summary = _app.RestoreGlobalDefaults();
        }
        catch (Exception ex)
        {
            _app.Log.Error($"Could not restore global defaults after '{profileName}'.", ex);
            Notify("Global restore failed", $"Could not restore global defaults after '{profileName}'.");
            _app.HeadsetAnnouncer.AnnounceProfileRestoreFailed(profileName);
            ApplyCadence();
            return;
        }

        _app.Log.Info($"{processName}.exe exited — restored global defaults after '{profileName}'. {summary}");
        Notify(
            "Global defaults restored",
            $"{processName}.exe closed.\nRestored your global VR settings after '{profileName}'.");
        _app.HeadsetAnnouncer.AnnounceProfileRestored(profileName, summary);
        ApplyCadence();
    }

    private void Notify(string title, string message)
    {
        if (!_app.Settings.Current.ShowNotifications)
        {
            return;
        }

        _app.TrayNotify(title, message);
    }

    private void TrySetPriority(string processName, string priorityName)
    {
        if (string.Equals(priorityName, "Normal", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(priorityName))
        {
            return;
        }

        ProcessPriorityClass priority = priorityName switch
        {
            "High" => ProcessPriorityClass.High,
            "AboveNormal" => ProcessPriorityClass.AboveNormal,
            _ => ProcessPriorityClass.Normal
        };

        if (priority == ProcessPriorityClass.Normal)
        {
            return;
        }

        try
        {
            foreach (var process in Process.GetProcessesByName(processName))
            {
                using (process)
                {
                    process.PriorityClass = priority;
                }
            }

            _app.Log.Info($"Set {processName}.exe priority to {priorityName}.");
        }
        catch (Exception ex)
        {
            _app.Log.Warn($"Could not change CPU priority for {processName}.exe: {ex.Message}");
        }
    }
}
