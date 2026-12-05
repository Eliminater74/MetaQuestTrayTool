using System.IO;
using MetaQuestTrayTool.Services.Recovery;

namespace MetaQuestTrayTool.Tests;

public sealed class Rec001RehearsalTests
{
    [Fact]
    public async Task FixtureFinishesOnlyAfterTemporaryContentIsGoneAndTheUpdateIsVerified()
    {
        using var directory = new RecoveryTestDirectory();
        using var host = new CancellationTokenSource();
        var run = new Rec001Rehearsal(directory.Path, Guid.NewGuid());
        var progress = new List<RecoveryState>();

        var result = await run.RunAsync(Consent(run.Id, RecoveryConsentPurpose.Backup), Rec001RehearsalScenario.Success,
            host.Token, new InlineProgress<RecoveryState>(progress.Add));

        Assert.Equal(RecoveryState.UpdateVerified, result.State);
        Assert.Equal(0, result.UpdaterExitCode);
        Assert.Equal(RecoveryState.UpdateVerified, Assert.Single(run.ReadHistory()).State);
        Assert.False(result.CanRestore);
        Assert.Equal(new[] { RecoveryState.BackupPreparing, RecoveryState.BackupVerified, RecoveryState.UpdateRunning,
            RecoveryState.UpdateVerified }, progress);
    }

    [Theory]
    [InlineData(false, 11)]
    [InlineData(true, 0)]
    public async Task TemporaryArtifactRequiresRestorationEvenWhenUpdaterReturnsZero(bool exitSuccess, int exit)
    {
        using var directory = new RecoveryTestDirectory();
        using var host = new CancellationTokenSource();
        var run = new Rec001Rehearsal(directory.Path, Guid.NewGuid());
        var scenario = exitSuccess ? Rec001RehearsalScenario.TemporaryArtifactAfterSuccess : Rec001RehearsalScenario.UpdaterFailed;
        var result = await run.RunAsync(Consent(run.Id, RecoveryConsentPurpose.Backup), scenario, host.Token);

        Assert.Equal(exit, result.UpdaterExitCode);
        Assert.Equal(RecoveryState.UpdateNeedsRestore, result.State);
        Assert.True(Assert.Single(run.ReadHistory()).CanRestore);
        var restored = await run.RestoreAsync(Consent(run.Id, RecoveryConsentPurpose.Restore), host.Token);

        Assert.Equal(RecoveryState.Restored, restored.State);
        Assert.Equal(RecoveryState.Restored, Assert.Single(run.ReadHistory()).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreservesUnexpectedOrNewVendorContentForReview(bool approvedVendorContent)
    {
        using var directory = new RecoveryTestDirectory();
        using var host = new CancellationTokenSource();
        var run = new Rec001Rehearsal(directory.Path, Guid.NewGuid());
        var scenario = approvedVendorContent ? Rec001RehearsalScenario.UpdatedAfterFailure : Rec001RehearsalScenario.UnrecognizedUpdate;
        var result = await run.RunAsync(Consent(run.Id, RecoveryConsentPurpose.Backup), scenario, host.Token);
        var contents = await File.ReadAllBytesAsync(run.ActiveFixturePath);

        Assert.Equal(RecoveryState.UpdateNeedsReview, result.State);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            run.RestoreAsync(Consent(run.Id, RecoveryConsentPurpose.Restore), host.Token));
        Assert.Equal(contents, await File.ReadAllBytesAsync(run.ActiveFixturePath));
    }

    [Fact]
    public async Task HostLossLeavesAnInterruptedJournalThatCanBeReopenedWithFreshConsent()
    {
        using var directory = new RecoveryTestDirectory();
        using var host = new CancellationTokenSource();
        var run = new Rec001Rehearsal(directory.Path, Guid.NewGuid());
        var consent = Consent(run.Id, RecoveryConsentPurpose.Backup);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            run.RunAsync(consent, Rec001RehearsalScenario.Success, host.Token,
                new InlineProgress<RecoveryState>(state => { if (state == RecoveryState.UpdateRunning) host.Cancel(); })));

        var reopened = new Rec001Rehearsal(directory.Path, run.Id);
        Assert.Equal(RecoveryState.Interrupted, Assert.Single(reopened.ReadHistory()).State);
        using var newHost = new CancellationTokenSource();
        await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.RestoreAsync(consent, newHost.Token));
        var restored = await reopened.RestoreAsync(Consent(run.Id, RecoveryConsentPurpose.Restore), newHost.Token);
        Assert.Equal(RecoveryState.Restored, restored.State);
    }

    [Fact]
    public async Task AnInterruptedJournalCannotOverwriteAVendorUpdateThatFinishedAfterHostExit()
    {
        using var directory = new RecoveryTestDirectory();
        using var host = new CancellationTokenSource();
        var run = new Rec001Rehearsal(directory.Path, Guid.NewGuid());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            run.RunAsync(Consent(run.Id, RecoveryConsentPurpose.Backup), Rec001RehearsalScenario.Success, host.Token,
                new InlineProgress<RecoveryState>(state => { if (state == RecoveryState.UpdateRunning) host.Cancel(); })));
        var updated = Rec001Rehearsal.UpdatedBytes.ToArray();
        await File.WriteAllBytesAsync(run.ActiveFixturePath, updated);
        using var newHost = new CancellationTokenSource();

        var history = Assert.Single(run.ReadHistory());
        Assert.Equal(RecoveryState.Interrupted, history.State);
        Assert.Equal(RecoveryRestoreStatus.UpdatedFilePreserved, history.RestoreStatus);
        Assert.False(history.CanRestore);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            run.RestoreAsync(Consent(run.Id, RecoveryConsentPurpose.Restore), newHost.Token));
        Assert.Equal(updated, await File.ReadAllBytesAsync(run.ActiveFixturePath));
    }

    [Fact]
    public async Task RequiresHostLifetimeAndConsentForTheExactRehearsal()
    {
        using var directory = new RecoveryTestDirectory();
        using var host = new CancellationTokenSource();
        var run = new Rec001Rehearsal(directory.Path, Guid.NewGuid());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            run.RunAsync(Consent(run.Id, RecoveryConsentPurpose.Backup), Rec001RehearsalScenario.Success, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            run.RunAsync(Consent(Guid.NewGuid(), RecoveryConsentPurpose.Backup), Rec001RehearsalScenario.Success, host.Token));
        Assert.False(File.Exists(run.ActiveFixturePath));
    }

    [Fact]
    public async Task AJournalWithThePreviousDisclaimerCanBeRestoredWithCurrentConsent()
    {
        using var directory = new RecoveryTestDirectory();
        using var host = new CancellationTokenSource();
        var run = new Rec001Rehearsal(directory.Path, Guid.NewGuid());
        await run.RunAsync(Consent(run.Id, RecoveryConsentPurpose.Backup), Rec001RehearsalScenario.UpdaterFailed, host.Token);
        var journal = Path.Combine(directory.Path, run.Id.ToString("N"), "history", run.Id.ToString("N"), "journal.json");
        var current = await File.ReadAllTextAsync(journal);
        await File.WriteAllTextAsync(journal,
            current.Replace(RecoveryConsent.DisclaimerVersion, RecoveryConsent.PreviousDisclaimerVersion, StringComparison.Ordinal));

        Assert.True(Assert.Single(run.ReadHistory()).CanRestore);
        var restored = await run.RestoreAsync(Consent(run.Id, RecoveryConsentPurpose.Restore), host.Token);
        Assert.Equal(RecoveryConsent.PreviousDisclaimerVersion, restored.Consent?.DisclaimerVersion);
        Assert.Equal(RecoveryConsent.DisclaimerVersion, restored.RestoreConsent?.DisclaimerVersion);
    }

    private static RecoveryConsent Consent(Guid id, RecoveryConsentPurpose purpose) =>
        RecoveryConsent.Capture(RecoveryRegistry.DaybreakRehearsal, id, purpose, RecoveryAcknowledgments.All, DateTimeOffset.UtcNow)!;

    private sealed class InlineProgress<T>(Action<T> callback) : IProgress<T>
    {
        public void Report(T value) => callback(value);
    }
}
