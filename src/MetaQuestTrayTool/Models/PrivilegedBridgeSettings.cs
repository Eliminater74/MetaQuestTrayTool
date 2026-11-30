namespace MetaQuestTrayTool.Models;

/// <summary>
/// Privileged IPC bridge (SEC-010, Experimental): lets unelevated Meta Quest Tray Tool programs (the Bridge Control
/// window today, VR menus later) ask the tray for status and a small allowlist of changes. Per-PC: a settings import
/// never changes these values (SettingsService.SanitizeImported keeps the local ones).
/// </summary>
public sealed class PrivilegedBridgeSettings
{
    /// <summary>Serve read-only status and capability queries to unelevated clients of this Windows user and session.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Also accept the allowlisted changes (OpenXR runtime, confirmed OVRService restart). Off by default: any program
    /// running as this user could ask for them, so the owner opts in.
    /// </summary>
    public bool AllowChanges { get; set; }
}
