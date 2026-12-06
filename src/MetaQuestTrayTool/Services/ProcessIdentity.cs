using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// Identity checks used before this app ends a process it found by name. A name match alone is not ownership:
/// another program can use the same executable name, run in another Windows session, or be part of Windows.
/// </summary>
internal static class ProcessIdentity
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    /// <summary>Full image path through PROCESS_QUERY_LIMITED_INFORMATION, which works for most same-user processes; null when denied.</summary>
    public static string? TryGetImagePath(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        IntPtr handle = IntPtr.Zero;
        try
        {
            handle = OpenProcess(ProcessQueryLimitedInformation, false, process.Id);
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            var capacity = 32768;
            var builder = new StringBuilder(capacity);
            return QueryFullProcessImageName(handle, 0, builder, ref capacity) ? builder.ToString(0, capacity) : null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                CloseHandle(handle);
            }
        }
    }

    public static int CurrentSessionId
    {
        get
        {
            using var current = Process.GetCurrentProcess();
            return current.SessionId;
        }
    }

    public static bool IsUnderDirectory(string? path, string? directory)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder exeName, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}

/// <summary>What is known about one running process found by name, without holding the process open.</summary>
public sealed record ProcessCandidate(string Name, int ProcessId, int SessionId, string? ImagePath);

public static class OverlayClosePolicy
{
    /// <summary>
    /// Names this app never ends from the overlay list: VR runtimes and their companions, streaming providers,
    /// Windows shell and session processes, and this app.
    /// </summary>
    public static readonly IReadOnlySet<string> NeverClose = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "steam", "steamwebhelper", "steamvr", "vrserver", "vrdashboard", "vrcompositor", "vrmonitor", "vrstartup",
        "vrwebhelper", "vrcleanup", "ovrserver_x64", "ovrservicelauncher", "ovrredir", "oculusclient", "oculusdash",
        "oculusvr", "oculusdebugtool", "oculusdebugtoolcli", "oculusmirror", "meta", "metaquestlink",
        "virtualdesktop.service", "virtualdesktop.streamer", "alvr_dashboard", "alvr_launcher", "adb",
        "discord", "explorer", "csrss", "winlogon", "wininit", "services", "lsass", "smss", "svchost", "system",
        "dwm", "sihost", "fontdrvhost", "ctfmon", "taskhostw", "runtimebroker", "searchhost", "startmenuexperiencehost",
        "shellexperiencehost", "audiodg", "conhost", "metaquesttraytool", "metaquesttraytool.overlay"
    };

    /// <summary>
    /// Decides whether a process found by an overlay name may be closed. It must be in this Windows session, must
    /// not be this process, must not run from the Windows directory or this app's folder, and must not be a
    /// never-close name. An unreadable image path is allowed only for same-session processes, because the
    /// common overlay tools (RTSS, Afterburner, HWiNFO) often run elevated where the path can be denied.
    /// </summary>
    public static bool MayClose(
        ProcessCandidate candidate,
        int currentSessionId,
        int currentProcessId,
        string windowsDirectory,
        string appDirectory,
        out string reason)
    {
        if (NeverClose.Contains(candidate.Name))
        {
            reason = "protected name";
            return false;
        }

        if (candidate.ProcessId == currentProcessId)
        {
            reason = "this app";
            return false;
        }

        if (candidate.SessionId != currentSessionId)
        {
            reason = "another Windows session";
            return false;
        }

        if (ProcessIdentity.IsUnderDirectory(candidate.ImagePath, windowsDirectory))
        {
            reason = "part of Windows";
            return false;
        }

        if (ProcessIdentity.IsUnderDirectory(candidate.ImagePath, appDirectory))
        {
            reason = "part of this app";
            return false;
        }

        reason = string.Empty;
        return true;
    }
}

internal static class ProcessSessionExtensions
{
    public static int SessionIdOrMinusOne(this Process process)
    {
        try
        {
            return process.SessionId;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return -1;
        }
    }
}
