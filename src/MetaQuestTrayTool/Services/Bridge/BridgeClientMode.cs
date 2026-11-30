using System.IO;
using MetaQuestTrayTool.Bridge.Client;

namespace MetaQuestTrayTool.Services.Bridge;

/// <summary>
/// "MetaQuestTrayTool.exe --bridge-client": the unelevated Bridge Control window (SEC-010 demonstration). It is a
/// client only: it never takes the tray's single-instance lock, never starts services or watchers, never asks for
/// elevation and never starts the tray. One Bridge Control window per Windows session.
/// </summary>
public static class BridgeClientMode
{
    public const string Switch = "--bridge-client";
    private const string ClientMutexName = @"Local\MetaQuestTrayTool.BridgeControl";

    public static bool IsClientProcess(IEnumerable<string> args) =>
        args.Any(arg => string.Equals(arg, Switch, StringComparison.OrdinalIgnoreCase));

    public static bool TryTakeClientSlot(out Mutex? mutex) => TryTakeClientSlot(ClientMutexName, out mutex);

    internal static bool TryTakeClientSlot(string name, out Mutex? mutex)
    {
        mutex = new Mutex(initiallyOwned: true, name, out var created);
        if (created)
        {
            return true;
        }

        mutex.Dispose();
        mutex = null;
        return false;
    }

    /// <summary>Client options for this executable: it trusts only a backend running from this same executable.</summary>
    public static BridgeClientOptions CreateOptions() => new()
    {
        ExpectedBackendImagePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MetaQuestTrayTool.exe"),
        ClientName = "bridge-control",
        BackendProcessRunning = IsTrayRunning
    };

    /// <summary>The tray's Global single-instance mutex exists (an elevated owner makes it unopenable, which also means it exists).</summary>
    internal static bool IsTrayRunning()
    {
        try
        {
            if (Mutex.TryOpenExisting(SingleInstanceGuard.PrimaryMutexName, out var existing))
            {
                existing.Dispose();
                return true;
            }

            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// Opens Bridge Control as the logged-on user. From the elevated tray this goes through the session helper (the
    /// same path that starts SteamVR unelevated), so the window never inherits Administrator rights.
    /// </summary>
    public static string Launch()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe))
        {
            return "Bridge Control was not opened: the tray's program path is unknown.";
        }

        return SessionHelperClient.TryLaunchExe(exe, Switch, Path.GetDirectoryName(exe), out var detail)
            ? "Opened Bridge Control (unelevated): " + detail
            : "Bridge Control was not opened: " + detail;
    }
}
