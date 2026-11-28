using System.Globalization;
using System.IO;

namespace MetaQuestTrayTool.Services;

/// <summary>The two headset properties this app pins for CPU and GPU performance levels.</summary>
public static class PerformancePins
{
    public const string CpuProperty = "debug.oculus.cpuLevel";
    public const string GpuProperty = ExperimentalGpuPolicy.PropertyName;

    public static IReadOnlyList<string> Properties { get; } = [CpuProperty, GpuProperty];

    public static bool IsPin(string? name) =>
        string.Equals(name, CpuProperty, StringComparison.Ordinal) || string.Equals(name, GpuProperty, StringComparison.Ordinal);

    /// <summary>
    /// Values this app may write: the standard levels 0-4 offered in the Headset page, and GPU 7 only through the
    /// experimental Quest 3 policy. Levels 5, 6, and 8 are documented by Meta for app requests in specific modes,
    /// not as accepted ADB pins, so they are refused here (GPU-007).
    /// </summary>
    public static bool IsAllowedValue(string name, string? value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var level)
            || !string.Equals(level.ToString(CultureInfo.InvariantCulture), value, StringComparison.Ordinal))
        {
            return false;
        }

        if (level is >= 0 and <= 4)
        {
            return IsPin(name);
        }

        return level == ExperimentalGpuPolicy.MaximumLevel && string.Equals(name, GpuProperty, StringComparison.Ordinal);
    }

    public static string Describe(IReadOnlyDictionary<string, string> pins)
    {
        var parts = new List<string>();
        if (pins.TryGetValue(CpuProperty, out var cpu))
        {
            parts.Add("CPU level " + cpu);
        }

        if (pins.TryGetValue(GpuProperty, out var gpu))
        {
            parts.Add(gpu == "7" ? "GPU level 7 (experimental)" : "GPU level " + gpu);
        }

        return parts.Count == 0 ? "No CPU/GPU level" : string.Join(", ", parts);
    }
}

/// <summary>The CPU/GPU pins this app owns on one headset, taken from the property snapshot.</summary>
public sealed class PerformanceOwnership
{
    public PerformanceOwnership(IReadOnlyDictionary<string, string> pins)
    {
        ArgumentNullException.ThrowIfNull(pins);
        Pins = pins.Where(pair => PerformancePins.IsPin(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }

    public IReadOnlyDictionary<string, string> Pins { get; }

    /// <summary>Experimental GPU level 7 keeps the stricter rule: automatic reapply stays blocked after any end of its watch.</summary>
    public bool IncludesExperimental =>
        Pins.TryGetValue(PerformancePins.GpuProperty, out var gpu)
        && gpu == ExperimentalGpuPolicy.MaximumLevel.ToString(CultureInfo.InvariantCulture);

    public string Description => PerformancePins.Describe(Pins);

    public static PerformanceOwnership ExperimentalGpuLevel7 { get; } = new(new Dictionary<string, string>
    {
        [PerformancePins.GpuProperty] = ExperimentalGpuPolicy.MaximumLevel.ToString(CultureInfo.InvariantCulture)
    });
}

public sealed record PerformancePinRequest
{
    public required string Serial { get; init; }
    public string? Model { get; init; }
    public string? Fingerprint { get; init; }
    public string? BootId { get; init; }

    /// <summary>Pins to write (property name to level). Empty means "no pin requested".</summary>
    public IReadOnlyDictionary<string, string> Pins { get; init; } = new Dictionary<string, string>();

    public HeadsetApplyOrigin Origin { get; init; } = HeadsetApplyOrigin.Explicit;

    /// <summary>
    /// True (Headset page, apply on connect): the request is the complete desired set, and an owned pin that is
    /// no longer requested is restored. False (game profile): only the given pins are written; other owned pins stay.
    /// </summary>
    public bool ReplaceOwnedSet { get; init; } = true;
}

public enum PerformancePinOutcome
{
    /// <summary>No pin was requested and none was owned.</summary>
    NothingRequested,

    /// <summary>Owned pins that are no longer requested were restored; nothing new was written.</summary>
    Released,

    /// <summary>The requested pins were written, read back, and are watched.</summary>
    Applied,

    /// <summary>An automatic apply found the reapply block; nothing was written or restored.</summary>
    SkippedBlocked,

    /// <summary>The thermal pre-check or a missing fingerprint refused the pins; owned pins were restored.</summary>
    Refused
}

public sealed class PerformancePinResult
{
    public PerformancePinOutcome Outcome { get; init; }
    public IReadOnlyList<string> Lines { get; init; } = [];
    public string? Warning { get; init; }
    public PropertyTransactionResult? Transaction { get; init; }
    public PropertyTransactionResult? Release { get; init; }
}

/// <summary>
/// Single entry point for CPU/GPU pins. Every pin (standard 0-4 and experimental GPU 7) is snapshotted through
/// <see cref="AdbPropertyTransactionService"/> so it can be restored exactly, and is owned by the one
/// <see cref="IPerformanceOverrideSession"/> watch. Before a pin is written, battery temperature and Android
/// thermal status are read with the same rules the watch uses; a reading that would make the watch restore
/// refuses the write. Nothing here runs while no pin is requested or owned.
/// </summary>
public sealed class PerformanceOverrideCoordinator
{
    private readonly IHeadsetPropertyStore _store;
    private readonly string? _recoveryPath;
    private readonly IPerformanceOverrideSession? _session;
    private readonly Func<string, ThermalReading> _readThermal;
    private readonly Func<DateTimeOffset> _clock;

    public PerformanceOverrideCoordinator(
        IHeadsetPropertyStore store,
        string? recoveryPath,
        IPerformanceOverrideSession? session,
        Func<string, ThermalReading> readThermal,
        Func<DateTimeOffset>? clock = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _recoveryPath = recoveryPath;
        _session = session;
        _readThermal = readThermal ?? throw new ArgumentNullException(nameof(readThermal));
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    private AdbPropertyTransactionService Transactions() => new(_store, _recoveryPath);

    /// <summary>
    /// One pin operation at a time per recovery file. Without it, a second apply (for example apply-on-connect
    /// while the Headset page applies) suspended the first one's watch and then, failing on the property lock,
    /// started a recovery that undid the first apply's pins.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.OrdinalIgnoreCase);
    public static readonly TimeSpan OperationWait = TimeSpan.FromSeconds(30);

    private SemaphoreSlim Gate() => Gates.GetOrAdd(_recoveryPath ?? "memory:" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_store), _ => new SemaphoreSlim(1, 1));

    public PerformancePinResult Apply(PerformancePinRequest request)
    {
        var gate = Gate();
        if (!gate.Wait(OperationWait))
        {
            return new PerformancePinResult
            {
                Outcome = PerformancePinOutcome.Refused,
                Warning = "CPU/GPU levels were not written: another CPU/GPU operation did not finish within 30 s."
            };
        }

        try
        {
            return ApplyCore(request);
        }
        finally
        {
            gate.Release();
        }
    }

    private PerformancePinResult ApplyCore(PerformancePinRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Serial);
        foreach (var (name, value) in request.Pins)
        {
            if (!PerformancePins.IsAllowedValue(name, value))
            {
                throw new InvalidOperationException($"Refused CPU/GPU pin {name}={value}. Only levels 0-4, and GPU 7 through the experimental Quest 3 option, are written.");
            }
        }

        var transactions = Transactions();
        if (request.Pins.Count > 0)
        {
            // Identity first, before the current watch is touched: a snapshot for another headset or an unreadable
            // recovery file means no pin can be tracked for this one.
            if (transactions.IsRecoveryCorrupt())
            {
                return new PerformancePinResult
                {
                    Outcome = PerformancePinOutcome.Refused,
                    Warning = "CPU/GPU levels were not written: the property recovery file is unreadable, so a new pin could not be tracked. It was left in place for inspection."
                };
            }

            var stored = transactions.StoredSerial();
            if (stored is not null && !string.Equals(stored, request.Serial, StringComparison.Ordinal))
            {
                return new PerformancePinResult
                {
                    Outcome = PerformancePinOutcome.Refused,
                    Warning = "CPU/GPU levels were not written: a snapshot for a different headset is still stored. Connect that headset so this app can restore it, or set the snapshot aside from the Headset page. Nothing was written to either headset."
                };
            }
        }

        var owned = OwnedPins(transactions, request.Serial);
        var release = request.ReplaceOwnedSet
            ? owned.Keys.Where(name => !request.Pins.ContainsKey(name)).ToList()
            : [];

        if (request.Pins.Count == 0 && release.Count == 0)
        {
            if (request.Origin == HeadsetApplyOrigin.Explicit)
            {
                _session?.ClearReapplyBlockAfterExplicitApply();
            }

            return new PerformancePinResult { Outcome = PerformancePinOutcome.NothingRequested };
        }

        if (request.Origin == HeadsetApplyOrigin.Automatic && _session?.AutomaticReapplyBlocked == true)
        {
            return new PerformancePinResult
            {
                Outcome = PerformancePinOutcome.SkippedBlocked,
                Warning = "CPU/GPU levels were not written automatically: thermal protection removed them earlier, or their watch ended. Apply from the Headset page to write them again."
            };
        }

        if (request.Pins.Count == 0)
        {
            var released = Restore(transactions, request, release, "The CPU/GPU levels are no longer requested.");
            return new PerformancePinResult
            {
                Outcome = PerformancePinOutcome.Released,
                Lines = [released.Summary],
                Release = released
            };
        }

        var refusal = ThermalRefusal(request.Serial);
        if (refusal is null && string.IsNullOrWhiteSpace(request.Fingerprint))
        {
            refusal = "The firmware fingerprint was not read, so the snapshot could not be bound to this firmware.";
        }

        if (refusal is not null)
        {
            // The headset is hot or cannot be measured, so every owned pin is removed as well.
            var lines = new List<string>();
            PropertyTransactionResult? released = null;
            if (owned.Count > 0)
            {
                released = Restore(transactions, request, owned.Keys.ToList(), "CPU/GPU levels were refused by the thermal pre-check.");
                lines.Add(released.Summary);
            }

            return new PerformancePinResult
            {
                Outcome = PerformancePinOutcome.Refused,
                Warning = "CPU/GPU levels were not written. " + refusal,
                Lines = lines,
                Release = released
            };
        }

        _session?.PrepareExplicitApply();
        var output = new List<string>();
        PropertyTransactionResult? releaseResult = null;
        if (release.Count > 0)
        {
            releaseResult = transactions.Restore(request.Serial, request.Fingerprint, release, request.BootId);
            output.Add("Released " + PerformancePins.Describe(owned.Where(pair => release.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value)) + ": " + releaseResult.Summary);
        }

        var transaction = transactions.Apply(request.Serial, request.Model, request.Fingerprint, request.Pins, bootId: request.BootId);
        if (transaction.Status != PropertyTransactionStatus.Verified)
        {
            _session?.ExplicitApplyFailed();
            throw new InvalidOperationException(transaction.ToDisplayText());
        }

        foreach (var (name, value) in request.Pins.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            output.Add(name + "=" + value + " (readback verified; clock not measured)");
        }

        var ownership = new PerformanceOwnership(OwnedPins(transactions, request.Serial));
        _session?.BeginExplicit(request.Serial, request.Model, request.Fingerprint, ownership);
        output.Add("Thermal watch active for " + ownership.Description + ": battery temperature and Android thermal status are sampled every "
            + PerformanceThermalPolicy.SampleInterval.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)
            + " s only while a level is pinned. " + PerformanceThermalPolicy.GateDisclaimer);
        return new PerformancePinResult
        {
            Outcome = PerformancePinOutcome.Applied,
            Lines = output,
            Transaction = transaction,
            Release = releaseResult
        };
    }

    /// <summary>
    /// Restores the named owned pins (a game profile ending, for example). Pins that stay owned keep their watch.
    /// </summary>
    public PropertyTransactionResult Release(string serial, string? fingerprint, string? bootId, IReadOnlyCollection<string> names, string? model = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        var gate = Gate();
        if (!gate.Wait(OperationWait))
        {
            return new PropertyTransactionResult
            {
                Status = PropertyTransactionStatus.Failed,
                Summary = "Another headset property operation is in progress. Nothing was written."
            };
        }

        try
        {
            var transactions = Transactions();
            var request = new PerformancePinRequest { Serial = serial, Fingerprint = fingerprint, BootId = bootId, Model = model };
            return Restore(transactions, request, names.Where(PerformancePins.IsPin).ToList(), "A game profile released its CPU/GPU level.");
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The restore the thermal watch runs: every CPU/GPU pin the snapshot tracks for this headset.</summary>
    public PropertyTransactionResult RestoreAllOwned(string serial, string? fingerprint, string? bootId) =>
        Transactions().Restore(serial, fingerprint, PerformancePins.Properties.ToList(), bootId);

    public IReadOnlyDictionary<string, string> OwnedPins(string serial) => OwnedPins(Transactions(), serial);

    private static IReadOnlyDictionary<string, string> OwnedPins(AdbPropertyTransactionService transactions, string serial) =>
        transactions.TrackedAppliedValues(serial)
            .Where(pair => PerformancePins.IsPin(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    private PropertyTransactionResult Restore(
        AdbPropertyTransactionService transactions,
        PerformancePinRequest request,
        IReadOnlyCollection<string> names,
        string reason)
    {
        _session?.StopWithoutRestore(reason);
        var result = transactions.Restore(request.Serial, request.Fingerprint, names, request.BootId);
        var remaining = OwnedPins(transactions, request.Serial);
        if (result.Status == PropertyTransactionStatus.Restored && remaining.Count > 0)
        {
            // Other pins are still owned, so they keep a watch.
            _session?.BeginExplicit(request.Serial, request.Model, request.Fingerprint, new PerformanceOwnership(remaining));
        }
        else
        {
            _session?.NoteRestoreResult(request.Serial, result);
        }

        return result;
    }

    /// <summary>
    /// Startup: a snapshot that still tracks a CPU or GPU pin without an owned watch lease means the process ended
    /// between the write and the watch, or a build before v1.2.1 wrote it. The pin is restored, not trusted.
    /// </summary>
    public static ThermalSessionOutcome? RecoverSnapshotWithoutWatch(PerformanceOverrideGuard guard, string recoveryPath)
    {
        if (!File.Exists(recoveryPath))
        {
            return null;
        }

        try
        {
            var snapshot = System.Text.Json.JsonSerializer.Deserialize<AdbPropertySnapshot>(File.ReadAllText(recoveryPath));
            if (snapshot is null
                || string.IsNullOrWhiteSpace(snapshot.Serial)
                || !string.Equals(snapshot.Owner, AdbPropertyTransactionService.OwnerId, StringComparison.Ordinal)
                || snapshot.Properties is null)
            {
                return null;
            }

            var pins = snapshot.Properties
                .Where(property => property is not null && PerformancePins.IsPin(property.Name) && !string.IsNullOrWhiteSpace(property.AppliedValue))
                .ToDictionary(property => property.Name, property => property.AppliedValue!, StringComparer.Ordinal);
            if (pins.Count == 0)
            {
                return null;
            }

            return guard.RecoverSnapshot(snapshot.Serial, snapshot.Fingerprint, new PerformanceOwnership(pins));
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            return new ThermalSessionOutcome
            {
                RestorationPending = true,
                BlockedAutomaticReapply = true,
                Summary = "The property recovery file could not be read during startup. No CPU/GPU level was written or restored."
            };
        }
    }

    private string? ThermalRefusal(string serial)
    {
        ThermalReading reading;
        try
        {
            reading = _readThermal(serial);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            reading = ThermalReading.Unreachable(_clock(), ex.GetType().Name);
        }

        var decision = PerformanceThermalPolicy.Evaluate(reading, _clock());
        return decision.Action == ThermalGuardAction.Restore ? decision.Reason : null;
    }
}
