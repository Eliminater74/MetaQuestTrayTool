namespace MetaQuestTrayTool.Services.Recovery;

internal enum Rec001Eligibility
{
    NoCurrentFailure, RetryInProgress, IncompleteEvidence, UnsupportedConfiguration, TargetUnavailable,
    InvalidVendorSignature, UnapprovedFingerprint, LiveApprovalRequired
}

internal static class Rec001Provider
{
    internal const string TargetRelativePath = @"Support\oculus-librarian\Daybreak.dll";

    // No known-good sample from the *failing* environment has been authenticated and approved.
    // A hash of the working installation or of the experimental archive is not an approval.
    private static readonly IReadOnlyList<string> ApprovedOriginals = Array.Empty<string>();

    internal static bool ShouldInspectTarget(RecoveryMatch compatibility, MetaUpdateEvidence? evidence) =>
        compatibility == RecoveryMatch.AffectedConfiguration
        && evidence is { LatestFailureMatchesRec001Field: true, ClientUpgradeInProgress: false };

    internal static Rec001Eligibility Assess(RecoveryMatch compatibility, bool fieldMatch, bool upgradeInProgress, DllFingerprint? target)
    {
        if (compatibility is RecoveryMatch.NoEvidence or RecoveryMatch.HistoricalEvidence)
            return Rec001Eligibility.NoCurrentFailure;
        if (upgradeInProgress || compatibility == RecoveryMatch.RetryInProgress)
            return Rec001Eligibility.RetryInProgress;
        if (compatibility == RecoveryMatch.UnsupportedEnvironment)
            return Rec001Eligibility.UnsupportedConfiguration;
        if (compatibility != RecoveryMatch.AffectedConfiguration || !fieldMatch)
            return Rec001Eligibility.IncompleteEvidence;
        if (target is null)
            return Rec001Eligibility.TargetUnavailable;
        if (target.SignatureStatus != 0)
            return Rec001Eligibility.InvalidVendorSignature;
        if (!RecoveryRegistry.Daybreak.FingerprintMatches(target.Sha256, ApprovedOriginals))
            return Rec001Eligibility.UnapprovedFingerprint;
        return Rec001Eligibility.LiveApprovalRequired;
    }

    internal static string Describe(Rec001Eligibility eligibility) => eligibility switch
    {
        Rec001Eligibility.RetryInProgress => "A later client hot swap has started. Wait for its outcome before reassessing recovery.",
        Rec001Eligibility.IncompleteEvidence => "Recovery requires the correlated client hot-swap failure, exact Windows build, PTC channel and package versions.",
        Rec001Eligibility.UnsupportedConfiguration => "This configuration is outside the recorded REC-001 Windows and PTC update pairs.",
        Rec001Eligibility.TargetUnavailable => "The expected installed Daybreak assembly could not be verified.",
        Rec001Eligibility.InvalidVendorSignature => "Windows could not validate the installed Daybreak assembly signature. Experimental repair is unavailable.",
        Rec001Eligibility.UnapprovedFingerprint => "The installed Daybreak fingerprint is not approved for REC-001.",
        Rec001Eligibility.LiveApprovalRequired => "Live REC-001 repair requires explicit approval of the target and recovery procedure.",
        _ => "The sampled evidence does not support applying a REC-001 repair."
    };
}
