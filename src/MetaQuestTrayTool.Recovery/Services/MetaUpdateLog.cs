using System.IO;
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
    PathNotFound = 64
}

internal sealed record MetaUpdateEvidence(
    UpdateSignals Signals, int FailedAttempts, int DaybreakAttempts, bool LastAttemptSucceeded,
    bool LatestFailureMatchesDaybreak, IReadOnlyList<int> WindowsErrors,
    string? InstalledVersion, string? StagedVersion, MetaUpdateChannel Channel)
{
    internal bool HasAttempt => LastAttemptSucceeded || FailedAttempts != 0;
}

internal static partial class MetaUpdateLog
{
    // Process each log independently. A new attempt or success is a hard boundary. The proximity bound
    // also keeps unrelated stack traces from old vendor logs from building one signature.
    private const int ContextLines = 32;
    private const int MaximumLineLength = 8192;

    internal static MetaUpdateEvidence Parse(string text, CancellationToken token)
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
        var linesAfterFailure = 0;

        void FinishAttempt()
        {
            if (!failed)
                return;
            attempts++;
            var required = RecoveryRegistry.Daybreak.ErrorSignatures;
            latestMatches = (current & required) == required;
            if (latestMatches)
                matches++;
            lastSucceeded = false;
            failed = false;
            current = UpdateSignals.None;
        }

        while (reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            if (line.Length > MaximumLineLength)
                line = line[..MaximumLineLength];

            if (UpdateStart().IsMatch(line))
            {
                FinishAttempt();
                context.Clear();
                installed = staged = null;
                channel = MetaUpdateChannel.Unknown;
            }
            else if (UpdateSuccess().IsMatch(line))
            {
                FinishAttempt();
                context.Clear();
                lastSucceeded = true;
                latestMatches = false;
                // A completed update makes the previous staged version historical.
                staged = null;
                continue;
            }

            installed = GetVersion(InstalledVersion(), line) ?? installed;
            staged = GetVersion(StagedVersion(), line) ?? staged;
            var observedChannel = ChannelValue(Channel().Match(line).Groups[1].Value);
            if (observedChannel != MetaUpdateChannel.Unknown)
                channel = observedChannel;

            var signals = ReadSignals(line, windowsErrors);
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
            else if ((signals & UpdateSignals.HotSwap11) != 0 || OtherUpdateFailure().IsMatch(line))
            {
                failed = true;
                linesAfterFailure = 0;
                foreach (var nearby in context)
                    current |= nearby;
            }
        }

        token.ThrowIfCancellationRequested();
        FinishAttempt();
        return new(flags, attempts, matches, lastSucceeded, latestMatches, windowsErrors.ToArray(), installed, staged, channel);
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
    [GeneratedRegex(@"\b(?:core[ _-]?channel|update[ _-]?channel|channel)\s*[:=]\s*""?(PUBLIC TEST CHANNEL|[\w-]+)", Flags)]
    private static partial Regex Channel();
    [GeneratedRegex(@"\b(?:begin(?:ning)?|start(?:ing)?|retrying)\s+(?:(?:Meta|package|an?)\s+)?update\b", Flags)]
    private static partial Regex UpdateStart();
    [GeneratedRegex(@"\b(?:update (?:completed|installed) successfully|update succeeded)\b", Flags)]
    private static partial Regex UpdateSuccess();
    [GeneratedRegex(@"\b(?:update failed|failed to (?:apply|install|stage) (?:the )?update)\b", Flags)]
    private static partial Regex OtherUpdateFailure();
    [GeneratedRegex(@"\bErrorStartingHotSwap\s*(?:\(\s*11\s*\)|[:=]\s*11\b)", Flags)]
    private static partial Regex HotSwapError();
    [GeneratedRegex(@"\bInstallTrustedFile\b", Flags)]
    private static partial Regex InstallTrustedFile();
    [GeneratedRegex(@"(?:[\\/]\s*Casting(?:[\\/\s]|$)|\bCasting\s+(?:directory|folder)\b)", Flags)]
    private static partial Regex CastingPath();
    [GeneratedRegex(@"\b(?:(?:NTFS |TxF |file(?:system)? )?transaction(?: was)? (?:roll(?:ed)?[ -]?back|aborted)|RollbackTransaction|STATUS_TRANSACTION_ABORTED|ERROR_TRANSACTION_ALREADY_ABORTED)\b", Flags)]
    private static partial Regex Rollback();
    [GeneratedRegex(@"\b(?:(?:Win32(?:Exception)?(?:\s+error)?|(?:native|filesystem|system|Windows)\s+(?:error|error code)|GetLastError|HRESULT)\s*[:=]?\s*\(?\s*)(0x[0-9a-f]{1,8}|[0-9]{1,9})\b", Flags)]
    private static partial Regex FilesystemError();
}
