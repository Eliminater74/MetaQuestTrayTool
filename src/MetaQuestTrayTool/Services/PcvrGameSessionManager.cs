using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

internal enum PcvrGameSessionStage
{
    Selected, LaunchRequested, PreparingProfile, Launching, Running, Exiting, RestoringProfile,
    Completed, Failed, Interrupted
}

internal sealed record PcvrGameSessionTarget(string Key, LibraryGame Game);
internal sealed record PcvrGamePreparation(bool Success, string Message, bool RetainForRecovery = false, bool NeedsRestoration = true);

internal sealed record PcvrGameSession(
    Guid Id, PcvrGameSessionTarget Target, PcvrGameSessionStage Stage, string Detail,
    DateTimeOffset? Started = null, DateTimeOffset? Ended = null, bool External = false)
{
    public bool CanCancel => Stage is PcvrGameSessionStage.LaunchRequested or PcvrGameSessionStage.PreparingProfile;
    public bool Active => Stage is >= PcvrGameSessionStage.LaunchRequested and <= PcvrGameSessionStage.RestoringProfile;
}

/// <summary>The shared process watcher is the sole writer that advances sessions or calls a backend.</summary>
internal sealed class PcvrGameSessionManager(
    Func<LibraryGame, PcvrLaunchCapability> check,
    Action<LibraryGame> dispatch,
    Func<Guid, GameProfile, string, PcvrGamePreparation> prepare,
    Func<Guid, string> restore)
{
    private static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(90);
    private readonly object _gate = new();
    private readonly Dictionary<string, PcvrGameSession> _external = new(StringComparer.Ordinal);
    private readonly HashSet<string> _absentExternal = new(StringComparer.Ordinal);
    private PcvrGameSession? _managed;
    private GameProfile? _profile;
    private bool _cancelled;
    private bool _ownsSettings;
    private DateTimeOffset _dispatched;
    private DateTimeOffset? _firstExitSample;
    private string? _launchDetail;
    private (PcvrGameSessionStage Stage, string Detail)? _pendingFinish;

    public event Action<PcvrGameSession>? Changed;
    public event Action<PcvrGameSession>? Recorded;

    public PcvrGameSession? Current
    {
        get { lock (_gate) return _managed is { Active: true } ? _managed : _external.Values.FirstOrDefault() ?? _managed; }
    }

    public bool Active => Current?.Active is true;
    public string? ManagedKey { get { lock (_gate) return _managed is { Active: true } ? _managed.Target.Key : null; } }
    public string? ActiveProfileName
    {
        get { lock (_gate) return _managed?.Stage is PcvrGameSessionStage.Launching or PcvrGameSessionStage.Running or PcvrGameSessionStage.Exiting ? _profile?.Name : null; }
    }

    public void Select(PcvrGameSessionTarget target)
    {
        lock (_gate)
        {
            if (_managed is { Active: true } || _external.Count != 0)
                return;
            _managed = new(Guid.NewGuid(), target, PcvrGameSessionStage.Selected, "Game selected.");
        }
        Changed?.Invoke(Current!);
    }

    public bool RequestLaunch(PcvrGameSessionTarget target, GameProfile? profile)
    {
        lock (_gate)
        {
            if (_managed is { Active: true } || _external.ContainsKey(target.Key) || (profile is not null && _external.Count > 0))
                return false;
            _profile = profile;
            _ownsSettings = false;
            _cancelled = false;
            _managed = new(Guid.NewGuid(), target, PcvrGameSessionStage.LaunchRequested, "Launch requested.");
        }
        Changed?.Invoke(Current!);
        return true;
    }

    public bool Cancel(Guid id)
    {
        lock (_gate)
        {
            if (_managed?.Id != id || !_managed.CanCancel || _cancelled)
                return false;
            _cancelled = true;
            return true;
        }
    }

    public void Advance(DateTimeOffset now, IReadOnlyList<PcvrGameSessionTarget> running, bool legacyActive, bool observationCertain = true)
    {
        PcvrGameSession? managed;
        lock (_gate) managed = _managed;
        ObserveExternal(now, running, managed);
        if (managed is not { Active: true })
            return;

        var isRunning = running.Any(target => target.Key == managed.Target.Key);
        switch (managed.Stage)
        {
            case PcvrGameSessionStage.LaunchRequested:
                StartLaunch(managed, now, isRunning, legacyActive || (_profile is not null && running.Count > 0));
                break;
            case PcvrGameSessionStage.Launching:
                if (isRunning)
                {
                    var active = managed with { Stage = PcvrGameSessionStage.Running, Started = now, Detail = "Game running. " + _launchDetail };
                    Publish(active);
                    Recorded?.Invoke(active);
                }
                else if (now - _dispatched >= LaunchTimeout)
                {
                    const string waiting = "Game observation was interrupted. Waiting for SteamVR confirmation before restoring settings.";
                    if (!_ownsSettings || observationCertain && running.Count == 0)
                        Finish(managed, now, PcvrGameSessionStage.Failed, "The provider did not report a matching game process within 90 seconds.", _ownsSettings);
                    else if (managed.Detail != waiting)
                        Publish(managed with { Detail = waiting });
                }
                break;
            case PcvrGameSessionStage.Running:
                if (!isRunning)
                {
                    _firstExitSample = !_ownsSettings || observationCertain && running.Count == 0 ? now : null;
                    Publish(managed with { Stage = PcvrGameSessionStage.Exiting, Detail = "Waiting for the game process to exit or return." });
                }
                break;
            case PcvrGameSessionStage.Exiting:
                if (isRunning)
                    Publish(managed with { Stage = PcvrGameSessionStage.Running, Detail = "Game running. " + _launchDetail });
                else if (_ownsSettings && (!observationCertain || running.Count > 0))
                    _firstExitSample = null;
                else
                {
                    _firstExitSample ??= now;
                    if (now - _firstExitSample.Value >= IdleCadence.Active)
                        Finish(managed, now, PcvrGameSessionStage.Completed, "Game session completed.", _ownsSettings);
                }
                break;
            case PcvrGameSessionStage.RestoringProfile:
                if (_pendingFinish is { } pending && observationCertain && running.Count == 0)
                {
                    _pendingFinish = null;
                    Finish(managed, now, pending.Stage, pending.Detail, true);
                }
                break;
        }
    }

    private void StartLaunch(PcvrGameSession session, DateTimeOffset now, bool isRunning, bool conflicts)
    {
        var needsRestore = false;
        var prepared = false;
        var startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            if (Cancelled())
            {
                Finish(session, now, PcvrGameSessionStage.Interrupted, "Launch cancelled before dispatch.", false);
                return;
            }
            if (isRunning || conflicts)
            {
                Finish(session, now, PcvrGameSessionStage.Failed,
                    isRunning ? "This game is already running." : "A running game or profile owns the current PC configuration.", false);
                return;
            }
            var capability = check(session.Target.Game);
            if (!capability.Available)
            {
                Finish(session, now, PcvrGameSessionStage.Failed, capability.Detail, false);
                return;
            }
            _launchDetail = "Started without an automatic profile.";
            if (_profile is not null)
            {
                Publish(session with { Stage = PcvrGameSessionStage.PreparingProfile, Detail = "Preparing " + _profile.Name + "." });
                needsRestore = true;
                var result = prepare(session.Id, _profile, session.Target.Key);
                _launchDetail = result.Message;
                needsRestore = result.NeedsRestoration;
                if (!result.Success)
                {
                    Finish(session, now, PcvrGameSessionStage.Failed, result.Message, needsRestore && !result.RetainForRecovery);
                    return;
                }
                prepared = _ownsSettings = needsRestore;
            }

            lock (_gate)
            {
                if (!_cancelled)
                    _managed = session with { Stage = PcvrGameSessionStage.Launching, Detail = "Waiting for the provider to start the game. " + _launchDetail };
            }
            if (Cancelled())
            {
                FinishAfterConfirmation(session, now, PcvrGameSessionStage.Interrupted, "Launch cancelled before dispatch.", prepared);
                return;
            }
            Changed?.Invoke(Current!);
            dispatch(session.Target.Game);
            _dispatched = now + System.Diagnostics.Stopwatch.GetElapsedTime(startedAt);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            FinishAfterConfirmation(session, now, PcvrGameSessionStage.Failed, ex.Message, needsRestore);
        }
    }

    private void FinishAfterConfirmation(PcvrGameSession session, DateTimeOffset now, PcvrGameSessionStage stage, string detail, bool restoreProfile)
    {
        if (!restoreProfile)
        {
            Finish(session, now, stage, detail, false);
            return;
        }
        _pendingFinish = (stage, detail);
        Publish(session with { Stage = PcvrGameSessionStage.RestoringProfile, Detail = detail + " Waiting to confirm the PCVR session is idle." });
    }

    private bool Cancelled() { lock (_gate) return _cancelled; }

    private void Finish(PcvrGameSession session, DateTimeOffset now, PcvrGameSessionStage stage, string detail, bool restoreProfile)
    {
        if (restoreProfile)
        {
            Publish(session with { Stage = PcvrGameSessionStage.RestoringProfile, Detail = "Restoring original settings." });
            try { detail += " " + restore(session.Id); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { detail += " Profile restoration requires recovery. " + ex.Message; }
        }
        var ended = session with { Stage = stage, Detail = detail, Ended = now };
        _profile = null;
        Publish(ended);
        Recorded?.Invoke(ended);
    }

    private void Publish(PcvrGameSession session)
    {
        lock (_gate) _managed = session;
        Changed?.Invoke(session);
    }

    private void ObserveExternal(DateTimeOffset now, IReadOnlyList<PcvrGameSessionTarget> running, PcvrGameSession? managed)
    {
        var changes = new List<PcvrGameSession>();
        lock (_gate)
        {
            var external = running.Where(target => managed is not { Active: true } || managed.Target.Key != target.Key)
                .ToDictionary(target => target.Key, StringComparer.Ordinal);
            foreach (var (key, target) in external)
            {
                _absentExternal.Remove(key);
                if (_external.ContainsKey(key))
                    continue;
                var active = new PcvrGameSession(Guid.NewGuid(), target, PcvrGameSessionStage.Running,
                    "Detected a game started outside PureFusion VR.", Started: now, External: true);
                _external.Add(key, active);
                changes.Add(active);
            }
            foreach (var key in _external.Keys.ToArray())
            {
                if (external.ContainsKey(key) || _absentExternal.Add(key))
                    continue;
                var ended = _external[key] with { Stage = PcvrGameSessionStage.Completed, Detail = "External game exited.", Ended = now };
                _external.Remove(key);
                _absentExternal.Remove(key);
                changes.Add(ended);
            }
        }
        foreach (var session in changes)
        {
            Changed?.Invoke(session);
            Recorded?.Invoke(session);
        }
    }
}
