using MetaQuestTrayTool.Services.Recovery;

namespace MetaQuestTrayTool.Tests;

public sealed class Rec001FieldTests
{
    // Reconstructed from the supplied December 4 capture. The installation prefix and staging GUID
    // are fixture values. The capture ended with exit 11 and did not contain package-version fields.
    private const string December4 = """
        Number of chunks that need to be downloaded: 0.
        Hot-swapping 'oculus-client'.
        Error hot-swapping: Daybreak.Core.Io+IoException:
        Error installing 'C:\Fixture\swap\oculus-client-00000000-0000-4000-8000-000000000001\resources\bin\Casting\crashpad_mqdh_casting.exe'.
        System.ComponentModel.Win32Exception:
        The system cannot find the path specified

        at Daybreak.Core.Io.InstallTrustedFile
        at Daybreak.OVRLibraryService.Packages.ChunkedPackageInstaller.HotSwapNonWholeFiles
        at Daybreak.OVRLibraryService.Libraries.LibraryController.CoreUpgradeChunkedFinish

        Operation failed. Rolling back changes.

        Exception in PerformBlockInTransaction():
        System.Exception: Block returned ErrorStartingHotSwap.

        at Daybreak.Core.TxF.PerformBlockInTransaction
        at Daybreak.OVRLibraryService.Libraries.LibraryController.PerformBlockInTransactionDeprecated

        Exiting with code 11 (ErrorStartingHotSwap).
        """;

    [Fact]
    public void SuppliedFieldCaptureCorrelatesTheFullClientCastingFailure()
    {
        var evidence = MetaUpdateLog.Parse(December4, default);

        Assert.Equal(1, evidence.DaybreakAttempts);
        Assert.Equal(new[] { 3 }, evidence.WindowsErrors);
        Assert.True(evidence.LatestFailureMatchesRec001Field);
        Assert.Equal(11, evidence.VendorExitCode);
        Assert.Null(evidence.InstalledVersion);
        Assert.Null(evidence.StagedVersion);
        Assert.Equal(MetaUpdateChannel.Unknown, evidence.Channel);
    }

    [Theory]
    [InlineData("System.ComponentModel.Win32Exception:", "System.Exception:")]
    [InlineData("Operation failed. Rolling back changes.", "Cleanup finished.")]
    [InlineData("CoreUpgradeChunkedFinish", "UnrelatedInstaller")]
    [InlineData("Hot-swapping 'oculus-client'.", "Hot-swapping 'oculus-library'.")]
    public void SimilarErrorsDoNotQualifyAsTheFieldSignature(string part, string replacement)
    {
        var evidence = MetaUpdateLog.Parse(December4.Replace(part, replacement), default);

        Assert.False(evidence.LatestFailureMatchesRec001Field);
    }

    [Fact]
    public void LaterRetryNeedsAFreshOutcomeAndScopedSuccessIsHistorical()
    {
        var retry = December4 + "\nHot-swapping 'oculus-client'.\n";
        var inProgress = MetaUpdateLog.Parse(retry, default);
        Assert.True(inProgress.ClientUpgradeInProgress);
        Assert.Null(inProgress.VendorExitCode);

        var resolved = MetaUpdateLog.Parse(retry + "Exiting with code 0 (Success).", default);
        Assert.True(resolved.LastAttemptSucceeded);
        Assert.Equal(0, resolved.VendorExitCode);
        Assert.Equal(RecoveryMatch.HistoricalEvidence, RecoveryRegistry.Daybreak.Evaluate(
            new WindowsBuild(26320, 10137), "210.0.0.99.541", "210.0.0.139.541", MetaUpdateChannel.PublicTest, resolved));
    }

    [Fact]
    public void AGenericSuccessfulServiceExitDoesNotClearTheFailure()
    {
        var unrelated = MetaUpdateLog.Parse(December4 + "\nExiting with code 0 (Success).", default);
        Assert.False(unrelated.LastAttemptSucceeded);
        Assert.Equal(11, unrelated.VendorExitCode);
        Assert.True(unrelated.LatestFailureMatchesRec001Field);
    }

    [Fact]
    public void ANewLibrarianProcessCannotCompleteThePreviousRetry()
    {
        var unrelated = MetaUpdateLog.Parse(
            December4 + "\nHot-swapping 'oculus-client'.\nStarting up OVRLibraryService v1.1.0.0.\nExiting with code 0 (Success).",
            default);

        Assert.False(unrelated.LastAttemptSucceeded);
        Assert.Null(unrelated.VendorExitCode);
    }

    [Fact]
    public void AValidSignatureAloneDoesNotApproveAProductionAssembly()
    {
        const string knownWorkingHash = "485BA87E1A750A2B584B35E1CB13C2AE51711AB8D6075AA056F44D7C5EB3C4E7";
        var result = Rec001Provider.Assess(RecoveryMatch.AffectedConfiguration, fieldMatch: true, upgradeInProgress: false,
            new DllFingerprint(knownWorkingHash, 0));
        Assert.Equal(Rec001Eligibility.UnapprovedFingerprint, result);
    }

    [Fact]
    public void InvalidSignatureAndRetryEachBlockRecovery()
    {
        const string observed = "BDE86B7D00812EAB956F392D22DAE593FDFA338809B9481AC8B748192D231C22";
        var invalid = new DllFingerprint(observed, unchecked((int)0x80096010));

        Assert.Equal(Rec001Eligibility.InvalidVendorSignature,
            Rec001Provider.Assess(RecoveryMatch.AffectedConfiguration, fieldMatch: true, upgradeInProgress: false, invalid));
        Assert.Equal(Rec001Eligibility.RetryInProgress,
            Rec001Provider.Assess(RecoveryMatch.RetryInProgress, fieldMatch: true, upgradeInProgress: true, invalid));
    }
}
