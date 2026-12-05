using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MetaQuestTrayTool.Services.Recovery;

internal enum RecoveryState
{
    BackupPreparing, BackupVerified, RestorePending, Restored, Interrupted, Cancelled, Failed, VendorGuidanceOpened, Unreadable,
    UpdateApplying, UpdateRunning, UpdateVerified, UpdateNeedsRestore, UpdateNeedsReview
}

internal enum RecoveryRestoreStatus
{
    None, Ready, OriginalIntact, BackupUnavailable, ActiveFileUnavailable, ActiveFileChanged,
    UpdatedFilePreserved, InsufficientSpace
}

// A future implementation supplies these from compiled code. The journal cannot select a root,
// introduce a target, grant elevation or turn on a recovery definition.
internal sealed record RecoveryTarget(string RecoveryId, string Directory, string FileName,
    string OriginalSha256, string ExpectedChangedSha256)
{
    internal bool Accepts(string? original, string? changed) =>
        RecoveryFiles.HashEquals(OriginalSha256, original) && RecoveryFiles.HashEquals(ExpectedChangedSha256, changed);
}

internal sealed record RecoveryRecord(Guid Id, string RecoveryId, string? FileName, RecoveryState State,
    DateTimeOffset UpdatedAtUtc, string? OriginalSha256 = null, string? ExpectedChangedSha256 = null,
    RecoveryConsentRecord? Consent = null, RecoveryConsentRecord? RestoreConsent = null, Guid? StagingId = null,
    int SchemaVersion = 1, int? UpdaterExitCode = null)
{
    [JsonIgnore] public RecoveryRestoreStatus RestoreStatus { get; init; }
    [JsonIgnore] public bool CanRestore => RestoreStatus is RecoveryRestoreStatus.Ready or RecoveryRestoreStatus.OriginalIntact;
}

internal sealed class RecoveryRestorePermit(Guid operationId, DateTimeOffset? issuedAt = null)
{
    private readonly DateTimeOffset _issuedAt = issuedAt ?? DateTimeOffset.UtcNow;
    private int _used;

    internal void Consume(Guid id)
    {
        var age = DateTimeOffset.UtcNow - _issuedAt;
        if (id != operationId || age < TimeSpan.Zero || age > TimeSpan.FromMinutes(5)
            || Interlocked.Exchange(ref _used, 1) != 0)
            throw new InvalidOperationException("Confirm this restoration before continuing.");
    }
}

internal sealed class RecoveryStore(string historyRoot, Func<string, long> availableSpace, params RecoveryTarget[] targets)
{
    private const int DiskFullHResult = unchecked((int)0x80070070);
    private const string JournalName = "journal.json";
    private const string BackupName = "original.bin";
    private const int JournalLimit = 8192;
    private const int HistoryLimit = 64;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<RecoveryState>(allowIntegerValues: false) }
    };

    internal RecoveryStore(string historyRoot, params RecoveryTarget[] targets)
        : this(historyRoot, path => new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace, targets)
    {
    }

    internal IReadOnlyList<RecoveryRecord> ReadHistory(CancellationToken token = default)
    {
        try
        {
            using var root = RecoveryFiles.PinDirectory(historyRoot);
            using var gate = OpenGate(create: false);
            var entries = new List<RecoveryRecord>();
            foreach (var directory in EnumerateOperationDirectories())
            {
                token.ThrowIfCancellationRequested();
                var id = Guid.ParseExact(Path.GetFileName(directory), "N");
                try
                {
                    using var pinned = RecoveryFiles.PinDirectory(directory);
                    var item = ReadRecord(id, directory);
                    var interrupted = item.State is RecoveryState.BackupPreparing or RecoveryState.RestorePending
                        or RecoveryState.UpdateApplying or RecoveryState.UpdateRunning;
                    if (item.State == RecoveryState.UpdateVerified &&
                        !RecoveryFiles.HashEquals(TryReadArtifact(RehearsalTarget(item), token)?.Hash, Rec001Rehearsal.UpdatedHash))
                        item = item with { State = RecoveryState.UpdateNeedsReview };
                    entries.Add(item with
                    {
                        State = interrupted ? RecoveryState.Interrupted : item.State,
                        RestoreStatus = AssessRestore(item, directory, token)
                    });
                }
                catch (Exception ex) when (RecoveryFiles.IsFileError(ex) || ex is JsonException)
                {
                    entries.Add(new(id, "Unknown", null, RecoveryState.Unreadable, DateTimeOffset.MinValue));
                }
            }
            return entries.OrderByDescending(entry => entry.UpdatedAtUtc).ToArray();
        }
        catch (Exception ex) when (RecoveryFiles.IsMissing(ex)) { return []; }
    }

    internal void RecordVendorGuidanceOpened()
    {
        using var root = RecoveryFiles.PinDirectory(historyRoot, create: true);
        using var gate = OpenGate();
        var entry = new RecoveryRecord(Guid.NewGuid(), RecoveryRegistry.VendorProcedureId, null,
            RecoveryState.VendorGuidanceOpened, DateTimeOffset.UtcNow);
        using var directory = RecoveryFiles.PinDirectory(OperationDirectory(entry.Id, create: true), create: true);
        WriteRecord(entry);
    }

    internal async Task<RecoveryRecord> BackupAsync(string id, string fileName, string originalSha256,
        string expectedChangedSha256, CancellationToken token, RecoveryConsent? consent = null, Guid? operationId = null)
    {
        var target = TryTarget(id, fileName) ?? throw new InvalidOperationException("This recovery target is unavailable.");
        if (!target.Accepts(originalSha256, expectedChangedSha256))
            throw new InvalidDataException("The target requires its approved before and after fingerprints.");
        token.ThrowIfCancellationRequested();
        using var root = RecoveryFiles.PinDirectory(historyRoot, create: true);
        using var gate = OpenGate();
        using var targetDirectory = RecoveryFiles.PinDirectory(target.Directory);
        var entryId = operationId ?? Guid.NewGuid();
        var directory = OperationDirectory(entryId, create: true);
        if (entryId == Guid.Empty || Directory.Exists(directory) || File.Exists(directory))
            throw new InvalidOperationException("The recovery operation identity is unavailable.");
        var definition = RecoveryRegistry.FindOperation(id);
        var consentRecord = definition?.Consent == RecoveryConsentKind.PerOperationDisclaimer
            ? (consent ?? throw new InvalidOperationException("Fresh experimental recovery consent is required."))
                .Consume(id, entryId, RecoveryConsentPurpose.Backup, DateTimeOffset.UtcNow)
            : null;
        var entry = new RecoveryRecord(entryId, id, fileName, RecoveryState.BackupPreparing, DateTimeOffset.UtcNow,
            originalSha256, expectedChangedSha256, consentRecord);
        using var pinned = RecoveryFiles.PinDirectory(directory, create: true);
        WriteRecord(entry);
        try
        {
            var backup = Path.Combine(directory, BackupName);
            await CopyVerifiedAsync(Path.Combine(target.Directory, target.FileName), backup, originalSha256, token);
            token.ThrowIfCancellationRequested();
            return WriteRecord(entry with { State = RecoveryState.BackupVerified });
        }
        catch (OperationCanceledException)
        {
            WriteRecord(entry with { State = RecoveryState.Cancelled });
            throw;
        }
        catch (Exception ex) when (RecoveryFiles.IsFileError(ex))
        {
            WriteRecord(entry with { State = RecoveryState.Failed });
            throw;
        }
    }

    internal async Task<RecoveryRecord> RestoreAsync(Guid operationId, RecoveryRestorePermit permit,
        Func<bool> disruptiveOperationBlocked, CancellationToken token, RecoveryConsent? consent = null)
    {
        permit.Consume(operationId);
        CheckRestoreAllowed();
        using var root = RecoveryFiles.PinDirectory(historyRoot);
        using var gate = OpenGate();
        var directory = OperationDirectory(operationId);
        using var pinned = RecoveryFiles.PinDirectory(directory);
        var entry = ReadRecord(operationId, directory);
        var target = TryTarget(entry.RecoveryId, entry.FileName);
        if (target is null || !IsRestorable(entry))
            throw new InvalidOperationException("This recovery has no approved, verified restoration target.");
        if (RecoveryRegistry.FindOperation(entry.RecoveryId)?.Consent == RecoveryConsentKind.PerOperationDisclaimer)
        {
            entry = entry with { RestoreConsent = (consent ?? throw new InvalidOperationException("Fresh experimental recovery consent is required."))
                .Consume(entry.RecoveryId, operationId, RecoveryConsentPurpose.Restore, DateTimeOffset.UtcNow) };
        }

        var destination = Path.Combine(target.Directory, target.FileName);
        var backup = Path.Combine(directory, BackupName);
        using var targetDirectory = RecoveryFiles.PinDirectory(target.Directory);
        await using var verifiedBackup = await OpenVerifiedAsync(backup, entry.OriginalSha256!, token);
        var observed = await ReadHashAsync(destination, token);
        if (RecoveryFiles.HashEquals(observed, entry.OriginalSha256))
            return WriteRecord(entry with { State = RecoveryState.Restored });
        if (!RecoveryFiles.HashEquals(observed, entry.ExpectedChangedSha256))
            throw new InvalidDataException("The destination has changed. Restoration requires the exact expected file.");

        var stagingId = entry.StagingId ?? Guid.NewGuid();
        var temporary = Path.Combine(target.Directory, $".mqt-recovery-{stagingId:N}.tmp");
        var ownsTemporary = false;
        try
        {
            // The pending state is durable before touching the target. A crash can leave the staged file.
            // Reuse a complete stage. A partial one is left in place and the retry uses a fresh name.
            if (entry.StagingId is not null && File.Exists(temporary))
            {
                var staged = await ReadHashAsync(temporary, token);
                ownsTemporary = RecoveryFiles.HashEquals(staged, entry.OriginalSha256);
                if (!ownsTemporary)
                {
                    stagingId = Guid.NewGuid();
                    temporary = Path.Combine(target.Directory, $".mqt-recovery-{stagingId:N}.tmp");
                }
            }
            entry = WriteRecord(entry with { State = RecoveryState.RestorePending, StagingId = stagingId });
            if (!ownsTemporary)
            {
                await CopyVerifiedAsync(verifiedBackup, temporary, entry.OriginalSha256!, token);
                ownsTemporary = true;
            }

            var beforeReplace = await ReadHashAsync(destination, token);
            if (!RecoveryFiles.HashEquals(beforeReplace, entry.ExpectedChangedSha256))
                throw new InvalidDataException("The destination changed during recovery.");
            CheckRestoreAllowed();
            File.Replace(temporary, destination, null);
            ownsTemporary = false;
            // Finish an already committed atomic replacement even if the user cancels at this point.
            var restored = await ReadHashAsync(destination, CancellationToken.None);
            if (!RecoveryFiles.HashEquals(restored, entry.OriginalSha256))
                throw new InvalidDataException("Post-restoration verification failed. The backup was kept.");
            return WriteRecord(entry with { State = RecoveryState.Restored });
        }
        finally
        {
            if (ownsTemporary)
                File.Delete(temporary);
        }

        void CheckRestoreAllowed()
        {
            token.ThrowIfCancellationRequested();
            if (disruptiveOperationBlocked())
                throw new InvalidOperationException("Restoration is unavailable during an active or unverified PCVR session.");
        }
    }

    internal async Task BeginRehearsalUpdateAsync(Guid id, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var root = RecoveryFiles.PinDirectory(historyRoot);
        using var gate = OpenGate();
        var directory = OperationDirectory(id);
        using var pinned = RecoveryFiles.PinDirectory(directory);
        var entry = ReadRecord(id, directory);
        var target = RehearsalTarget(entry);
        if (entry.State != RecoveryState.BackupVerified)
            throw new InvalidOperationException("The rehearsal needs a verified backup.");
        await using var verified = await OpenVerifiedAsync(Path.Combine(directory, BackupName), Rec001Rehearsal.OriginalHash, token)
            .ConfigureAwait(false);

        entry = WriteRecord(entry with { State = RecoveryState.UpdateApplying });
        await ReplaceRehearsalFixtureAsync(target, Rec001Rehearsal.OriginalHash, Rec001Rehearsal.TemporaryBytes, token)
            .ConfigureAwait(false);
        WriteRecord(entry with { State = RecoveryState.UpdateRunning });
    }

    internal async Task<RecoveryRecord> CompleteRehearsalUpdateAsync(Guid id, Rec001RehearsalScenario scenario, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var root = RecoveryFiles.PinDirectory(historyRoot);
        using var gate = OpenGate();
        var directory = OperationDirectory(id);
        using var pinned = RecoveryFiles.PinDirectory(directory);
        var entry = ReadRecord(id, directory);
        var target = RehearsalTarget(entry);
        if (entry.State != RecoveryState.UpdateRunning)
            throw new InvalidOperationException("The rehearsal update is not running.");
        var (replacement, exit) = scenario switch
        {
            Rec001RehearsalScenario.Success => (Rec001Rehearsal.UpdatedBytes, 0),
            Rec001RehearsalScenario.UpdaterFailed => (ReadOnlyMemory<byte>.Empty, 11),
            Rec001RehearsalScenario.TemporaryArtifactAfterSuccess => (ReadOnlyMemory<byte>.Empty, 0),
            Rec001RehearsalScenario.UpdatedAfterFailure => (Rec001Rehearsal.UpdatedBytes, 11),
            Rec001RehearsalScenario.UnrecognizedUpdate => (Rec001Rehearsal.UnrecognizedBytes, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        if (!replacement.IsEmpty)
            await ReplaceRehearsalFixtureAsync(target, Rec001Rehearsal.TemporaryHash, replacement, token).ConfigureAwait(false);
        var actual = await ReadHashAsync(target, CancellationToken.None).ConfigureAwait(false);
        var state = exit == 0 && RecoveryFiles.HashEquals(actual, Rec001Rehearsal.UpdatedHash) ? RecoveryState.UpdateVerified
            : RecoveryFiles.HashEquals(actual, Rec001Rehearsal.TemporaryHash) ? RecoveryState.UpdateNeedsRestore
            : RecoveryState.UpdateNeedsReview;
        return WriteRecord(entry with { State = state, UpdaterExitCode = exit });
    }

    private string RehearsalTarget(RecoveryRecord entry)
    {
        var target = TryTarget(entry.RecoveryId, entry.FileName);
        if (entry.RecoveryId != RecoveryRegistry.DaybreakRehearsal.Id || target is null)
            throw new InvalidOperationException("Only the fixed disposable rehearsal fixture can be used here.");
        return Path.Combine(target.Directory, target.FileName);
    }

    private async Task ReplaceRehearsalFixtureAsync(string target, string expected, ReadOnlyMemory<byte> payload, CancellationToken token)
    {
        var directory = Path.GetDirectoryName(target)!;
        using var pinned = RecoveryFiles.PinDirectory(directory);
        var staging = Path.Combine(directory, $".rehearsal-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            RequireCopySpace(staging, payload.Length);
            await using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             4096, FileOptions.Asynchronous))
            {
                created = true;
                await stream.WriteAsync(payload, token).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            var staged = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload.Span));
            if (!RecoveryFiles.HashEquals(await ReadHashAsync(staging, token).ConfigureAwait(false), staged)
                || !RecoveryFiles.HashEquals(await ReadHashAsync(target, token).ConfigureAwait(false), expected))
                throw new InvalidDataException("The staged rehearsal artifact or active fixture changed.");
            token.ThrowIfCancellationRequested();
            File.Replace(staging, target, null);
            created = false;
            if (!RecoveryFiles.HashEquals(await ReadHashAsync(target, CancellationToken.None).ConfigureAwait(false), staged))
                throw new InvalidDataException("The replaced rehearsal artifact could not be verified.");
        }
        finally
        {
            if (created)
                File.Delete(staging);
        }
    }

    private RecoveryTarget? TryTarget(string recoveryId, string? name)
    {
        if (RecoveryRegistry.FindOperation(recoveryId)?.OperationAvailable == false
            || name is null || name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || name.EndsWith('.') || name.EndsWith(' '))
            return null;
        var target = targets.SingleOrDefault(target => target.RecoveryId == recoveryId
            && string.Equals(target.FileName, name, StringComparison.Ordinal));
        if (target is not null && recoveryId == RecoveryRegistry.DaybreakRehearsal.Id)
        {
            var expectedFolder = Path.Combine(Path.GetDirectoryName(historyRoot)!, "installation");
            if (target.FileName != Rec001Rehearsal.FixtureName
                || !target.Accepts(Rec001Rehearsal.OriginalHash, Rec001Rehearsal.TemporaryHash)
                || !string.Equals(target.Directory, expectedFolder, StringComparison.OrdinalIgnoreCase))
                return null;
        }
        return target;
    }

    private static bool IsRestorable(RecoveryRecord entry) =>
        (entry.State is RecoveryState.BackupVerified or RecoveryState.RestorePending
            or RecoveryState.UpdateApplying or RecoveryState.UpdateRunning or RecoveryState.UpdateNeedsRestore)
        && RecoveryFiles.IsSha256(entry.OriginalSha256) && RecoveryFiles.IsSha256(entry.ExpectedChangedSha256);

    private RecoveryRestoreStatus AssessRestore(RecoveryRecord entry, string directory, CancellationToken token)
    {
        if (!IsRestorable(entry) || TryTarget(entry.RecoveryId, entry.FileName) is not { } target)
            return RecoveryRestoreStatus.None;

        var destination = Path.Combine(target.Directory, target.FileName);
        var active = TryReadArtifact(destination, token);
        if (active is null)
            return RecoveryRestoreStatus.ActiveFileUnavailable;
        if (entry.RecoveryId == RecoveryRegistry.DaybreakRehearsal.Id
            && RecoveryFiles.HashEquals(active.Value.Hash, Rec001Rehearsal.UpdatedHash))
            return RecoveryRestoreStatus.UpdatedFilePreserved;
        var originalIntact = RecoveryFiles.HashEquals(active.Value.Hash, entry.OriginalSha256);
        if (!originalIntact && !RecoveryFiles.HashEquals(active.Value.Hash, entry.ExpectedChangedSha256))
            return RecoveryRestoreStatus.ActiveFileChanged;
        if (TryReadArtifact(Path.Combine(directory, BackupName), token) is not { } backup
            || !RecoveryFiles.HashEquals(backup.Hash, entry.OriginalSha256))
            return RecoveryRestoreStatus.BackupUnavailable;
        if (originalIntact)
            return RecoveryRestoreStatus.OriginalIntact;

        try
        {
            if (File.GetAttributes(destination).HasFlag(FileAttributes.ReadOnly))
                return RecoveryRestoreStatus.ActiveFileUnavailable;
            if (entry.StagingId is { } stage
                && RecoveryFiles.HashEquals(TryReadArtifact(
                    Path.Combine(target.Directory, $".mqt-recovery-{stage:N}.tmp"), token)?.Hash, entry.OriginalSha256))
                return RecoveryRestoreStatus.Ready;
            return availableSpace(destination) < backup.Length
                ? RecoveryRestoreStatus.InsufficientSpace : RecoveryRestoreStatus.Ready;
        }
        catch (Exception ex) when (RecoveryFiles.IsFileError(ex))
        {
            return RecoveryRestoreStatus.ActiveFileUnavailable;
        }
    }

    private static (string Hash, long Length)? TryReadArtifact(string path, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            using var stream = RecoveryFiles.OpenRead(path);
            var hash = RecoveryFiles.HashAsync(stream, token).GetAwaiter().GetResult();
            return (hash, stream.Length);
        }
        catch (Exception ex) when (RecoveryFiles.IsFileError(ex)) { return null; }
    }

    private IEnumerable<string> EnumerateOperationDirectories()
    {
        var options = new EnumerationOptions { AttributesToSkip = 0, MaxRecursionDepth = 0 };
        return Directory.EnumerateDirectories(historyRoot, "*", options).Take(HistoryLimit + 1)
            .Where(path => Guid.TryParseExact(Path.GetFileName(path), "N", out _));
    }

    private string OperationDirectory(Guid id, bool create = false)
    {
        if (create && EnumerateOperationDirectories().Count() >= HistoryLimit)
            throw new InvalidOperationException("Recovery history is full. Existing backups were retained.");
        return Path.Combine(historyRoot, id.ToString("N"));
    }

    private FileStream OpenGate(bool create = true)
    {
        var path = Path.Combine(historyRoot, ".journal.lock");
        // This handle is used exclusively for sharing semantics. It never writes bytes.
        return RecoveryFiles.OpenGate(path, create);
    }

    private RecoveryRecord ReadRecord(Guid id, string directory)
    {
        using var stream = RecoveryFiles.OpenRead(Path.Combine(directory, JournalName));
        if (stream.Length is 0 or > JournalLimit)
            throw new InvalidDataException("Invalid recovery journal size.");
        using var document = JsonDocument.Parse(stream);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid recovery journal.");
        var fields = new HashSet<string>(StringComparer.Ordinal);
        if (document.RootElement.EnumerateObject().Any(property => !fields.Add(property.Name)))
            throw new InvalidDataException("Duplicate recovery journal field.");
        var item = document.RootElement.Deserialize<RecoveryRecord>(Json);
        if (item is null || item.Id != id || item.Id == Guid.Empty || item.SchemaVersion != 1 || item.UpdatedAtUtc == default
            || item.UpdatedAtUtc > DateTimeOffset.UtcNow.AddMinutes(5) || !HasValidOperation(item))
            throw new InvalidDataException("The recovery journal failed validation.");
        return item;
    }

    private bool HasValidOperation(RecoveryRecord item)
    {
        if (item.State == RecoveryState.VendorGuidanceOpened)
            return item.RecoveryId == RecoveryRegistry.VendorProcedureId && item.FileName is null && item.StagingId is null
                && item.OriginalSha256 is null && item.ExpectedChangedSha256 is null && item.Consent is null && item.RestoreConsent is null;
        var target = TryTarget(item.RecoveryId, item.FileName);
        if (target is null || !target.Accepts(item.OriginalSha256, item.ExpectedChangedSha256)
            || item.State is RecoveryState.Unreadable or RecoveryState.Interrupted || item.StagingId == Guid.Empty)
            return false;
        if (item.State is RecoveryState.UpdateApplying or RecoveryState.UpdateRunning or RecoveryState.UpdateVerified
            or RecoveryState.UpdateNeedsRestore or RecoveryState.UpdateNeedsReview)
        {
            if (item.RecoveryId != RecoveryRegistry.DaybreakRehearsal.Id)
                return false;
            if (item.State == RecoveryState.UpdateVerified && item.UpdaterExitCode != 0)
                return false;
        }
        var needsConsent = RecoveryRegistry.FindOperation(item.RecoveryId)?.Consent == RecoveryConsentKind.PerOperationDisclaimer;
        if (!needsConsent)
            return item.Consent is null && item.RestoreConsent is null;
        return item.Consent?.Matches(item, RecoveryConsentPurpose.Backup) == true
            && (item.State is not (RecoveryState.RestorePending or RecoveryState.Restored)
                || item.RestoreConsent?.Matches(item, RecoveryConsentPurpose.Restore) == true);
    }

    private RecoveryRecord WriteRecord(RecoveryRecord record)
    {
        var updated = record with { UpdatedAtUtc = DateTimeOffset.UtcNow };
        var directory = OperationDirectory(record.Id);
        var staging = Path.Combine(directory, $".journal-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(stream, updated, Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(staging, Path.Combine(directory, JournalName), overwrite: true);
            created = false;
            return updated;
        }
        finally
        {
            if (created)
                File.Delete(staging);
        }
    }

    private static async Task<string> ReadHashAsync(string file, CancellationToken token)
    {
        await using var stream = RecoveryFiles.OpenRead(file);
        return await RecoveryFiles.HashAsync(stream, token);
    }

    private static async Task<FileStream> OpenVerifiedAsync(string file, string expected, CancellationToken token)
    {
        var stream = RecoveryFiles.OpenRead(file);
        try
        {
            if (!RecoveryFiles.HashEquals(await RecoveryFiles.HashAsync(stream, token), expected))
                throw new InvalidDataException("A recovery file failed SHA-256 verification.");
            stream.Position = 0;
            return stream;
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    private async Task CopyVerifiedAsync(string source, string destination, string expected, CancellationToken token)
    {
        await using var input = await OpenVerifiedAsync(source, expected, token);
        await CopyVerifiedAsync(input, destination, expected, token);
    }

    private async Task CopyVerifiedAsync(FileStream input, string destination, string expected, CancellationToken token)
    {
        var created = false;
        try
        {
            RequireCopySpace(destination, input.Length);
            await using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16384, useAsync: true))
            {
                created = true;
                input.Position = 0;
                await input.CopyToAsync(output, token);
                await output.FlushAsync(token);
                output.Flush(flushToDisk: true);
            }
            if (!RecoveryFiles.HashEquals(await ReadHashAsync(destination, token), expected))
                throw new InvalidDataException("A recovery copy failed SHA-256 verification.");
        }
        catch
        {
            if (created)
                File.Delete(destination);
            throw;
        }
    }

    private void RequireCopySpace(string destination, long bytes)
    {
        if (availableSpace(destination) < bytes)
            throw new IOException("The recovery workspace has insufficient free space.", DiskFullHResult);
    }
}
