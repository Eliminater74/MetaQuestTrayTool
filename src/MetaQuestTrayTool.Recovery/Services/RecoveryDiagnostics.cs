using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using Microsoft.Win32;

namespace MetaQuestTrayTool.Services.Recovery;

internal sealed record RecoveryDiagnosticSources(
    IEnumerable<string> InstallCandidates, IEnumerable<string> LogDirectories, WindowsBuild Windows,
    string WindowsRelease, MetaUpdateChannel Channel, Func<string, string> ServiceStatus)
{
    internal static RecoveryDiagnosticSources FromWindows()
    {
        const string metaKey = @"SOFTWARE\Oculus VR, LLC\Oculus";
        var installs = new List<string>();
        var channel = MetaUpdateChannel.Unknown;
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var oculus = hklm.OpenSubKey(metaKey);
            foreach (var name in new[] { "Base", "InitialInstallDir" })
            {
                if (oculus?.GetValue(name) is string path && !string.IsNullOrWhiteSpace(path))
                    installs.Add(path.TrimEnd('\\', '/').Replace('/', '\\'));
            }
            using var config = oculus?.OpenSubKey("Config");
            if (channel == MetaUpdateChannel.Unknown && config?.GetValue("CoreChannel") is string value)
                channel = MetaUpdateLog.ChannelValue(value);
        }
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        installs.AddRange(new[] { Path.Combine(programFiles, "Oculus"), Path.Combine(programFiles, "Meta", "Quest Link") });

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var logs = new[]
        {
            Path.Combine(local, "Oculus"), Path.Combine(local, "Oculus", "Logs"),
            Path.Combine(local, "OVRLibraryService"), Path.Combine(common, "Oculus", "Logs")
        };
        using var version = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var windows = new WindowsBuild(Environment.OSVersion.Version.Build, version?.GetValue("UBR") as int?);
        var release = version?.GetValue("DisplayVersion") as string;
        var displayVersion = release is { Length: <= 12 } && release.All(char.IsAsciiLetterOrDigit) ? release : "release unknown";
        var windowsName = windows.Number >= 22000 ? "Windows 11" : "Windows";
        return new(installs.Distinct(StringComparer.OrdinalIgnoreCase), logs, windows, $"{windowsName} {displayVersion}",
            channel, ReadServiceStatus);
    }

    private static string ReadServiceStatus(string name)
    {
        using var service = new ServiceController(name);
        try { return service.Status.ToString(); }
        catch (InvalidOperationException ex) when (ex.InnerException is Win32Exception native)
        {
            return native.NativeErrorCode == 1060 ? "Not installed" : $"Unavailable (Win32 {native.NativeErrorCode})";
        }
        catch (InvalidOperationException) { return "Unavailable"; }
    }
}

internal sealed record RecoveryDiagnosticReport(
    DateTimeOffset CheckedUtc, string WindowsRelease, WindowsBuild Windows, bool InstallationFound, string? InstalledVersion,
    string? StagedVersion, string? InstalledSource, string? StagedSource, MetaUpdateChannel Channel,
    string UpdateStatus, RecoveryMatch Compatibility, int LogsRead, int FailureCount, int DaybreakCount,
    UpdateSignals Signals, IReadOnlyList<int> WindowsErrors, IReadOnlyList<string> Services,
    IReadOnlyList<string> Integrity, IReadOnlyList<string> Notes)
{
    internal string WindowsDisplay => $"{WindowsRelease} (build {Windows.Number}.{Windows.Revision?.ToString(CultureInfo.InvariantCulture) ?? "unknown"})";

    internal string Render()
    {
        var report = new StringBuilder();
        report.AppendLine("PureFusion VR Update Recovery Center");
        report.AppendLine($"Checked at {CheckedUtc:u}");
        report.AppendLine(WindowsDisplay);
        report.AppendLine($"Meta Horizon Link installation: {(InstallationFound ? "found" : "not discovered")}");
        report.AppendLine($"Installed package: {DescribeVersion(InstalledVersion, InstalledSource)}");
        report.AppendLine($"Staged package: {DescribeVersion(StagedVersion, StagedSource)}");
        report.AppendLine($"Channel: {Channel}");
        report.AppendLine($"Update status: {UpdateStatus}");
        report.AppendLine($"Recent log tails read: {LogsRead}. Failure groups: {FailureCount}. REC-001 groups: {DaybreakCount}.");
        report.AppendLine($"Signals: {Signals}");
        if (Signals.HasFlag(UpdateSignals.HotSwap11))
            report.AppendLine("Observed ErrorStartingHotSwap (11).");
        if (Signals.HasFlag(UpdateSignals.TransactionRollback))
            report.AppendLine("Observed explicit filesystem transaction rollback evidence.");
        foreach (var error in WindowsErrors)
            report.AppendLine($"Win32 {error}: {new Win32Exception(error).Message}");
        report.AppendLine($"REC-001 compatibility: {DescribeMatch(Compatibility)}");
        foreach (var service in Services)
            report.AppendLine(service);
        foreach (var line in Integrity.Concat(Notes))
            report.AppendLine(line);
        return report.ToString();
    }

    private static string DescribeVersion(string? version, string? source) =>
        version is null ? "Unknown" : $"{version} ({source})";

    internal static string DescribeMatch(RecoveryMatch match) => match switch
    {
        RecoveryMatch.AffectedConfiguration => "REC-001 evidence and the observed configuration match. Experimental repair unavailable.",
        RecoveryMatch.IncompleteEvidence => "REC-001 signature found. Build, channel or package evidence is incomplete.",
        RecoveryMatch.UnsupportedEnvironment => "REC-001 signature found outside the confirmed configurations.",
        RecoveryMatch.HistoricalEvidence => "REC-001 signature found in earlier activity.",
        _ => "No correlated REC-001 evidence in the sampled logs."
    };
}

internal static class RecoveryDiagnostics
{
    private static readonly string[] Clients = [
        @"Support\oculus-client\OculusClient.exe", @"Support\oculus-client\Client.exe", "OculusClient.exe", "Client.exe"
    ];

    private static readonly string[] StagedClients = [
        @"Staging\oculus-client\OculusClient.exe", @"Staging\Support\oculus-client\OculusClient.exe",
        @"swap\oculus-client\OculusClient.exe", @"Support\oculus-client\swap\OculusClient.exe",
        @"Support\oculus-client\swap\Client.exe"
    ];

    private static readonly string[] DiagnosticDlls = [
        @"Support\oculus-librarian\Daybreak.dll", @"Support\oculus-librarian\Daybreak.Core.dll",
        @"Support\oculus-client\Daybreak.dll", @"Support\oculus-client\Daybreak.Core.dll",
        @"Support\oculus-runtime\LibOVRRT64_1.dll"
    ];

    private const int DirectoryLimit = 256;
    private const int LogCountLimit = 6;
    private static readonly TimeSpan LogLookback = TimeSpan.FromDays(30);

    internal static async Task<RecoveryDiagnosticReport> CheckAsync(RecoveryDiagnosticSources inputs, bool checkIntegrity,
        DateTimeOffset now, CancellationToken token, bool readLogs = true)
    {
        token.ThrowIfCancellationRequested();
        var notes = new List<string>();
        var installation = FindInstallation(inputs.InstallCandidates, notes, token);
        var installed = ReadVersion(installation, Clients, notes, token);
        var staged = ReadVersion(installation, StagedClients, notes, token);
        var logs = readLogs ? await ReadLogsAsync(inputs.LogDirectories, now, notes, token).ConfigureAwait(false) : [];
        var newest = logs.FirstOrDefault(evidence => evidence.HasAttempt);
        var failed = logs.Sum(evidence => evidence.FailedAttempts);
        var matches = logs.Sum(evidence => evidence.DaybreakAttempts);
        var signals = logs.Aggregate(UpdateSignals.None, (upto, log) => upto | log.Signals);
        var windowsErrors = logs.SelectMany(evidence => evidence.WindowsErrors).Distinct().Order().ToArray();
        var logMetadata = newest ?? logs.FirstOrDefault();
        var installedSource = installed is null ? "service log" : "client product version";
        var stagedSource = staged is null ? "target version in service log, staging unverified" : "staged client product version";
        if (installed is null || ExtendsVersion(logMetadata?.InstalledVersion, installed))
        {
            installed = logMetadata?.InstalledVersion;
            installedSource = "service log";
        }
        if (staged is null || ExtendsVersion(logMetadata?.StagedVersion, staged))
        {
            staged = logMetadata?.StagedVersion;
            stagedSource = "target version in service log, staging unverified";
        }
        var channel = inputs.Channel == MetaUpdateChannel.Unknown
            ? logMetadata?.Channel ?? MetaUpdateChannel.Unknown : inputs.Channel;
        var compatibility = newest is null ? RecoveryMatch.NoEvidence : RecoveryRegistry.Daybreak.Evaluate(
            inputs.Windows, installed, staged, channel, newest with { DaybreakAttempts = matches });
        var status = !readLogs ? "Update logs have not been checked"
            : newest?.LastAttemptSucceeded == true ? "Latest sampled attempt reported success"
            : failed >= 2 ? "Repeated update failures in sampled logs"
            : failed == 1 ? "Update failure in sampled logs"
            : staged is not null ? "Update target observed"
            : logs.Count > 0 ? "No update failure found in sampled logs"
            : "Unknown. No recent readable service logs";

        var services = new List<string>();
        foreach (var service in new[] { "OVRLibraryService", "OVRService" })
        {
            token.ThrowIfCancellationRequested();
            services.Add($"{service}: {inputs.ServiceStatus(service)}");
        }
        var integrity = checkIntegrity
            ? await CheckDllsAsync(installation, token).ConfigureAwait(false)
            : ["Installation integrity check has not been requested."];
        return new(now.ToUniversalTime(), inputs.WindowsRelease, inputs.Windows, installation is not null,
            installed, staged, installedSource, stagedSource, channel, status, compatibility, logs.Count, failed, matches,
            signals, windowsErrors, services, integrity, notes.Distinct().ToArray());
    }

    private static bool ExtendsVersion(string? detailed, string shorter) =>
        detailed?.StartsWith(shorter + ".", StringComparison.Ordinal) == true;

    private static string? FindInstallation(IEnumerable<string> candidates, List<string> notes, CancellationToken token)
    {
        foreach (var candidate in candidates)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var root = RecoveryFiles.PinDirectory(candidate);
                // A stale registry entry or empty folder does not establish an installation.
                foreach (var relative in Clients.Concat([@"Support\oculus-runtime\OVRServer_x64.exe"]))
                {
                    try
                    {
                        using var file = RecoveryFiles.OpenRead(Path.Combine(candidate, relative));
                        return candidate;
                    }
                    catch (Exception ex) when (RecoveryFiles.IsMissing(ex)) { }
                }
            }
            catch (Exception ex) when (RecoveryFiles.IsFileError(ex))
            {
                if (!RecoveryFiles.IsMissing(ex))
                    notes.Add("A candidate Meta installation was unreadable or refused.");
            }
        }
        return null;
    }

    private static string? ReadVersion(string? installation, string[] candidates, List<string> notes, CancellationToken token)
    {
        if (installation is null)
            return null;
        foreach (var relative in candidates)
        {
            token.ThrowIfCancellationRequested();
            var path = Path.Combine(installation, relative);
            try
            {
                using var parent = RecoveryFiles.PinDirectory(Path.GetDirectoryName(path)!);
                using var file = RecoveryFiles.OpenRead(path);
                if (file.Length > RecoveryFiles.ArtifactLimit)
                    continue;
                var version = FileVersionInfo.GetVersionInfo(path);
                if ((MetaUpdateLog.VersionValue(version.ProductVersion) ?? MetaUpdateLog.VersionValue(version.FileVersion)) is { } exact)
                    return exact;
            }
            catch (Exception ex) when (RecoveryFiles.IsFileError(ex))
            {
                if (!RecoveryFiles.IsMissing(ex))
                    notes.Add("A candidate version file was unreadable or refused.");
            }
        }
        return null;
    }

    private static async Task<List<MetaUpdateEvidence>> ReadLogsAsync(IEnumerable<string> directories,
        DateTimeOffset now, List<string> notes, CancellationToken token)
    {
        var files = new List<FileInfo>();
        foreach (var directory in directories)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var pinned = RecoveryFiles.PinDirectory(directory);
                var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
                var inspected = 0;
                foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", options).Take(DirectoryLimit + 1))
                {
                    token.ThrowIfCancellationRequested();
                    if (++inspected > DirectoryLimit)
                    {
                        notes.Add("One or more log directories reached the 256-entry sampling limit.");
                        break;
                    }
                    if (entry is FileInfo file && IsLibraryLog(file.Name) && file.LastWriteTimeUtc >= now.UtcDateTime - LogLookback
                        && file.LastWriteTimeUtc <= now.UtcDateTime.AddMinutes(5))
                        files.Add(file);
                }
            }
            catch (Exception ex) when (RecoveryFiles.IsFileError(ex))
            {
                if (!RecoveryFiles.IsMissing(ex))
                    notes.Add("A candidate service log directory was unreadable or refused.");
            }
        }

        var results = new List<MetaUpdateEvidence>();
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files.OrderByDescending(item => item.LastWriteTimeUtc).Take(LogCountLimit))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var text = await RecoveryFiles.ReadLogTailAsync(file.FullName, token).ConfigureAwait(false);
                if (text.Length != 0 && distinct.Add(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))))
                    results.Add(MetaUpdateLog.Parse(text, token));
            }
            catch (Exception ex) when (RecoveryFiles.IsFileError(ex))
            {
                notes.Add("A service log was unreadable, rotated during sampling or refused.");
            }
        }
        notes.Add("Log summary uses up to six bounded tails from the last 30 days. No raw log lines or local paths are included.");
        return results;
    }

    private static bool IsLibraryLog(string name)
    {
        var prefix = name.StartsWith("OVRLibraryService", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Service_", StringComparison.OrdinalIgnoreCase);
        var extension = Path.GetExtension(name);
        return prefix && (extension.Equals(".log", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".txt", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<IReadOnlyList<string>> CheckDllsAsync(string? installation, CancellationToken token)
    {
        if (installation is null)
            return ["Installation integrity unavailable. A local Meta installation was not discovered."];

        var output = new List<string>();
        foreach (var relative in DiagnosticDlls)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var result = await RecoveryFiles.InspectDllAsync(Path.Combine(installation, relative), token).ConfigureAwait(false);
                var signature = result.SignatureStatus == 0
                    ? "Windows Authenticode policy passed (local cache)"
                    : $"Authenticode unverified (0x{result.SignatureStatus:X8}, local cache)";
                output.Add($"{relative}: {signature}. SHA-256 {result.Sha256}.");
            }
            catch (Exception ex) when (RecoveryFiles.IsFileError(ex))
            {
                if (!RecoveryFiles.IsMissing(ex))
                    output.Add($"{relative}: unreadable, unsafe path or over size limit.");
            }
        }
        if (output.Count == 0)
            output.Add("No supported DLL paths were found for the integrity check.");
        output.Add("REC-001 has no approved binary fingerprints. Integrity results cannot authorize repair.");
        return output;
    }
}
