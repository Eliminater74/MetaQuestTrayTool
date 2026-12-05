using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using MetaQuestTrayTool.Services.Recovery;

namespace MetaQuestTrayTool.Tests;

public sealed class RecoveryStoreTests
{
    [Fact]
    public async Task RestoresOnlyTheOriginalVerifiedBytesAndPersistsHistory()
    {
        using var fixture = new RecoveryTestDirectory();
        var target = fixture.File("test.bin", "original");
        var store = fixture.Store();
        var record = await store.BackupAsync("TEST-001", "test.bin", Hash("original"), Hash("changed"), default);
        File.WriteAllText(target, "changed");

        var restored = await fixture.Store().RestoreAsync(record.Id, new RecoveryRestorePermit(record.Id), () => false, default);

        Assert.Equal("original", File.ReadAllText(target));
        Assert.Equal(RecoveryState.Restored, restored.State);
        Assert.Equal(RecoveryState.Restored, Assert.Single(fixture.Store().ReadHistory()).State);
    }

    [Fact]
    public async Task RefusesToOverwriteUnexpectedDestinationOrUseATamperedBackup()
    {
        using var fixture = new RecoveryTestDirectory();
        var target = fixture.File("test.bin", "original");
        var store = fixture.Store();
        var record = await store.BackupAsync("TEST-001", "test.bin", Hash("original"), Hash("changed"), default);
        var permit = new RecoveryRestorePermit(record.Id);
        File.WriteAllText(target, "unrelated");

        await Assert.ThrowsAsync<InvalidDataException>(() => store.RestoreAsync(record.Id, permit, () => false, default));
        Assert.Equal("unrelated", File.ReadAllText(target));
        File.WriteAllText(target, "changed");
        File.WriteAllText(Path.Combine(fixture.Path, "history", record.Id.ToString("N"), "original.bin"), "tampered");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.RestoreAsync(record.Id, new(record.Id), () => false, default));
        Assert.Equal("changed", File.ReadAllText(target));
    }

    [Fact]
    public async Task RefusesActiveGameplayWrongPermitAndReusedConsent()
    {
        using var fixture = new RecoveryTestDirectory();
        var target = fixture.File("test.bin", "original");
        var store = fixture.Store();
        var record = await store.BackupAsync("TEST-001", "test.bin", Hash("original"), Hash("changed"), default);
        File.WriteAllText(target, "changed");
        var permit = new RecoveryRestorePermit(record.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.RestoreAsync(record.Id, permit, () => true, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.RestoreAsync(record.Id, new(Guid.NewGuid()), () => false, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.RestoreAsync(record.Id, permit, () => false, default));
        Assert.Equal("changed", File.ReadAllText(target));
    }

    [Fact]
    public async Task ReplacingBothBackupAndJournalCannotSubstituteAnUnapprovedOriginal()
    {
        using var fixture = new RecoveryTestDirectory();
        var target = fixture.File("test.bin", "original");
        var store = fixture.Store();
        var record = await store.BackupAsync("TEST-001", "test.bin", Hash("original"), Hash("changed"), default);
        File.WriteAllText(target, "changed");
        var directory = Path.Combine(fixture.Path, "history", record.Id.ToString("N"));
        var journal = Path.Combine(directory, "journal.json");
        File.WriteAllText(Path.Combine(directory, "original.bin"), "substitute");
        File.WriteAllText(journal, File.ReadAllText(journal).Replace(Hash("original"), Hash("substitute")));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            store.RestoreAsync(record.Id, new(record.Id), () => false, default));
        Assert.Equal(RecoveryState.Unreadable, Assert.Single(store.ReadHistory()).State);
        Assert.Equal("changed", File.ReadAllText(target));
    }

    [Fact]
    public void LegacyVendorHistoryIsReadableAndDuplicateJournalFieldsAreRejected()
    {
        using var fixture = new RecoveryTestDirectory();
        var store = fixture.Store();
        store.RecordVendorGuidanceOpened();
        var entry = Assert.Single(store.ReadHistory());
        var journal = Path.Combine(fixture.Path, "history", entry.Id.ToString("N"), "journal.json");
        var legacy = File.ReadAllText(journal).Replace(",\n  \"SchemaVersion\": 1", "");
        File.WriteAllText(journal, legacy);
        Assert.Equal(RecoveryState.VendorGuidanceOpened, Assert.Single(store.ReadHistory()).State);
        File.WriteAllText(journal, legacy.Insert(1, "\n  \"State\": \"Restored\","));
        Assert.Equal(RecoveryState.Unreadable, Assert.Single(store.ReadHistory()).State);
    }

    [Fact]
    public async Task RestorationPermissionExpiresBeforeAnyFileIsReplaced()
    {
        using var fixture = new RecoveryTestDirectory();
        var target = fixture.File("test.bin", "original");
        var store = fixture.Store();
        var record = await store.BackupAsync("TEST-001", "test.bin", Hash("original"), Hash("changed"), default);
        File.WriteAllText(target, "changed");
        var stale = new RecoveryRestorePermit(record.Id, DateTimeOffset.UtcNow.AddMinutes(-6));

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.RestoreAsync(record.Id, stale, () => false, default));
        Assert.Equal("changed", File.ReadAllText(target));
    }

    [Fact]
    public async Task PcvrBecomingActiveWhileStagingPreventsReplacementAndAllowsRetry()
    {
        using var fixture = new RecoveryTestDirectory();
        var target = fixture.File("test.bin", "original");
        var store = fixture.Store();
        var record = await store.BackupAsync("TEST-001", "test.bin", Hash("original"), Hash("changed"), default);
        File.WriteAllText(target, "changed");
        var checks = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.RestoreAsync(record.Id, new(record.Id), () => ++checks >= 2, default));
        Assert.Equal("changed", File.ReadAllText(target));
        Assert.Equal(RecoveryState.Interrupted, Assert.Single(store.ReadHistory()).State);
        Assert.Equal(RecoveryState.Restored,
            (await store.RestoreAsync(record.Id, new(record.Id), () => false, default)).State);
    }

    [Fact]
    public async Task InterruptedRestoreIsRecognizedAndRequiresAFreshPermit()
    {
        using var fixture = new RecoveryTestDirectory();
        var target = fixture.File("test.bin", "original");
        var store = fixture.Store();
        var record = await store.BackupAsync("TEST-001", "test.bin", Hash("original"), Hash("changed"), default);
        File.WriteAllText(target, "changed");
        var journal = Path.Combine(fixture.Path, "history", record.Id.ToString("N"), "journal.json");
        var staging = Guid.NewGuid();
        var partial = Path.Combine(fixture.Path, "target", $".mqt-recovery-{staging:N}.tmp");
        File.WriteAllText(partial, "part");
        File.WriteAllText(journal, File.ReadAllText(journal).Replace("BackupVerified", "RestorePending")
            .Replace("\"StagingId\": null", $"\"StagingId\": \"{staging:D}\""));

        Assert.Equal(RecoveryState.Interrupted, Assert.Single(fixture.Store().ReadHistory()).State);
        var restored = await fixture.Store().RestoreAsync(record.Id, new(record.Id), () => false, default);
        Assert.Equal(RecoveryState.Restored, restored.State);
        Assert.Equal("original", File.ReadAllText(target));
        Assert.Equal("part", File.ReadAllText(partial));
    }

    [Theory]
    [InlineData(@"..\test.bin")]
    [InlineData(@"sub\..\test.bin")]
    [InlineData(@"C:\test.bin")]
    [InlineData("test.bin:stream")]
    [InlineData("test.bin.")]
    public async Task RefusesTargetPathsOutsideTheCompiledAllowlist(string relative)
    {
        using var fixture = new RecoveryTestDirectory();
        var store = fixture.Store();
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.BackupAsync(
            "TEST-001", relative, Hash("original"), Hash("changed"), default));
    }

    [Fact]
    public async Task RefusesAnAllowedFileLinkedOutsideTheTargetDirectory()
    {
        using var fixture = new RecoveryTestDirectory();
        var target = fixture.File("other.bin", "original");
        var link = Path.Combine(fixture.Path, "target", "test.bin");
        // Windows Developer Mode and elevated test runners can create symlinks. The directory junction
        // test below exercises reparse refusal on standard-token hosts that cannot create symlinks.
        try { File.CreateSymbolicLink(link, target); }
        catch (IOException ex) when ((ex.HResult & 0xffff) == 1314) { return; }
        await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Store().BackupAsync(
            "TEST-001", "test.bin", Hash("original"), Hash("changed"), default));
    }

    [Fact]
    public async Task RefusesADirectoryJunctionEvenWhenTheTargetFileHasTheExpectedHash()
    {
        using var fixture = new RecoveryTestDirectory();
        var external = Path.Combine(fixture.Path, "other");
        Directory.CreateDirectory(external);
        File.WriteAllText(Path.Combine(external, "test.bin"), "original");
        var link = Path.Combine(fixture.Path, "target");
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            ArgumentList = { "/c", "mklink", "/J", link, external },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true
        })!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await process.WaitForExitAsync(timeout.Token);
        Assert.Equal(0, process.ExitCode);
        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Store().BackupAsync(
                "TEST-001", "test.bin", Hash("original"), Hash("changed"), default));
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public async Task ValidConsentCannotEnableAnUnapprovedRecovery()
    {
        using var fixture = new RecoveryTestDirectory();
        fixture.File("test.bin", "original");
        var store = new RecoveryStore(Path.Combine(fixture.Path, "history"),
            new RecoveryTarget("REC-001", Path.Combine(fixture.Path, "target"), "test.bin", Hash("original"), Hash("changed")));
        var id = Guid.NewGuid();
        var consent = RecoveryConsent.Capture(RecoveryRegistry.Daybreak, id, RecoveryConsentPurpose.Backup,
            RecoveryAcknowledgments.All, DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.BackupAsync("REC-001", "test.bin", Hash("original"), Hash("changed"), default, consent, id));
        Assert.Empty(store.ReadHistory());
    }

    [Fact]
    public async Task AWrongOriginalHashCannotCreateARestorableBackup()
    {
        using var fixture = new RecoveryTestDirectory();
        fixture.File("test.bin", "different");
        var store = fixture.Store();
        await Assert.ThrowsAsync<InvalidDataException>(() => store.BackupAsync(
            "TEST-001", "test.bin", Hash("original"), Hash("changed"), default));
        Assert.DoesNotContain(store.ReadHistory(), entry => entry.State == RecoveryState.BackupVerified);
    }

    internal static string Hash(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
}

internal sealed class RecoveryTestDirectory : IDisposable
{
    public RecoveryTestDirectory() => Path = Directory.CreateTempSubdirectory("mqt-recovery-").FullName;

    public string Path { get; }

    public string File(string name, string content)
    {
        var target = Directory.CreateDirectory(System.IO.Path.Combine(Path, "target"));
        var file = System.IO.Path.Combine(target.FullName, name);
        System.IO.File.WriteAllText(file, content);
        return file;
    }

    public RecoveryStore Store() => new(System.IO.Path.Combine(Path, "history"),
        new RecoveryTarget("TEST-001", System.IO.Path.Combine(Path, "target"), "test.bin",
            RecoveryStoreTests.Hash("original"), RecoveryStoreTests.Hash("changed")));

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
