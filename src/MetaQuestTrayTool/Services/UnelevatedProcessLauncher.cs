using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// Start a process at the logged-on user's integrity when the tray is elevated.
/// SteamVR is fine as Administrator when <b>Steam itself</b> is also elevated; mixed
/// High-IL vrstartup next to a normal Steam client is what produces a broken session.
/// </summary>
public static class UnelevatedProcessLauncher
{
    public static bool IsCurrentProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>
    /// True when we should drop to the shell's medium token so the child matches
    /// the user's Steam (or starts Steam as the user). False when the tray is already
    /// not elevated, or when <paramref name="peerProcessName"/> is also elevated.
    /// </summary>
    public static bool ShouldDropElevationToMatch(string? peerProcessName)
    {
        if (!IsCurrentProcessElevated())
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(peerProcessName))
        {
            return true;
        }

        return !TryIsNamedProcessElevated(peerProcessName, out var peerElevated) || !peerElevated;
    }

    public static bool TryStart(
        string fileName,
        string? arguments,
        string? workingDirectory,
        bool dropElevation,
        out string detail) =>
        TryStart(fileName, arguments, workingDirectory, dropElevation, hideWindow: false, allowExplorerFallback: true, out detail);

    /// <summary>Starts a validated executable in the current Windows user's unelevated context.</summary>
    internal static bool TryStartStrictlyUnelevated(string fileName, string arguments, string workingDirectory, out string detail)
    {
        using var current = Process.GetCurrentProcess();
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is not { } user || !TryIsProcessElevated(current, out var elevated, user))
        {
            detail = "Could not verify the tray's Windows token.";
            return false;
        }

        return elevated
            ? TryStartWithShellToken(fileName, arguments, workingDirectory, hideWindow: false, out detail, requiredUser: user)
            : TryStartDirect(fileName, arguments, workingDirectory, out detail, useShellExecute: false);
    }

    internal static bool IsVerifiedUnelevated(Process process, SecurityIdentifier user) =>
        TryIsProcessElevated(process, out var elevated, user) && !elevated;

    /// <summary>
    /// SEC-013: start this app again on the shell's (unelevated) token, with a normal window state and its arguments.
    /// Never via explorer.exe, which cannot pass arguments and would start a plain second copy.
    /// </summary>
    public static bool TryRestartSelfUnelevated(
        string fileName,
        string arguments,
        string workingDirectory,
        out string detail) =>
        TryStart(fileName, arguments, workingDirectory, dropElevation: true, hideWindow: false, allowExplorerFallback: false, out detail);

    /// <summary>
    /// Drop to the shell token only — never via explorer.exe (that would start a second
    /// GUI copy of this app if used to launch our own exe).
    /// </summary>
    public static bool TryStartHiddenUnelevated(
        string fileName,
        string? arguments,
        string? workingDirectory,
        out string detail) =>
        TryStart(fileName, arguments, workingDirectory, dropElevation: true, hideWindow: true, allowExplorerFallback: false, out detail);

    /// <summary>
    /// Starts a hidden process on the Explorer shell token with an inheritable standard-input handle.
    /// Used so an elevated tray can hand a pipe token to a medium-integrity companion without putting it on the command line.
    /// </summary>
    public static bool TryStartHiddenWithStandardInput(
        string fileName,
        string? workingDirectory,
        SafeHandle standardInput,
        out int processId,
        out string detail,
        bool hideWindow = true)
    {
        processId = 0;
        ArgumentNullException.ThrowIfNull(standardInput);
        if (standardInput.IsInvalid)
        {
            detail = "standard input handle is invalid";
            return false;
        }

        var shell = GetShellWindow();
        if (shell == IntPtr.Zero)
        {
            detail = "no Explorer shell window";
            return false;
        }

        _ = GetWindowThreadProcessId(shell, out var pid);
        if (pid == 0)
        {
            detail = "could not resolve Explorer pid";
            return false;
        }

        var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero)
        {
            detail = Win32("OpenProcess(Explorer)");
            return false;
        }

        try
        {
            if (!OpenProcessToken(process, TokenDuplicate, out var token))
            {
                detail = Win32("OpenProcessToken(Explorer)");
                return false;
            }

            try
            {
                if (!DuplicateTokenEx(
                        token,
                        TokenAssignPrimary | TokenDuplicate | TokenQuery | TokenAdjustDefault | TokenAdjustSessionId,
                        IntPtr.Zero,
                        SecurityImpersonation,
                        TokenPrimary,
                        out var primary))
                {
                    detail = Win32("DuplicateTokenEx");
                    return false;
                }

                try
                {
                    var inherit = new SecurityAttributes
                    {
                        nLength = Marshal.SizeOf<SecurityAttributes>(),
                        bInheritHandle = 1
                    };
                    var nullWrite = CreateFileW("NUL", GenericWrite, FileShareWrite, ref inherit, OpenExisting, 0, IntPtr.Zero);
                    if (nullWrite == InvalidHandle)
                    {
                        detail = Win32("CreateFile(NUL)");
                        return false;
                    }

                    try
                    {
                        var command = new StringBuilder();
                        command.Append(Quote(fileName));
                        var startup = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
                        startup.dwFlags = StartfUseStdHandles | (hideWindow ? StartfUseShowWindow : 0);
                        startup.wShowWindow = SwHide;
                        startup.hStdInput = standardInput.DangerousGetHandle();
                        startup.hStdOutput = nullWrite;
                        startup.hStdError = nullWrite;
                        if (!CreateProcessWithTokenW(
                                primary,
                                LogonWithProfile,
                                fileName.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase) ? null : fileName,
                                command,
                                CreateUnicodeEnvironment | CreateNoWindow,
                                IntPtr.Zero,
                                string.IsNullOrWhiteSpace(workingDirectory) ? null : workingDirectory,
                                ref startup,
                                out var info))
                        {
                            detail = Win32("CreateProcessWithTokenW");
                            return false;
                        }

                        processId = info.dwProcessId;
                        CloseHandle(info.hThread);
                        CloseHandle(info.hProcess);
                        detail = "started via Explorer token (unelevated, inherited stdin)";
                        return true;
                    }
                    finally
                    {
                        CloseHandle(nullWrite);
                    }
                }
                finally
                {
                    CloseHandle(primary);
                }
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static bool TryStart(
        string fileName,
        string? arguments,
        string? workingDirectory,
        bool dropElevation,
        bool hideWindow,
        bool allowExplorerFallback,
        out string detail)
    {
        if (!dropElevation)
        {
            return TryStartDirect(fileName, arguments, workingDirectory, out detail);
        }

        if (TryStartWithShellToken(fileName, arguments, workingDirectory, hideWindow, out detail))
        {
            return true;
        }

        if (!allowExplorerFallback)
        {
            detail = "unelevated launch failed (" + detail + ")";
            return false;
        }

        var tokenError = detail;
        if (TryStartViaExplorer(fileName, arguments, out detail))
        {
            detail += $" (explorer fallback; token: {tokenError})";
            return true;
        }

        detail = $"unelevated launch failed ({tokenError}); explorer: {detail}";
        return false;
    }

    public static bool TryStartUri(string uri, bool dropElevation, out string detail)
    {
        if (!dropElevation)
        {
            return TryStartDirect(uri, arguments: null, workingDirectory: null, out detail);
        }

        var explorer = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "explorer.exe");
        if (TryStartWithShellToken(
                explorer,
                BuildUriLaunchArguments(uri),
                workingDirectory: null,
                hideWindow: true,
                out detail))
        {
            return true;
        }

        var tokenError = detail;
        if (TryStartViaExplorer(uri, arguments: null, out detail))
        {
            detail += $" (explorer fallback; token: {tokenError})";
            return true;
        }

        detail = $"unelevated URI launch failed ({tokenError}); explorer: {detail}";
        return false;
    }

    internal static string BuildUriLaunchArguments(string uri) => Quote(uri);

    /// <summary>
    /// True when a process with this name exists and its token is elevated.
    /// False if it is not running, or the token could not be read.
    /// </summary>
    public static bool TryGetNamedProcessElevated(string processName, out bool elevated) =>
        TryIsNamedProcessElevated(processName, out elevated);

    private static bool TryIsNamedProcessElevated(string processName, out bool elevated)
    {
        elevated = false;
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(processName);
        }
        catch
        {
            return false;
        }

        try
        {
            foreach (var process in processes)
            {
                if (TryIsProcessElevated(process, out elevated))
                {
                    return true;
                }
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return false;
    }

    private static bool TryIsProcessElevated(Process process, out bool elevated, SecurityIdentifier? requiredUser = null)
    {
        elevated = false;
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)process.Id);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (!OpenProcessToken(handle, TokenQuery, out var token))
            {
                return false;
            }

            try
            {
                return (requiredUser is null || IsTokenForUser(token, requiredUser)) && TryReadElevation(token, out elevated);
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool IsTokenForUser(IntPtr token, SecurityIdentifier requiredUser)
    {
        using var identity = new WindowsIdentity(token);
        return identity.User is { } user && requiredUser.Equals(user);
    }

    private static bool TryReadElevation(IntPtr token, out bool elevated)
    {
        var elevation = new TokenElevation();
        var verified = GetTokenInformation(token, TokenElevationType, ref elevation, Marshal.SizeOf<TokenElevation>(), out _);
        elevated = elevation.TokenIsElevated != 0;
        return verified;
    }

    private static bool TryStartDirect(
        string fileName,
        string? arguments,
        string? workingDirectory,
        out string detail,
        bool useShellExecute = true)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments ?? string.Empty,
                WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory)
                    ? Environment.CurrentDirectory
                    : workingDirectory,
                UseShellExecute = useShellExecute
            });
            detail = !useShellExecute && process is null ? "No child process was created." : "started";
            return useShellExecute || process is not null;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return false;
        }
    }

    private static bool TryStartViaExplorer(string fileOrUri, string? arguments, out string detail)
    {
        try
        {
            var explorer = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "explorer.exe");
            var target = string.IsNullOrWhiteSpace(arguments)
                ? Quote(fileOrUri)
                : $"{Quote(fileOrUri)} {arguments}";
            Process.Start(new ProcessStartInfo
            {
                FileName = explorer,
                Arguments = target,
                UseShellExecute = false
            });
            detail = "started via explorer";
            return true;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return false;
        }
    }

    private static bool TryStartWithShellToken(
        string fileName,
        string? arguments,
        string? workingDirectory,
        bool hideWindow,
        out string detail,
        SecurityIdentifier? requiredUser = null)
    {
        var shell = GetShellWindow();
        if (shell == IntPtr.Zero)
        {
            detail = "no Explorer shell window";
            return false;
        }

        _ = GetWindowThreadProcessId(shell, out var pid);
        if (pid == 0)
        {
            detail = "could not resolve Explorer pid";
            return false;
        }

        var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero)
        {
            detail = Win32("OpenProcess(Explorer)");
            return false;
        }

        try
        {
            if (!OpenProcessToken(process, TokenDuplicate | (requiredUser is null ? 0 : TokenQuery), out var token))
            {
                detail = Win32("OpenProcessToken(Explorer)");
                return false;
            }

            try
            {
                if (requiredUser is not null && (!IsTokenForUser(token, requiredUser)
                    || !TryReadElevation(token, out var elevated) || elevated))
                {
                    detail = "The Explorer shell has no verified unelevated token for the current user.";
                    return false;
                }

                if (!DuplicateTokenEx(
                        token,
                        TokenAssignPrimary | TokenDuplicate | TokenQuery | TokenAdjustDefault | TokenAdjustSessionId,
                        IntPtr.Zero,
                        SecurityImpersonation,
                        TokenPrimary,
                        out var primary))
                {
                    detail = Win32("DuplicateTokenEx");
                    return false;
                }

                try
                {
                    var command = new StringBuilder();
                    command.Append(Quote(fileName));
                    if (!string.IsNullOrWhiteSpace(arguments))
                    {
                        command.Append(' ').Append(arguments);
                    }

                    var startup = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
                    var creationFlags = CreateUnicodeEnvironment;
                    if (hideWindow)
                    {
                        startup.dwFlags = StartfUseShowWindow;
                        startup.wShowWindow = SwHide;
                        creationFlags |= CreateNoWindow;
                    }

                    try
                    {
                        if (!CreateProcessWithTokenW(
                                primary,
                                LogonWithProfile,
                                fileName.EndsWith("cmd.exe", StringComparison.OrdinalIgnoreCase) ? null : fileName,
                                command,
                                creationFlags,
                                IntPtr.Zero,
                                string.IsNullOrWhiteSpace(workingDirectory) ? null : workingDirectory,
                                ref startup,
                                out var info))
                        {
                            detail = Win32("CreateProcessWithTokenW");
                            return false;
                        }

                        CloseHandle(info.hThread);
                        CloseHandle(info.hProcess);
                    }
                    catch (Exception ex)
                    {
                        detail = "CreateProcessWithTokenW threw: " + ex.Message;
                        return false;
                    }
                    detail = "started via Explorer token (unelevated)";
                    return true;
                }
                finally
                {
                    CloseHandle(primary);
                }
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static string Quote(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            trimmed = trimmed[1..^1];
        }

        return "\"" + trimmed.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    private static string Win32(string op) =>
        $"{op}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}";

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const uint TokenDuplicate = 0x0002;
    private const uint TokenAssignPrimary = 0x0001;
    private const uint TokenAdjustDefault = 0x0080;
    private const uint TokenAdjustSessionId = 0x0100;
    private const int TokenElevationType = 20;
    private const int SecurityImpersonation = 2;
    private const int TokenPrimary = 1;
    private const uint LogonWithProfile = 1;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint CreateNoWindow = 0x08000000;
    private const int StartfUseShowWindow = 0x00000001;
    private const int StartfUseStdHandles = 0x00000100;
    private const short SwHide = 0;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private static readonly IntPtr InvalidHandle = new(-1);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        ref SecurityAttributes securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public int bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenElevation
    {
        public int TokenIsElevated;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public IntPtr lpReserved;
        public IntPtr lpDesktop;
        public IntPtr lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(
        IntPtr existingToken,
        uint desiredAccess,
        IntPtr tokenAttributes,
        int impersonationLevel,
        int tokenType,
        out IntPtr newToken);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        ref TokenElevation tokenInformation,
        int tokenInformationLength,
        out int returnLength);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessWithTokenW(
        IntPtr token,
        uint logonFlags,
        string? applicationName,
        StringBuilder commandLine,
        uint creationFlags,
        IntPtr environment,
        string? currentDirectory,
        ref StartupInfo startupInfo,
        out ProcessInformation processInformation);
}
