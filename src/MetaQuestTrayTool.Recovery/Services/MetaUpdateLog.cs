using System.IO;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MetaQuestTrayTool.Services.Recovery;

[Flags]
internal enum UpdateSignals
{
    None = 0,
    HotSwap11 = 1,
    InstallTrustedFile = 2,
    HotSwapNonWholeFiles = 4,
    TransactionFrame = 8,
    TransactionRollback = 16,
    Casting = 32,
    PathNotFound = 64,
    CoreVersionMismatch = 128,
    CoreUpgradeFrame = 256,
    CastingSwapInstall = 512
}

internal sealed record MetaUpdateEvidence(
    UpdateSignals Signals, int FailedAttempts, int DaybreakAttempts, bool LastAttemptSucceeded,
    bool LatestFailureMatchesDaybreak, IReadOnlyList<int> WindowsErrors,
    string? InstalledVersion, string? StagedVersion, MetaUpdateChannel Channel, DateTimeOffset? OutcomeAt = null,
    bool LatestFailureMatchesRec001Field = false, bool ClientUpgradeInProgress = false, int? VendorExitCode = null)
{
    internal bool HasAttempt => ClientUpgradeInProgress || LastAttemptSucceeded || FailedAttempts != 0;
}

internal static partial class MetaUpdateLog
{
    // Process each log independently. A new attempt or success is a hard boundary. The proximity bound
    // also keeps unrelated stack traces from old vendor logs from building one signature.
    private const int ContextLines = 32;
    private const int MaximumLineLength = 8192;

    internal static MetaUpdateEvidence Parse(string text, CancellationToken token, DateTimeOffset? serviceStartedAt = null)
    {
        using var reader = new StringReader(text);
        var windowsErrors = new SortedSet<int>();
        var context = new Queue<UpdateSignals>();
        var attempts = 0;
        var matches = 0;
        var flags = UpdateSignals.None;
        var current = UpdateSignals.None;
        string? installed = null;
        string? staged = null;
        var channel = MetaUpdateChannel.Unknown;
        var failed = false;
        var lastSucceeded = false;
        var latestMatches = false;
        var latestFieldMatch = false;
        var clientUpgrade = false;
        var win32ExceptionPending = false;
        int? vendorExitCode = null;
        var linesAfterFailure = 0;
        DateTimeOffset? outcomeAt = null;
        DateTimeOffset? failureAt = null;

        void FinishAttempt()
        {
            if (!failed)
                return;
            attempts++;
            var required = RecoveryRegistry.Daybreak.ErrorSignatures;
            latestMatches = (current & required) == required;
            const UpdateSignals fieldEvidence = UpdateSignals.TransactionRollback | UpdateSignals.CoreUpgradeFrame | UpdateSignals.CastingSwapInstall;
            latestFieldMatch = latestMatches && clientUpgrade && vendorExitCode == 11 && (current & fieldEvidence) == fieldEvidence;
            if (latestMatches)
                matches++;
            lastSucceeded = false;
            outcomeAt = failureAt;
            failureAt = null;
            failed = false;
            current = UpdateSignals.None;
        }

        while (reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            if (line.Length > MaximumLineLength)
                line = line[..MaximumLineLength];
            // These rows can quote earlier errors and downloads for unrelated packages. They are not operation outcomes.
            if (line.Contains("[Analytics] addEvent:", StringComparison.OrdinalIgnoreCase))
                continue;

            if (LibraryProcessStart().IsMatch(line))
            {
                FinishAttempt();
                context.Clear();
                clientUpgrade = false;
                win32ExceptionPending = false;
                continue;
            }
            var hotSwap = HotSwapStart().Match(line);
            if (UpdateStart().IsMatch(line) || hotSwap.Success)
            {
                FinishAttempt();
                context.Clear();
                win32ExceptionPending = false;
                vendorExitCode = null;
                clientUpgrade = hotSwap.Success && hotSwap.Groups[1].Value.Equals("oculus-client", StringComparison.OrdinalIgnoreCase);
                if (clientUpgrade)
                {
                    lastSucceeded = false;
                    outcomeAt = ReadTime(line, serviceStartedAt);
                }
                if (!hotSwap.Success)
                {
                    installed = staged = null;
                    channel = MetaUpdateChannel.Unknown;
                }
            }
            else if (UpdateSuccess().IsMatch(line) || (clientUpgrade && SuccessfulExit().IsMatch(line)))
            {
                FinishAttempt();
                context.Clear();
                lastSucceeded = true;
                latestMatches = false;
                latestFieldMatch = false;
                clientUpgrade = false;
                vendorExitCode = SuccessfulExit().IsMatch(line) ? 0 : null;
                outcomeAt = ReadTime(line, serviceStartedAt);
                // A completed update makes the previous staged version historical.
                staged = null;
                continue;
            }

            var mispatch = VersionMismatch().Match(line);
            if (mispatch.Success)
            {
                var currentVersion = mispatch.Groups[1].Value;
                var expectedVersion = mispatch.Groups[2].Value;
                if (failed && staged is not null && !string.Equals(staged, expectedVersion, StringComparison.Ordinal))
                {
                    FinishAttempt();
                    context.Clear();
                }
                installed = currentVersion;
                staged = expectedVersion;
            }
            else
            {
                installed = GetVersion(InstalledVersion(), line) ?? installed;
                staged = GetVersion(StagedVersion(), line) ?? staged;
            }
            var observedChannel = ChannelValue(Channel().Match(line).Groups[1].Value);
            if (observedChannel != MetaUpdateChannel.Unknown)
                channel = observedChannel;

            var signals = ReadSignals(line, windowsErrors);
            if (win32ExceptionPending && PathNotFoundMessage().IsMatch(line))
            {
                signals |= UpdateSignals.PathNotFound;
                windowsErrors.Add(3);
            }
            if (!string.IsNullOrWhiteSpace(line))
                win32ExceptionPending = Win32ExceptionHeader().IsMatch(line);
            if (mispatch.Success)
                signals |= UpdateSignals.CoreVersionMismatch;
            flags |= signals;
            if (failed && ++linesAfterFailure > ContextLines)
            {
                FinishAttempt();
                context.Clear();
            }

            context.Enqueue(signals);
            if (context.Count > ContextLines)
                context.Dequeue();

            if (failed)
                current |= signals;
            else if ((signals & (UpdateSignals.HotSwap11 | UpdateSignals.CoreVersionMismatch)) != 0
                || OtherUpdateFailure().IsMatch(line))
            {
                failed = true;
                failureAt = ReadTime(line, serviceStartedAt);
                linesAfterFailure = 0;
                foreach (var nearby in context)
                    current |= nearby;
            }

            if (HotSwapExit().IsMatch(line))
            {
                vendorExitCode = 11;
                failureAt = ReadTime(line, serviceStartedAt) ?? failureAt;
                FinishAttempt();
                context.Clear();
                clientUpgrade = false;
            }
        }

        token.ThrowIfCancellationRequested();
        FinishAttempt();
        return new(flags, attempts, matches, lastSucceeded, latestMatches, windowsErrors.ToArray(), installed, staged, channel, outcomeAt,
            latestFieldMatch, clientUpgrade, vendorExitCode);
    }

    internal static string? RuntimeVersion(string header) => GetVersion(RuntimeHeader(), header);

    private static DateTimeOffset? ReadTime(string line, DateTimeOffset? serviceStartedAt)
    {
        var library = LibraryTime().Match(line);
        if (library.Success && DateTimeOffset.TryParseExact(library.Groups[1].Value, "M/d/yyyy h:mm:ss tt",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var stamp))
            return stamp;

        var runtime = RuntimeTime().Match(line);
        if (!runtime.Success || serviceStartedAt is not { } start)
            return null;
        // OVRServer prefixes omit the year. Match the named session, including long sessions crossing New Year's Day.
        foreach (var year in new[] { start.Year, start.Year + 1 })
        {
            if (DateTimeOffset.TryParseExact($"{year} {runtime.Value}", "yyyy dd/MM HH:mm:ss.fff",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out stamp)
                && stamp >= start.AddSeconds(-1) && stamp <= start.AddDays(30))
                return stamp;
        }
        return null;
    }

    internal static MetaUpdateChannel ChannelValue(string value) => value.Trim().ToUpperInvariant() switch
    {
        "PTC" or "PUBLICTEST" or "PUBLIC TEST CHANNEL" or "PUBLIC_TEST_CHANNEL" or "PUBLIC_TEST" => MetaUpdateChannel.PublicTest,
        "STABLE" or "PRODUCTION" or "LIVE" or "RELEASE" => MetaUpdateChannel.Production,
        "NO_UPDATES" => MetaUpdateChannel.UpdatesDisabled,
        _ => MetaUpdateChannel.Unknown
    };

    internal static string? VersionValue(string? value) =>
        value is not null && PackageVersion().IsMatch(value.Trim()) ? value.Trim() : null;

    private static string? GetVersion(Regex pattern, string line) =>
        pattern.Match(line) is { Success: true } match ? match.Groups[1].Value : null;

    private static UpdateSignals ReadSignals(string line, SortedSet<int> errors)
    {
        var result = UpdateSignals.None;
        if (HotSwapError().IsMatch(line))
            result |= UpdateSignals.HotSwap11;
        if (InstallTrustedFile().IsMatch(line))
            result |= UpdateSignals.InstallTrustedFile;
        if (line.Contains("HotSwapNonWholeFiles", StringComparison.OrdinalIgnoreCase))
            result |= UpdateSignals.HotSwapNonWholeFiles;
        if (line.Contains("PerformBlockInTransactionDeprecated", StringComparison.OrdinalIgnoreCase))
            result |= UpdateSignals.TransactionFrame;
        if (Rollback().IsMatch(line))
            result |= UpdateSignals.TransactionRollback;
        if (CastingPath().IsMatch(line))
            result |= UpdateSignals.Casting;
        if (CastingSwapInstall().IsMatch(line))
            result |= UpdateSignals.CastingSwapInstall;
        if (line.Contains("LibraryController.CoreUpgradeChunkedFinish", StringComparison.OrdinalIgnoreCase))
            result |= UpdateSignals.CoreUpgradeFrame;

        foreach (Match match in FilesystemError().Matches(line))
        {
            var value = match.Groups[1].Value;
            var code = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? Convert.ToUInt32(value[2..], 16)
                : uint.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            if ((code & 0xffff0000) == 0x80070000)
                code &= 0xffff;
            if (code == 3)
                result |= UpdateSignals.PathNotFound;
            if (code is 6700 or 6704 or 6800 or 6813 or 6814 && line.Contains("rollback", StringComparison.OrdinalIgnoreCase))
                result |= UpdateSignals.TransactionRollback;
            if (code <= int.MaxValue && errors.Count < 32)
                errors.Add((int)code);
        }
        return result;
    }

    private const RegexOptions Flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Version = @"[0-9]{1,6}(?:\.[0-9]{1,6}){3,4}";
    [GeneratedRegex(@"^" + Version + "$", Flags)] private static partial Regex PackageVersion();
    [GeneratedRegex(@"\b(?:installed[ _-]?(?:package[ _-]?)?version|current(?:[ _-]package)?[ _-]version)\s*[:=]\s*""?(" + Version + @")(?![\d.])", Flags)]
    private static partial Regex InstalledVersion();
    [GeneratedRegex(@"\b(?:staged[ _-]?(?:package[ _-]?)?version|target(?:[ _-]package)?[ _-]version|update[ _-]version)\s*[:=]\s*""?(" + Version + @")(?![\d.])", Flags)]
    private static partial Regex StagedVersion();
    [GeneratedRegex(@"^[^\r\n]*\{!ERROR!\}\s+\[PackageManager\]\s+Upgrade failed, package version mispatch for oculus-(?:runtime|client|librarian|redistributable-installer) after an upgrade\.\s+Current version:\s*(" + Version + @")\s+\(\d+\),\s+expected version:\s*(" + Version + @")(?![\d.])", Flags)]
    private static partial Regex VersionMismatch();
    [GeneratedRegex(@"^\d\d/\d\d\s+\d\d:\d\d:\d\d\.\d{3}\s+\[\s*\d+\]\s+\{INFO\}\s+\[OVRServer\]\s+Starting Oculus Runtime Service OVRServer\.\s+Version:[^\r\n]*?\((" + Version + @")\)", Flags)]
    private static partial Regex RuntimeHeader();
    [GeneratedRegex(@"^\[[A-Za-z]+\]\s+\[(\d{1,2}/\d{1,2}/\d{4}\s+\d{1,2}:\d\d:\d\d\s+[AP]M)\]", Flags)]
    private static partial Regex LibraryTime();
    [GeneratedRegex(@"^\d\d/\d\d\s+\d\d:\d\d:\d\d\.\d{3}", Flags)]
    private static partial Regex RuntimeTime();
    [GeneratedRegex(@"\b(?:core[ _-]?channel|update[ _-]?channel|channel)\s*[:=]\s*""?(PUBLIC TEST CHANNEL|[\w-]+)", Flags)]
    private static partial Regex Channel();
    [GeneratedRegex(@"\b(?:begin(?:ning)?|start(?:ing)?|retrying)\s+(?:(?:Meta|package|an?)\s+)?update\b", Flags)]
    private static partial Regex UpdateStart();
    [GeneratedRegex(@"\bHot-swapping\s+'([a-z0-9-]+)'\.", Flags)]
    private static partial Regex HotSwapStart();
    [GeneratedRegex(@"\bStarting up OVRLibraryService v[0-9.]+\b", Flags)]
    private static partial Regex LibraryProcessStart();
    [GeneratedRegex(@"\bExiting with code 0\s*\(Success\)", Flags)]
    private static partial Regex SuccessfulExit();
    [GeneratedRegex(@"\b(?:update (?:completed|installed) successfully|update succeeded)\b", Flags)]
    private static partial Regex UpdateSuccess();
    [GeneratedRegex(@"\b(?:update failed|failed to (?:apply|install|stage) (?:the )?update)\b", Flags)]
    private static partial Regex OtherUpdateFailure();
    [GeneratedRegex(@"\b(?:ErrorStartingHotSwap\s*(?:\(\s*11\s*\)|[:=]\s*11\b)|Exiting with code 11\s*\(ErrorStartingHotSwap\))", Flags)]
    private static partial Regex HotSwapError();
    [GeneratedRegex(@"\bExiting with code 11\s*\(ErrorStartingHotSwap\)", Flags)]
    private static partial Regex HotSwapExit();
    [GeneratedRegex(@"\bInstallTrustedFile\b", Flags)]
    private static partial Regex InstallTrustedFile();
    [GeneratedRegex(@"(?:[\\/]\s*Casting(?:[\\/\s]|$)|\bCasting\s+(?:directory|folder)\b)", Flags)]
    private static partial Regex CastingPath();
    [GeneratedRegex(@"\bError installing '[^'\r\n]*[\\/]swap[\\/]oculus-client(?:-[^\\/']+)?[\\/]resources[\\/]bin[\\/]Casting[\\/][^'\r\n]+'", Flags)]
    private static partial Regex CastingSwapInstall();
    [GeneratedRegex(@"\bSystem\.ComponentModel\.Win32Exception:\s*$", Flags)]
    private static partial Regex Win32ExceptionHeader();
    [GeneratedRegex(@"(?:^|\]\s*)The system cannot find the path specified\.?\s*$", Flags)]
    private static partial Regex PathNotFoundMessage();
    [GeneratedRegex(@"\b(?:(?:NTFS |TxF |file(?:system)? )?transaction(?: was)? (?:roll(?:ed)?[ -]?back|aborted)|Operation failed\.\s+Rolling back changes|RollbackTransaction|STATUS_TRANSACTION_ABORTED|ERROR_TRANSACTION_ALREADY_ABORTED)\b", Flags)]
    private static partial Regex Rollback();
    [GeneratedRegex(@"\b(?:(?:Win32(?:Exception)?(?:\s+error)?|(?:native|filesystem|system|Windows)\s+(?:error|error code)|GetLastError|HRESULT)\s*[:=]?\s*\(?\s*)(0x[0-9a-f]{1,8}|[0-9]{1,9})\b", Flags)]
    private static partial Regex FilesystemError();
}
