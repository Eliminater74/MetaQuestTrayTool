using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MetaQuestTrayTool.Services.Recovery;

internal sealed record DllFingerprint(string Sha256, int SignatureStatus);

internal static class RecoveryFiles
{
    internal const int LogTailLimit = 512 * 1024;
    internal const int LogHeadLimit = 128 * 1024;
    internal const long ArtifactLimit = 64 * 1024 * 1024;

    internal static string LocalPath(string path)
    {
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\'
            || path.AsSpan(2).Contains(':') || path.Contains('/'))
            throw new InvalidDataException("Recovery requires an absolute local path.");

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!string.Equals(full, Path.TrimEndingDirectorySeparator(path), StringComparison.OrdinalIgnoreCase)
            || full[3..].Split('\\').Any(part => part.EndsWith('.') || part.EndsWith(' '))
            || new DriveInfo(full[..3]).DriveType != DriveType.Fixed)
            throw new InvalidDataException("Recovery requires a canonical path on a fixed drive.");
        return full;
    }

    internal static DirectoryPins PinDirectory(string path, bool create = false) => new(LocalPath(path), create);

    internal static FileStream OpenGate(string path, bool create)
    {
        var handle = Open(LocalPath(path), access: 0x80000000, FileShare.None, flags: 0x00200000,
            mode: create ? FileMode.OpenOrCreate : FileMode.Open);
        try
        {
            ValidateHandle(handle, isDirectory: false);
            return new FileStream(handle, FileAccess.Read);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static FileStream OpenRead(string path, bool growing = false)
    {
        path = LocalPath(path);
        using var parent = PinDirectory(Path.GetDirectoryName(path)!);
        var share = growing ? FileShare.ReadWrite : FileShare.Read;
        var handle = Open(path, access: 0x80000000, share, flags: 0x40200000);
        try
        {
            ValidateHandle(handle, isDirectory: false);
            return new FileStream(handle, FileAccess.Read, 16384, isAsync: true);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static async Task<string> ReadLogTailAsync(string path, CancellationToken token) =>
        (await ReadLogAsync(path, token).ConfigureAwait(false)).Tail;

    internal static async Task<(string Header, string Tail, bool Split)> ReadLogAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await using var stream = OpenRead(path, growing: true);
        var header = new byte[LogHeadLimit];
        var headerLength = await stream.ReadAtLeastAsync(header, header.Length, false, token);
        var encoding = headerLength >= 2 && header[0] == 0xff && header[1] == 0xfe ? Encoding.Unicode
            : headerLength >= 2 && header[0] == 0xfe && header[1] == 0xff ? Encoding.BigEndianUnicode : Encoding.UTF8;
        var length = stream.Length;
        var start = length <= LogHeadLimit + LogTailLimit ? 0 : length - LogTailLimit;
        if (encoding != Encoding.UTF8)
            start -= start % 2;
        stream.Position = start;
        var bytes = new byte[(int)(length - start)];
        var read = 0;
        while (read < bytes.Length)
        {
            var count = await stream.ReadAsync(bytes.AsMemory(read), token);
            if (count == 0)
                break;
            read += count;
        }

        var text = encoding.GetString(bytes, 0, read);
        var prefix = encoding.GetString(header, 0, headerLength).TrimStart('\uFEFF');
        if (start == 0)
            return (prefix, text.TrimStart('\uFEFF'), false);
        var newline = text.IndexOf('\n');
        var endOfPrefix = prefix.LastIndexOf('\n');
        return (endOfPrefix < 0 ? string.Empty : prefix[..endOfPrefix],
            newline < 0 ? string.Empty : text[(newline + 1)..], true);
    }

    internal static async Task<DllFingerprint> InspectDllAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var parent = PinDirectory(Path.GetDirectoryName(path)!);
        await using var stream = OpenRead(path);
        var hash = await HashAsync(stream, token);
        token.ThrowIfCancellationRequested();
        var status = VerifyAuthenticode(path, stream.SafeFileHandle);
        token.ThrowIfCancellationRequested();
        return new(hash, status);
    }

    internal static bool IsSha256(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);

    internal static async Task<string> HashAsync(FileStream stream, CancellationToken token)
    {
        if (stream.Length > ArtifactLimit)
            throw new InvalidDataException("The artifact exceeds the Recovery Center size limit.");
        stream.Position = 0;
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
    }

    internal static bool HashEquals(string? left, string? right) =>
        IsSha256(left) && IsSha256(right) && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    internal static bool IsMissing(Exception ex) => ex is Win32Exception { NativeErrorCode: 2 or 3 }
        or FileNotFoundException or DirectoryNotFoundException;

    internal static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or Win32Exception
        or InvalidDataException or ArgumentException or NotSupportedException or System.Security.SecurityException;

    internal static int Win32Code(Exception ex) => ex is Win32Exception native ? native.NativeErrorCode : ex.HResult & 0xffff;

    internal sealed class DirectoryPins : IDisposable
    {
        private readonly List<SafeFileHandle> _handles = [];

        internal DirectoryPins(string path, bool create)
        {
            try
            {
                var component = Path.GetPathRoot(path)!;
                foreach (var segment in path[component.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
                {
                    component = Path.Combine(component, segment);
                    if (create && !Directory.Exists(component))
                        Directory.CreateDirectory(component);
                    var handle = Open(component, access: 0x80, FileShare.ReadWrite, flags: 0x02200000);
                    _handles.Add(handle);
                    ValidateHandle(handle, isDirectory: true);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            foreach (var handle in _handles.AsEnumerable().Reverse())
                handle.Dispose();
            _handles.Clear();
        }
    }

    private static SafeFileHandle Open(string path, uint access, FileShare share, uint flags, FileMode mode = FileMode.Open)
    {
        var handle = CreateFileW(path, access, share, IntPtr.Zero, mode, flags, IntPtr.Zero);
        if (!handle.IsInvalid)
            return handle;
        var error = Marshal.GetLastWin32Error();
        handle.Dispose();
        throw new Win32Exception(error);
    }

    private static void ValidateHandle(SafeFileHandle handle, bool isDirectory)
    {
        if (!GetFileInformationByHandle(handle, out var info))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var attributes = (FileAttributes)info.Attributes;
        if (attributes.HasFlag(FileAttributes.ReparsePoint)
            || attributes.HasFlag(FileAttributes.Directory) != isDirectory
            || (!isDirectory && info.NumberOfLinks != 1))
            throw new InvalidDataException("Recovery refuses redirected paths, linked files and unexpected file types.");
    }

    private static int VerifyAuthenticode(string path, SafeFileHandle handle)
    {
        var file = new WinTrustFile
        {
            Size = (uint)Marshal.SizeOf<WinTrustFile>(),
            Path = path,
            File = handle.DangerousGetHandle()
        };
        var data = new WinTrustData
        {
            Size = (uint)Marshal.SizeOf<WinTrustData>(),
            UiChoice = 2,                       // WTD_UI_NONE
            RevocationChecks = 1,               // WTD_REVOKE_WHOLECHAIN
            UnionChoice = 1,                    // WTD_CHOICE_FILE
            StateAction = 1,                    // WTD_STATEACTION_VERIFY
            ProviderFlags = 0x1000 | 0x80 | 0x2000 // Cache-only chain checks, excluding root, with weak digest rejection.
        };
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        data.File = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFile>());
        try
        {
            Marshal.StructureToPtr(file, data.File, false);
            try { return WinVerifyTrust(new IntPtr(-1), in action, ref data); }
            finally
            {
                data.StateAction = 2;           // WTD_STATEACTION_CLOSE
                WinVerifyTrust(new IntPtr(-1), in action, ref data);
                Marshal.DestroyStructure<WinTrustFile>(data.File);
                GC.KeepAlive(handle);
            }
        }
        finally { Marshal.FreeHGlobal(data.File); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFile
    {
        public uint Size;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        public IntPtr File;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint Size;
        public IntPtr PolicyCallbackData, SipClientData;
        public uint UiChoice, RevocationChecks, UnionChoice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr StateData, UrlReference;
        public uint ProviderFlags, UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WinVerifyTrust(IntPtr hwnd, in Guid action, ref WinTrustData data);
}
