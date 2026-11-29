namespace MetaQuestTrayTool.Services;

/// <summary>Automatic interventions that "Troubleshooting Mode — Observe Only" suspends.</summary>
public enum AutomaticAction
{
    /// <summary>Stopping, starting or restarting OVRService on its own (SteamVR exit recovery, sleep resume).</summary>
    RuntimeServiceManagement,

    /// <summary>Stopping SteamVR processes (leftover vrserver, respawn after an exit).</summary>
    ProcessTermination,

    /// <summary>Starting SteamVR on a Meta Link connect.</summary>
    SteamVrAutoLaunch,

    /// <summary>Switching Windows audio defaults to VR endpoints.</summary>
    AudioSwitching,

    /// <summary>Switching the OpenXR runtime for a Steam Link session.</summary>
    OpenXrSwitching,

    /// <summary>Applying game profiles when a game starts.</summary>
    ProfileMutation,

    /// <summary>Applying headset ADB settings when the headset connects.</summary>
    HeadsetAdbTweaks,

    /// <summary>Closing configured overlay programs on a Link connect.</summary>
    OverlayClose,

    /// <summary>Turning the PC monitors off, and holding a keep-awake request, during a PCVR session.</summary>
    DisplayPowerManagement
}

/// <summary>
/// "Troubleshooting Mode — Observe Only" (Phase 3, DIAG-001): suspends the tray's automatic interventions so a user
/// can tell whether a connection problem comes from the tray or from the VR runtime. Read-only diagnostics, logging
/// and the session trace keep running.
/// <para>
/// Never suspended: thermal monitoring of CPU/GPU levels the tray already pinned (PerformanceOverrideGuard has no
/// gate), and restoration of state the tray already changed (owned audio roles, an OpenXR switch it made, a running
/// OVRService recovery finishing its start). Only new interventions are skipped, each logged once as "would have".
/// </para>
/// Not persisted: the mode ends when the tray restarts, so it cannot be left on by accident.
/// </summary>
public sealed class AutomationPolicy
{
    private readonly object _sync = new();
    private readonly Dictionary<string, DateTime> _lastSuppressed = new(StringComparer.Ordinal);
    private readonly Func<DateTime> _utcNow;
    private readonly Action<string>? _log;
    private volatile bool _observeOnly;

    public static readonly TimeSpan SuppressedLogInterval = TimeSpan.FromMinutes(5);

    public AutomationPolicy(Action<string>? log = null, Func<DateTime>? utcNow = null)
    {
        _log = log;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public bool ObserveOnly => _observeOnly;

    public event EventHandler? Changed;

    public string SetObserveOnly(bool enabled, string source)
    {
        if (_observeOnly == enabled)
        {
            return enabled ? "Troubleshooting Mode — Observe Only is already on." : "Troubleshooting Mode is already off.";
        }

        _observeOnly = enabled;
        lock (_sync)
        {
            _lastSuppressed.Clear();
        }

        var message = enabled
            ? $"Troubleshooting Mode — Observe Only ON ({source}). The tray keeps logging and watching but will not "
              + "restart OVRService, stop or start SteamVR, switch audio or OpenXR, apply profiles or headset settings, "
              + "close overlays, or turn the monitors off on its own. Thermal protection for CPU/GPU levels it already set keeps running, and "
              + "it still restores what it changed. Ends when the tray restarts."
            : $"Troubleshooting Mode — Observe Only OFF ({source}). Automatic handling is back on.";
        SessionFlightRecorder.State("automation", enabled ? "ObserveOnly.On" : "ObserveOnly.Off", $"source={source}", nameof(AutomationPolicy));
        _log?.Invoke(message);
        Changed?.Invoke(this, EventArgs.Empty);
        return message;
    }

    /// <summary>
    /// True when the automatic <paramref name="action"/> may run. In observe-only mode returns false and logs a
    /// "would have" line, at most once per action and description every <see cref="SuppressedLogInterval"/>.
    /// </summary>
    public bool Allows(AutomaticAction action, string description)
    {
        if (!_observeOnly)
        {
            return true;
        }

        var key = action + "|" + description;
        var now = _utcNow();
        bool log;
        lock (_sync)
        {
            log = !_lastSuppressed.TryGetValue(key, out var last) || now - last >= SuppressedLogInterval;
            if (log)
            {
                _lastSuppressed[key] = now;
            }
        }

        if (log)
        {
            SessionFlightRecorder.State("automation", "Suppressed", $"action={action} {description}", nameof(AutomationPolicy));
            _log?.Invoke($"Observe-only: would {description} ({action}). Nothing changed.");
        }

        return false;
    }
}
