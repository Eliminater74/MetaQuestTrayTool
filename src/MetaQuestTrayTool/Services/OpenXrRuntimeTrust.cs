using System.IO;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;

namespace MetaQuestTrayTool.Services;

/// <summary>Where a candidate OpenXR runtime manifest path came from.</summary>
public enum RuntimeManifestSource
{
    /// <summary>
    /// Listed in HKLM Khronos <c>AvailableRuntimes</c> (a vendor installer's registration), and that key and its parent
    /// are writable only by administrators / SYSTEM.
    /// </summary>
    AdministratorRegistered = 1,

    /// <summary>
    /// A vendor's fixed default install location under Program Files. Not derived from any setting, but nothing proves
    /// an administrator installed the runtime there, so it must be protected to be used.
    /// </summary>
    VendorDefault,

    /// <summary>
    /// Derived from configuration a standard user can change: HKCU Steam settings, Steam's HKLM key when Steam has
    /// made it user-writable (it grants BUILTIN\Users Full Control on common installs), or an AvailableRuntimes key
    /// whose ACL lets standard users write.
    /// </summary>
    UserConfigured
}

public enum RuntimeTrustVerdict
{
    /// <summary>Manifest, runtime library and their folders cannot be changed by standard users.</summary>
    Trusted = 1,

    /// <summary>
    /// Registered by an administrator (not found through user-writable configuration), structurally valid, but its
    /// files are writable by standard users — how Steam installs SteamVR. Registered with a warning.
    /// </summary>
    TrustedWithWarning,

    /// <summary>Never registered machine-wide.</summary>
    Refused
}

/// <summary>Outcome of checking one manifest. <see cref="Findings"/> name paths and principals, never file contents.</summary>
public sealed record RuntimeManifestInspection(
    string ManifestPath,
    RuntimeManifestSource Source,
    RuntimeTrustVerdict Verdict,
    string? LibraryPath,
    bool Protected,
    IReadOnlyList<string> Findings)
{
    public string Describe() => Verdict switch
    {
        RuntimeTrustVerdict.Trusted => $"{ManifestPath}: trusted (only administrators can change it).",
        RuntimeTrustVerdict.TrustedWithWarning =>
            $"{ManifestPath}: registered by the vendor, but standard users can change its files ({string.Join("; ", Findings.Take(2))}).",
        _ => $"{ManifestPath}: refused — {string.Join("; ", Findings.Take(3))}."
    };
}

/// <summary>One access-control entry as the policy needs it.</summary>
public sealed record RuntimeAce(SecurityIdentifier Sid, bool Allow, int Mask, bool InheritOnly);

/// <summary>Owner and DACL of a file, folder or registry key.</summary>
public sealed record RuntimeObjectSecurity(SecurityIdentifier? Owner, IReadOnlyList<RuntimeAce> Aces);

/// <summary>
/// Everything OpenXR runtime switching reads and writes. The real implementation is
/// <see cref="WindowsOpenXrRuntimeEnvironment"/>; tests supply a fake, so no test touches the real registry or disk.
/// </summary>
public interface IOpenXrRuntimeEnvironment
{
    IReadOnlyList<string> ReadAvailableRuntimes(RegistryView view);

    /// <summary>Owner and DACL of HKLM Khronos <c>OpenXR\1</c> and its <c>AvailableRuntimes</c> key (null when unreadable).</summary>
    IReadOnlyList<RuntimeObjectSecurity?> AvailableRuntimesKeySecurity(RegistryView view);

    /// <summary>Steam's <c>InstallPath</c> from HKLM and that key's security.</summary>
    (string? Path, RuntimeObjectSecurity? KeySecurity) ReadSteamInstallPath();

    /// <summary>Steam's <c>SteamPath</c> from HKCU (always user-writable).</summary>
    string? ReadSteamUserPath();

    string ProgramFiles { get; }
    string ProgramFilesX86 { get; }

    bool FileExists(string path);
    bool DirectoryExists(string path);
    long FileLength(string path);
    string ReadAllText(string path);

    /// <summary>Attributes of an existing file or folder; null when missing or unreadable.</summary>
    FileAttributes? GetAttributes(string path);

    /// <summary>The path Windows resolves for an existing file (GetFinalPathNameByHandle); null when unavailable.</summary>
    string? GetFinalPath(string path);

    RuntimeObjectSecurity? GetFileSecurity(string path, bool directory);

    bool IsFixedDrive(string root);

    string? ReadActiveRuntime(RegistryView view);
    void WriteActiveRuntime(RegistryView view, string manifestPath);
    void ClearActiveRuntime(RegistryView view);
}

/// <summary>
/// SEC-011: the one rule for every OpenXR runtime the tray registers in HKLM <c>ActiveRuntime</c> — tray menu, hot keys,
/// voice, pages, PCVR Ready, status chips, Steam Link assist, Dash → SteamVR, recovery, game profiles and their restore,
/// and the privileged bridge all go through <see cref="OpenXrRuntimeService.SetResult(Models.OpenXrRuntimeKind)"/>,
/// which inspects the chosen manifest here immediately before writing.
/// <para>
/// A manifest must be a local, absolute <c>.json</c> path with no relative segments, at most 64 KiB, valid OpenXR
/// manifest JSON whose <c>runtime.library_path</c> names an existing <c>.dll</c> inside the manifest's own folder tree,
/// and neither file may be reached through a junction or symbolic link. Its protection is read from the real ACLs:
/// the files, their folders and every folder above them must not let anyone but administrators, SYSTEM or service
/// accounts change, replace or re-permission them. Only a path an administrator registered (HKLM AvailableRuntimes, in
/// keys only administrators can write) may be used while its files are writable by users — that is how Steam installs
/// SteamVR — and then with a warning. Every other path must be protected.
/// </para>
/// The policy never changes ACLs, moves files or edits any other configuration.
/// </summary>
public static class OpenXrRuntimeTrustPolicy
{
    public const long MaxManifestBytes = 64 * 1024;
    private const int MaxPathLength = 1024;

    // File rights that let a principal change or replace a file.
    private const int FileWriteRights = 0x2 | 0x4 | 0x10 | 0x10000 | 0x40000 | 0x80000 | 0x10000000 | 0x40000000;

    // Folder rights that let a principal add, delete or replace what the folder contains.
    private const int FolderWriteRights = 0x2 | 0x4 | 0x10 | 0x40 | 0x10000 | 0x40000 | 0x80000 | 0x10000000 | 0x40000000;

    // On a folder above the runtime: rights that let a principal remove or re-permission a child.
    private const int AncestorRights = 0x40 | 0x40000 | 0x80000 | 0x10000000;

    // On a folder on the path: rights that let a principal rename, delete or re-permission it.
    private const int PathComponentRights = 0x10000 | 0x40000 | 0x80000 | 0x10000000;

    // Registry rights that let a principal add, change or remove values or keys.
    private const int RegistryWriteRights = 0x2 | 0x4 | 0x10000 | 0x40000 | 0x80000 | 0x10000000 | 0x40000000;

    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier CreatorOwner = new(WellKnownSidType.CreatorOwnerSid, null);
    private static readonly SecurityIdentifier OwnerRights = new("S-1-3-4");

    /// <summary>Principals a standard user cannot act as: SYSTEM, Administrators, service SIDs (TrustedInstaller, Meta's OVRLibraryService).</summary>
    public static bool IsTrustedPrincipal(SecurityIdentifier? sid) =>
        sid is not null
        && (sid == LocalSystem
            || sid == Administrators
            || sid.Value.StartsWith("S-1-5-80-", StringComparison.Ordinal)
            || sid == CreatorOwner
            || sid == OwnerRights);

    /// <summary>A registry key standard users cannot write (owner and every effective allow ACE trusted for write rights).</summary>
    public static bool IsKeyProtected(RuntimeObjectSecurity? security) =>
        security is not null && IsTrustedPrincipal(security.Owner) && Writers(security, RegistryWriteRights).Count == 0;

    public static RuntimeManifestInspection Inspect(string manifestPath, RuntimeManifestSource source, IOpenXrRuntimeEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var findings = new List<string>();
        RuntimeManifestInspection Refuse(string reason, string? library = null)
        {
            findings.Insert(0, reason);
            return new(manifestPath, source, RuntimeTrustVerdict.Refused, library, false, findings);
        }

        if (!TryNormalize(manifestPath, environment, out var manifest, out var pathProblem))
        {
            return Refuse(pathProblem);
        }

        if (!manifest.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return Refuse("the manifest is not a .json file");
        }

        if (!environment.FileExists(manifest))
        {
            return Refuse("the manifest does not exist");
        }

        long length;
        string text;
        try
        {
            length = environment.FileLength(manifest);
            if (length <= 0 || length > MaxManifestBytes)
            {
                return Refuse($"the manifest is {length} bytes (expected 1 to {MaxManifestBytes})");
            }

            text = environment.ReadAllText(manifest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refuse("the manifest could not be read (" + ex.GetType().Name + ")");
        }

        if (!TryReadLibraryPath(text, out var libraryValue, out var jsonProblem))
        {
            return Refuse(jsonProblem);
        }

        var folder = Path.GetDirectoryName(manifest)!;
        string library;
        try
        {
            library = Path.IsPathRooted(libraryValue)
                ? libraryValue
                : Path.GetFullPath(Path.Combine(folder, libraryValue));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Refuse("the manifest's library path is not a valid path");
        }

        if (!TryNormalize(library, environment, out library, out var libraryProblem))
        {
            return Refuse("library: " + libraryProblem);
        }

        if (!library.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
        {
            return Refuse("the runtime library is outside the manifest's folder", library);
        }

        if (!library.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return Refuse("the runtime library is not a .dll", library);
        }

        if (!environment.FileExists(library))
        {
            return Refuse("the runtime library does not exist", library);
        }

        foreach (var file in new[] { manifest, library })
        {
            if (FindRedirection(file, environment) is { } redirect)
            {
                return Refuse(redirect, library);
            }
        }

        var protection = new List<string>();
        CheckFile(manifest, environment, protection);
        CheckFile(library, environment, protection);
        CheckFolder(folder, environment, protection);
        var libraryFolder = Path.GetDirectoryName(library)!;
        if (!string.Equals(libraryFolder, folder, StringComparison.OrdinalIgnoreCase))
        {
            CheckFolder(libraryFolder, environment, protection);
        }

        CheckAncestors(libraryFolder, environment, protection);
        var isProtected = protection.Count == 0;
        findings.AddRange(protection.Distinct(StringComparer.Ordinal));
        if (isProtected)
        {
            return new(manifest, source, RuntimeTrustVerdict.Trusted, library, true, findings);
        }

        if (source != RuntimeManifestSource.AdministratorRegistered)
        {
            findings.Insert(0, source == RuntimeManifestSource.UserConfigured
                ? "found only through settings a standard user can change, and its files are not protected"
                : "not registered by an administrator, and its files are not protected");
            return new(manifest, source, RuntimeTrustVerdict.Refused, library, false, findings);
        }

        return new(manifest, source, RuntimeTrustVerdict.TrustedWithWarning, library, false, findings);
    }

    /// <summary>Absolute local drive path, no relative segments, no device / UNC / alternate-stream forms, fixed drive.</summary>
    internal static bool TryNormalize(string? path, IOpenXrRuntimeEnvironment environment, out string normalized, out string problem)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || path.Length > MaxPathLength || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            problem = "the path is empty, too long or has invalid characters";
            return false;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            problem = "network and device paths are not accepted";
            return false;
        }

        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/'))
        {
            problem = "the path is not an absolute local drive path";
            return false;
        }

        if (path.IndexOf(':', 2) >= 0)
        {
            problem = "alternate data streams are not accepted";
            return false;
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            problem = "the path is not valid";
            return false;
        }

        // A manifest's ".\x.dll" is resolved before this check, so anything still relative here is refused.
        if (path.Replace('/', '\\').Split('\\').Any(segment => segment is "." or ".."))
        {
            problem = "the path contains relative segments";
            return false;
        }

        if (full.EndsWith('\\') || full.EndsWith(' ') || full.EndsWith('.'))
        {
            problem = "the path does not name a file";
            return false;
        }

        if (!environment.IsFixedDrive(full[..3]))
        {
            problem = "the path is not on a local fixed drive";
            return false;
        }

        normalized = full;
        problem = string.Empty;
        return true;
    }

    internal static bool TryReadLibraryPath(string text, out string library, out string problem)
    {
        library = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 16, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("file_format_version", out var version) || version.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("runtime", out var runtime) || runtime.ValueKind != JsonValueKind.Object
                || !runtime.TryGetProperty("library_path", out var path) || path.ValueKind != JsonValueKind.String)
            {
                problem = "the manifest is not an OpenXR runtime manifest (file_format_version and runtime.library_path required)";
                return false;
            }

            library = path.GetString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(library) || library.Length > MaxPathLength)
            {
                problem = "the manifest's library path is empty or too long";
                return false;
            }

            problem = string.Empty;
            return true;
        }
        catch (JsonException)
        {
            problem = "the manifest is not valid JSON";
            return false;
        }
    }

    /// <summary>A junction / symbolic link on any component, or a final path that differs from the requested one.</summary>
    private static string? FindRedirection(string file, IOpenXrRuntimeEnvironment environment)
    {
        foreach (var component in Components(file).Skip(1))
        {
            var attributes = environment.GetAttributes(component);
            if (attributes is null)
            {
                return $"{component} could not be read";
            }

            if ((attributes.Value & FileAttributes.ReparsePoint) != 0)
            {
                return $"{component} is a junction or symbolic link (redirection is not accepted)";
            }
        }

        var final = environment.GetFinalPath(file);
        if (final is null)
        {
            return $"Windows could not resolve {file}";
        }

        final = final.StartsWith(@"\\?\", StringComparison.Ordinal) ? final[4..] : final;
        return string.Equals(final, file, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"{file} resolves to another location ({final})";
    }

    private static void CheckFile(string file, IOpenXrRuntimeEnvironment environment, List<string> findings) =>
        Check(file, environment.GetFileSecurity(file, directory: false), FileWriteRights, "can change or replace", findings);

    private static void CheckFolder(string folder, IOpenXrRuntimeEnvironment environment, List<string> findings) =>
        Check(folder, environment.GetFileSecurity(folder, directory: true), FolderWriteRights, "can add, change or delete files in", findings);

    /// <summary>Every folder from the drive root down: no untrusted principal may remove, rename or re-permission the next folder on the path.</summary>
    private static void CheckAncestors(string folder, IOpenXrRuntimeEnvironment environment, List<string> findings)
    {
        var components = Components(folder).ToList();
        for (var i = 0; i < components.Count - 1; i++)
        {
            var parent = components[i];
            var child = components[i + 1];
            var parentSecurity = environment.GetFileSecurity(parent, directory: true);
            foreach (var sid in Writers(parentSecurity, AncestorRights))
            {
                findings.Add($"{Name(sid)} can delete or re-permission folders in {parent}");
            }

            if (parentSecurity is null)
            {
                findings.Add($"the permissions of {parent} could not be read");
            }

            Check(child, environment.GetFileSecurity(child, directory: true), PathComponentRights, "can rename, delete or re-permission", findings);
        }
    }

    private static void Check(string path, RuntimeObjectSecurity? security, int rights, string verb, List<string> findings)
    {
        if (security is null)
        {
            findings.Add($"the permissions of {path} could not be read");
            return;
        }

        if (!IsTrustedPrincipal(security.Owner))
        {
            findings.Add($"{path} is owned by {Name(security.Owner)}, who can change its permissions");
        }

        foreach (var sid in Writers(security, rights))
        {
            findings.Add($"{Name(sid)} {verb} {path}");
        }
    }

    /// <summary>Untrusted principals with an effective (not inherit-only) allow entry carrying any of <paramref name="rights"/>.</summary>
    private static List<SecurityIdentifier> Writers(RuntimeObjectSecurity? security, int rights) =>
        security is null
            ? []
            : security.Aces
                .Where(ace => ace.Allow && !ace.InheritOnly && (ace.Mask & rights) != 0 && !IsTrustedPrincipal(ace.Sid))
                .Select(ace => ace.Sid)
                .Distinct()
                .ToList();

    /// <summary>"C:\", "C:\a", "C:\a\b", …, then the path itself.</summary>
    internal static IEnumerable<string> Components(string path)
    {
        var root = Path.GetPathRoot(path)!;
        yield return root;
        var current = root;
        foreach (var part in path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            yield return current;
        }
    }

    /// <summary>
    /// Built-in groups by name (BUILTIN\Users, Authenticated Users); personal and domain accounts only as "a user
    /// account", so results that reach app.log never name the person.
    /// </summary>
    private static string Name(SecurityIdentifier? sid)
    {
        if (sid is null)
        {
            return "an unknown account";
        }

        if (sid.AccountDomainSid is not null)
        {
            return "a user account";
        }

        try
        {
            return sid.Translate(typeof(NTAccount)).Value;
        }
        catch (Exception ex) when (ex is IdentityNotMappedException or SystemException)
        {
            return sid.Value;
        }
    }
}
