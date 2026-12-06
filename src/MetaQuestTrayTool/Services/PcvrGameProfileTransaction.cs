using System.ComponentModel;
using System.IO;
using System.Security;
using System.Text.Json;
using System.Text.Json.Serialization;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

public enum PcvrGameProfileStatus
{
    NoChange,
    Applied,
    Restored,
    PreservedUserChange,
    Deferred,
    Unavailable,
    Failed
}

public sealed record PcvrGameProfileResult(PcvrGameProfileStatus Status, string Message, bool RecoveryPending = false)
{
    public bool Success => Status is not (PcvrGameProfileStatus.Deferred or PcvrGameProfileStatus.Unavailable or PcvrGameProfileStatus.Failed);
}

public sealed record PcvrGameProfileProcess(int ProcessId, DateTimeOffset Started);

/// <summary>Owns a single game power-plan change until the session or restart recovery releases it.</summary>
public sealed class PcvrGameProfileTransaction
{
    private const int JournalVersion = 1;
    private const int MaxJournalBytes = 4096;
    private const string ElevatedMessage = "Game profile power switching requires the unelevated tray.";
    private const string LegacyAutomationMessage = "Turn off automatic switching in Windows Power Options to use game profile power plans.";
    private static readonly JsonSerializerOptions JournalJson = new()
    {
        MaxDepth = 5,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly Func<IReadOnlyList<PowerPlanInfo>> _listPlans;
    private readonly Action<Guid> _setActivePlan;
    private readonly Func<bool> _legacyPowerAutomationEnabled;
    private readonly Func<bool> _writesAllowed;
    private readonly string _journalPath;
    private readonly object _gate;
    private volatile JournalState? _journalState;

    public PcvrGameProfileTransaction(PowerPlanService power, string? journalPath = null,
        Func<bool>? globalPowerAutomationEnabled = null)
        : this(power.ListPlans, power.ChangeActivePlan,
            journalPath ?? Path.Combine(AppPaths.AppDataDirectory, "pcvr-game-power-recovery.json"),
            globalPowerAutomationEnabled, () => !UnelevatedProcessLauncher.IsCurrentProcessElevated(),
            power.OperationGate)
    {
    }

    internal PcvrGameProfileTransaction(Func<IReadOnlyList<PowerPlanInfo>> listPlans, Action<Guid> setActivePlan,
        string journalPath, Func<bool>? globalPowerAutomationEnabled = null, Func<bool>? writesAllowed = null,
        object? operationGate = null)
    {
        _listPlans = listPlans;
        _setActivePlan = setActivePlan;
        _journalPath = Path.GetFullPath(journalPath);
        _legacyPowerAutomationEnabled = globalPowerAutomationEnabled ?? (() => false);
        _writesAllowed = writesAllowed ?? (() => true);
        _gate = operationGate ?? new object();
    }

    public bool HasPendingRecovery => ReadJournal().HasPending;
    public string? PendingGameKey => ReadJournal().Entry?.GameKey;
    public PcvrGameProfileProcess? PendingProcess => ReadJournal().Entry?.Process;

    public string Describe(GameProfile? profile)
    {
        if (profile?.PowerPlanGuid is not Guid plan || plan == Guid.Empty)
            return "Choose a Windows power plan in the profile editor to enable a reversible game setting.";
        if (!_writesAllowed())
            return ElevatedMessage;
        if (_legacyPowerAutomationEnabled())
            return LegacyAutomationMessage;
        if (HasPendingRecovery)
            return "An existing game power-plan change still owns recovery.";

        return "Windows power plan can be applied before launch and restored when the game ends. Headset and runtime settings are unavailable for reversible game sessions.";
    }

    public DateTimeOffset? PendingLaunchSince => ReadJournal().Entry is { WriteIntent: true } journal
        ? journal.DispatchRequested ?? journal.PreparedAt : null;

    public PcvrGameProfileResult Begin(Guid sessionId, GameProfile profile, string gameKey, Func<bool>? canApply = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        lock (_gate)
        {
            var recovery = ReadJournal();
            if (profile.PowerPlanGuid is not Guid expected)
                return Result(PcvrGameProfileStatus.NoChange, "This profile has no Windows power plan selected.");
            if (expected == Guid.Empty || sessionId == Guid.Empty || !IsGameKeyValid(gameKey))
                return Result(PcvrGameProfileStatus.Unavailable, "Game power-plan request is invalid.");
            if (recovery.Error is not null)
                return Result(PcvrGameProfileStatus.Failed, recovery.Error);
            if (recovery.Entry is not null)
                return Result(PcvrGameProfileStatus.Unavailable, "An existing game power-plan change still owns recovery.");
            if (!_writesAllowed())
                return Result(PcvrGameProfileStatus.Unavailable, ElevatedMessage);
            if (_legacyPowerAutomationEnabled())
                return Result(PcvrGameProfileStatus.Unavailable, LegacyAutomationMessage);

            try
            {
                var plans = _listPlans();
                if (!plans.Any(plan => plan.Guid == expected))
                    return Result(PcvrGameProfileStatus.Unavailable, "The profile's Windows power plan is no longer installed.");

                var original = ReadActivePlan(plans);
                if (original.Guid == expected)
                    return Result(PcvrGameProfileStatus.NoChange, "The profile's Windows power plan is already active.");

                var journal = new PowerPlanJournal(JournalVersion, sessionId, gameKey, original.Guid, expected,
                    DateTimeOffset.UtcNow, WriteIntent: false, DispatchRequested: null, Process: null);
                SaveJournal(journal);

                // Writing the journal takes time. A Windows or user change during that interval owns the result.
                Guid current;
                try
                {
                    current = ReadActivePlan(_listPlans()).Guid;
                }
                catch (Exception ex) when (IsOperationFailure(ex))
                {
                    return ClearJournal(PcvrGameProfileStatus.Failed, "Could not verify the active power plan before switching. " + ex.Message);
                }

                if (current != original.Guid || _legacyPowerAutomationEnabled() || canApply?.Invoke() == false)
                    return ClearJournal(PcvrGameProfileStatus.Unavailable, "The power plan, automation or running game changed during preparation.");

                journal = journal with { WriteIntent = true };
                SaveJournal(journal);
                return Apply(journal, canApply);
            }
            catch (Exception ex) when (IsOperationFailure(ex))
            {
                return Result(PcvrGameProfileStatus.Failed, "Could not prepare the game power plan. " + ex.Message);
            }
        }
    }

    public bool RecordDispatch(Guid sessionId)
    {
        lock (_gate)
        {
            if (ReadJournal().Entry is not { } journal)
                return !HasPendingRecovery;
            if (journal.SessionId != sessionId || !journal.WriteIntent || !_writesAllowed())
                return false;
            SaveJournal(journal with { DispatchRequested = DateTimeOffset.UtcNow });
            return true;
        }
    }

    public bool RecordProcess(Guid sessionId, int processId, DateTimeOffset started)
    {
        lock (_gate)
        {
            if (ReadJournal().Entry is not { WriteIntent: true } journal || journal.SessionId != sessionId || !_writesAllowed()
                || processId <= 0 || started == default)
                return false;

            var process = new PcvrGameProfileProcess(processId, started.ToUniversalTime());
            if (journal.Process == process)
                return true;

            try
            {
                SaveJournal(journal with { Process = process });
                return true;
            }
            catch (Exception ex) when (IsOperationFailure(ex))
            {
                return false;
            }
        }
    }

    public PcvrGameProfileResult Restore(Guid sessionId, Func<bool>? canRestore = null)
    {
        lock (_gate)
        {
            if (ReadJournal().Entry is { } journal && journal.SessionId != sessionId)
                return Result(PcvrGameProfileStatus.Unavailable, "Another game session owns the Windows power-plan change.");

            return RestorePending(canRestore);
        }
    }

    /// <summary>Called only after session monitoring has ruled out a live owner.</summary>
    public PcvrGameProfileResult Recover(Func<bool>? canRestore = null)
    {
        lock (_gate)
        {
            if (ReadJournal().Error is not null)
                _journalState = LoadJournal();
            return RestorePending(canRestore);
        }
    }

    private PcvrGameProfileResult Result(PcvrGameProfileStatus status, string message) =>
        new(status, message, ReadJournal().HasPending);

    private PcvrGameProfileResult Apply(PowerPlanJournal journal, Func<bool>? canRestore)
    {
        string error;
        try
        {
            _setActivePlan(journal.Expected);
            var plan = ReadActivePlan(_listPlans());
            if (plan.Guid == journal.Expected)
                return Result(PcvrGameProfileStatus.Applied, $"Windows power plan switched to '{plan.Name}' for this game.");

            error = "Windows reported a different active power plan after the switch.";
        }
        catch (TimeoutException ex)
        {
            return Result(PcvrGameProfileStatus.Failed, "Game power-plan switching timed out. Recovery is pending. " + ex.Message);
        }
        catch (Exception ex) when (IsOperationFailure(ex))
        {
            error = ex.Message;
        }

        var rollback = RestorePending(canRestore);
        return Result(PcvrGameProfileStatus.Failed, "Could not apply the game power plan. " + error + " " + rollback.Message);
    }

    private PcvrGameProfileResult RestorePending(Func<bool>? canRestore)
    {
        var recovery = ReadJournal();
        if (recovery.Error is not null)
            return Result(PcvrGameProfileStatus.Failed, recovery.Error);
        if (recovery.Entry is not { } journal)
            return Result(PcvrGameProfileStatus.NoChange, "There is no game power-plan change to restore.");
        if (!journal.WriteIntent)
            return ClearJournal(PcvrGameProfileStatus.NoChange, "The interrupted preparation made no Windows power-plan changes.");
        if (!_writesAllowed())
            return Result(PcvrGameProfileStatus.Unavailable, ElevatedMessage);

        try
        {
            var plans = _listPlans();
            var current = ReadActivePlan(plans).Guid;
            if (current == journal.Expected)
            {
                if (!plans.Any(plan => plan.Guid == journal.Original))
                    return Result(PcvrGameProfileStatus.Failed, "The original Windows power plan is unavailable. Recovery is pending.");

                current = ReadActivePlan(_listPlans()).Guid;
                if (current == journal.Expected)
                {
                    if (canRestore?.Invoke() == false)
                        return Result(PcvrGameProfileStatus.Deferred, "Windows power-plan restoration is waiting for an idle PCVR session.");
                    _setActivePlan(journal.Original);
                    var restored = ReadActivePlan(_listPlans());
                    if (restored.Guid == journal.Original)
                        return ClearJournal(PcvrGameProfileStatus.Restored, $"Restored Windows power plan '{restored.Name}'.");
                    if (restored.Guid == journal.Expected)
                        return Result(PcvrGameProfileStatus.Failed, "Windows did not confirm the original power plan. Recovery is pending.");
                    current = restored.Guid;
                }
            }

            return current == journal.Original
                ? ClearJournal(PcvrGameProfileStatus.NoChange, "The original Windows power plan is already active.")
                : ClearJournal(PcvrGameProfileStatus.PreservedUserChange, "Kept the Windows power plan selected during the game.");
        }
        catch (Exception ex) when (IsOperationFailure(ex))
        {
            return Result(PcvrGameProfileStatus.Failed, "Could not restore the Windows power plan. Recovery is pending. " + ex.Message);
        }
    }

    private void SaveJournal(PowerPlanJournal journal)
    {
        SettingsService.WriteDurable(_journalPath, JsonSerializer.Serialize(journal, JournalJson));
        _journalState = new(journal);
    }

    private PcvrGameProfileResult ClearJournal(PcvrGameProfileStatus status, string message)
    {
        File.Delete(_journalPath);
        _journalState = new();
        return Result(status, message);
    }

    private JournalState ReadJournal()
    {
        if (_journalState is { } cached)
            return cached;

        lock (_gate)
        {
            return _journalState ??= LoadJournal();
        }
    }

    private JournalState LoadJournal()
    {
        try
        {
            using var stream = File.Open(_journalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > MaxJournalBytes)
                throw new JsonException("Invalid journal size.");

            using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = JournalJson.MaxDepth });
            var root = document.RootElement;
            var recorded = HasUniqueProperties(root) ? root.Deserialize<PowerPlanJournal>(JournalJson) : null;
            if (recorded is null || recorded.Version != JournalVersion || recorded.SessionId == Guid.Empty
                || !IsGameKeyValid(recorded.GameKey) || recorded.Original == Guid.Empty || recorded.Expected == Guid.Empty
                || recorded.Original == recorded.Expected || recorded.PreparedAt == default
                || recorded.DispatchRequested is { } dispatch && (!recorded.WriteIntent || dispatch < recorded.PreparedAt)
                || !recorded.WriteIntent && recorded.Process is not null
                || recorded.Process is { } process && (process.ProcessId <= 0 || process.Started == default))
                throw new JsonException("Invalid journal contents.");

            return new(recorded);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new();
        }
        catch (Exception ex) when (ex is JsonException || IsOperationFailure(ex))
        {
            return new(Error: "The game power-plan recovery file is invalid or unreadable. Power-plan changes are unavailable while it cannot be verified.");
        }
    }

    private static bool HasUniqueProperties(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return false;

        var names = new HashSet<string>(StringComparer.Ordinal);
        return element.EnumerateObject().All(property => names.Add(property.Name)
            && (property.Value.ValueKind != JsonValueKind.Object || HasUniqueProperties(property.Value)));
    }

    private static PowerPlanInfo ReadActivePlan(IReadOnlyList<PowerPlanInfo> plans) =>
        plans.SingleOrDefault(plan => plan.IsActive && plan.Guid != Guid.Empty)
        ?? throw new InvalidOperationException("Windows did not report an active power plan.");

    private static bool IsGameKeyValid(string? key) =>
        key is { Length: > 0 and <= 512 } && !string.IsNullOrWhiteSpace(key) && !key.Any(char.IsControl);

    private static bool IsOperationFailure(Exception ex) => ex is IOException or UnauthorizedAccessException
        or SecurityException or Win32Exception or TimeoutException or InvalidOperationException;

    private sealed record PowerPlanJournal(int Version, Guid SessionId, string GameKey, Guid Original, Guid Expected,
        DateTimeOffset PreparedAt, bool WriteIntent, DateTimeOffset? DispatchRequested, PcvrGameProfileProcess? Process);

    private sealed record JournalState(PowerPlanJournal? Entry = null, string? Error = null)
    {
        public bool HasPending => Entry is not null || Error is not null;
    }
}
