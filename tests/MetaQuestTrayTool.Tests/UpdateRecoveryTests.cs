using System.IO;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Services.Recovery;

namespace MetaQuestTrayTool.Tests;

public sealed class UpdateRecoveryTests
{
    private const string Failure = """
        Beginning update InstalledVersion=210.0.0.99.541 StagedVersion=210.0.0.139.541 Channel=PTC
        System.ComponentModel.Win32Exception: Win32 error 3: The system cannot find the path specified: bin\Casting\assets\a.dll
            at Daybreak.Core.Io.InstallTrustedFile()
            at Daybreak.Core.Io.PerformBlockInTransactionDeprecated()
            at Daybreak.Core.Updates.HotSwapNonWholeFiles()
        Update failed: ErrorStartingHotSwap (11)
        """;

    [Fact]
    public void CorrelatesRepeatedFailuresAndExtractsPackageFacts()
    {
        var parsed = MetaUpdateLog.Parse(Failure + "\n" + Failure, default);

        Assert.Equal(2, parsed.FailedAttempts);
        Assert.Equal(2, parsed.DaybreakAttempts);
        Assert.Equal(new[] { 3 }, parsed.WindowsErrors);
        Assert.Equal("210.0.0.99.541", parsed.InstalledVersion);
        Assert.Equal("210.0.0.139.541", parsed.StagedVersion);
        Assert.Equal(MetaUpdateChannel.PublicTest, parsed.Channel);
        Assert.Equal(RecoveryMatch.AffectedConfiguration, RecoveryRegistry.Daybreak.Evaluate(
            new WindowsBuild(26320, 10137), parsed.InstalledVersion, parsed.StagedVersion, parsed.Channel, parsed));
    }

    [Theory]
    [InlineData("Win32 error 30")]
    [InlineData("Win32 error 5")]
    [InlineData("transaction started")]
    public void NearbyButDifferentFailuresDoNotMatch(string filesystemMessage)
    {
        var parsed = MetaUpdateLog.Parse(Failure.Replace("Win32 error 3", filesystemMessage), default);
        Assert.Equal(1, parsed.FailedAttempts);
        Assert.Equal(0, parsed.DaybreakAttempts);
    }

    [Fact]
    public void SeparateAttemptsAndDuplicateMessagesCannotManufactureAnIssue()
    {
        var partial = Failure.Replace("Update failed: ErrorStartingHotSwap (11)", "");
        var parsed = MetaUpdateLog.Parse(partial + "\nBeginning update\nErrorStartingHotSwap (11)\nErrorStartingHotSwap (11)", default);

        Assert.Equal(1, parsed.FailedAttempts);
        Assert.Equal(0, parsed.DaybreakAttempts);
        Assert.False(parsed.Signals.HasFlag(UpdateSignals.TransactionRollback));
    }

    [Fact]
    public void RecognizesRollbackWithExplicitEvidenceAndClearsCurrentFailureAfterSuccess()
    {
        var parsed = MetaUpdateLog.Parse(Failure + "\nNTFS transaction rolled back\nBeginning update\nUpdate completed successfully", default);

        Assert.True(parsed.Signals.HasFlag(UpdateSignals.TransactionRollback));
        Assert.True(parsed.LastAttemptSucceeded);
        Assert.Equal(RecoveryMatch.HistoricalEvidence, RecoveryRegistry.Daybreak.Evaluate(
            new WindowsBuild(26320, 10022), "210.0.0.99.541", "210.0.0.139.541", MetaUpdateChannel.PublicTest, parsed));
    }

    [Theory]
    [InlineData(26320, 10022, "210.0.0.99.541", "210.0.0.139.541", "PublicTest", "AffectedConfiguration")]
    [InlineData(26320, 10138, "210.0.0.99.541", "210.0.0.139.541", "PublicTest", "UnsupportedEnvironment")]
    [InlineData(26320, 10022, "210.0.0.99.541", "210.0.0.139.541", "Production", "UnsupportedEnvironment")]
    [InlineData(26320, 10022, "210.0.0.139.541", "210.0.0.99.541", "PublicTest", "UnsupportedEnvironment")]
    [InlineData(26320, 10022, "210.0.0.99.541", null, "Unknown", "IncompleteEvidence")]
    public void ChecksExactSupportedEnvironments(int build, int revision, string installed, string? staged,
        string channel, string expected)
    {
        var parsed = MetaUpdateLog.Parse(Failure, default);
        Assert.Equal(expected, RecoveryRegistry.Daybreak.Evaluate(
            new WindowsBuild(build, revision), installed, staged, Enum.Parse<MetaUpdateChannel>(channel), parsed).ToString());
    }

    [Fact]
    public void RecoveryOperationsCannotBeSentThroughTheBridge()
    {
        Assert.False(BridgeOperationCatalog.TryGet((BridgeOperation)int.MaxValue, out _));
        Assert.DoesNotContain(BridgeOperationCatalog.All.Values, operation => operation.Description.Contains("restore file", StringComparison.OrdinalIgnoreCase));
        Assert.False(RecoveryRegistry.Daybreak.OperationAvailable);
    }

    [Fact]
    public async Task CancellationReleasesLogHandles()
    {
        using var fixture = new RecoveryTestDirectory();
        var path = Path.Combine(fixture.Path, "OVRLibraryService.log");
        await File.WriteAllTextAsync(path, Failure);
        using var cancellation = new CancellationTokenSource();
        var first = await RecoveryFiles.ReadLogTailAsync(path, default);
        Assert.Contains("ErrorStartingHotSwap", first);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RecoveryFiles.ReadLogTailAsync(path, cancellation.Token));
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }

    [Fact]
    public async Task HashesTheFileWithoutTreatingAnUnsignedDllAsTrusted()
    {
        using var fixture = new RecoveryTestDirectory();
        var path = Path.Combine(fixture.Path, "Daybreak.dll");
        await File.WriteAllTextAsync(path, "abc");

        var fingerprint = await RecoveryFiles.InspectDllAsync(path, default);

        Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", fingerprint.Sha256);
        Assert.NotEqual(0, fingerprint.SignatureStatus);
        Assert.False(RecoveryRegistry.Daybreak.FingerprintMatches(fingerprint.Sha256, []));
        Assert.True(RecoveryRegistry.Daybreak.FingerprintMatches(fingerprint.Sha256,
            ["ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"]));
    }

    [Fact]
    public async Task DiagnosticReportUsesBoundedDeduplicatedLogEvidenceWithoutExportingPrivatePaths()
    {
        using var fixture = new RecoveryTestDirectory();
        var installed = fixture.File("OculusClient.exe", "synthetic installation marker");
        var log = Path.Combine(fixture.Path, "OVRLibraryService.log");
        var body = Failure + "\nsource=C:\\Users\\Example\\PrivateData\\a.dll";
        await File.WriteAllTextAsync(log, body);
        await File.WriteAllTextAsync(Path.Combine(fixture.Path, "Service_2.txt"), body);
        await File.WriteAllTextAsync(Path.Combine(fixture.Path, "Game_1.log"), Failure + "\nshould be ignored");
        var old = Path.Combine(fixture.Path, "Service_old.txt");
        await File.WriteAllTextAsync(old, Failure + "\nold");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-31));
        var sources = new RecoveryDiagnosticSources([Path.GetDirectoryName(installed)!], [fixture.Path],
            new WindowsBuild(26320, 10022), "Windows 11 26H2", MetaUpdateChannel.Unknown, _ => "Stopped");

        var result = await RecoveryDiagnostics.CheckAsync(sources, checkIntegrity: false, DateTimeOffset.UtcNow, default);

        Assert.True(result.InstallationFound);
        Assert.Equal("210.0.0.139.541", result.StagedVersion);
        Assert.Equal(1, result.FailureCount);
        Assert.Equal(1, result.LogsRead);
        Assert.Equal(RecoveryMatch.AffectedConfiguration, result.Compatibility);
        Assert.DoesNotContain("PrivateData", result.Render());
        Assert.DoesNotContain(fixture.Path, result.Render());
    }

    [Fact]
    public void ExperimentalConsentRequiresEveryAcknowledgmentAndExpires()
    {
        var now = DateTimeOffset.UtcNow;
        var issue = RecoveryRegistry.Daybreak;
        var incomplete = RecoveryAcknowledgments.All & ~RecoveryAcknowledgments.Backups;
        Assert.Null(RecoveryConsent.Capture(issue, incomplete, now));
        var consent = Assert.IsType<RecoveryConsent>(RecoveryConsent.Capture(issue, RecoveryAcknowledgments.All, now));
        Assert.Throws<InvalidOperationException>(() => consent.Consume("REC-002", now));
        Assert.Throws<InvalidOperationException>(() => consent.Consume(issue.Id, now.AddMinutes(6)));
        var record = consent.Consume(issue.Id, now);
        Assert.Equal(issue.Id, record.RecoveryId);
        Assert.Equal(now, record.AcceptedAtUtc);
        Assert.Equal(RecoveryConsent.DisclaimerVersion, record.DisclaimerVersion);
        Assert.Throws<InvalidOperationException>(() => consent.Consume(issue.Id, now));
    }
}
