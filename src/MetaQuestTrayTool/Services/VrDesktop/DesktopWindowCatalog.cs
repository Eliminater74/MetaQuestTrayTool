#nullable enable
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Bridge.Security;
using Microsoft.Win32.SafeHandles;

#if OVERLAY_DESKTOP
namespace MetaQuestTrayTool.Overlay;
#else
namespace MetaQuestTrayTool.Services.VrDesktop;
#endif

internal sealed record DesktopWindow(DesktopWindowKey Key, string Application, string Title, DesktopCaptureState State)
{
    public bool Eligible => State == DesktopCaptureState.Waiting;
    public string Eligibility => State switch
    {
        DesktopCaptureState.Waiting => "Eligible",
        DesktopCaptureState.Minimized => "Restore window",
        DesktopCaptureState.Closed => "Window closed",
        _ => "Restricted or unavailable"
    };
}

/// <summary>Shared target policy. The tray lists candidates and the unelevated companion independently verifies the grant.</summary>
internal static class DesktopWindowCatalog
{
    private static readonly HashSet<string> DeniedImages = new(StringComparer.OrdinalIgnoreCase)
    {
        "consent.exe", "CredentialUIBroker.exe", "LogonUI.exe", "LockApp.exe", "winlogon.exe",
        "WindowsSecurity.exe", "SecHealthUI.exe", "MetaQuestTrayTool.exe", "MetaQuestTrayTool.Overlay.exe"
    };

    internal static bool IsEligibleProcess(BridgeTokenIdentity target, BridgeTokenIdentity self, string image) =>
        target.User == self.User && target.SessionId == self.SessionId && !target.Elevated
        && target.IntegrityRid is >= IntegrityLevels.Medium and < IntegrityLevels.High
        && !target.Anonymous && !target.Restricted && !target.AppContainer
        && !string.IsNullOrEmpty(image) && !DeniedImages.Contains(image);

    public static IReadOnlyList<DesktopWindow> Enumerate()
    {
        var rows = new List<DesktopWindow>();
        if (!IsDefaultInputDesktop())
            return rows;
        var self = BridgeTokenInspector.CurrentProcess();
        var title = new StringBuilder(257);
        _ = EnumWindows((window, _) =>
        {
            if (!IsApplicationWindow(window) || GetWindowText(window, title, title.Capacity) == 0)
                return true;

            var thread = GetWindowThreadProcessId(window, out var pid);
            var facts = InspectProcess(pid, self);
            var key = new DesktopWindowKey(window.ToInt64(), pid, thread, facts.Created);
            var state = facts.Eligible ? CheckWindow(key) : DesktopCaptureState.Restricted;
            rows.Add(new(key, facts.Image.Length == 0 ? "Application" : Path.GetFileNameWithoutExtension(facts.Image),
                CleanTitle(title.ToString()), state));
            return rows.Count < 128;
        }, 0);
        return rows.OrderByDescending(row => row.Eligible).ThenBy(row => row.Application, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(row => row.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public static DesktopCaptureState Revalidate(DesktopWindowKey key)
    {
        var state = CheckWindow(key);
        if (state != DesktopCaptureState.Waiting)
            return state;
        if (!IsApplicationWindow((nint)key.Handle))
            return DesktopCaptureState.Restricted;
        var facts = InspectProcess(key.ProcessId, BridgeTokenInspector.CurrentProcess());
        if (facts.Created == 0 || facts.Created != key.Created)
            return DesktopCaptureState.Closed;
        return facts.Eligible ? DesktopCaptureState.Waiting : DesktopCaptureState.Restricted;
    }

    public static DesktopCaptureState CheckWindow(DesktopWindowKey key)
    {
        if (!key.IsValid)
            return DesktopCaptureState.Restricted;
        if (!IsDefaultInputDesktop())
            return DesktopCaptureState.Restricted;

        var hwnd = (nint)key.Handle;
        if (GetWindowThreadProcessId(hwnd, out var pid) != key.ThreadId || pid != key.ProcessId)
            return DesktopCaptureState.Closed;
        if (IsIconic(hwnd))
            return DesktopCaptureState.Minimized;
        if (!IsWindowVisible(hwnd) || IsCloaked(hwnd)
            || (GetWindowDisplayAffinity(hwnd, out var affinity) && affinity != 0))
            return DesktopCaptureState.Restricted;
        return DesktopCaptureState.Waiting;
    }

    public static nint Monitor(DesktopWindowKey window) => MonitorFromWindow((nint)window.Handle, 2);

    internal static string CleanTitle(string title) =>
        new string(title.Where(c => !char.IsControl(c) && c is not (>= '\u202a' and <= '\u202e')
            and not (>= '\u2066' and <= '\u2069')).Take(256).ToArray()).Trim();

    private static bool IsApplicationWindow(nint window)
    {
        if (window == GetShellWindow() || !IsWindowVisible(window) || GetWindow(window, 4) != 0 || IsCloaked(window))
            return false;
        var flags = GetWindowLong(window, -20);
        if ((flags & (0x80 | 0x08000000)) != 0) // tool window / no-activate
            return false;
        var name = new StringBuilder(64);
        return GetClassName(window, name, name.Capacity) != 0
            && name.ToString() is not ("#32770" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW");
    }

    private static bool IsCloaked(nint window) =>
        DwmGetWindowAttribute(window, 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    internal static bool IsDefaultInputDesktop()
    {
        var desktop = OpenInputDesktop(0, false, 0x0001);
        if (desktop == 0)
            return false;
        try
        {
            var name = new StringBuilder(64);
            return GetUserObjectInformation(desktop, 2, name, (uint)(name.Capacity * sizeof(char)), out _)
                && string.Equals(name.ToString(), "Default", StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseDesktop(desktop); }
    }

    private static (long Created, string Image, bool Eligible) InspectProcess(uint pid, BridgeTokenIdentity self)
    {
        using var process = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process.IsInvalid || !GetProcessTimes(process, out var created, out _, out _, out _))
            return (0, "", false);
        var path = new StringBuilder(1024);
        var size = path.Capacity;
        var image = QueryFullProcessImageName(process, 0, path, ref size) ? Path.GetFileName(path.ToString()) : "";
        if (!OpenProcessToken(process, 0x0008, out var token))
        {
            token.Dispose();
            return (created, image, false);
        }
        using (token)
        {
            try { return (created, image, IsEligibleProcess(BridgeTokenInspector.FromToken(token), self, image)); }
            catch (InvalidOperationException) { return (created, image, false); }
        }
    }

    private delegate bool EnumWindow(nint window, nint state);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindow callback, nint state);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint window, out uint affinity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder title, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int capacity);
    [DllImport("user32.dll")] private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(nint handle, int index, StringBuilder info, uint bytes, out uint needed);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, uint attribute, out int value, int bytes);
    [DllImport("kernel32.dll")] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, StringBuilder path, ref int size);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
}
