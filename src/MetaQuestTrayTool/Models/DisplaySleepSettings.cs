namespace MetaQuestTrayTool.Models;

/// <summary>
/// "PCVR Display Management": turn the physical PC monitors off during a confirmed PCVR session.
/// Off for new and existing users. Stored as plain numbers and booleans so a settings.json written by this
/// build still loads in older builds (they ignore the unknown section).
/// </summary>
public sealed class DisplaySleepSettings
{
    /// <summary>Delay after a confirmed session before the monitors are turned off (0 = immediately).</summary>
    public static readonly int[] DelayChoicesSeconds = [0, 15, 30, 60, 120, 300, 600];

    /// <summary>Desktop inactivity before the monitors go back to sleep after you woke them.</summary>
    public static readonly int[] InactivityChoicesSeconds = [60, 120, 300, 600];

    public const int DefaultDelaySeconds = 30;
    public const int DefaultInactivitySeconds = 120;

    /// <summary>Master switch. Off by default; nothing below has any effect while it is off.</summary>
    public bool Enabled { get; set; }

    public int DelaySeconds { get; set; } = DefaultDelaySeconds;

    /// <summary>After desktop input woke the monitors, turn them off again once the desktop is idle.</summary>
    public bool ReturnToSleepAfterInactivity { get; set; } = true;

    public int InactivitySeconds { get; set; } = DefaultInactivitySeconds;

    /// <summary>Ask Windows to wake the monitors when the session ends or the tray exits, if the tray turned them off.</summary>
    public bool WakeWhenSessionEnds { get; set; } = true;

    /// <summary>Hold a system-required power request (not display-required) while a selected session is confirmed.</summary>
    public bool KeepComputerAwake { get; set; } = true;

    public bool MetaAirLink { get; set; } = true;
    public bool MetaWiredLink { get; set; } = true;
    public bool SteamLink { get; set; } = true;

    public DisplaySleepSettings Clone() => (DisplaySleepSettings)MemberwiseClone();

    /// <summary>Snap hand-edited or imported values to the offered choices. Returns true when anything changed.</summary>
    public bool Normalize()
    {
        var delay = Nearest(DelaySeconds, DelayChoicesSeconds);
        var inactivity = Nearest(InactivitySeconds, InactivityChoicesSeconds);
        var changed = delay != DelaySeconds || inactivity != InactivitySeconds;
        DelaySeconds = delay;
        InactivitySeconds = inactivity;
        return changed;
    }

    public static string DescribeSeconds(int seconds) => seconds switch
    {
        <= 0 => "Immediately",
        < 60 => $"{seconds} seconds",
        60 => "1 minute",
        _ when seconds % 60 == 0 => $"{seconds / 60} minutes",
        _ => $"{seconds} seconds"
    };

    private static int Nearest(int value, int[] choices)
    {
        if (choices.Contains(value))
        {
            return value;
        }

        // Out-of-range or negative values snap to the closest offered choice.
        return choices.OrderBy(choice => Math.Abs((long)choice - value)).ThenBy(choice => choice).First();
    }
}
