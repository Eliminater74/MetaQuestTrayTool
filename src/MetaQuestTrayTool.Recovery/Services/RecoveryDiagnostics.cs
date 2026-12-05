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
        installs.AddRange(new[] { Path.Combine(programFiles, "Meta Horizon"), Path.Combine(programFiles, "Oculus"),
            Path.Combine(programFiles, "Meta", "Quest Link") });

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

internal enum RecoveryUpdateState
{
    NotChecked, Unknown, NoFailureObserved, UpdateTargetObserved, Healthy, HistoricalResolved,
    UpdatePending, FailureRecorded, KnownFailure, UnsupportedConfiguration
}

internal sealed record RecoveryDiagnosticReport(
    DateTimeOffset CheckedUtc, string WindowsRelease, WindowsBuild Windows, bool InstallationFound, string? InstalledVersion,
    string? StagedVersion, string? InstalledSource, string? StagedSource, MetaUpdateChannel Channel,
    string UpdateStatus, RecoveryMatch Compatibility, int LogsRead, int FailureCount, int DaybreakCount,
    UpdateSignals Signals, IReadOnlyList<int> WindowsErrors, IReadOnlyList<string> Services,
    IReadOnlyList<string> Integrity, IReadOnlyList<string> Notes,
    Rec001Eligibility? Eligibility = null, int? VendorExitCode = null,
    RecoveryUpdateState State = RecoveryUpdateState.NotChecked)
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
        report.AppendLine($"Recent logs sampled: {LogsRead}. Failure groups: {FailureCount}. REC-001 groups: {DaybreakCount}.");
        report.AppendLine($"Signals: {Signals}");
        if (Signals.HasFlag(UpdateSignals.HotSwap11))
            report.AppendLine("Observed ErrorStartingHotSwap (11).");
        if (Signals.HasFlag(UpdateSignals.TransactionRollback))
            report.AppendLine("A transaction reported a rollback. Check the failure signature to determine whether it involved the core upgrade.");
        if (Signals.HasFlag(UpdateSignals.CoreVersionMismatch))
            report.AppendLine("Meta reported a core package still at the previous version after an upgrade.");
        foreach (var error in WindowsErrors)
            report.AppendLine($"Win32 {error}: {new Win32Exception(error).Message}");
        report.AppendLine($"REC-001 compatibility: {DescribeMatch(Compatibility)}");
        if (Eligibility is { } eligibility)
            report.AppendLine($"REC-001 recovery eligibility: {Rec001Provider.Describe(eligibility)}");
        if (VendorExitCode is { } exitCode)
            report.AppendLine($"Observed librarian exit code: {exitCode}");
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
        RecoveryMatch.AffectedConfiguration => "The REC-001 signature and sampled configuration match. Experimental repair remains unavailable.",
        RecoveryMatch.IncompleteEvidence => "The REC-001 signature was found. Confirm the Windows build, PTC setting and both package versions.",
        RecoveryMatch.UnsupportedEnvironment => "The signature was found outside the confirmed PTC upgrade on Windows builds 26320.10022 and 26320.10137.",
        RecoveryMatch.HistoricalEvidence => "Earlier upgrade trouble was found. Later evidence indicates recovery or a different update outcome.",
        RecoveryMatch.RetryInProgress => "A later client hot swap has started. Its outcome is pending.",
        _ => "No correlated REC-001 evidence in the sampled logs."
    };
}

internal static class RecoveryDiagnostics
{
    private static readonly string[] Clients = [
        @"Support\oculus-client\OculusClient.exe", @"Support\oculus-runtime\OVRServer_x64.exe",
        @"Support\oculus-client\Client.exe", "OculusClient.exe", "Client.exe"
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
    private sealed record RuntimeObservation(DateTimeOffset StartedAt, string Version);
    private sealed record LogSample(DateTimeOffset ModifiedAt, MetaUpdateEvidence Evidence, RuntimeObservation? Runtime);

    internal static async Task<RecoveryDiagnosticReport> CheckAsync(RecoveryDiagnosticSources inputs, bool checkIntegrity,
        DateTimeOffset now, CancellationToken token, bool readLogs = true)
    {
        token.ThrowIfCancellationRequested();
        var notes = new List<string>();
        var installation = FindInstallation(inputs.InstallCandidates, notes, token);
        var installed = ReadVersion(installation, Clients, notes, token);
        var staged = ReadVersion(installation, StagedClients, notes, token);
        var logs = readLogs ? await ReadLogsAsync(inputs.LogDirectories, now, notes, token).ConfigureAwait(false) : [];
        var newest = logs.Where(log => log.Evidence.HasAttempt)
            .MaxBy(log => log.Evidence.OutcomeAt ?? log.ModifiedAt)?.Evidence;
        var runtime = logs.Select(log => log.Runtime).OfType<RuntimeObservation>().MaxBy(item => item.StartedAt);
        var latestTarget = newest?.StagedVersion;
        var runtimeAtTarget = newest is { FailedAttempts: > 0, LastAttemptSucceeded: false, OutcomeAt: { } failureAt }
            && runtime is not null && runtime.StartedAt > failureAt && runtime.Version == latestTarget
            && (installed is null || installed == runtime.Version || ExtendsVersion(runtime.Version, installed));
        var failed = logs.Sum(log => log.Evidence.FailedAttempts);
        var matches = logs.Sum(log => log.Evidence.DaybreakAttempts);
        var signals = logs.Aggregate(UpdateSignals.None, (upto, log) => upto | log.Evidence.Signals);
        var windowsErrors = logs.SelectMany(log => log.Evidence.WindowsErrors).Distinct().Order().ToArray();
        var logMetadata = newest ?? logs.FirstOrDefault()?.Evidence;
        var installedSource = installed is null ? "service log" : "client product version";
        var stagedSource = staged is null ? "target version in service log, staging unverified" : "staged client product version";
        if (runtime is not null && (installed is null || ExtendsVersion(runtime.Version, installed)))
        {
            installed = runtime.Version;
            installedSource = "last sampled runtime startup";
        }
        if (installed is null || (runtime is null && ExtendsVersion(logMetadata?.InstalledVersion, installed)))
        {
            installed = logMetadata?.InstalledVersion;
            installedSource = "service log";
        }
        if (!runtimeAtTarget && newest?.LastAttemptSucceeded != true
            && (staged is null || ExtendsVersion(logMetadata?.StagedVersion, staged)))
        {
            staged = logMetadata?.StagedVersion;
            stagedSource = "target version in service log, staging unverified";
        }
        var channel = inputs.Channel == MetaUpdateChannel.Unknown
            ? logMetadata?.Channel ?? MetaUpdateChannel.Unknown : inputs.Channel;
        var compatibility = runtimeAtTarget ? RecoveryMatch.HistoricalEvidence
            : newest is null ? RecoveryMatch.NoEvidence : RecoveryRegistry.Daybreak.Evaluate(
            inputs.Windows, installed, staged, channel, newest with { DaybreakAttempts = matches });
        var status = !readLogs ? "Update logs have not been checked"
            : runtimeAtTarget ? "Historical update failure · a later runtime started on the target version"
            : newest?.ClientUpgradeInProgress == true ? "A client hot swap has started · outcome pending"
            : newest?.LastAttemptSucceeded == true ? "Latest sampled attempt reported success · earlier failures are historical"
            : failed >= 2 ? "Repeated update failures recorded · resolution is unconfirmed"
            : failed == 1 ? "Update failure recorded · resolution is unconfirmed"
            : staged is not null ? "Update target observed"
            : logs.Count > 0 ? "No update failure found in sampled logs"
            : "Unknown. No recent readable service logs";

        var services = new List<string>();
        foreach (var service in new[] { "OVRLibraryService", "OVRService" })
        {
            token.ThrowIfCancellationRequested();
            services.Add($"{service}: {inputs.ServiceStatus(service)}");
        }
        DllFingerprint? recoveryTarget = null;
        if (installation is not null && Rec001Provider.ShouldInspectTarget(compatibility, newest))
        {
            try
            {
                recoveryTarget = await RecoveryFiles.InspectDllAsync(Path.Combine(installation, Rec001Provider.TargetRelativePath), token)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (RecoveryFiles.IsFileError(ex))
            {
                notes.Add("The REC-001 candidate assembly could not be inspected.");
            }
        }
        var integrity = checkIntegrity
            ? await CheckDllsAsync(installation, token, recoveryTarget).ConfigureAwait(false)
            : ["Installation integrity check has not been requested."];
        var eligibility = readLogs ? (Rec001Eligibility?)Rec001Provider.Assess(compatibility,
            newest?.LatestFailureMatchesRec001Field == true, newest?.ClientUpgradeInProgress == true, recoveryTarget) : null;
        var state = !readLogs ? RecoveryUpdateState.NotChecked
            : newest?.ClientUpgradeInProgress == true ? RecoveryUpdateState.UpdatePending
            : failed > 0 && (runtimeAtTarget || newest?.LastAttemptSucceeded == true) ? RecoveryUpdateState.HistoricalResolved
            : eligibility == Rec001Eligibility.UnsupportedConfiguration ? RecoveryUpdateState.UnsupportedConfiguration
            : newest?.LatestFailureMatchesRec001Field == true ? RecoveryUpdateState.KnownFailure
            : failed > 0 ? RecoveryUpdateState.FailureRecorded
            : staged is not null ? RecoveryUpdateState.UpdateTargetObserved
            : logs.Count == 0 ? RecoveryUpdateState.Unknown
            : installation is not null && installed is not null &&
              services.Contains("OVRLibraryService: Running") && services.Contains("OVRService: Running")
                ? RecoveryUpdateState.Healthy : RecoveryUpdateState.NoFailureObserved;
        return new(now.ToUniversalTime(), inputs.WindowsRelease, inputs.Windows, installation is not null,
            installed, staged, installedSource, stagedSource, channel, status, compatibility, logs.Count, failed, matches,
            signals, windowsErrors, services, integrity, notes.Distinct().ToArray(), eligibility, newest?.VendorExitCode, state);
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
                foreach (var relative in Clients)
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

    private static async Task<List<LogSample>> ReadLogsAsync(IEnumerable<string> directories,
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
                    if (entry is FileInfo file && IsLibraryLog(file.Name) && file.Length > 0 && file.LastWriteTimeUtc >= now.UtcDateTime - LogLookback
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

        var results = new List<LogSample>();
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files.OrderByDescending(item => item.LastWriteTimeUtc).Take(LogCountLimit))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var (header, tail, split) = await RecoveryFiles.ReadLogAsync(file.FullName, token).ConfigureAwait(false);
                if (header.Length == 0 && tail.Length == 0)
                    continue;
                var start = ReadSessionStart(file.Name);
                var runtime = start is { } session && session <= now && session >= now - LogLookback
                    && MetaUpdateLog.RuntimeVersion(header) is { } version ? new RuntimeObservation(session, version) : null;
                if (distinct.Add(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(split ? header + "\n" + tail : tail)))))
                {
                    var evidence = MetaUpdateLog.Parse(tail, token, start);
                    if (split)
                    {
                        // Missing bytes are a hard boundary. Only combine completed observations, never partial signatures.
                        var early = MetaUpdateLog.Parse(header, token, start);
                        var latest = evidence.HasAttempt ? evidence : early;
                        evidence = latest with
                        {
                            Signals = early.Signals | evidence.Signals,
                            FailedAttempts = early.FailedAttempts + evidence.FailedAttempts,
                            DaybreakAttempts = early.DaybreakAttempts + evidence.DaybreakAttempts,
                            WindowsErrors = early.WindowsErrors.Concat(evidence.WindowsErrors).Distinct().ToArray()
                        };
                    }
                    results.Add(new(file.LastWriteTimeUtc, evidence, runtime));
                }
                else if (runtime is not null)
                    results.Add(new(file.LastWriteTimeUtc, MetaUpdateLog.Parse(string.Empty, token), runtime));
            }
            catch (Exception ex) when (RecoveryFiles.IsFileError(ex))
            {
                notes.Add("A service log was unreadable, rotated during sampling or refused.");
            }
        }
        notes.Add("Up to six logs from the last 30 days were sampled. The report contains derived findings without raw log lines or local paths.");
        return results;
    }

    private static DateTimeOffset? ReadSessionStart(string name)
    {
        const string prefix = "Service_";
        return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && DateTimeOffset.TryParseExact(Path.GetFileNameWithoutExtension(name)[prefix.Length..], "yyyy-MM-dd_HH.mm.ss",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var value) ? value : null;
    }

    private static bool IsLibraryLog(string name)
    {
        var prefix = name.StartsWith("OVRLibraryService", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Service_", StringComparison.OrdinalIgnoreCase);
        var extension = Path.GetExtension(name);
        return prefix && (extension.Equals(".log", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".txt", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<IReadOnlyList<string>> CheckDllsAsync(string? installation, CancellationToken token, DllFingerprint? recoveryTarget)
    {
        if (installation is null)
            return ["Installation integrity unavailable. A local Meta installation was not discovered."];

        var output = new List<string>();
        foreach (var relative in DiagnosticDlls)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var result = relative == Rec001Provider.TargetRelativePath && recoveryTarget is not null
                    ? recoveryTarget
                    : await RecoveryFiles.InspectDllAsync(Path.Combine(installation, relative), token).ConfigureAwait(false);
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
