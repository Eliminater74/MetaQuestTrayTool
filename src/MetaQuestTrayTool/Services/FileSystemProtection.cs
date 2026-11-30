using System.IO;
using System.Security.Principal;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// What a protection check reads from the file system. Real implementations read Windows; tests supply fakes, so no
/// test needs real ACLs, junctions or other users.
/// </summary>
public interface IFileProtectionReader
{
    bool FileExists(string path);
    bool DirectoryExists(string path);

    /// <summary>Attributes of an existing file or folder; null when missing or unreadable.</summary>
    FileAttributes? GetAttributes(string path);

    /// <summary>The path Windows resolves for an existing file or folder (GetFinalPathNameByHandle); null when unavailable.</summary>
    string? GetFinalPath(string path);

    /// <summary>Owner and DACL; null when unreadable.</summary>
    RuntimeObjectSecurity? GetFileSecurity(string path, bool directory);

    bool IsFixedDrive(string root);
}

/// <summary>
/// One rule, shared by SEC-011 (OpenXR runtimes the elevated tray registers) and SEC-013 (the folder the elevated tray
/// itself runs from), for "only administrators can change this": the real owner and DACL of every file, its folders and
/// every folder above them, read from Windows rather than inferred from a name such as "Program Files". Only SYSTEM,
/// Administrators, service SIDs and the CREATOR OWNER / OWNER RIGHTS placeholders are trusted; inherit-only entries are
/// ignored and deny entries are not credited. Junctions and symbolic links on the path are refused, and the path Windows
/// resolves must be the one requested. Nothing here changes an ACL.
/// </summary>
internal static class FileSystemProtection
{
    // File rights that let a principal change or replace a file.
    internal const int FileWriteRights = 0x2 | 0x4 | 0x10 | 0x10000 | 0x40000 | 0x80000 | 0x10000000 | 0x40000000;

    // Folder rights that let a principal add, delete or replace what the folder contains.
    internal const int FolderWriteRights = 0x2 | 0x4 | 0x10 | 0x40 | 0x10000 | 0x40000 | 0x80000 | 0x10000000 | 0x40000000;

    // On a folder above the protected item: rights that let a principal remove or re-permission a child.
    internal const int AncestorRights = 0x40 | 0x40000 | 0x80000 | 0x10000000;

    // On a folder on the path: rights that let a principal rename, delete or re-permission it.
    internal const int PathComponentRights = 0x10000 | 0x40000 | 0x80000 | 0x10000000;

    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier CreatorOwner = new(WellKnownSidType.CreatorOwnerSid, null);
    private static readonly SecurityIdentifier OwnerRights = new("S-1-3-4");

    /// <summary>Principals a standard user cannot act as: SYSTEM, Administrators, service SIDs (TrustedInstaller, Meta's OVRLibraryService).</summary>
    internal static bool IsTrustedPrincipal(SecurityIdentifier? sid) =>
        sid is not null
        && (sid == LocalSystem
            || sid == Administrators
            || sid.Value.StartsWith("S-1-5-80-", StringComparison.Ordinal)
            || sid == CreatorOwner
            || sid == OwnerRights);

    /// <summary>A junction / symbolic link on any component, or a final path that differs from the requested one.</summary>
    internal static string? FindRedirection(string path, IFileProtectionReader reader)
    {
        foreach (var component in Components(path).Skip(1))
        {
            var attributes = reader.GetAttributes(component);
            if (attributes is null)
            {
                return $"{component} could not be read";
            }

            if ((attributes.Value & FileAttributes.ReparsePoint) != 0)
            {
                return $"{component} is a junction or symbolic link (redirection is not accepted)";
            }
        }

        var final = reader.GetFinalPath(path);
        if (final is null)
        {
            return $"Windows could not resolve {path}";
        }

        final = final.StartsWith(@"\\?\", StringComparison.Ordinal) ? final[4..] : final;
        return string.Equals(final.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            ? null
            : $"{path} resolves to another location ({final})";
    }

    internal static void CheckFile(string file, IFileProtectionReader reader, List<string> findings) =>
        Check(file, reader.GetFileSecurity(file, directory: false), FileWriteRights, "can change or replace", findings);

    internal static void CheckFolder(string folder, IFileProtectionReader reader, List<string> findings) =>
        Check(folder, reader.GetFileSecurity(folder, directory: true), FolderWriteRights, "can add, change or delete files in", findings);

    /// <summary>Every folder from the drive root down: no untrusted principal may remove, rename or re-permission the next folder on the path.</summary>
    internal static void CheckAncestors(string folder, IFileProtectionReader reader, List<string> findings)
    {
        var components = Components(folder).ToList();
        for (var i = 0; i < components.Count - 1; i++)
        {
            var parent = components[i];
            var child = components[i + 1];
            var parentSecurity = reader.GetFileSecurity(parent, directory: true);
            foreach (var sid in Writers(parentSecurity, AncestorRights))
            {
                findings.Add($"{Name(sid)} can delete or re-permission folders in {parent}");
            }

            if (parentSecurity is null)
            {
                findings.Add($"the permissions of {parent} could not be read");
            }

            Check(child, reader.GetFileSecurity(child, directory: true), PathComponentRights, "can rename, delete or re-permission", findings);
        }
    }

    internal static void Check(string path, RuntimeObjectSecurity? security, int rights, string verb, List<string> findings)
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
    internal static List<SecurityIdentifier> Writers(RuntimeObjectSecurity? security, int rights) =>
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
    internal static string Name(SecurityIdentifier? sid)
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
