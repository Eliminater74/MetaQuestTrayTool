using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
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
        IntPtr PinBytes(byte[] bytes)
        {
            var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            pins.Add(handle);
            return handle.AddrOfPinnedObject();
        }

        IntPtr Pin(SecurityIdentifier sid)
        {
            var bytes = new byte[sid.BinaryLength];
            sid.GetBinaryForm(bytes, 0);
            return PinBytes(bytes);
        }

        try
        {
            var disable = new[] { new SidAndAttributes { Sid = Pin(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)) } };
            var user = WindowsIdentity.GetCurrent().User!;
            var logon = LogonSid(own);
            // The logon SID is needed for write access to the window station and desktop, without which user32 cannot
            // initialize in the child (STATUS_DLL_INIT_FAILED).
            var restrict = shape == ProbeToken.WriteRestricted
                ? new[]
                {
                    new SidAndAttributes { Sid = Pin(user) },
                    new SidAndAttributes { Sid = Pin(new SecurityIdentifier(WellKnownSidType.WorldSid, null)) },
                    new SidAndAttributes { Sid = Pin(logon) }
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

                // An elevated parent's token has Administrators as owner and a default DACL of Administrators and SYSTEM.
                // With Administrators deny-only the child could not own or open the objects it creates itself, and fails
                // to initialize (STATUS_DLL_INIT_FAILED). Give it the owner and default DACL of a UAC-filtered token.
                SetPointer(reduced, TokenOwner, Pin(user), "TokenOwner");
                var dacl = new RawAcl(GenericAcl.AclRevision, 3);
                dacl.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, GenericAll, user, false, null));
                dacl.InsertAce(1, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, GenericAll, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), false, null));
                dacl.InsertAce(2, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, GenericReadExecute, logon, false, null));
                var daclBytes = new byte[dacl.BinaryLength];
                dacl.GetBinaryForm(daclBytes, 0);
                SetPointer(reduced, TokenDefaultDacl, PinBytes(daclBytes), "TokenDefaultDacl");

                var result = Start(reduced, executable, arguments, timeout);
                if (result.ExitCode == StatusDllInitFailed)
                {
                    throw new InvalidOperationException(
                        $"The {shape} probe could not initialize (STATUS_DLL_INIT_FAILED). Parent: {Describe(own)}. {DescribeDesktop()}");
                }

                return result;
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

    /// <summary>Sets a token information class whose structure is a single pointer (TOKEN_OWNER, TOKEN_DEFAULT_DACL).</summary>
    private static void SetPointer(SafeAccessTokenHandle token, int informationClass, IntPtr value, string name)
    {
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, value);
            if (!SetTokenInformation(token, informationClass, buffer, IntPtr.Size))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"SetTokenInformation({name})");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Owner and default DACL of a token, for the failure message only.</summary>
    private static string Describe(SafeAccessTokenHandle token)
    {
        try
        {
            var owner = ReadPointerClass(token, TokenOwner, p => new SecurityIdentifier(p).Value);
            var dacl = ReadPointerClass(token, TokenDefaultDacl, p =>
            {
                var bytes = new byte[(ushort)Marshal.ReadInt16(p, 2)];
                Marshal.Copy(p, bytes, 0, bytes.Length);
                return new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent, null, null, null, new RawAcl(bytes, 0))
                    .GetSddlForm(AccessControlSections.Access);
            });
            return $"owner {owner}, default DACL {dacl}";
        }
        catch (Exception ex) when (ex is Win32Exception or ArgumentException)
        {
            return "token unreadable: " + ex.Message;
        }
    }

    private static string ReadPointerClass(SafeAccessTokenHandle token, int informationClass, Func<IntPtr, string> read)
    {
        _ = GetTokenInformation(token, informationClass, IntPtr.Zero, 0, out var length);
        var buffer = Marshal.AllocHGlobal(Math.Max(length, IntPtr.Size));
        try
        {
            if (!GetTokenInformation(token, informationClass, buffer, length, out _))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            var value = Marshal.ReadIntPtr(buffer);
            return value == IntPtr.Zero ? "(none)" : read(value);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>The window station and desktop the child inherits, with their security, for the failure message only.</summary>
    private static string DescribeDesktop()
    {
        var parts = new List<string> { "session " + System.Diagnostics.Process.GetCurrentProcess().SessionId };
        foreach (var (label, handle) in new[] { ("window station", GetProcessWindowStation()), ("desktop", GetThreadDesktop(GetCurrentThreadId())) })
        {
            if (handle == IntPtr.Zero)
            {
                parts.Add(label + " unknown");
                continue;
            }

            var name = new StringBuilder(256);
            _ = GetUserObjectInformation(handle, UoiName, name, name.Capacity * 2, out _);
            uint requested = 0x1 | 0x4 | 0x10; // owner, DACL, label
            _ = GetUserObjectSecurity(handle, ref requested, null, 0, out var needed);
            var descriptor = new byte[Math.Max(needed, 1)];
            var sddl = GetUserObjectSecurity(handle, ref requested, descriptor, (uint)descriptor.Length, out _)
                ? new RawSecurityDescriptor(descriptor, 0).GetSddlForm(AccessControlSections.All)
                : "unreadable (Win32 " + Marshal.GetLastWin32Error() + ")";
            parts.Add($"{label} {name}: {sddl}");
        }

        return string.Join("; ", parts);
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass, IntPtr information, int length, out int returnLength);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetProcessWindowStation();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetThreadDesktop(uint threadId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "GetUserObjectInformationW")]
    private static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder info, int length, out int needed);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetUserObjectSecurity(IntPtr handle, ref uint requested, byte[]? descriptor, uint length, out uint needed);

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
    private const int TokenOwner = 4;
    private const int TokenDefaultDacl = 6;
    private const int GenericAll = 0x10000000;
    private const int GenericReadExecute = unchecked((int)0xA0000000);
    private const int StatusDllInitFailed = unchecked((int)0xC0000142);
    private const int UoiName = 2;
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
