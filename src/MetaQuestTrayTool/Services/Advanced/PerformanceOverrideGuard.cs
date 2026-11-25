using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MetaQuestTrayTool.Services;

public enum ThermalGuardAction
{
    Continue,
    Restore
}

public sealed class ThermalReading
{
    public bool HeadsetReachable { get; init; }
    public double? BatteryCelsius { get; init; }
    public string? ThermalStatusText { get; init; }
    public DateTimeOffset SampledUtc { get; init; }
    public string? ReadError { get; init; }

    public static ThermalReading Unreachable(DateTimeOffset sampledUtc, string? error) => new()
    {
        HeadsetReachable = false,
        SampledUtc = sampledUtc,
        ReadError = error
    };
}

public sealed class ThermalGuardDecision
{
    public ThermalGuardAction Action { get; init; }
    public string Reason { get; init; } = string.Empty;
}

/// <summary>
/// Thermal policy for every application-written CPU/GPU pin (standard levels 0-4 and experimental GPU level 7).
/// Meta documents that a pinned level overrides the one-level reduction Horizon OS applies under severe thermal
/// throttling, so any pin this app writes is watched with the same rules. The 45 C figure is an application gate
/// on battery temperature. It is not a CPU/GPU junction limit, not a Meta firmware threshold, and not a claim that
/// temperatures below it are safe.
/// </summary>
public static class PerformanceThermalPolicy
{
    public static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan MaxSampleAge = TimeSpan.FromSeconds(45);
    public const int MaxSamplesPerSession = 1500;

    /// <summary>Restoration retries back off while the headset stays unreachable (GPU-009).</summary>
    public static readonly TimeSpan MaxRetryInterval = TimeSpan.FromMinutes(5);

    public const string GateDisclaimer =
        "The 45 C value is an application gate on battery temperature. It is not CPU or GPU junction temperature, not a firmware thermal limit, and not an established universal hardware safety limit. Meta documents that a pinned CPU or GPU level overrides the one-level reduction Horizon OS applies under severe thermal throttling, which is why this watch also restores at Android thermal status 3 (severe) or higher. This app does not change other firmware or hardware thermal protection.";

    private static readonly Regex SevereStatus = new(
        @"\b(severe|critical|emergency|shutdown)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// AOSP ThermalManagerService prints the overall status as an integer ("Thermal Status: 3").
    /// 0 none, 1 light, 2 moderate, 3 severe, 4 critical, 5 emergency, 6 shutdown.
    /// </summary>
    private static readonly Regex NumericStatus = new(
        @"(?im)^\s*Thermal Status:\s*(?<n>\d+)\s*$",
        RegexOptions.Compiled);

    public const int SevereThermalStatus = 3;

    /// <summary>Parses the overall Android thermal status from a dumpsys thermalservice dump.</summary>
    public static int? ParseThermalStatus(string? dump)
    {
        if (string.IsNullOrWhiteSpace(dump))
        {
            return null;
        }

        var match = NumericStatus.Match(dump);
        return match.Success
            && int.TryParse(match.Groups["n"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var status)
            && status is >= 0 and <= 6
                ? status
                : null;
    }

    public static string DescribeThermalStatus(int? status) => status switch
    {
        0 => "0 (none)",
        1 => "1 (light)",
        2 => "2 (moderate)",
        3 => "3 (severe)",
        4 => "4 (critical)",
        5 => "5 (emergency)",
        6 => "6 (shutdown)",
        _ => "unavailable"
    };

    /// <summary>
    /// Retry delay after a failed restoration: 20 s, 40 s, 80 s, 160 s, then every 5 minutes, so an
    /// unreachable headset costs at most about a dozen adb launches an hour instead of one every 20 s.
    /// </summary>
    public static TimeSpan RetryDelay(int attempt)
    {
        if (attempt <= 0)
        {
            return SampleInterval;
        }

        var seconds = SampleInterval.TotalSeconds * Math.Pow(2, Math.Min(attempt, 10));
        return TimeSpan.FromSeconds(Math.Min(seconds, MaxRetryInterval.TotalSeconds));
    }

    public static ThermalGuardDecision Evaluate(ThermalReading? reading, DateTimeOffset nowUtc)
    {
        if (reading is null || !reading.HeadsetReachable)
        {
            return Restore("The headset could not be read while a CPU/GPU override was active. " + (reading?.ReadError ?? "No sample.") + " Missing telemetry is not treated as safe. " + GateDisclaimer);
        }

        if (nowUtc - reading.SampledUtc > MaxSampleAge)
        {
            return Restore("The battery reading is stale. A stale reading is not treated as safe. " + GateDisclaimer);
        }

        if (reading.BatteryCelsius is not double temperature || double.IsNaN(temperature) || double.IsInfinity(temperature))
        {
            return Restore("Battery temperature was unavailable while a CPU/GPU override was active. A missing reading is not treated as safe. " + GateDisclaimer);
        }

        if (temperature >= ExperimentalGpuPolicy.RefuseAtOrAboveCelsius)
        {
            return Restore(
                $"Battery temperature is {temperature.ToString("0.0", CultureInfo.InvariantCulture)} C, which is at or above the {ExperimentalGpuPolicy.RefuseAtOrAboveCelsius.ToString("0", CultureInfo.InvariantCulture)} C application gate. {GateDisclaimer}");
        }

        if (ParseThermalStatus(reading.ThermalStatusText) is int status)
        {
            // The numeric overall status is authoritative when it is printed; the word match below is only a
            // fallback for builds that do not print it, so an unrelated word in the dump cannot trip the watch.
            if (status >= SevereThermalStatus)
            {
                return Restore($"Android thermal status is {status.ToString(CultureInfo.InvariantCulture)} (3 = severe or higher). " + GateDisclaimer);
            }
        }
        else if (!string.IsNullOrWhiteSpace(reading.ThermalStatusText) && SevereStatus.IsMatch(reading.ThermalStatusText))
        {
            return Restore("The thermal status text reported a severe or higher condition. " + GateDisclaimer);
        }

        return new ThermalGuardDecision
        {
            Action = ThermalGuardAction.Continue,
            Reason = $"Battery temperature {temperature.ToString("0.0", CultureInfo.InvariantCulture)} C is under the application gate. {GateDisclaimer}"
        };
    }

    private static ThermalGuardDecision Restore(string reason) => new()
    {
        Action = ThermalGuardAction.Restore,
        Reason = reason
    };
}

public sealed class ThermalSessionOutcome
{
    public bool Watching { get; init; }
    public bool Restored { get; init; }
    public bool Cancelled { get; init; }
    public bool BlockedAutomaticReapply { get; init; }
    public bool RestorationPending { get; init; }
    public PropertyTransactionStatus? RestorationStatus { get; init; }
    public string Summary { get; init; } = string.Empty;
}

public enum PerformanceOverrideState
{
    /// <summary>No CPU/GPU level is owned by this app; nothing is sampled.</summary>
    None,

    /// <summary>An owned level is applied and the thermal watch samples the headset.</summary>
    Monitoring,

    /// <summary>The owned level was removed; automatic reapply stays blocked until an explicit apply.</summary>
    Blocked,

    /// <summary>A removal did not complete or was refused because the value changed; recovery is kept.</summary>
    RestorationPending
}

/// <summary>Read-only view of the thermal watch for the Headset and Performance pages. Taking it runs no adb command.</summary>
public sealed class PerformanceOverrideStatus
{
    public PerformanceOverrideState State { get; init; }
    public string? Serial { get; init; }
    public string? OwnedDescription { get; init; }
    public DateTimeOffset? LastSampleUtc { get; init; }
    public double? LastBatteryCelsius { get; init; }
    public int? LastThermalStatus { get; init; }
    public string? LastSampleError { get; init; }
    public string? Detail { get; init; }

    public string ToDisplayText(DateTimeOffset nowUtc)
    {
        switch (State)
        {
            case PerformanceOverrideState.Monitoring:
                var owned = OwnedDescription ?? "A CPU/GPU level";
                if (LastSampleUtc is not DateTimeOffset sampled)
                {
                    return owned + " is pinned by this app. Thermal watch active; the first battery and thermal sample is taken within "
                        + PerformanceThermalPolicy.SampleInterval.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)
                        + " s. The property readback is not a clock measurement.";
                }

                var age = nowUtc - sampled;
                var ageText = age < TimeSpan.Zero ? "just now" : age.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s ago";
                var reading = LastSampleError is not null
                    ? "headset not readable (" + LastSampleError + ")"
                    : "battery " + (LastBatteryCelsius is double c ? c.ToString("0.0", CultureInfo.InvariantCulture) + " °C" : "unavailable")
                      + ", Android thermal status " + PerformanceThermalPolicy.DescribeThermalStatus(LastThermalStatus);
                return owned + " is pinned by this app. Thermal watch active; last sample " + ageText + ": " + reading
                    + ". The property readback is not a clock measurement.";
            case PerformanceOverrideState.Blocked:
                return "The pinned CPU/GPU level was removed. Automatic reapply is blocked until you apply from the Headset page. "
                    + (Detail ?? string.Empty);
            case PerformanceOverrideState.RestorationPending:
                return "CPU/GPU level restoration is pending. " + (Detail ?? string.Empty);
            default:
                return "No CPU/GPU level is pinned by this app. The thermal watch is idle and does not poll the headset.";
        }
    }
}

public interface IPerformanceOverrideSession
{
    bool AutomaticReapplyBlocked { get; }
    bool RestorationPending { get; }
    string? PendingSummary { get; }
    PerformanceOverrideStatus Status { get; }
    void PrepareExplicitApply();

    /// <summary>
    /// Starts (or restarts) the watch for the pins in <paramref name="ownership"/>. A null ownership means the
    /// experimental GPU level 7 alone, which is how this API was used before standard pins were watched.
    /// </summary>
    void BeginExplicit(string serial, string? model, string? fingerprint, PerformanceOwnership? ownership = null);
    void ExplicitApplyFailed();
    void StopWithoutRestore(string reason);
    void NoteRestoreResult(string serial, PropertyTransactionResult result);
    ThermalSessionOutcome RestoreOwnedAndStop(string reason, TimeSpan timeout);

    /// <summary>
    /// An explicit apply that writes no thermally watched override still ends the automatic-reapply block,
    /// as long as no restoration is pending. A pending restoration keeps its latch and its retry.
    /// </summary>
    void ClearReapplyBlockAfterExplicitApply();

    /// <summary>
    /// After the user set aside a different headset's snapshot: stops any retry for that headset and drops its
    /// latch. State that belongs to <paramref name="currentSerial"/> is left alone.
    /// </summary>
    void ForgetForeignOwnership(string currentSerial, string reason);
}

/// <summary>
/// One watch per headset for every CPU/GPU level this app pins (standard 0-4 and experimental GPU level 7).
/// It runs only while a pin is owned: it samples battery temperature and Android thermal status every 20 s,
/// restores the owned pins on a trip, on missing, stale, or unreadable telemetry, on its sample budget, on
/// cancellation, and on application exit, and persists a latch so a crash is recovered at the next start.
/// Automatic reapply is blocked after a safety restoration; for experimental level 7 it is blocked after
/// any end of the watch. An explicit apply clears the block.
/// </summary>
public sealed class PerformanceOverrideGuard : IPerformanceOverrideSession, IDisposable
{
    private readonly Func<string, ThermalReading> _read;
    private readonly Func<string, string?, PropertyTransactionResult> _restore;
    private readonly Action<string>? _log;
    private readonly Action<string>? _notify;
    private readonly string? _latchPath;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action<TimeSpan, CancellationToken> _wait;
    private readonly object _gate = new();
    private CancellationTokenSource? _cancel;
    private Task? _task;
    private int _generation;
    private bool _blocked;
    private bool _pending;
    private bool _shutdown;
    private bool _suspendRestore;
    private bool _safetyTripped;
    // Unknown ownership is treated like experimental level 7 (the only pin watched before v1.2.1).
    private bool _blockAfterAnyEnd = true;
    private bool _monitoring;
    private string? _serial;
    private string? _fingerprint;
    private string? _pendingSummary;
    private string? _ownedDescription;
    private ThermalReading? _lastReading;

    public PerformanceOverrideGuard(
        Func<string, ThermalReading> read,
        Func<string, string?, PropertyTransactionResult> restore,
        Action<string>? log = null,
        string? latchPath = null,
        Action<string>? notify = null,
        Func<DateTimeOffset>? clock = null,
        Action<TimeSpan, CancellationToken>? wait = null)
    {
        _read = read ?? throw new ArgumentNullException(nameof(read));
        _restore = restore ?? throw new ArgumentNullException(nameof(restore));
        _log = log;
        _notify = notify;
        _latchPath = string.IsNullOrWhiteSpace(latchPath) ? null : latchPath;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _wait = wait ?? SleepWait;
        _blocked = LoadLatch();
    }

    public bool AutomaticReapplyBlocked
    {
        get { lock (_gate) return _blocked; }
    }

    public bool RestorationPending
    {
        get { lock (_gate) return _pending; }
    }

    public string? PendingSummary
    {
        get { lock (_gate) return _pendingSummary; }
    }

    public bool IsWatching
    {
        get { lock (_gate) return _cancel is not null; }
    }

    public string? ActiveSerial
    {
        get { lock (_gate) return _serial; }
    }

    public ThermalSessionOutcome? LastOutcome { get; private set; }

    public PerformanceOverrideStatus Status
    {
        get
        {
            lock (_gate)
            {
                var state = _pending
                    ? PerformanceOverrideState.RestorationPending
                    : _monitoring
                        ? PerformanceOverrideState.Monitoring
                        : _blocked ? PerformanceOverrideState.Blocked : PerformanceOverrideState.None;
                var reading = state == PerformanceOverrideState.Monitoring ? _lastReading : null;
                return new PerformanceOverrideStatus
                {
                    State = state,
                    Serial = _serial,
                    OwnedDescription = _ownedDescription,
                    LastSampleUtc = reading?.SampledUtc,
                    LastBatteryCelsius = reading?.BatteryCelsius,
                    LastThermalStatus = PerformanceThermalPolicy.ParseThermalStatus(reading?.ThermalStatusText),
                    LastSampleError = reading is { HeadsetReachable: false } ? reading.ReadError ?? "unreachable" : null,
                    Detail = _pendingSummary
                };
            }
        }
    }

    private string Owned
    {
        get { lock (_gate) return _ownedDescription ?? "The CPU/GPU override"; }
    }

    public void AcknowledgeExplicitApply()
    {
        lock (_gate)
        {
            _blocked = false;
            _pending = false;
            _safetyTripped = false;
            _pendingSummary = null;
            _suspendRestore = false;
            DeleteLatch();
        }
    }

    public void ClearReapplyBlockAfterExplicitApply()
    {
        lock (_gate)
        {
            if (_pending)
            {
                return;
            }

            _blocked = false;
            _safetyTripped = false;
            _pendingSummary = null;
            DeleteLatch();
        }
    }

    public void ForgetForeignOwnership(string currentSerial, string reason)
    {
        lock (_gate)
        {
            if (_serial is null || string.Equals(_serial, currentSerial, StringComparison.Ordinal))
            {
                return;
            }

            _generation++;
            _suspendRestore = true;
            _monitoring = false;
            _cancel?.Cancel();
            _blocked = false;
            _pending = false;
            _safetyTripped = false;
            _pendingSummary = null;
            _ownedDescription = null;
            _serial = null;
            _fingerprint = null;
            DeleteLatch();
        }

        _log?.Invoke(reason);
    }

    public void PrepareExplicitApply()
    {
        lock (_gate)
        {
            _generation++;
            _suspendRestore = true;
            _monitoring = false;
            _cancel?.Cancel();
        }
    }

    public void ExplicitApplyFailed()
    {
        string? serial;
        string? fingerprint;
        var resume = false;
        lock (_gate)
        {
            _suspendRestore = false;
            serial = _serial;
            fingerprint = _fingerprint;
            resume = _pending || LeaseSaysOwned();
        }

        if (resume && !string.IsNullOrWhiteSpace(serial))
        {
            EnsureRecoveryLoop(serial, fingerprint, "The explicit CPU/GPU apply did not verify. Restoration of the previous override remains pending.");
        }
    }

    public void BeginExplicit(string serial, string? model, string? fingerprint, PerformanceOwnership? ownership = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ownership ??= PerformanceOwnership.ExperimentalGpuLevel7;
        CancellationToken token;
        CancellationTokenSource started;
        int generation;
        lock (_gate)
        {
            _blocked = false;
            _pending = false;
            _safetyTripped = false;
            _pendingSummary = null;
            _suspendRestore = false;
            _shutdown = false;
            _serial = serial;
            _fingerprint = fingerprint;
            _ownedDescription = ownership.Description;
            _blockAfterAnyEnd = ownership.IncludesExperimental;
            _lastReading = null;
            _monitoring = true;
            _generation++;
            generation = _generation;
            _cancel?.Cancel();
            _cancel = new CancellationTokenSource();
            started = _cancel;
            token = started.Token;
            SaveOwnedLease(serial);
        }

        _log?.Invoke("Thermal watch started for " + ownership.Description + " on " + serial + ". " + PerformanceThermalPolicy.GateDisclaimer);
        _ = model;
        var task = Task.Run(() => Watch(generation, serial, fingerprint, started, token));
        lock (_gate)
        {
            _task = task;
        }
    }

    public void StopWithoutRestore(string reason)
    {
        lock (_gate)
        {
            _generation++;
            _suspendRestore = true;
            _monitoring = false;
            _cancel?.Cancel();
        }

        _log?.Invoke(string.IsNullOrWhiteSpace(reason)
            ? "Thermal watch stopped without a restoration."
            : reason);
    }

    public void NoteRestoreResult(string serial, PropertyTransactionResult result)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ArgumentNullException.ThrowIfNull(result);
        var owned = Owned;
        if (result.Status == PropertyTransactionStatus.Restored)
        {
            lock (_gate)
            {
                _blocked = false;
                _pending = false;
                _safetyTripped = false;
                _pendingSummary = null;
                _suspendRestore = false;
                _monitoring = false;
                _serial = null;
                _fingerprint = null;
                _ownedDescription = null;
                DeleteLatch();
            }

            LastOutcome = new ThermalSessionOutcome
            {
                Restored = true,
                RestorationStatus = result.Status,
                Summary = result.Summary
            };
            return;
        }

        if (result.Status == PropertyTransactionStatus.Conflict)
        {
            lock (_gate)
            {
                _blocked = true;
                _pending = true;
                _monitoring = false;
                _suspendRestore = false;
                _pendingSummary = owned + ": the restore left an externally changed value in place. Automatic reapplication stays blocked. " + result.Summary;
                SaveLatch(serial, _pendingSummary, result.Status, failed: true, owned: false);
            }

            _notify?.Invoke(_pendingSummary!);
            LastOutcome = new ThermalSessionOutcome
            {
                BlockedAutomaticReapply = true,
                RestorationPending = true,
                RestorationStatus = result.Status,
                Summary = _pendingSummary ?? result.Summary
            };
            return;
        }

        var retry = IsRetryable(result);
        lock (_gate)
        {
            _blocked = true;
            _pending = true;
            _monitoring = false;
            _suspendRestore = false;
            _serial = serial;
            _pendingSummary = "Restoration of " + owned + " is pending (" + result.Status + "). " + result.Summary;
            SaveLatch(serial, _pendingSummary, result.Status, failed: true, owned: retry);
        }

        _notify?.Invoke(_pendingSummary!);
        if (retry)
        {
            EnsureRecoveryLoop(serial, _fingerprint, _pendingSummary);
        }
    }

    private static bool IsRetryable(PropertyTransactionResult result)
    {
        if (result.Status == PropertyTransactionStatus.Incomplete)
        {
            return true;
        }

        if (result.Status != PropertyTransactionStatus.Failed)
        {
            return false;
        }

        var summary = result.Summary ?? string.Empty;
        return summary.Contains("could not be read", StringComparison.OrdinalIgnoreCase)
            || summary.Contains("in progress", StringComparison.OrdinalIgnoreCase)
            || summary.Contains("Thermal restoration failed", StringComparison.OrdinalIgnoreCase);
    }

    public ThermalSessionOutcome RestoreOwnedAndStop(string reason, TimeSpan timeout)
    {
        Task? task;
        lock (_gate)
        {
            _shutdown = true;
            _suspendRestore = false;
            _monitoring = false;
            task = _task;
            _cancel?.Cancel();
        }

        if (task is not null)
        {
            try
            {
                task.Wait(timeout);
            }
            catch (AggregateException)
            {
            }
        }

        if (LeaseNeedsRestore(out var serial, out var fingerprint, out _))
        {
            return CompleteRestore(serial, fingerprint, _restore, reason, generation: null, stopWatch: true, safetyTrip: false);
        }

        return LastOutcome ?? new ThermalSessionOutcome
        {
            Summary = string.IsNullOrWhiteSpace(reason)
                ? "No owned CPU/GPU override was active."
                : reason
        };
    }

    /// <summary>
    /// Startup found a snapshot that tracks a CPU/GPU level without an active watch (for example the process
    /// ended between the write and the start of the watch). The level is restored. A null ownership is treated
    /// as experimental level 7, which keeps automatic reapply blocked afterwards.
    /// </summary>
    public ThermalSessionOutcome? RecoverSnapshot(string serial, string? fingerprint, PerformanceOwnership? ownership = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ownership ??= PerformanceOwnership.ExperimentalGpuLevel7;
        lock (_gate)
        {
            if (_cancel is not null)
            {
                return null;
            }

            _serial = serial;
            _fingerprint = fingerprint;
            _ownedDescription = ownership.Description;
            _blockAfterAnyEnd = ownership.IncludesExperimental;
            _blocked = _blocked || _blockAfterAnyEnd;
            _pending = true;
            _pendingSummary = "A stored headset snapshot still tracks " + ownership.Description + " without an active thermal watch.";
            SaveLatch(serial, _pendingSummary, PropertyTransactionStatus.Incomplete, failed: true, owned: true);
        }

        var outcome = CompleteRestore(
            serial,
            fingerprint,
            _restore,
            "Startup found a stored snapshot for " + ownership.Description + " without an active thermal watch. " + PerformanceThermalPolicy.GateDisclaimer,
            generation: null,
            stopWatch: true,
            safetyTrip: false);
        if (outcome.RestorationStatus == PropertyTransactionStatus.Incomplete
            || (outcome.RestorationStatus == PropertyTransactionStatus.Failed
                && outcome.Summary.Contains("could not be read", StringComparison.OrdinalIgnoreCase)))
        {
            EnsureRecoveryLoop(serial, fingerprint, outcome.Summary);
        }

        return outcome;
    }

    public ThermalSessionOutcome? RecoverPendingLease()
    {
        if (!LeaseNeedsRestore(out var serial, out var fingerprint, out var owned))
        {
            return null;
        }

        var outcome = CompleteRestore(
            serial,
            fingerprint,
            _restore,
            "Startup found " + owned + " still owned by this app. Restoration was attempted. " + PerformanceThermalPolicy.GateDisclaimer,
            generation: null,
            stopWatch: true,
            safetyTrip: false);
        if (outcome.RestorationStatus == PropertyTransactionStatus.Incomplete
            || (outcome.RestorationStatus == PropertyTransactionStatus.Failed
                && (outcome.Summary.Contains("could not be read", StringComparison.OrdinalIgnoreCase)
                    || outcome.Summary.Contains("in progress", StringComparison.OrdinalIgnoreCase)
                    || outcome.Summary.Contains("Thermal restoration failed", StringComparison.OrdinalIgnoreCase))))
        {
            EnsureRecoveryLoop(serial, fingerprint, outcome.Summary);
        }

        return outcome;
    }

    public ThermalSessionOutcome Run(
        string serial,
        string? fingerprint,
        Func<string, ThermalReading> read,
        Func<string, string?, PropertyTransactionResult> restore,
        Func<DateTimeOffset> clock,
        Action<TimeSpan, CancellationToken> wait,
        CancellationToken cancellation,
        Func<bool>? stillOwner = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(restore);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(wait);
        if (AutomaticReapplyBlocked && stillOwner is null)
        {
            return new ThermalSessionOutcome
            {
                BlockedAutomaticReapply = true,
                Summary = "Automatic reapplication of " + Owned + " is blocked because its thermal watch ended or thermal protection removed it. Apply it again from the Headset page if you still want it. " + PerformanceThermalPolicy.GateDisclaimer
            };
        }

        var samples = 0;
        while (samples < PerformanceThermalPolicy.MaxSamplesPerSession)
        {
            if (cancellation.IsCancellationRequested || OwnerEnded(stillOwner))
            {
                return EndOwnedWatch(serial, fingerprint, restore, stillOwner, cancellation);
            }

            wait(PerformanceThermalPolicy.SampleInterval, cancellation);
            if (cancellation.IsCancellationRequested || OwnerEnded(stillOwner))
            {
                return EndOwnedWatch(serial, fingerprint, restore, stillOwner, cancellation);
            }

            samples++;
            ThermalReading reading;
            try
            {
                reading = read(serial);
            }
            catch (Exception ex)
            {
                reading = ThermalReading.Unreachable(clock(), ex.GetType().Name);
            }

            if (stillOwner is null || stillOwner())
            {
                lock (_gate)
                {
                    _lastReading = reading;
                }
            }

            var decision = PerformanceThermalPolicy.Evaluate(reading, clock());
            if (decision.Action == ThermalGuardAction.Continue)
            {
                continue;
            }

            var restored = CompleteRestore(serial, fingerprint, restore, Owned + " is being removed by thermal protection. " + decision.Reason, generation: null, stopWatch: false, safetyTrip: true);
            if (!restored.Summary.Contains("superseded", StringComparison.OrdinalIgnoreCase))
            {
                _notify?.Invoke(restored.Summary);
            }

            return restored;
        }

        return CompleteRestore(
            serial,
            fingerprint,
            restore,
            "The thermal watch reached its sample budget and is restoring " + Owned + ". " + PerformanceThermalPolicy.GateDisclaimer,
            generation: null,
            stopWatch: false,
            safetyTrip: false);
    }

    public void Dispose() => RestoreOwnedAndStop("Thermal watch disposed.", TimeSpan.FromSeconds(5));

    private void Watch(int generation, string serial, string? fingerprint, CancellationTokenSource started, CancellationToken token)
    {
        ThermalSessionOutcome outcome;
        try
        {
            outcome = Run(serial, fingerprint, _read, _restore, _clock, _wait, token, () => IsGeneration(generation));
            var attempt = 0;
            while (ShouldRetry(outcome) && IsGeneration(generation) && !_shutdown)
            {
                _wait(PerformanceThermalPolicy.RetryDelay(attempt++), token);
                if (!IsGeneration(generation))
                {
                    break;
                }

                outcome = CompleteRestore(
                    serial,
                    fingerprint,
                    _restore,
                    "Retrying restoration of " + Owned + ". " + PerformanceThermalPolicy.GateDisclaimer,
                    generation,
                    stopWatch: false,
                    safetyTrip: false);
            }
        }
        catch (Exception ex)
        {
            outcome = IsGeneration(generation)
                ? CompleteRestore(serial, fingerprint, _restore, "The thermal watch failed (" + ex.GetType().Name + "). " + PerformanceThermalPolicy.GateDisclaimer, generation, stopWatch: false, safetyTrip: true)
                : Superseded();
            _log?.Invoke("Thermal watch failed: " + ex.GetType().Name);
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_cancel, started))
                {
                    _cancel.Dispose();
                    _cancel = null;
                    _monitoring = false;
                }
                else
                {
                    started.Dispose();
                }
            }
        }

        Publish(outcome);
        _log?.Invoke(outcome.Summary);
    }

    private void EnsureRecoveryLoop(string serial, string? fingerprint, string reason)
    {
        CancellationToken token;
        CancellationTokenSource started;
        int generation;
        lock (_gate)
        {
            if (_shutdown)
            {
                return;
            }

            _generation++;
            generation = _generation;
            _suspendRestore = false;
            _monitoring = false;
            _serial = serial;
            _fingerprint = fingerprint;
            _cancel?.Cancel();
            _cancel = new CancellationTokenSource();
            started = _cancel;
            token = started.Token;
            SaveLatch(serial, reason, PropertyTransactionStatus.Incomplete, failed: true, owned: true);
        }

        var task = Task.Run(() =>
        {
            var outcome = new ThermalSessionOutcome
            {
                RestorationPending = true,
                BlockedAutomaticReapply = true,
                Summary = reason
            };
            try
            {
                var attempt = 0;
                while (IsGeneration(generation) && !_shutdown)
                {
                    outcome = CompleteRestore(serial, fingerprint, _restore, reason, generation, stopWatch: false, safetyTrip: false);
                    if (outcome.Restored || outcome.RestorationStatus == PropertyTransactionStatus.Conflict || !IsGeneration(generation) || _shutdown)
                    {
                        break;
                    }

                    _wait(PerformanceThermalPolicy.RetryDelay(attempt++), token);
                }
            }
            catch (Exception ex)
            {
                _log?.Invoke("CPU/GPU restoration retry failed: " + ex.GetType().Name);
            }
            finally
            {
                lock (_gate)
                {
                    if (ReferenceEquals(_cancel, started))
                    {
                        _cancel.Dispose();
                        _cancel = null;
                    }
                    else
                    {
                        started.Dispose();
                    }
                }
            }

            Publish(outcome);
        });
        lock (_gate)
        {
            _task = task;
        }
    }

    private ThermalSessionOutcome EndOwnedWatch(
        string serial,
        string? fingerprint,
        Func<string, string?, PropertyTransactionResult> restore,
        Func<bool>? stillOwner,
        CancellationToken cancellation)
    {
        if (stillOwner is not null && !stillOwner())
        {
            return Superseded();
        }

        var outcome = CompleteRestore(
            serial,
            fingerprint,
            restore,
            "The thermal watch ended. " + Owned + " is being restored so it cannot remain active without this watch. " + PerformanceThermalPolicy.GateDisclaimer,
            generation: null,
            stopWatch: true,
            safetyTrip: false);
        return new ThermalSessionOutcome
        {
            Restored = outcome.Restored,
            Cancelled = cancellation.IsCancellationRequested,
            BlockedAutomaticReapply = outcome.BlockedAutomaticReapply,
            RestorationPending = outcome.RestorationPending,
            RestorationStatus = outcome.RestorationStatus,
            Summary = outcome.Summary
        };
    }

    private static bool OwnerEnded(Func<bool>? stillOwner) => stillOwner is not null && !stillOwner();

    private static bool ShouldRetry(ThermalSessionOutcome outcome) =>
        !outcome.Restored
        && outcome.RestorationStatus is PropertyTransactionStatus.Failed or PropertyTransactionStatus.Incomplete
        && !outcome.Summary.Contains("superseded", StringComparison.OrdinalIgnoreCase);

    private bool IsGeneration(int generation)
    {
        lock (_gate) return _generation == generation && !_suspendRestore;
    }

    private void Publish(ThermalSessionOutcome outcome)
    {
        lock (_gate)
        {
            LastOutcome = outcome;
        }
    }

    private static ThermalSessionOutcome Superseded() => new()
    {
        Cancelled = true,
        Summary = "Thermal watch superseded. This watch did not restore."
    };

    private ThermalSessionOutcome CompleteRestore(
        string serial,
        string? fingerprint,
        Func<string, string?, PropertyTransactionResult> restore,
        string reason,
        int? generation,
        bool stopWatch,
        bool safetyTrip)
    {
        lock (_gate)
        {
            if (_suspendRestore || (generation is int expected && expected != _generation))
            {
                return Superseded();
            }
        }

        PropertyTransactionResult result;
        try
        {
            result = restore(serial, fingerprint);
        }
        catch (Exception ex)
        {
            result = new PropertyTransactionResult
            {
                Status = PropertyTransactionStatus.Failed,
                Summary = "Thermal restoration failed (" + ex.GetType().Name + ")."
            };
        }

        var restored = result.Status == PropertyTransactionStatus.Restored;
        var failed = !restored && result.Status != PropertyTransactionStatus.Conflict;
        bool blocked;
        lock (_gate)
        {
            if (_suspendRestore || (generation is int expected && expected != _generation))
            {
                return Superseded();
            }

            _safetyTripped = _safetyTripped || safetyTrip;
            // A safety restoration blocks automatic reapply. Experimental level 7 stays blocked after any end of
            // its watch. A failed or refused restoration also blocks until it is resolved.
            _blocked = restored ? (_blocked || _safetyTripped || _blockAfterAnyEnd) : true;
            blocked = _blocked;
            _pending = !restored;
            _monitoring = false;
            _serial = serial;
            _fingerprint = fingerprint;
            _pendingSummary = !restored
                ? reason + " Restoration is pending. Status: " + result.Status + ". " + result.Summary
                : _safetyTripped ? reason : null;
            if (restored && !_blocked)
            {
                DeleteLatch();
                _ownedDescription = null;
            }
            else
            {
                SaveLatch(serial, reason, result.Status, failed: !restored, owned: failed);
            }

            if (stopWatch)
            {
                _cancel?.Cancel();
            }
        }

        var summary = reason + " Restoration status: " + result.Status + ". " + result.Summary;
        summary += failed
            ? " The failure was recorded. Automatic reapplication stays blocked."
            : blocked
                ? " Automatic reapplication stays blocked until an explicit Headset page apply."
                : " The levels may be applied again automatically on the next headset connection.";
        var outcome = new ThermalSessionOutcome
        {
            Restored = restored,
            RestorationStatus = result.Status,
            BlockedAutomaticReapply = blocked,
            RestorationPending = failed,
            Summary = summary
        };
        Publish(outcome);
        return outcome;
    }

    private static void SleepWait(TimeSpan delay, CancellationToken cancellation)
    {
        var remaining = delay;
        while (remaining > TimeSpan.Zero)
        {
            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            var slice = remaining > TimeSpan.FromMilliseconds(200) ? TimeSpan.FromMilliseconds(200) : remaining;
            Thread.Sleep(slice);
            remaining -= slice;
        }
    }

    private bool LeaseNeedsRestore(out string serial, out string? fingerprint, out string owned)
    {
        serial = string.Empty;
        fingerprint = null;
        owned = "the CPU/GPU override";
        var latch = ReadLatch();
        if (latch is null || string.IsNullOrWhiteSpace(latch.Serial))
        {
            return false;
        }

        if (!latch.Owned)
        {
            return false;
        }

        serial = latch.Serial;
        fingerprint = latch.Fingerprint;
        owned = latch.OwnedDescription ?? owned;
        return true;
    }

    private bool LeaseSaysOwned()
    {
        var latch = ReadLatch();
        return latch is not null && (latch.Owned || latch.RestorationFailed);
    }

    private bool LoadLatch()
    {
        var latch = ReadLatch();
        if (latch is null)
        {
            return _latchPath is not null && File.Exists(_latchPath);
        }

        _pending = latch.RestorationFailed || latch.Owned;
        _pendingSummary = latch.Reason;
        _serial = latch.Serial;
        _fingerprint = latch.Fingerprint;
        _ownedDescription = latch.OwnedDescription;
        // Latches written before standard pins were watched only covered GPU level 7.
        _blockAfterAnyEnd = latch.Experimental ?? true;
        _safetyTripped = latch.SafetyTrip ?? latch.Blocked;
        return latch.Blocked || latch.Owned || latch.RestorationFailed;
    }

    private ThermalLatchFile? ReadLatch()
    {
        if (_latchPath is null || !File.Exists(_latchPath))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ThermalLatchFile>(File.ReadAllText(_latchPath));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Fail closed: an unreadable latch blocks automatic reapplication and writes nothing.
            // The guard is created during application startup, so this must not throw.
            _pending = true;
            _pendingSummary = "The thermal recovery file is unreadable (" + ex.GetType().Name + "). Automatic CPU/GPU level reapplication stays blocked and nothing was written.";
            return null;
        }
    }

    private void SaveOwnedLease(string serial)
    {
        SaveLatch(serial, (_ownedDescription ?? "A CPU/GPU level") + " is owned by an active thermal watch.", PropertyTransactionStatus.Verified, failed: false, owned: true, blocked: false);
    }

    private void SaveLatch(string serial, string reason, PropertyTransactionStatus status, bool failed, bool owned, bool blocked = true)
    {
        if (_latchPath is null)
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(_latchPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temp = _latchPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new ThermalLatchFile
            {
                Blocked = blocked,
                Owned = owned,
                RestorationFailed = failed,
                Serial = serial,
                Fingerprint = _fingerprint,
                Reason = reason,
                RestorationStatus = status.ToString(),
                OwnedDescription = _ownedDescription,
                Experimental = _blockAfterAnyEnd,
                SafetyTrip = _safetyTripped
            }));
            if (File.Exists(_latchPath))
            {
                File.Replace(temp, _latchPath, null);
            }
            else
            {
                File.Move(temp, _latchPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Invoke("Could not persist the thermal restoration latch (" + ex.GetType().Name + "). The in-memory block still applies.");
        }
    }

    private void DeleteLatch()
    {
        if (_latchPath is null || !File.Exists(_latchPath))
        {
            return;
        }

        try
        {
            File.Delete(_latchPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed class ThermalLatchFile
    {
        public bool Blocked { get; set; }
        public bool Owned { get; set; }
        public bool RestorationFailed { get; set; }
        public string? Serial { get; set; }
        public string? Fingerprint { get; set; }
        public string? Reason { get; set; }
        public string? RestorationStatus { get; set; }

        /// <summary>Human-readable pins, for example "CPU level 4, GPU level 4". Absent in older latches.</summary>
        public string? OwnedDescription { get; set; }

        /// <summary>True when the owned set included experimental GPU level 7. Absent (treated as true) in older latches.</summary>
        public bool? Experimental { get; set; }

        /// <summary>True when a thermal or telemetry trip removed the pins. Absent in older latches.</summary>
        public bool? SafetyTrip { get; set; }
    }
}
