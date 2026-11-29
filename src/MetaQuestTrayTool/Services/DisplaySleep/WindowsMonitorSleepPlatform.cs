using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace MetaQuestTrayTool.Services.DisplaySleep;

/// <summary>
/// Windows implementation of <see cref="IMonitorSleepPlatform"/>, owned by the UI thread.
/// <list type="bullet">
/// <item>Power-off: <c>WM_SYSCOMMAND</c> / <c>SC_MONITORPOWER</c> (2) posted to this tray's own hidden window, which the
/// default window procedure carries out. Posted, not broadcast and not sent, so it cannot block. Windows applies it to
/// the console display as a whole (all monitors together); it is not a per-monitor control.</item>
/// <item>Display state: <c>RegisterPowerSettingNotification(GUID_CONSOLE_DISPLAY_STATE)</c> reports off / on / dimmed.
/// This is what "observed" means in the logs; a posted request alone is never reported as done.</item>
/// <item>Wake: one non-continuous <c>SetThreadExecutionState(ES_DISPLAY_REQUIRED)</c> (resets the display idle timer)
/// plus <c>SC_MONITORPOWER</c> (-1). No keyboard or mouse input is injected.</item>
/// <item>Idle time: <c>GetLastInputInfo</c> (no hooks, no keystrokes). It counts any input to the session, including
/// input injected by other programs (for example a VR desktop overlay), so it cannot tell physical input apart.</item>
/// <item>Keep awake: <c>PowerCreateRequest</c> + <c>PowerSetRequest(PowerRequestSystemRequired)</c>, a handle owned by
/// this process (visible in <c>powercfg /requests</c>); Windows drops it automatically if the process ends.</item>
/// <item>Lock / unlock: <c>WTSRegisterSessionNotification</c> (this session only).</item>
/// </list>
/// None of these need administrator rights, change power plans or display settings, or persist after exit.
/// </summary>
internal sealed class WindowsMonitorSleepPlatform : IMonitorSleepPlatform, IDisposable
{
    private const int WmSysCommand = 0x0112;
    private const int ScMonitorPower = 0xF170;
    private const int MonitorOff = 2;
    private const int MonitorOn = -1;
    private const int WmPowerBroadcast = 0x0218;
    private const int PbtPowerSettingChange = 0x8013;
    private const int WmWtsSessionChange = 0x02B1;
    private const int WtsSessionLock = 0x7;
    private const int WtsSessionUnlock = 0x8;
    private const int NotifyForThisSession = 0;
    private const int DeviceNotifyWindowHandle = 0;
    private const uint EsDisplayRequired = 0x00000002;
    private const int PowerRequestSystemRequired = 1;
    private const uint PowerRequestContextVersion = 0;
    private const uint PowerRequestContextSimpleString = 0x1;
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    private static Guid _consoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

    private readonly Action<DisplayPowerState> _displayStateChanged;
    private readonly Action<bool> _lockChanged;
    private HwndSource? _window;
    private IntPtr _powerNotification;
    private bool _sessionNotificationRegistered;
    private IntPtr _powerRequest;

    private WindowsMonitorSleepPlatform(Action<DisplayPowerState> displayStateChanged, Action<bool> lockChanged)
    {
        _displayStateChanged = displayStateChanged;
        _lockChanged = lockChanged;
    }

    public bool CanObserveDisplayState => _powerNotification != IntPtr.Zero;

    public bool KeepAwakeHeld => _powerRequest != IntPtr.Zero;

    /// <summary>Creates the hidden window and registrations. Never throws; a partial setup is reported in <paramref name="detail"/>.</summary>
    public static WindowsMonitorSleepPlatform Create(
        Action<DisplayPowerState> displayStateChanged,
        Action<bool> lockChanged,
        out string detail)
    {
        var platform = new WindowsMonitorSleepPlatform(displayStateChanged, lockChanged);
        var notes = new List<string>();
        try
        {
            var parameters = new HwndSourceParameters("Meta Quest Tray Tool display power")
            {
                Width = 0,
                Height = 0,
                WindowStyle = WsPopup,
                ExtendedWindowStyle = WsExToolWindow | WsExNoActivate,
                ParentWindow = IntPtr.Zero
            };
            platform._window = new HwndSource(parameters);
            platform._window.AddHook(platform.WndProc);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ExternalException)
        {
            platform._window = null;
            detail = "could not create the display power window: " + ex.Message;
            return platform;
        }

        var hwnd = platform._window.Handle;
        platform._powerNotification = RegisterPowerSettingNotification(hwnd, ref _consoleDisplayState, DeviceNotifyWindowHandle);
        if (platform._powerNotification == IntPtr.Zero)
        {
            notes.Add($"display-state reports unavailable (error {Marshal.GetLastWin32Error()})");
        }

        platform._sessionNotificationRegistered = WTSRegisterSessionNotification(hwnd, NotifyForThisSession);
        if (!platform._sessionNotificationRegistered)
        {
            notes.Add($"lock/unlock reports unavailable (error {Marshal.GetLastWin32Error()})");
        }

        detail = notes.Count == 0 ? "ready" : string.Join("; ", notes);
        return platform;
    }

    public PlatformResult RequestDisplaysOff()
    {
        if (_window is null)
        {
            return PlatformResult.Fail("the display power window is not available");
        }

        return PostMessage(_window.Handle, WmSysCommand, (IntPtr)ScMonitorPower, (IntPtr)MonitorOff)
            ? PlatformResult.Ok("SC_MONITORPOWER off posted")
            : PlatformResult.Fail($"PostMessage error {Marshal.GetLastWin32Error()}");
    }

    public PlatformResult RequestDisplaysOn()
    {
        var reset = SetThreadExecutionState(EsDisplayRequired) != 0;
        var posted = _window is not null
                     && PostMessage(_window.Handle, WmSysCommand, (IntPtr)ScMonitorPower, (IntPtr)MonitorOn);
        return reset || posted
            ? PlatformResult.Ok($"display idle timer reset={reset}; SC_MONITORPOWER on posted={posted}")
            : PlatformResult.Fail($"SetThreadExecutionState and PostMessage both failed (error {Marshal.GetLastWin32Error()})");
    }

    public TimeSpan? GetUserIdleTime()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
        {
            return null;
        }

        // Both values are 32-bit millisecond tick counts; unsigned subtraction handles wrap-around.
        var idleMs = unchecked((uint)Environment.TickCount - info.Time);
        return TimeSpan.FromMilliseconds(idleMs);
    }

    public PlatformResult AcquireKeepAwake(string reason)
    {
        if (_powerRequest != IntPtr.Zero)
        {
            return PlatformResult.Ok("already held");
        }

        var text = Marshal.StringToHGlobalUni(reason);
        try
        {
            var context = new ReasonContext
            {
                Version = PowerRequestContextVersion,
                Flags = PowerRequestContextSimpleString,
                SimpleReasonString = text
            };
            var handle = PowerCreateRequest(ref context);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                return PlatformResult.Fail($"PowerCreateRequest error {Marshal.GetLastWin32Error()}");
            }

            if (!PowerSetRequest(handle, PowerRequestSystemRequired))
            {
                var error = Marshal.GetLastWin32Error();
                CloseHandle(handle);
                return PlatformResult.Fail($"PowerSetRequest error {error}");
            }

            _powerRequest = handle;
            return PlatformResult.Ok("system-required power request set");
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }

    public void ReleaseKeepAwake()
    {
        var handle = _powerRequest;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        _powerRequest = IntPtr.Zero;
        PowerClearRequest(handle, PowerRequestSystemRequired);
        CloseHandle(handle);
    }

    public void Dispose()
    {
        ReleaseKeepAwake();
        if (_powerNotification != IntPtr.Zero)
        {
            UnregisterPowerSettingNotification(_powerNotification);
            _powerNotification = IntPtr.Zero;
        }

        if (_window is not null)
        {
            if (_sessionNotificationRegistered)
            {
                WTSUnRegisterSessionNotification(_window.Handle);
                _sessionNotificationRegistered = false;
            }

            _window.RemoveHook(WndProc);
            _window.Dispose();
            _window = null;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (message)
        {
            case WmPowerBroadcast when wParam.ToInt64() == PbtPowerSettingChange && lParam != IntPtr.Zero:
                var setting = Marshal.PtrToStructure<PowerBroadcastSettingHeader>(lParam);
                if (setting.PowerSetting == _consoleDisplayState && setting.DataLength >= sizeof(int))
                {
                    var value = Marshal.ReadInt32(lParam, Marshal.SizeOf<PowerBroadcastSettingHeader>());
                    if (value is >= 0 and <= 2)
                    {
                        _displayStateChanged((DisplayPowerState)value);
                    }
                }

                handled = true;
                return new IntPtr(1);

            case WmWtsSessionChange:
                var change = wParam.ToInt64();
                if (change == WtsSessionLock)
                {
                    _lockChanged(true);
                }
                else if (change == WtsSessionUnlock)
                {
                    _lockChanged(false);
                }

                break;
        }

        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerBroadcastSettingHeader
    {
        public Guid PowerSetting;
        public uint DataLength;
    }

    /// <summary>REASON_CONTEXT with the simple-string member of the union, padded to the union's full size.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ReasonContext
    {
        public uint Version;
        public uint Flags;
        public IntPtr SimpleReasonString;
        private IntPtr _reserved1;
        private IntPtr _reserved2;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, int flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr PowerCreateRequest(ref ReasonContext context);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PowerSetRequest(IntPtr powerRequest, int requestType);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PowerClearRequest(IntPtr powerRequest, int requestType);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSRegisterSessionNotification(IntPtr hWnd, int flags);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr hWnd);
}
