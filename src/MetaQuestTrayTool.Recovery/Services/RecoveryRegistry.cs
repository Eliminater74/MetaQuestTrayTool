namespace MetaQuestTrayTool.Services.Recovery;

internal enum MetaUpdateChannel { Unknown, Production, PublicTest, UpdatesDisabled }
internal enum RecoveryRisk { VendorGuided, Experimental }
internal enum RecoveryConsentKind { None, PerOperationDisclaimer }
internal enum RecoveryMatch { NoEvidence, HistoricalEvidence, IncompleteEvidence, UnsupportedEnvironment, AffectedConfiguration, RetryInProgress }
internal readonly record struct WindowsBuild(int Number, int? Revision);
internal sealed record RecoveryEnvironment(int Build, int Revision, MetaUpdateChannel Channel, string Installed, string Staged);

internal sealed record RecoveryDefinition(
    string Id,
    string Title,
    string Description,
    UpdateSignals ErrorSignatures,
    IReadOnlyList<RecoveryEnvironment> Environments,
    RecoveryRisk Risk,
    RecoveryConsentKind Consent,
    string Prerequisites,
    string Verification,
    string Restoration,
    bool OperationAvailable)
{
    internal RecoveryMatch Evaluate(WindowsBuild windows, string? installed, string? staged,
        MetaUpdateChannel channel, MetaUpdateEvidence evidence)
    {
        if (evidence.DaybreakAttempts == 0)
            return RecoveryMatch.NoEvidence;
        if (evidence.ClientUpgradeInProgress)
            return RecoveryMatch.RetryInProgress;
        if (evidence.LastAttemptSucceeded || !evidence.LatestFailureMatchesDaybreak)
            return RecoveryMatch.HistoricalEvidence;
        if (!Environments.Any(environment =>
                (windows.Number == 0 || environment.Build == windows.Number)
                && (windows.Revision is null || environment.Revision == windows.Revision)
                && (installed is null || environment.Installed == installed)
                && (staged is null || environment.Staged == staged)
                && (channel == MetaUpdateChannel.Unknown || environment.Channel == channel)))
            return RecoveryMatch.UnsupportedEnvironment;
        return windows.Number == 0 || windows.Revision is null || installed is null || staged is null || channel == MetaUpdateChannel.Unknown
            ? RecoveryMatch.IncompleteEvidence
            : RecoveryMatch.AffectedConfiguration;
    }

    internal bool FingerprintMatches(string? observed, IReadOnlyList<string> approved) =>
        RecoveryFiles.IsSha256(observed) && approved.Any(hash =>
            RecoveryFiles.IsSha256(hash) && string.Equals(hash, observed, StringComparison.OrdinalIgnoreCase));
}

internal static class RecoveryRegistry
{
    internal const string VendorProcedureId = "META-SUPPORT";
    internal const string MetaSupportUrl = "https://www.meta.com/help/quest/975178886590868/";
    internal const string ProjectUrl = "https://github.com/Eliminater74/MetaQuestTrayTool";

    internal static RecoveryDefinition Daybreak { get; } = new(
        "REC-001",
        "Meta Daybreak update failure",
        "Hot swap fails while installing a trusted file in the Casting directory. Owner observations: November 29 and December 4, 2026.",
        UpdateSignals.HotSwap11 | UpdateSignals.PathNotFound | UpdateSignals.InstallTrustedFile |
            UpdateSignals.HotSwapNonWholeFiles | UpdateSignals.TransactionFrame | UpdateSignals.Casting,
        Array.AsReadOnly(new[]
        {
            new RecoveryEnvironment(26320, 10022, MetaUpdateChannel.PublicTest, "210.0.0.99.541", "210.0.0.139.541"),
            new RecoveryEnvironment(26320, 10137, MetaUpdateChannel.PublicTest, "210.0.0.99.541", "210.0.0.139.541")
        }),
        RecoveryRisk.Experimental,
        RecoveryConsentKind.PerOperationDisclaimer,
        "Exact Windows build, PTC and package versions. Independently validated binary fingerprints, licensing, idle PCVR, verified backup and fresh consent are required before enabling repair.",
        "Verify publisher and known fingerprints, a successful vendor update, and runtime and Casting operation.",
        "Restore the verified original through an approved recovery target, check its fingerprint, then verify Meta services.",
        OperationAvailable: false);

    internal static IReadOnlyList<RecoveryDefinition> KnownIssues { get; } = Array.AsReadOnly(new[] { Daybreak });

    internal static RecoveryDefinition DaybreakRehearsal { get; } = Daybreak with
    {
        Id = "REC-001-REHEARSAL",
        Title = "REC-001 development rehearsal",
        Description = "Exercises the recovery workflow with a disposable synthetic installation.",
        OperationAvailable = true
    };

    internal static RecoveryDefinition? FindOperation(string id) =>
        id == DaybreakRehearsal.Id ? DaybreakRehearsal : KnownIssues.SingleOrDefault(issue => issue.Id == id);
}

[Flags]
internal enum RecoveryAcknowledgments
{
    None = 0, Independent = 1, ThirdPartyChanges = 2, Risk = 4, Backups = 8, Authorization = 16,
    All = Independent | ThirdPartyChanges | Risk | Backups | Authorization
}

internal enum RecoveryConsentPurpose { Backup, Restore }

internal sealed record RecoveryConsentRecord(string RecoveryId, Guid OperationId, RecoveryConsentPurpose Purpose,
    string DisclaimerVersion, DateTimeOffset AcceptedAtUtc)
{
    internal bool Matches(RecoveryRecord entry, RecoveryConsentPurpose purpose) =>
        RecoveryId == entry.RecoveryId && OperationId == entry.Id && Purpose == purpose
        && DisclaimerVersion is RecoveryConsent.DisclaimerVersion or RecoveryConsent.PreviousDisclaimerVersion
        && AcceptedAtUtc != default && AcceptedAtUtc <= entry.UpdatedAtUtc;
}

internal sealed class RecoveryConsent
{
    internal const string PreviousDisclaimerVersion = "2026-12-05-draft.1";
    internal const string DisclaimerVersion = "2026-12-05-draft.2";
    private readonly RecoveryConsentRecord _record;
    private int _used;

    private RecoveryConsent(RecoveryConsentRecord record) => _record = record;

    internal static RecoveryConsent? Capture(RecoveryDefinition definition, Guid operationId, RecoveryConsentPurpose purpose,
        RecoveryAcknowledgments acknowledgments, DateTimeOffset now) =>
        definition.Consent == RecoveryConsentKind.PerOperationDisclaimer && operationId != Guid.Empty
        && Enum.IsDefined(purpose) && acknowledgments == RecoveryAcknowledgments.All
            ? new(new RecoveryConsentRecord(definition.Id, operationId, purpose, DisclaimerVersion, now.ToUniversalTime()))
            : null;

    internal RecoveryConsentRecord Consume(string recoveryId, Guid operationId, RecoveryConsentPurpose purpose, DateTimeOffset now)
    {
        if (!IsFreshFor(recoveryId, operationId, purpose, now) || Interlocked.Exchange(ref _used, 1) != 0)
            throw new InvalidOperationException("The operation requires fresh consent.");
        return _record;
    }

    internal bool IsFreshFor(string recoveryId, Guid operationId, RecoveryConsentPurpose purpose, DateTimeOffset now)
    {
        var age = now - _record.AcceptedAtUtc;
        return _record.RecoveryId == recoveryId && _record.OperationId == operationId && _record.Purpose == purpose
            && age >= TimeSpan.Zero && age <= TimeSpan.FromMinutes(5) && Volatile.Read(ref _used) == 0;
    }
}
