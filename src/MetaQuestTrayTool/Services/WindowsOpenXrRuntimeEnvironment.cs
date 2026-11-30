using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MetaQuestTrayTool.Services;

/// <summary>The real registry and file system behind <see cref="IOpenXrRuntimeEnvironment"/> (SEC-011).</summary>
internal sealed class WindowsOpenXrRuntimeEnvironment : IOpenXrRuntimeEnvironment
{
    private const string AvailableRuntimesPath = OpenXrRuntimeService.RegistryPath + @"\AvailableRuntimes";

    public string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

    public string ProgramFilesX86 => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

    public IReadOnlyList<string> ReadAvailableRuntimes(RegistryView view)
    {
        var runtimes = new List<string>();
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = root.OpenSubKey(AvailableRuntimesPath, writable: false);
            if (key is null)
            {
                return runtimes;
            }

            runtimes.AddRange(key.GetValueNames().Where(name => !string.IsNullOrWhiteSpace(name)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Unreadable: no administrator-registered runtimes.
        }

        return runtimes;
    }

    public IReadOnlyList<RuntimeObjectSecurity?> AvailableRuntimesKeySecurity(RegistryView view) =>
        [KeySecurity(RegistryHive.LocalMachine, view, OpenXrRuntimeService.RegistryPath), KeySecurity(RegistryHive.LocalMachine, view, AvailableRuntimesPath)];

    public (string? Path, RuntimeObjectSecurity? KeySecurity) ReadSteamInstallPath()
    {
        const string steamKey = @"SOFTWARE\Valve\Steam";
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var key = root.OpenSubKey(steamKey, writable: false);
            var path = key?.GetValue("InstallPath") as string;
            return (string.IsNullOrWhiteSpace(path) ? null : path.Replace('/', '\\'), KeySecurity(RegistryHive.LocalMachine, RegistryView.Registry32, steamKey));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return (null, null);
        }
    }

    public string? ReadSteamUserPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam", writable: false);
            return key?.GetValue("SteamPath") is string path && !string.IsNullOrWhiteSpace(path) ? path.Replace('/', '\\') : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public long FileLength(string path) => new FileInfo(path).Length;

    public string ReadAllText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > OpenXrRuntimeTrustPolicy.MaxManifestBytes)
        {
            throw new IOException("Manifest too large.");
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    public FileAttributes? GetAttributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public string? GetFinalPath(string path)
    {
        // Query-only handle (no read/write access needed) that does not follow the last reparse point blindly:
        // GetFinalPathNameByHandle reports where the open actually landed.
        using var handle = CreateFile(path, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, 0x02000000, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            return null;
        }

        var buffer = new StringBuilder(1024);
        var length = GetFinalPathNameByHandle(handle, buffer, buffer.Capacity, 0);
        return length > 0 && length < buffer.Capacity ? buffer.ToString() : null;
    }

    public RuntimeObjectSecurity? GetFileSecurity(string path, bool directory)
    {
        try
        {
            FileSystemSecurity security = directory
                ? new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access)
                : new FileInfo(path).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            return Convert(security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier,
                security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                    .Select(rule => new RuntimeAce(
                        (SecurityIdentifier)rule.IdentityReference,
                        rule.AccessControlType == AccessControlType.Allow,
                        (int)rule.FileSystemRights,
                        (rule.PropagationFlags & PropagationFlags.InheritOnly) != 0)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PrivilegeNotHeldException)
        {
            return null;
        }
    }

    public bool IsFixedDrive(string root)
    {
        try
        {
            return new DriveInfo(root).DriveType == DriveType.Fixed;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            return false;
        }
    }

    public string? ReadActiveRuntime(RegistryView view)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = root.OpenSubKey(OpenXrRuntimeService.RegistryPath, writable: false);
            return key?.GetValue(OpenXrRuntimeService.ValueName) as string;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    public void WriteActiveRuntime(RegistryView view, string manifestPath)
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
        using var key = root.OpenSubKey(OpenXrRuntimeService.RegistryPath, writable: true)
                        ?? root.CreateSubKey(OpenXrRuntimeService.RegistryPath, writable: true)
                        ?? throw new UnauthorizedAccessException($"Could not open HKLM\\{OpenXrRuntimeService.RegistryPath}.");
        key.SetValue(OpenXrRuntimeService.ValueName, manifestPath, RegistryValueKind.String);
    }

    public void ClearActiveRuntime(RegistryView view)
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
        using var key = root.OpenSubKey(OpenXrRuntimeService.RegistryPath, writable: true);
        key?.DeleteValue(OpenXrRuntimeService.ValueName, throwOnMissingValue: false);
    }

    private static RuntimeObjectSecurity? KeySecurity(RegistryHive hive, RegistryView view, string path)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var key = root.OpenSubKey(path, RegistryKeyPermissionCheck.ReadSubTree, RegistryRights.ReadPermissions);
            if (key is null)
            {
                return null;
            }

            var security = key.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            return Convert(security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier,
                security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<RegistryAccessRule>()
                    .Select(rule => new RuntimeAce(
                        (SecurityIdentifier)rule.IdentityReference,
                        rule.AccessControlType == AccessControlType.Allow,
                        (int)rule.RegistryRights,
                        (rule.PropagationFlags & PropagationFlags.InheritOnly) != 0)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static RuntimeObjectSecurity Convert(SecurityIdentifier? owner, IEnumerable<RuntimeAce> aces) => new(owner, aces.ToList());

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetFinalPathNameByHandleW")]
    private static extern int GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, int length, uint flags);
}
