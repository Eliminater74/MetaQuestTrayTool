using System.Diagnostics;
using System.IO;

namespace MetaQuestTrayTool.Services;

public enum InstallLocationVerdict
{
    /// <summary>Only SYSTEM, Administrators or service accounts can change the folder, its contents or anything above it.</summary>
    Protected = 1,

    /// <summary>A standard user (or an account that is not an administrator) can change, add, replace or re-permission something.</summary>
    UserWritable,

    /// <summary>The folder could not be fully checked (unreadable permissions, network path, too many entries): treated as not protected.</summary>
    Unverifiable
}

/// <summary>Outcome of checking the folder the tray runs from. Findings name paths and built-in groups, never personal accounts.</summary>
public sealed record InstallLocationInspection(
    string Directory,
    InstallLocationVerdict Verdict,
    int EntriesChecked,
    IReadOnlyList<string> Findings,
    TimeSpan Duration)
{
    public bool IsProtected => Verdict == InstallLocationVerdict.Protected;

    public string Describe() => Verdict switch
    {
        InstallLocationVerdict.Protected =>
            $"Installation folder is protected: only administrators can change it ({EntriesChecked} files and folders checked in {Duration.TotalMilliseconds:0} ms).",
        InstallLocationVerdict.UserWritable =>
            $"Installation folder can be changed without administrator rights ({string.Join("; ", Findings.Take(2))}).",
        _ => $"Installation folder could not be verified ({string.Join("; ", Findings.Take(2))})."
    };
}

/// <summary>The file-system access <see cref="InstallLocationTrustPolicy"/> needs; tests use a fake.</summary>
public interface IInstallLocationEnvironment : IFileProtectionReader
{
    /// <summary>Immediate children of a folder (not recursive, junctions not followed); null when the folder cannot be listed.</summary>
    IReadOnlyList<string>? ListDirectory(string directory);
}

/// <summary>
/// SEC-013: is the folder the tray runs from — and everything it can load from it — protected from standard users?
/// <para>
/// The elevated tray, and the elevated logon task that starts it, run <c>MetaQuestTrayTool.exe</c> and load its
/// self-contained runtime, assemblies and native libraries from that folder, some of them only later (lazily). If a
/// program running as an ordinary user can change any of those files, it can run code as Administrator at the next
/// start, or even while the elevated tray runs. Setup's "Install for me only" choice installs into such a folder, and
/// so does copying a portable or development build into a user folder.
/// </para>
/// The check uses the shared SEC-011 rules (<see cref="FileSystemProtection"/>): real owners and DACLs of the folder,
/// every file and folder in it, and every folder above it; no junction or symbolic link on the path or inside the
/// folder; the path Windows resolves must be the requested one; local fixed drives only. It does not rely on the folder
/// being called "Program Files", and it never changes an ACL.
/// </summary>
public static class InstallLocationTrustPolicy
{
    /// <summary>A published tray has ~700 files and folders; far more means something else is in there.</summary>
    public const int DefaultMaxEntries = 5000;

    /// <summary>Stop collecting after this many findings; one is enough to refuse.</summary>
    private const int MaxFindings = 8;

    public static InstallLocationInspection Inspect(string directory, IInstallLocationEnvironment environment, int maxEntries = DefaultMaxEntries)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var clock = Stopwatch.StartNew();
        var findings = new List<string>();
        var checkedEntries = 0;
        InstallLocationInspection Result(InstallLocationVerdict verdict, string path) =>
            new(path, verdict, checkedEntries, findings.Distinct(StringComparer.Ordinal).Take(MaxFindings).ToList(), clock.Elapsed);

        if (!TryNormalizeDirectory(directory, environment, out var root, out var problem))
        {
            findings.Add(problem);
            return Result(InstallLocationVerdict.Unverifiable, directory ?? string.Empty);
        }

        if (!environment.DirectoryExists(root))
        {
            findings.Add($"{root} does not exist");
            return Result(InstallLocationVerdict.Unverifiable, root);
        }

        if (FileSystemProtection.FindRedirection(root, environment) is { } redirect)
        {
            findings.Add(redirect);
            return Result(InstallLocationVerdict.UserWritable, root);
        }

        FileSystemProtection.CheckAncestors(root, environment, findings);
        var pending = new Queue<string>();
        pending.Enqueue(root);
        while (pending.Count > 0 && findings.Count < MaxFindings)
        {
            var folder = pending.Dequeue();
            checkedEntries++;
            FileSystemProtection.CheckFolder(folder, environment, findings);
            var children = environment.ListDirectory(folder);
            if (children is null)
            {
                findings.Add($"the contents of {folder} could not be listed");
                continue;
            }

            foreach (var child in children)
            {
                if (findings.Count >= MaxFindings)
                {
                    break;
                }

                if (checkedEntries + pending.Count >= maxEntries)
                {
                    findings.Add($"the installation folder holds more than {maxEntries} files and folders");
                    return Result(InstallLocationVerdict.Unverifiable, root);
                }

                var attributes = environment.GetAttributes(child);
                if (attributes is null)
                {
                    findings.Add($"{child} could not be read");
                    continue;
                }

                if ((attributes.Value & FileAttributes.ReparsePoint) != 0)
                {
                    // A junction or link inside the folder can point anywhere, including a user folder; not followed.
                    findings.Add($"{child} is a junction or symbolic link (redirection is not accepted)");
                    continue;
                }

                if ((attributes.Value & FileAttributes.Directory) != 0)
                {
                    pending.Enqueue(child);
                }
                else
                {
                    checkedEntries++;
                    FileSystemProtection.CheckFile(child, environment, findings);
                }
            }
        }

        if (findings.Count == 0)
        {
            return Result(InstallLocationVerdict.Protected, root);
        }

        // Only "could not be read / listed" findings: unknown, still not protected.
        var onlyUnreadable = findings.All(f => f.Contains("could not be", StringComparison.Ordinal));
        return Result(onlyUnreadable ? InstallLocationVerdict.Unverifiable : InstallLocationVerdict.UserWritable, root);
    }

    /// <summary>Absolute local fixed-drive folder; no UNC, device, relative or alternate-stream forms.</summary>
    internal static bool TryNormalizeDirectory(string? path, IFileProtectionReader environment, out string normalized, out string problem)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || path.Length > 1024 || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            problem = "the installation path is empty, too long or has invalid characters";
            return false;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            problem = "the tray runs from a network or device path, which cannot be verified";
            return false;
        }

        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/') || path.IndexOf(':', 2) >= 0)
        {
            problem = "the installation path is not an absolute local drive path";
            return false;
        }

        if (path.Replace('/', '\\').Split('\\').Any(segment => segment is "." or ".."))
        {
            problem = "the installation path contains relative segments";
            return false;
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            problem = "the installation path is not valid";
            return false;
        }

        full = full.Length > 3 ? full.TrimEnd('\\') : full;
        if (!environment.IsFixedDrive(full[..3]))
        {
            problem = "the tray runs from a drive that is not a local fixed drive (removable, network or virtual), which cannot be verified";
            return false;
        }

        normalized = full;
        problem = string.Empty;
        return true;
    }
}

/// <summary>Real Windows reads for <see cref="InstallLocationTrustPolicy"/> (shared with SEC-011's environment).</summary>
internal sealed class WindowsInstallLocationEnvironment : IInstallLocationEnvironment
{
    private readonly WindowsOpenXrRuntimeEnvironment _files = new();

    public bool FileExists(string path) => _files.FileExists(path);

    public bool DirectoryExists(string path) => _files.DirectoryExists(path);

    public FileAttributes? GetAttributes(string path) => _files.GetAttributes(path);

    public string? GetFinalPath(string path) => _files.GetFinalPath(path);

    public RuntimeObjectSecurity? GetFileSecurity(string path, bool directory) => _files.GetFileSecurity(path, directory);

    public bool IsFixedDrive(string root) => _files.IsFixedDrive(root);

    public IReadOnlyList<string>? ListDirectory(string directory)
    {
        try
        {
            // Not recursive: the policy walks the tree itself so it can refuse, not follow, junctions.
            return System.IO.Directory.GetFileSystemEntries(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}

public enum ElevationLocationDecision
{
    /// <summary>The folder is protected: the tray may run elevated and register the elevated logon task.</summary>
    Allowed = 1,

    /// <summary>
    /// Development build started with <see cref="ElevationLocationGate.DevelopmentOverrideArgument"/>: this run may be
    /// elevated from an unprotected folder, but the persistent elevated logon task is still never registered.
    /// </summary>
    AllowedForDevelopmentRun,

    /// <summary>The folder is not protected: no elevation request, no elevated logon task, and an elevated start steps down.</summary>
    Refused
}

public sealed record ElevationLocationResult(ElevationLocationDecision Decision, InstallLocationInspection Inspection)
{
    /// <summary>True when this process may run (or ask to run) as Administrator.</summary>
    public bool MayElevate => Decision is ElevationLocationDecision.Allowed or ElevationLocationDecision.AllowedForDevelopmentRun;

    /// <summary>True when the elevated logon task may be registered (never for a development override).</summary>
    public bool MayRegisterElevatedTask => Decision == ElevationLocationDecision.Allowed;

    /// <summary>One sentence for the log, the Service &amp; Startup page and the support bundle.</summary>
    public string Explanation => Decision switch
    {
        ElevationLocationDecision.Allowed => Inspection.Describe(),
        ElevationLocationDecision.AllowedForDevelopmentRun =>
            "Development build started with " + ElevationLocationGate.DevelopmentOverrideArgument
            + ": Administrator is allowed for this run although the folder is not protected (" + Inspection.Describe()
            + "). The elevated logon task is never registered for it. Official releases ignore this switch.",
        _ => ElevationLocationGate.RefusalMessage + " " + Inspection.Describe()
    };
}

/// <summary>
/// SEC-013 decision: may the tray run as Administrator from where it is installed? Pure; the inspection and the build
/// kind are inputs, so every combination is testable without real folders.
/// </summary>
public static class ElevationLocationGate
{
    /// <summary>
    /// Development-only switch for testing elevated features from a build folder (bin, publish\dev-*). Accepted only by
    /// development builds (product version with <c>+dev</c> build metadata); official releases ignore it. It never
    /// allows the persistent elevated logon task.
    /// </summary>
    public const string DevelopmentOverrideArgument = "--dev-allow-unprotected-elevation";

    public const string RefusalMessage =
        "Administrator features are off: Meta Quest Tray Tool is installed in a folder your Windows account can change "
        + "(for example Setup's \"Install for me only\", or a copied or development build), so running it as Administrator "
        + "would let any program running as you gain Administrator rights. It runs without Administrator rights instead. "
        + "To use OpenXR switching, OVRService control and hands-free Administrator start, install it for all users "
        + "(the default, in Program Files); settings and profiles are kept.";

    public static ElevationLocationResult Evaluate(InstallLocationInspection inspection, bool developmentBuild, IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(inspection);
        if (inspection.IsProtected)
        {
            return new(ElevationLocationDecision.Allowed, inspection);
        }

        var overrideRequested = arguments?.Any(a => string.Equals(a, DevelopmentOverrideArgument, StringComparison.OrdinalIgnoreCase)) == true;
        return developmentBuild && overrideRequested
            ? new(ElevationLocationDecision.AllowedForDevelopmentRun, inspection)
            : new(ElevationLocationDecision.Refused, inspection);
    }
}
