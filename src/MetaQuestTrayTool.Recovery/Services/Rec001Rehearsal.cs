using System.IO;
using System.Security.Cryptography;

namespace MetaQuestTrayTool.Services.Recovery;

internal enum Rec001RehearsalScenario
{
    Success, UpdaterFailed, TemporaryArtifactAfterSuccess, UpdatedAfterFailure, UnrecognizedUpdate
}

/// <summary>The local development rehearsal has no inputs for an installer, DLL, command, or Meta installation.</summary>
internal sealed class Rec001Rehearsal
{
    internal const string FixtureName = "synthetic-daybreak.fixture";
    internal const int HistoryLimit = 24;
    private static ReadOnlySpan<byte> OriginalBytes => "SYNTHETIC REC-001 vendor original 210.0.0.99.541"u8;
    internal static readonly ReadOnlyMemory<byte> TemporaryBytes = "SYNTHETIC REC-001 temporary artifact"u8.ToArray();
    internal static readonly ReadOnlyMemory<byte> UpdatedBytes = "SYNTHETIC REC-001 vendor replacement 210.0.0.139.541"u8.ToArray();
    internal static readonly ReadOnlyMemory<byte> UnrecognizedBytes = "SYNTHETIC REC-001 unrecognized replacement"u8.ToArray();
    internal static readonly string OriginalHash = Convert.ToHexString(SHA256.HashData(OriginalBytes));
    internal static readonly string TemporaryHash = Convert.ToHexString(SHA256.HashData(TemporaryBytes.Span));
    internal static readonly string UpdatedHash = Convert.ToHexString(SHA256.HashData(UpdatedBytes.Span));

    private static string RecoveryId => RecoveryRegistry.DaybreakRehearsal.Id;
    private readonly string _laboratoryRoot;
    private readonly string _installation;
    private readonly RecoveryStore _store;

    internal Rec001Rehearsal(string laboratoryRoot, Guid id)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("The rehearsal requires its own operation identity.", nameof(id));
        Id = id;
        _laboratoryRoot = RecoveryFiles.LocalPath(laboratoryRoot);
        var root = Path.Combine(_laboratoryRoot, id.ToString("N"));
        _installation = Path.Combine(root, "installation");
        _store = new RecoveryStore(Path.Combine(root, "history"),
            new RecoveryTarget(RecoveryId, _installation, FixtureName, OriginalHash, TemporaryHash));
    }

    internal Guid Id { get; }
    internal string ActiveFixturePath => Path.Combine(_installation, FixtureName);

    internal IReadOnlyList<RecoveryRecord> ReadHistory(CancellationToken token = default) => _store.ReadHistory(token);

    internal async Task<RecoveryRecord> RunAsync(RecoveryConsent consent, Rec001RehearsalScenario scenario,
        CancellationToken hostLifetime, IProgress<RecoveryState>? progress = null)
    {
        RequireHost(hostLifetime);
        if (!Enum.IsDefined(scenario))
            throw new ArgumentOutOfRangeException(nameof(scenario));
        if (!consent.IsFreshFor(RecoveryId, Id, RecoveryConsentPurpose.Backup, DateTimeOffset.UtcNow))
            throw new InvalidOperationException("Authorize this rehearsal before starting.");

        using var laboratory = RecoveryFiles.PinDirectory(_laboratoryRoot, create: true);
        if (Directory.EnumerateFileSystemEntries(_laboratoryRoot).Take(HistoryLimit).Count() >= HistoryLimit)
            throw new InvalidOperationException("The development rehearsal history is full. Existing journals were kept.");
        using var installation = RecoveryFiles.PinDirectory(_installation, create: true);
        // CreateNew prevents restarting over a previously used fixture or any interrupted operation.
        using (var file = new FileStream(ActiveFixturePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            file.Write(OriginalBytes);
            file.Flush(flushToDisk: true);
        }
        progress?.Report(RecoveryState.BackupPreparing);
        await _store.BackupAsync(RecoveryId, FixtureName, OriginalHash, TemporaryHash, hostLifetime, consent, Id)
            .ConfigureAwait(false);
        progress?.Report(RecoveryState.BackupVerified);
        await _store.BeginRehearsalUpdateAsync(Id, hostLifetime).ConfigureAwait(false);
        progress?.Report(RecoveryState.UpdateRunning);

        // Simulate the narrow updater contract inside this fixture. Exit 0 is insufficient for success.
        var result = await _store.CompleteRehearsalUpdateAsync(Id, scenario, hostLifetime).ConfigureAwait(false);
        progress?.Report(result.State);
        return result;
    }

    internal Task<RecoveryRecord> RestoreAsync(RecoveryConsent consent, CancellationToken hostLifetime)
    {
        RequireHost(hostLifetime);
        return _store.RestoreAsync(Id, new RecoveryRestorePermit(Id), () => hostLifetime.IsCancellationRequested,
            hostLifetime, consent);
    }

    private static void RequireHost(CancellationToken hostLifetime)
    {
        if (!hostLifetime.CanBeCanceled)
            throw new InvalidOperationException("The development rehearsal requires an authenticated host lifetime.");
        hostLifetime.ThrowIfCancellationRequested();
    }
}
