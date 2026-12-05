using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MetaQuestTrayTool.Services.Recovery;

internal enum RecoveryState
{
    BackupPreparing, BackupVerified, RestorePending, Restored, Interrupted, Cancelled, Failed, VendorGuidanceOpened, Unreadable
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
    int SchemaVersion = 1)
{
    [JsonIgnore] public bool CanRestore { get; init; }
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

internal sealed class RecoveryStore(string historyRoot, params RecoveryTarget[] targets)
{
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
                    var interrupted = item.State is RecoveryState.BackupPreparing or RecoveryState.RestorePending;
                    entries.Add(item with
                    {
                        State = interrupted ? RecoveryState.Interrupted : item.State,
                        CanRestore = IsRestorable(item)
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
        var definition = RecoveryRegistry.KnownIssues.SingleOrDefault(item => item.Id == id);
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
        if (RecoveryRegistry.KnownIssues.Any(item => item.Id == entry.RecoveryId
            && item.Consent == RecoveryConsentKind.PerOperationDisclaimer))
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

    private RecoveryTarget? TryTarget(string recoveryId, string? name)
    {
        if (RecoveryRegistry.KnownIssues.Any(item => item.Id == recoveryId && !item.OperationAvailable)
            || name is null || name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || name.EndsWith('.') || name.EndsWith(' '))
            return null;
        return targets.SingleOrDefault(target => target.RecoveryId == recoveryId
            && string.Equals(target.FileName, name, StringComparison.Ordinal));
    }

    private static bool IsRestorable(RecoveryRecord entry) =>
        (entry.State is RecoveryState.BackupVerified or RecoveryState.RestorePending)
        && RecoveryFiles.IsSha256(entry.OriginalSha256) && RecoveryFiles.IsSha256(entry.ExpectedChangedSha256);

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
        var needsConsent = RecoveryRegistry.KnownIssues.Any(issue => issue.Id == item.RecoveryId
            && issue.Consent == RecoveryConsentKind.PerOperationDisclaimer);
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

    private static async Task CopyVerifiedAsync(string source, string destination, string expected, CancellationToken token)
    {
        await using var input = await OpenVerifiedAsync(source, expected, token);
        await CopyVerifiedAsync(input, destination, expected, token);
    }

    private static async Task CopyVerifiedAsync(FileStream input, string destination, string expected, CancellationToken token)
    {
        var created = false;
        try
        {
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
}
