using System.IO;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Services.Recovery;

namespace MetaQuestTrayTool.Tests;

public sealed class UpdateRecoveryTests
{
    // Reconstructed from the December 4 field lines. Process IDs and package build IDs are synthetic.
    private const string FieldMismatch = """
        04/12 21:10:53.092 [ 1000] {INFO} [OVRServer] Starting Oculus Runtime Service OVRServer. Version: [Stable Runtime] (Release) 1.210.0 (210.0.0.99.541)
        04/12 21:10:54.151 [ 1000] {!ERROR!} [PackageManager] Upgrade failed, package version mispatch for oculus-redistributable-installer after an upgrade. Current version: 210.0.0.99.541 (10001), expected version: 210.0.0.139.541 (10002)
        04/12 21:10:54.151 [ 1000] {!ERROR!} [PackageManager] Upgrade failed, package version mispatch for oculus-runtime after an upgrade. Current version: 210.0.0.99.541 (10001), expected version: 210.0.0.139.541 (10002)
        04/12 21:10:56.921 [ 1000] {INFO} [Analytics] addEvent: event=oculus_waterfall, fields={flow=core_upgrade, newVersion=210.0.0.139.541, oldVersion=210.0.0.99.541, step=download_finished}
        """;

    private const string FieldUpdatedRuntime =
        "04/12 21:27:40.188 [ 1000] {INFO} [OVRServer] Starting Oculus Runtime Service OVRServer. Version: [Stable Runtime] (Release) 1.210.0 (210.0.0.139.541)";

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

    [Fact]
    public void FieldMispatchCountsAsOneCoreUpgradeFailureWithoutAssumingDaybreakOrPtc()
    {
        var evidence = MetaUpdateLog.Parse(FieldMismatch, default);

        Assert.Equal(1, evidence.FailedAttempts);
        Assert.Equal(0, evidence.DaybreakAttempts);
        Assert.Equal("210.0.0.99.541", evidence.InstalledVersion);
        Assert.Equal("210.0.0.139.541", evidence.StagedVersion);
        Assert.False(evidence.LastAttemptSucceeded);
        Assert.Equal(MetaUpdateChannel.Unknown, evidence.Channel);
    }

    [Fact]
    public void NovemberIconRollbackAndUnrelatedExitSuccessDoNotImplyACoreUpgrade()
    {
        var evidence = MetaUpdateLog.Parse("""
            [Debug] [11/29/2026 9:55:03 AM] Operation failed.  Rolling back changes.
            [Error] [11/29/2026 9:55:03 AM] Exception in PerformBlockInTransaction():
            System.Exception: Block returned ErrorExtractingIcons.
            at Daybreak.Core.TxF.PerformBlockInTransaction[T](Func block, Nullable existingTransaction)
            at Daybreak.OVRLibraryService.Libraries.LibraryController.PerformBlockInTransactionDeprecated(Func block)
            [Debug] [11/29/2026 9:55:03 AM] Exiting with code 49 (ErrorExtractingIcons).
            [Debug] [12/2/2026 7:14:59 AM] Exiting with code 0 (Success).
            """, default);

        Assert.True(evidence.Signals.HasFlag(UpdateSignals.TransactionRollback));
        Assert.False(evidence.HasAttempt);
        Assert.Equal(0, evidence.DaybreakAttempts);
    }

    [Fact]
    public async Task NewerRuntimeHeaderOnExactTargetMakesEarlierFailuresHistorical()
    {
        using var fixture = new RecoveryTestDirectory();
        var older = Path.Combine(fixture.Path, "Service_2026-12-04_21.10.53.txt");
        var newer = Path.Combine(fixture.Path, "Service_2026-12-04_21.27.40.txt");
        await File.WriteAllTextAsync(older, FieldMismatch + "\n" + new string('y', 650000) + "\nidle\n");
        // A real Service log can have megabytes after its version header.
        await File.WriteAllTextAsync(newer, FieldUpdatedRuntime + "\n" + new string('x', 600000) + "\nidle\n");
        var scanAt = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
        // Reversed LastWriteTime proves health is based on the vendor session chronology.
        File.SetLastWriteTimeUtc(older, scanAt.UtcDateTime.AddMinutes(-2));
        File.SetLastWriteTimeUtc(newer, scanAt.UtcDateTime.AddHours(-4));
        var sources = new RecoveryDiagnosticSources([], [fixture.Path],
            new WindowsBuild(26320, 10137), "Windows 11 26H2", MetaUpdateChannel.Unknown, _ => "Running");

        var report = await RecoveryDiagnostics.CheckAsync(sources, false, scanAt, default);

        Assert.Equal(1, report.FailureCount);
        Assert.Equal("210.0.0.139.541", report.InstalledVersion);
        Assert.Null(report.StagedVersion);
        Assert.Equal(RecoveryUpdateState.HistoricalResolved, report.State);
        Assert.Contains("Historical", report.UpdateStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("repair recommended", report.Render(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AFailureAfterTheTargetRuntimeStartedRemainsUnconfirmed()
    {
        using var fixture = new RecoveryTestDirectory();
        var runtime = Path.Combine(fixture.Path, "Service_2026-12-04_21.27.40.txt");
        var failed = Path.Combine(fixture.Path, "Service_2026-12-04_22.10.53.txt");
        await File.WriteAllTextAsync(runtime, FieldUpdatedRuntime);
        await File.WriteAllTextAsync(failed, FieldMismatch.Replace("04/12 21:", "04/12 22:"));
        var scanAt = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
        File.SetLastWriteTimeUtc(runtime, scanAt.UtcDateTime.AddMinutes(-2));
        File.SetLastWriteTimeUtc(failed, scanAt.UtcDateTime.AddHours(-4));
        var sources = new RecoveryDiagnosticSources([], [fixture.Path],
            new WindowsBuild(26320, 10137), "Windows 11 26H2", MetaUpdateChannel.Unknown, _ => "Running");

        var report = await RecoveryDiagnostics.CheckAsync(sources, false, scanAt, default);

        Assert.Contains("resolution is unconfirmed", report.UpdateStatus, StringComparison.Ordinal);
        Assert.Equal(RecoveryUpdateState.FailureRecorded, report.State);
        Assert.Equal("210.0.0.139.541", report.StagedVersion);
    }

    [Theory]
    [InlineData(false, false, false, "NotChecked")]
    [InlineData(true, false, true, "Unknown")]
    [InlineData(true, true, false, "NoFailureObserved")]
    [InlineData(true, true, true, "Healthy")]
    public async Task DashboardOnlyShowsHealthyWithLogEvidenceInstalledVersionAndRunningServices(
        bool readLogs, bool withLogs, bool servicesRunning, string expected)
    {
        using var fixture = new RecoveryTestDirectory();
        var installed = fixture.File("OculusClient.exe", "synthetic installation marker");
        if (withLogs)
            await File.WriteAllTextAsync(Path.Combine(fixture.Path, "Service_2026-12-04_21.27.40.txt"), FieldUpdatedRuntime);
        var sources = new RecoveryDiagnosticSources([Path.GetDirectoryName(installed)!], [fixture.Path],
            new WindowsBuild(26320, 10137), "Windows 11 26H2", MetaUpdateChannel.Unknown, _ => servicesRunning ? "Running" : "Stopped");

        var report = await RecoveryDiagnostics.CheckAsync(sources, false, DateTimeOffset.UtcNow, default, readLogs);

        Assert.Equal(expected, report.State.ToString());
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
        var id = Guid.NewGuid();
        const RecoveryConsentPurpose purpose = RecoveryConsentPurpose.Backup;
        var incomplete = RecoveryAcknowledgments.All & ~RecoveryAcknowledgments.Backups;
        Assert.Null(RecoveryConsent.Capture(issue, id, purpose, incomplete, now));
        var consent = Assert.IsType<RecoveryConsent>(RecoveryConsent.Capture(issue, id, purpose, RecoveryAcknowledgments.All, now));
        Assert.Throws<InvalidOperationException>(() => consent.Consume("REC-002", id, purpose, now));
        Assert.Throws<InvalidOperationException>(() => consent.Consume(issue.Id, Guid.NewGuid(), purpose, now));
        Assert.Throws<InvalidOperationException>(() => consent.Consume(issue.Id, id, RecoveryConsentPurpose.Restore, now));
        Assert.Throws<InvalidOperationException>(() => consent.Consume(issue.Id, id, purpose, now.AddMinutes(6)));
        var record = consent.Consume(issue.Id, id, purpose, now);
        Assert.Equal(issue.Id, record.RecoveryId);
        Assert.Equal(now, record.AcceptedAtUtc);
        Assert.Equal(RecoveryConsent.DisclaimerVersion, record.DisclaimerVersion);
        Assert.Equal(id, record.OperationId);
        Assert.Equal(purpose, record.Purpose);
        Assert.Throws<InvalidOperationException>(() => consent.Consume(issue.Id, id, purpose, now));
    }
}
