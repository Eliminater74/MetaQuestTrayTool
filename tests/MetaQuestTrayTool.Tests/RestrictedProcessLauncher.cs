using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MetaQuestTrayTool.Tests;

/// <summary>The kind of reduced token the probe process gets.</summary>
internal enum ProbeToken
{
    /// <summary>Administrators deny-only, all privileges but traverse removed, Medium integrity — a UAC-filtered desktop token.</summary>
    FilteredMedium,

    /// <summary>The same, at Low integrity — a sandboxed process.</summary>
    LowIntegrity,

    /// <summary>Filtered Medium plus write-restricting SIDs — a restricted (sandbox-style) token.</summary>
    WriteRestricted
}

/// <summary>
/// Starts a process with a restricted version of this test process's own token (CreateRestrictedToken, then
/// CreateProcessAsUser, as Windows documents for starting lower-integrity processes). No UAC prompt, no other
/// account, no privilege beyond what the test process already has; the child is always less privileged.
/// </summary>
internal static class RestrictedProcessLauncher
{
    public static (int ExitCode, string Output) Run(ProbeToken shape, string executable, string arguments, TimeSpan timeout)
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenDuplicate | TokenQuery | TokenAssignPrimary | TokenAdjustDefault, out var own))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenProcessToken");
        }

        var pins = new List<GCHandle>();
        IntPtr Pin(SecurityIdentifier sid)
        {
            var bytes = new byte[sid.BinaryLength];
            sid.GetBinaryForm(bytes, 0);
            var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            pins.Add(handle);
            return handle.AddrOfPinnedObject();
        }

        try
        {
            var disable = new[] { new SidAndAttributes { Sid = Pin(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)) } };
            var user = WindowsIdentity.GetCurrent().User!;
            // The logon SID is needed for write access to the window station and desktop, without which user32 cannot
            // initialize in the child (STATUS_DLL_INIT_FAILED).
            var restrict = shape == ProbeToken.WriteRestricted
                ? new[]
                {
                    new SidAndAttributes { Sid = Pin(user) },
                    new SidAndAttributes { Sid = Pin(new SecurityIdentifier(WellKnownSidType.WorldSid, null)) },
                    new SidAndAttributes { Sid = Pin(LogonSid(own)) }
                }
                : null;
            var flags = DisableMaxPrivilege | (shape == ProbeToken.WriteRestricted ? WriteRestricted : 0);
            if (!CreateRestrictedToken(own, flags, disable.Length, disable, 0, IntPtr.Zero, restrict?.Length ?? 0, restrict, out var reduced))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateRestrictedToken");
            }

            using (reduced)
            {
                var label = new TokenMandatoryLabel
                {
                    Label = new SidAndAttributes
                    {
                        Sid = Pin(new SecurityIdentifier(shape == ProbeToken.LowIntegrity ? "S-1-16-4096" : "S-1-16-8192")),
                        Attributes = SeGroupIntegrity
                    }
                };
                var labelSize = Marshal.SizeOf<TokenMandatoryLabel>();
                var labelBuffer = Marshal.AllocHGlobal(labelSize);
                try
                {
                    Marshal.StructureToPtr(label, labelBuffer, false);
                    if (!SetTokenInformation(reduced, TokenIntegrityLevel, labelBuffer, labelSize + GetLengthSid(label.Label.Sid)))
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "SetTokenInformation(TokenIntegrityLevel)");
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(labelBuffer);
                }

                return Start(reduced, executable, arguments, timeout);
            }
        }
        finally
        {
            own.Dispose();
            foreach (var pin in pins)
            {
                pin.Free();
            }
        }
    }

    /// <summary>The token's logon SID (the group with SE_GROUP_LOGON_ID).</summary>
    private static SecurityIdentifier LogonSid(SafeAccessTokenHandle token)
    {
        _ = GetTokenInformation(token, 2, IntPtr.Zero, 0, out var length);
        var buffer = Marshal.AllocHGlobal(length);
        try
        {
            if (!GetTokenInformation(token, 2, buffer, length, out _))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GetTokenInformation(TokenGroups)");
            }

            var count = Marshal.ReadInt32(buffer);
            for (var i = 0; i < count; i++)
            {
                var entry = buffer + IntPtr.Size + (i * IntPtr.Size * 2);
                var attributes = (uint)Marshal.ReadInt32(entry + IntPtr.Size);
                if ((attributes & 0xC0000000) == 0xC0000000)
                {
                    return new SecurityIdentifier(Marshal.ReadIntPtr(entry));
                }
            }

            throw new InvalidOperationException("The token has no logon SID.");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass, IntPtr information, int length, out int returnLength);

    private static (int ExitCode, string Output) Start(SafeAccessTokenHandle token, string executable, string arguments, TimeSpan timeout)
    {
        var inherit = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), InheritHandle = 1 };
        if (!CreatePipe(out var read, out var write, ref inherit, 0))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreatePipe");
        }

        using (read)
        {
            SetHandleInformation(read, HandleFlagInherit, 0);
            var startup = new StartupInfo
            {
                Cb = Marshal.SizeOf<StartupInfo>(),
                Flags = StartfUseStdHandles,
                StdOutput = write.DangerousGetHandle(),
                StdError = write.DangerousGetHandle()
            };
            var commandLine = new StringBuilder($"\"{executable}\" {arguments}");
            ProcessInformation process;
            using (write)
            {
                if (!CreateProcessAsUser(token, null, commandLine, IntPtr.Zero, IntPtr.Zero, true, CreateNoWindow, IntPtr.Zero,
                        Path.GetDirectoryName(executable), ref startup, out process))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcessAsUser");
                }
            }

            try
            {
                using var stream = new FileStream(read, FileAccess.Read);
                var reading = Task.Run(() => new StreamReader(stream, Encoding.UTF8).ReadToEnd());
                var exited = WaitForSingleObject(process.Process, (uint)timeout.TotalMilliseconds) == 0;
                if (!exited)
                {
                    TerminateProcess(process.Process, 1);
                }

                GetExitCodeProcess(process.Process, out var code);
                var output = reading.Wait(TimeSpan.FromSeconds(10)) ? reading.Result : string.Empty;
                return (exited ? (int)code : -1, output);
            }
            finally
            {
                CloseHandle(process.Process);
                CloseHandle(process.Thread);
            }
        }
    }

    private const uint TokenDuplicate = 0x0002;
    private const uint TokenQuery = 0x0008;
    private const uint TokenAssignPrimary = 0x0001;
    private const uint TokenAdjustDefault = 0x0080;
    private const uint DisableMaxPrivilege = 0x1;
    private const uint WriteRestricted = 0x8;
    private const uint SeGroupIntegrity = 0x20;
    private const int TokenIntegrityLevel = 25;
    private const uint HandleFlagInherit = 0x1;
    private const int StartfUseStdHandles = 0x100;
    private const uint CreateNoWindow = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes
    {
        public IntPtr Sid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenMandatoryLabel
    {
        public SidAndAttributes Label;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr Descriptor;
        public int InheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Cb;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X;
        public int Y;
        public int XSize;
        public int YSize;
        public int XCountChars;
        public int YCountChars;
        public int FillAttribute;
        public int Flags;
        public short ShowWindow;
        public short Reserved2;
        public IntPtr Reserved2Pointer;
        public IntPtr StdInput;
        public IntPtr StdOutput;
        public IntPtr StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CreateRestrictedToken(SafeAccessTokenHandle existing, uint flags, int disableCount, SidAndAttributes[] sidsToDisable,
        int deleteCount, IntPtr privilegesToDelete, int restrictedCount, SidAndAttributes[]? sidsToRestrict, out SafeAccessTokenHandle newToken);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetTokenInformation(SafeAccessTokenHandle token, int informationClass, IntPtr information, int length);

    [DllImport("advapi32.dll")]
    private static extern int GetLengthSid(IntPtr sid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, ref SecurityAttributes attributes, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateProcessAsUserW")]
    private static extern bool CreateProcessAsUser(SafeAccessTokenHandle token, string? application, StringBuilder commandLine, IntPtr processAttributes,
        IntPtr threadAttributes, bool inheritHandles, uint creationFlags, IntPtr environment, string? currentDirectory, ref StartupInfo startup, out ProcessInformation process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
