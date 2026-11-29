namespace MetaQuestTrayTool.Models;

public enum ProfilePresetKind
{
    Global,
    Game,
    GameTemplate
}

/// <summary>Built-in starting point for global defaults or a personal profile. Not stored in the user profile file.</summary>
public sealed class ProfilePreset
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = string.Empty;

    /// <summary>Longer hover text; falls back to <see cref="Description"/>.</summary>
    public string? Tooltip { get; init; }

    /// <summary>
    /// Optional troubleshooting preset. Global defaults asks before applying it, writes and verifies its
    /// Link overrides immediately (instead of at the next tray start or game exit), and then offers an
    /// OVRService restart, which is never automatic and never offered during a live session.
    /// Other global presets keep their existing apply behavior.
    /// </summary>
    public bool IsTroubleshootingWorkaround { get; init; }

    public string HoverText => string.IsNullOrWhiteSpace(Tooltip) ? Description : Tooltip;
    public ProfilePresetKind Kind { get; init; }
    public string? ProcessName { get; init; }
    public GameSettings Settings { get; init; } = new();
    public LinkProfileOverrides Link { get; init; } = new();
    public LinkSettings? GlobalLink { get; init; }
    public OpenXrRuntimeKind OpenXrRuntime { get; init; } = OpenXrRuntimeKind.Inherit;
    public string CpuPriority { get; init; } = "Normal";
}
