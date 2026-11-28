using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// PreventDashLaunch registry + launch SteamVR so Air Link / wired Link can drive SteamVR games
/// without Meta Dash owning the session. Does <b>not</b> kill Meta processes.
/// See <see href="https://github.com/DevOculus-Meta-Quest/OculusKiller">OculusKiller</see>
/// and <c>HKLM\SOFTWARE\WOW6432Node\Oculus VR, LLC\Oculus\Config\PreventDashLaunch</c> = 1.
/// </summary>
public sealed class DashToSteamVrService : IDisposable
{
    public const string PreventDashLaunchValueName = "PreventDashLaunch";
    public const string CoreChannelValueName = "CoreChannel";

    public static readonly string[] PreventDashLaunchKeyPaths =
    [
        @"SOFTWARE\WOW6432Node\Oculus VR, LLC\Oculus\Config",
        @"SOFTWARE\Oculus VR, LLC\Oculus\Config"
    ];

    /// <summary>Known Meta Quest Link PC client channels (CoreChannel).</summary>
    public static readonly string[] KnownCoreChannels =
    [
        "LIVE",
        "PublicTest",
        "NO_UPDATES"
    ];

    private readonly App _app;
    private readonly DispatcherTimer _sessionTimer;
    private readonly DispatcherTimer _steamVrExitWatch;
    private readonly SteamVrExitCoordinator _exit = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private DispatcherTimer? _pendingAutoLaunchTimer;
    private bool _ranThisMetaSession;
    private bool _wasMetaSession;
    private CancellationTokenSource? _ovrDropCts;
    private Task? _ovrDropTask;
    private DateTime? _metaStreamFirstSeenUtc;
    private volatile OvrLinkDropResult? _lastRecovery;
    private string? _lastNotArmedMessage;

    private int _streamingConfirmPolls;

    /// <summary>Require consecutive streaming probes before auto-launch (avoids one-off ghosts).</summary>
    private const int StreamingConfirmPollsRequired = 2;

    /// <summary>Stop OVRService this long so Air Link fully drops to Quest Home (restart is too fast).</summary>
    private static readonly TimeSpan OvrHoldForLinkDrop = TimeSpan.FromSeconds(10);

    public DashToSteamVrService(App app)
    {
        _app = app;
        _sessionTimer = new DispatcherTimer { Interval = IdleCadence.Quiet };
        _sessionTimer.Tick += (_, _) => PollAuto();
        _steamVrExitWatch = new DispatcherTimer { Interval = IdleCadence.Active };
        _steamVrExitWatch.Tick += (_, _) => PollSteamVrExit();
    }

    public DashToSteamVrSettings Settings => _app.Settings.Current.DashToSteamVr;

    public void Start()
    {
        ArmSessionBaselineFromCurrentProbe();
        SyncSessionWatch();
        SyncSteamVrExitWatch();
    }

    /// <summary>
    /// If Link is already streaming <b>and</b> SteamVR is healthy at tray start, do not treat that
    /// as a fresh connect (avoids launching SteamVR again on every app/update restart).
    /// If Link is up without SteamVR, PollAuto will still start it (PreventDash black-void case).
    /// </summary>
    private void ArmSessionBaselineFromCurrentProbe()
    {
        if (!ShouldAutoStartSteamVrOnMetaLink())
        {
            return;
        }

        try
        {
            var status = _app.LinkConnection.Probe(includeEnumHmd: false, includeAudioLink: true);
            if (!IsPreventDashConnect(status) || !IsSteamVrSessionHealthy())
            {
                return;
            }

            _wasMetaSession = true;
            _ranThisMetaSession = true;
            if (Settings.RestartOvrServiceWhenSteamVrExits)
            {
                ApplyArm(SteamVrArmSource.Baseline, ObserveRuntime(status));
            }

            _app.Log.Info(
                "Meta Link + SteamVR already running at tray start — will drop OVRService when SteamVR exits.");
        }
        catch (Exception ex)
        {
            _app.Log.Warn($"Dash → SteamVR baseline probe failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Run the Meta Link poll only while auto Dash→SteamVR / PreventDashLaunch is armed.
    /// Otherwise stay completely quiet in the tray.
    /// </summary>
    public void SyncSessionWatch()
    {
        if (ShouldAutoStartSteamVrOnMetaLink())
        {
            if (!_sessionTimer.IsEnabled)
            {
                _sessionTimer.Start();
                PollAuto();
            }

            // PreventDash must notice Air Link within seconds, not the idle 30s Quiet cadence.
            IdleCadence.Set(_sessionTimer, IdleCadence.Active);
        }
        else
        {
            _sessionTimer.Stop();
            _wasMetaSession = false;
            _ranThisMetaSession = false;
            _exit.Reset();
            SyncExitWatchTimer();
        }
    }

    /// <summary>Exit-watch state, for the Status page, diagnostics and tests.</summary>
    public SteamVrExitPhase ExitPhase => _exit.Phase;

    /// <summary>Result of the last OVRService link-drop recovery this run (null when none ran).</summary>
    public OvrLinkDropResult? LastRecovery => _lastRecovery;

    /// <summary>
    /// SteamVR-exit → OVRService drop. Armed only for SteamVR running over a live Meta Link stream
    /// (or an explicit tray start). Steam Link, Virtual Desktop and SteamVR without a Meta stream never arm it:
    /// they have no Meta stream to drop, and dropping OVRService there only breaks other sessions.
    /// </summary>
    public void SyncSteamVrExitWatch()
    {
        if (!Settings.RestartOvrServiceWhenSteamVrExits)
        {
            _exit.Reset();
            SyncExitWatchTimer();
            return;
        }

        if (ShouldAutoStartSteamVrOnMetaLink())
        {
            try
            {
                var status = _app.LinkConnection.Probe(includeEnumHmd: false, includeAudioLink: true);
                ApplyArm(SteamVrArmSource.Observed, ObserveRuntime(status));
            }
            catch (Exception ex)
            {
                _app.Log.Warn($"SteamVR exit watch sync failed: {ex.Message}");
            }
        }

        SyncExitWatchTimer();
    }

    public void Dispose() => ShutdownAndDrain(TimeSpan.Zero);

    /// <summary>
    /// Exit path: block new work (no arming, no recovery, no stops), stop both timers, cancel a running OVRService
    /// recovery and wait up to <paramref name="timeout"/> for it to put the service back. The recovery restores the
    /// service itself on cancellation (bounded), so the tray never exits with OVRService stopped by its own hold
    /// unless that start fails, which is reported.
    /// </summary>
    public string ShutdownAndDrain(TimeSpan timeout)
    {
        _exit.BeginShutdown();
        CancelPendingAutoLaunch();
        _sessionTimer.Stop();
        _steamVrExitWatch.Stop();
        var task = _ovrDropTask;
        if (task is null || task.IsCompleted)
        {
            return string.Empty;
        }

        CancelOvrDrop();
        if (timeout <= TimeSpan.Zero)
        {
            return "OVRService recovery was running at exit; cancelled without waiting.";
        }

        var started = Stopwatch.GetTimestamp();
        bool finished;
        try
        {
            finished = task.Wait(timeout);
        }
        catch (AggregateException ex)
        {
            return "OVRService recovery failed during exit: " + ex.InnerException?.Message;
        }

        var waited = Stopwatch.GetElapsedTime(started).TotalSeconds;
        if (!finished)
        {
            return $"OVRService recovery was still running {waited:0.0}s after exit began — OVRService may be stopped. "
                   + "Start it from Windows Services or the tray after the next start.";
        }

        var result = _lastRecovery;
        return result is null
            ? $"OVRService recovery was running at exit; it finished in {waited:0.0}s."
            : $"OVRService recovery was running at exit; it finished in {waited:0.0}s ({result.Outcome}). {result.Summary}";
    }

    private void CancelOvrDrop()
    {
        try
        {
            _ovrDropCts?.Cancel();
        }
        catch
        {
            // dispose path
        }
    }

    /// <summary>Manual / hotkey / voice entry point.</summary>
    public string RunNow(string reason = "manual", bool restartSteamVrIfRunning = false)
    {
        if (!IsPreventDashLaunchEnabled())
        {
            const string msg =
                "PreventDashLaunch is off — enable it on Service & Startup and Apply. "
                + "This tool does not kill Meta processes; Dash is blocked via registry only.";
            _app.Log.Warn($"Dash → SteamVR ({reason}): {msg}");
            return msg;
        }

        OnUi(_exit.ClearLatchForExplicitStart);
        if (!reason.StartsWith("auto", StringComparison.OrdinalIgnoreCase))
        {
            _app.HeadsetAnnouncer.AnnounceSteamVrStarting();
        }

        var (openXr, openXrProblem) = PrepareOpenXr();
        var start = LaunchSteamVr(restartIfRunning: restartSteamVrIfRunning);
        var ovrApplies = ArmAfterStart(reason.StartsWith("auto", StringComparison.OrdinalIgnoreCase)
            ? SteamVrArmSource.AutoLaunch
            : SteamVrArmSource.Manual, start.Running);
        var summary = SteamVrStartSummary.Compose(start.Summary, preventDashBlocked: true, openXr, openXrProblem, ovrApplies);
        LogStart($"Dash → SteamVR ({reason})", summary, start);
        if (_app.Settings.Current.ShowNotifications)
        {
            _app.TrayNotify("Dash → SteamVR", summary);
        }

        return summary;
    }

    /// <summary>Switches OpenXR to SteamVR when that option is on; reports what happened without repeating it.</summary>
    private (OpenXrPreparation State, string? Problem) PrepareOpenXr()
    {
        if (!Settings.SwitchOpenXrToSteamVr)
        {
            return (OpenXrPreparation.NotManaged, null);
        }

        OpenXrPreparation state;
        string? problem = null;
        if (_app.OpenXr.ReadActiveKind() == OpenXrRuntimeKind.SteamVr)
        {
            state = OpenXrPreparation.AlreadySteamVr;
        }
        else
        {
            var result = _app.OpenXr.Set(OpenXrRuntimeKind.SteamVr);
            state = _app.OpenXr.ReadActiveKind() == OpenXrRuntimeKind.SteamVr
                ? OpenXrPreparation.SwitchedToSteamVr
                : OpenXrPreparation.Problem;
            problem = state == OpenXrPreparation.Problem ? result : null;
        }

        PcvrSetup.SyncSavedOpenXrToSetup(_app);
        return (state, problem);
    }

    /// <summary>
    /// Arms the exit watch for a SteamVR start and says whether the OVRService restart actually applies now: only
    /// when Dash is blocked, Meta Link is streaming and Steam Link does not own the session.
    /// </summary>
    private bool ArmAfterStart(SteamVrArmSource source, bool steamVrRunning)
    {
        if (!Settings.RestartOvrServiceWhenSteamVrExits || !steamVrRunning || !IsPreventDashLaunchEnabled())
        {
            return false;
        }

        var observation = ObserveRuntime(TryProbe());
        OnUi(() => ApplyArm(source, observation));
        return observation.MetaLinkStreaming && !observation.SteamLinkEvidence;
    }

    private void LogStart(string label, string summary, SteamVrStartOutcome start)
    {
        _app.Log.Info($"{label}: {summary}");
        if (!string.IsNullOrWhiteSpace(start.LogDetail))
        {
            // Raw helper / launcher diagnostics stay in the log; the notification uses fixed wording.
            _app.Log.Info($"{label} launch detail: {start.LogDetail}");
        }
    }

    /// <summary>
    /// Always launch SteamVR (no PreventDashLaunch required). Use when auto-start missed or you want
    /// SteamVR by hand from the tray, Status, hotkey, or voice.
    /// </summary>
    public string StartSteamVrNow(string reason = "manual")
    {
        OnUi(_exit.ClearLatchForExplicitStart);
        _app.HeadsetAnnouncer.AnnounceSteamVrStarting();

        var (openXr, openXrProblem) = PrepareOpenXr();
        var start = LaunchSteamVr();
        var ovrApplies = ArmAfterStart(SteamVrArmSource.Manual, start.Running);
        var summary = SteamVrStartSummary.Compose(start.Summary, IsPreventDashLaunchEnabled(), openXr, openXrProblem, ovrApplies);
        LogStart($"Start SteamVR ({reason})", summary, start);
        if (_app.Settings.Current.ShowNotifications)
        {
            _app.TrayNotify("SteamVR", summary);
        }

        return summary;
    }

    public string DescribeSteamVrPaths()
    {
        var paths = TryResolveSteamVrPaths();
        if (paths is null)
        {
            return "SteamVR paths not found (run SteamVR once so openvrpaths.vrpath exists).";
        }

        return $"SteamVR startup: {paths.Value.StartupPath}";
    }

    public string DescribePreventDashLaunch()
    {
        var live = IsPreventDashLaunchEnabled();
        return live
            ? "PreventDashLaunch: ON — Dash blocked; SteamVR auto-starts when Meta Link connects (and on Apply if already linked)."
            : "PreventDashLaunch: OFF — Meta may launch Oculus Dash on Link.";
    }

    public string DescribeCoreChannel()
    {
        var channel = ReadCoreChannel() ?? "(not set)";
        var label = DescribeCoreChannelLabel(channel);
        return $"CoreChannel: {channel} — {label}";
    }

    public static string DescribeCoreChannelLabel(string? channel) => channel switch
    {
        "LIVE" => "Stable / production Meta Quest Link builds",
        "PublicTest" => "Public Test Channel (PC beta / PTC)",
        "NO_UPDATES" => "Block Meta PC client/runtime updates (OculusKiller precaution — not a beta track)",
        _ => "Unknown / custom channel string"
    };

    public string? ReadCoreChannel()
    {
        foreach (var path in PreventDashLaunchKeyPaths)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(path, writable: false);
                if (key?.GetValue(CoreChannelValueName) is string channel
                    && !string.IsNullOrWhiteSpace(channel))
                {
                    return channel.Trim();
                }
            }
            catch
            {
                // try next
            }
        }

        return null;
    }

    /// <summary>Writes CoreChannel (LIVE / PublicTest / NO_UPDATES). Needs Administrator.</summary>
    public string SetCoreChannel(string channel, bool restartOvrService)
    {
        if (string.IsNullOrWhiteSpace(channel))
        {
            return "CoreChannel value is empty.";
        }

        channel = channel.Trim();
        try
        {
            var previous = ReadCoreChannel();
            if (string.Equals(channel, "NO_UPDATES", StringComparison.OrdinalIgnoreCase)
                && previous is not null
                && !string.Equals(previous, "NO_UPDATES", StringComparison.OrdinalIgnoreCase))
            {
                Settings.CoreChannelBeforeNoUpdates = previous;
                _app.Settings.Save();
            }

            var wrote = false;
            Exception? lastError = null;
            foreach (var path in PreventDashLaunchKeyPaths)
            {
                try
                {
                    using var key = Registry.LocalMachine.CreateSubKey(path, writable: true);
                    if (key is null)
                    {
                        continue;
                    }

                    key.SetValue(CoreChannelValueName, channel, RegistryValueKind.String);
                    wrote = true;
                    break;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (!wrote)
            {
                return lastError is null
                    ? "Could not open Oculus Config registry key (run the tray elevated)."
                    : $"Could not write CoreChannel: {lastError.Message}";
            }

            var message = $"CoreChannel set to {channel} ({DescribeCoreChannelLabel(channel)}).";
            if (restartOvrService)
            {
                message += " " + _app.Oculus.Restart();
            }
            else
            {
                message += " Restart OVRService (or re-open Meta Link) for full effect.";
            }

            _app.Log.Info(message);
            return message;
        }
        catch (UnauthorizedAccessException)
        {
            return "CoreChannel needs Administrator rights (enable Run as Administrator on Service & Startup).";
        }
        catch (Exception ex)
        {
            return $"Could not write CoreChannel: {ex.Message}";
        }
    }

    public string RestoreCoreChannelBeforeNoUpdates(bool restartOvrService)
    {
        var previous = Settings.CoreChannelBeforeNoUpdates;
        if (string.IsNullOrWhiteSpace(previous))
        {
            previous = "LIVE";
        }

        return SetCoreChannel(previous, restartOvrService);
    }

    public bool IsPreventDashLaunchEnabled()
    {
        foreach (var path in PreventDashLaunchKeyPaths)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(path, writable: false);
                if (key?.GetValue(PreventDashLaunchValueName) is int dword && dword != 0)
                {
                    return true;
                }

                if (key?.GetValue(PreventDashLaunchValueName) is long qword && qword != 0)
                {
                    return true;
                }
            }
            catch
            {
                // try next path
            }
        }

        return false;
    }

    /// <summary>
    /// Writes <c>PreventDashLaunch</c> under Oculus Config (needs Administrator).
    /// Does not start SteamVR — call <see cref="RunNow"/> or restart OVRService separately.
    /// </summary>
    public string SetPreventDashLaunch(bool enabled, bool restartOvrService)
    {
        try
        {
            var wrote = false;
            Exception? lastError = null;
            foreach (var path in PreventDashLaunchKeyPaths)
            {
                try
                {
                    using var key = Registry.LocalMachine.CreateSubKey(path, writable: true);
                    if (key is null)
                    {
                        continue;
                    }

                    if (enabled)
                    {
                        key.SetValue(PreventDashLaunchValueName, 1, RegistryValueKind.DWord);
                    }
                    else if (key.GetValue(PreventDashLaunchValueName) is not null)
                    {
                        key.DeleteValue(PreventDashLaunchValueName, throwOnMissingValue: false);
                    }

                    wrote = true;
                    break;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (!wrote)
            {
                return lastError is null
                    ? "Could not open Oculus Config registry key (run the tray elevated)."
                    : $"Could not write PreventDashLaunch: {lastError.Message}";
            }

            Settings.PreferPreventDashLaunch = enabled;

            _app.Settings.Save();
            SyncSessionWatch();
            SyncSteamVrExitWatch();
            if (enabled)
            {
                var aligned = PcvrSetup.SyncSavedOpenXrToSetup(_app);
                if (!string.IsNullOrWhiteSpace(aligned))
                {
                    _app.Log.Info(aligned);
                }
            }

            var message = enabled
                ? "PreventDashLaunch set to 1 — Meta should not launch Dash."
                : "PreventDashLaunch removed — Meta may launch Dash again.";

            if (restartOvrService)
            {
                var restart = _app.Oculus.Restart();
                message += " " + restart;
            }
            else
            {
                message += " Restart OVRService for full effect.";
            }

            if (enabled)
            {
                // Registry alone never starts SteamVR — we do when Link is already up, else on next connect.
                var steam = TryStartSteamVrAfterPreventDash("PreventDashLaunch enabled");
                if (!string.IsNullOrWhiteSpace(steam))
                {
                    message += " " + steam;
                }

                if (Settings.AlsoSetNoUpdatesWithPreventDash)
                {
                    var channel = SetCoreChannel("NO_UPDATES", restartOvrService: false);
                    message += " " + channel;
                }
            }

            _app.Log.Info(message);
            return message;
        }
        catch (UnauthorizedAccessException)
        {
            return "PreventDashLaunch needs Administrator rights (enable Run as Administrator on Service & Startup).";
        }
        catch (Exception ex)
        {
            return $"Could not write PreventDashLaunch: {ex.Message}";
        }
    }

    private void PollAuto()
    {
        try
        {
            // PreventDashLaunch implies auto SteamVR on Meta Link (registry alone never starts it).
            if (!ShouldAutoStartSteamVrOnMetaLink())
            {
                _wasMetaSession = false;
                _ranThisMetaSession = false;
                _metaStreamFirstSeenUtc = null;
                _exit.Reset();
                SyncSessionWatch();
                SyncSteamVrExitWatch();
                return;
            }

            var status = _app.LinkConnection.Probe(includeEnumHmd: false, includeAudioLink: true);
            var meta = IsPreventDashConnect(status);
            // When this Meta stream was first seen: a SteamVR older than it belongs to an earlier session.
            _metaStreamFirstSeenUtc = meta ? _metaStreamFirstSeenUtc ?? DateTime.UtcNow : null;
            var observation = ObserveRuntime(status);
            _exit.ObserveOnly = _app.Automation.ObserveOnly;

            // After an OVRService link drop a bounded latch holds auto-launch until Link goes idle. It expires,
            // treats SteamVR started during a live Meta stream as a deliberate new run, and stops a respawn at
            // most twice before opening the circuit (November 26: an unbounded latch killed SteamVR every poll).
            // Then SteamVR seen over a live Meta stream (our launch, a manual start, or a game) arms the exit
            // watch; SteamVR without a Meta stream (Steam Link, no headset) never does.
            if (_exit.HoldsAutoLaunch)
            {
                IdleCadence.Set(_sessionTimer, IdleCadence.Active);
            }

            var poll = _exit.OnLinkPoll(observation, _clock.Elapsed, Settings.RestartOvrServiceWhenSteamVrExits);
            Execute(poll.Latch);
            Execute(poll.Arm);
            SyncExitWatchTimer();
            switch (poll.Effect)
            {
                case SteamVrLinkSessionEffect.HoldThisStream:
                    _ranThisMetaSession = true;
                    _wasMetaSession = true;
                    return;
                case SteamVrLinkSessionEffect.MarkStreamHandled:
                    _ranThisMetaSession = true;
                    _wasMetaSession = true;
                    break;
                case SteamVrLinkSessionEffect.ResetStream:
                    _ranThisMetaSession = false;
                    _wasMetaSession = false;
                    break;
            }

            if (!meta)
            {
                if (_wasMetaSession)
                {
                    _app.Log.Info("Meta Link session ended — Dash → SteamVR auto will arm again next connect.");
                }

                _wasMetaSession = false;
                _ranThisMetaSession = false;
                _streamingConfirmPolls = 0;
                IdleCadence.Set(_sessionTimer, IdleCadence.Active);
                return;
            }

            if (!_wasMetaSession)
            {
                _wasMetaSession = true;
                _ranThisMetaSession = false;
                _streamingConfirmPolls = 0;
                IdleCadence.Set(_sessionTimer, IdleCadence.Active);
            }

            if (_ranThisMetaSession)
            {
                return;
            }

            if (IsSteamVrSessionHealthy())
            {
                _app.Log.Info(
                    "SteamVR processes are still running at this Link connect — will restart them so they attach to this session.");
            }

            _streamingConfirmPolls++;
            var confirmNeeded = status.MetaLinkStreaming ? 1 : StreamingConfirmPollsRequired;
            if (_streamingConfirmPolls < confirmNeeded)
            {
                _app.Log.Info(
                    $"Meta Link streaming suspected ({_streamingConfirmPolls}/{confirmNeeded}) — "
                    + $"{status.Detail ?? status.Summary}; waiting before auto SteamVR.");
                IdleCadence.Set(_sessionTimer, IdleCadence.Active);
                return;
            }

            // Give Link a moment to settle after connect before starting SteamVR.
            _ranThisMetaSession = true;
            if (!_app.Automation.Allows(AutomaticAction.SteamVrAutoLaunch, "start SteamVR for this Meta Link connect"))
            {
                return;
            }

            var reason = IsPreventDashLaunchEnabled() || Settings.PreferPreventDashLaunch
                ? "auto SteamVR (PreventDashLaunch)"
                : "auto on Meta Link connect";
            _app.Log.Info($"Meta Link connected — {reason} in 2s…");
            _app.HeadsetAnnouncer.AnnounceSteamVrComing(status);
            CancelPendingAutoLaunch();
            _pendingAutoLaunchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _pendingAutoLaunchTimer.Tick += OnPendingAutoLaunchTick;
            _pendingAutoLaunchTimer.Tag = reason;
            _pendingAutoLaunchTimer.Start();
        }
        catch (Exception ex)
        {
            _app.Log.Warn($"Dash → SteamVR auto poll failed: {ex.Message}");
        }
    }

    private void OnPendingAutoLaunchTick(object? sender, EventArgs e)
    {
        var timer = sender as DispatcherTimer ?? _pendingAutoLaunchTimer;
        var reason = timer?.Tag as string ?? "auto SteamVR (PreventDashLaunch)";
        CancelPendingAutoLaunch();
        try
        {
            _app.LinkConnection.InvalidateCache();
            var again = _app.LinkConnection.Probe(includeEnumHmd: false, includeAudioLink: true);
            if (!IsPreventDashConnect(again))
            {
                _app.Log.Info("Auto Dash → SteamVR cancelled — Meta Link session no longer active.");
                _ranThisMetaSession = false;
                _streamingConfirmPolls = 0;
                return;
            }

            RunNow(reason, restartSteamVrIfRunning: true);
        }
        catch (Exception ex)
        {
            _app.Log.Warn($"Auto Dash → SteamVR failed: {ex.Message}");
        }
    }

    private void CancelPendingAutoLaunch()
    {
        if (_pendingAutoLaunchTimer is null)
        {
            return;
        }

        _pendingAutoLaunchTimer.Stop();
        _pendingAutoLaunchTimer.Tick -= OnPendingAutoLaunchTick;
        _pendingAutoLaunchTimer = null;
    }

    private bool ShouldAutoStartSteamVrOnMetaLink() =>
        Settings.PreferPreventDashLaunch || IsPreventDashLaunchEnabled();

    /// <summary>
    /// PreventDash connect: live Meta stream only. Companion is not used (it lingers while charging).
    /// </summary>
    private bool IsPreventDashConnect(VrConnectionStatus status) =>
        !status.VirtualDesktopRunning && status.MetaLinkStreaming;

    /// <summary>If Meta Link is already active, run Dash→SteamVR now; otherwise wait for connect poll.</summary>
    private string TryStartSteamVrAfterPreventDash(string reason)
    {
        try
        {
            var status = _app.LinkConnection.Probe(includeEnumHmd: false, includeAudioLink: true);
            if (IsPreventDashConnect(status))
            {
                return RunNow(reason);
            }

            return "SteamVR will auto-start on the next Meta Link / Air Link connect.";
        }
        catch (Exception ex)
        {
            return $"Could not auto-start SteamVR yet: {ex.Message}";
        }
    }

    /// <summary>Runs <paramref name="action"/> on the dispatcher thread (the coordinator is single-threaded).</summary>
    private void OnUi(Action action)
    {
        if (_app.Dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _app.Dispatcher.Invoke(action);
        }
    }

    private VrConnectionStatus? TryProbe()
    {
        try
        {
            return _app.LinkConnection.Probe(includeEnumHmd: false, includeAudioLink: true);
        }
        catch
        {
            return null;
        }
    }

    private SteamVrRuntimeObservation ObserveRuntime(VrConnectionStatus? status)
    {
        // One process snapshot per poll instead of a full enumeration per name (these polls run on the UI thread).
        var snapshot = CaptureSteamVrProcesses();
        var running = snapshot.Names;
        var server = running.Contains("vrserver");
        var healthy = server && (running.Contains("vrcompositor") || running.Contains("vrdashboard"));
        var streamSince = _metaStreamFirstSeenUtc;
        return new SteamVrRuntimeObservation(
            MetaLinkStreaming: status is not null && IsPreventDashConnect(status),
            SteamVrHealthy: healthy,
            VrServerRunning: server,
            VrStartupRunning: running.Contains("vrstartup"),
            AnyRuntimeProcess: running.Count > 0,
            // Audio enumeration only when SteamVR is actually there to protect.
            SteamLinkEvidence: running.Count > 0 && HasSteamLinkEvidence(),
            DashBlocked: IsPreventDashLaunchEnabled(),
            SteamVrPredatesMetaStream: server
                                       && snapshot.ServerStartedUtc is { } started
                                       && streamSince is { } since
                                       && started < since - StreamStartTolerance);
    }

    /// <summary>A vrserver started this long before the stream was first seen predates it (poll granularity).</summary>
    private static readonly TimeSpan StreamStartTolerance = TimeSpan.FromSeconds(10);

    private readonly record struct SteamVrProcessSnapshot(HashSet<string> Names, DateTime? ServerStartedUtc);

    private static SteamVrProcessSnapshot CaptureSteamVrProcesses()
    {
        var wanted = new HashSet<string>(SteamVrRuntimeProcessNames, StringComparer.OrdinalIgnoreCase);
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DateTime? serverStarted = null;
        Process[] all;
        try
        {
            all = Process.GetProcesses();
        }
        catch
        {
            return new SteamVrProcessSnapshot(found, null);
        }

        foreach (var process in all)
        {
            try
            {
                if (!wanted.Contains(process.ProcessName))
                {
                    continue;
                }

                found.Add(process.ProcessName);
                if (string.Equals(process.ProcessName, "vrserver", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var startedUtc = process.StartTime.ToUniversalTime();
                        serverStarted = serverStarted is { } earlier && earlier < startedUtc ? earlier : startedUtc;
                    }
                    catch
                    {
                        // start time not readable: unknown
                    }
                }
            }
            catch
            {
                // exited while enumerating
            }
            finally
            {
                process.Dispose();
            }
        }

        return new SteamVrProcessSnapshot(found, serverStarted);
    }

    private SteamVrLaunchState CaptureLaunchState()
    {
        var snapshot = CaptureSteamVrProcesses();
        var running = snapshot.Names;
        var server = running.Contains("vrserver");
        return new SteamVrLaunchState(
            Healthy: server && (running.Contains("vrcompositor") || running.Contains("vrdashboard")),
            StartupRunning: running.Contains("vrstartup"),
            ServerRunning: server,
            ServerAge: snapshot.ServerStartedUtc is { } started ? DateTime.UtcNow - started : null,
            AnyRuntimeProcess: running.Count > 0,
            SteamLinkEvidence: running.Count > 0 && HasSteamLinkEvidence());
    }

    /// <summary>Steam Link makes its Steam Streaming speakers the Windows default while it streams.</summary>
    private bool HasSteamLinkEvidence()
    {
        try
        {
            return AudioEndpointClassifier.SteamLinkOwnsDefaultPlayback(_app.Audio.ListDevices(AudioDeviceKind.Playback));
        }
        catch
        {
            return false;
        }
    }

    private void ApplyArm(SteamVrArmSource source, SteamVrRuntimeObservation observation)
    {
        if (!Settings.RestartOvrServiceWhenSteamVrExits)
        {
            return;
        }

        Execute(_exit.Arm(source, observation));
        SyncExitWatchTimer();
    }

    /// <summary>The exit-watch timer runs only while the coordinator watches a SteamVR run.</summary>
    private void SyncExitWatchTimer()
    {
        if (_exit.Phase == SteamVrExitPhase.Watching)
        {
            if (!_steamVrExitWatch.IsEnabled)
            {
                _steamVrExitWatch.Start();
            }

            IdleCadence.Set(_steamVrExitWatch, IdleCadence.Active);
            return;
        }

        _steamVrExitWatch.Stop();
    }

    private void PollSteamVrExit()
    {
        try
        {
            if (!Settings.RestartOvrServiceWhenSteamVrExits)
            {
                _exit.Reset();
                return;
            }

            if (_exit.Phase != SteamVrExitPhase.Watching)
            {
                return;
            }

            var status = _app.LinkConnection.Probe(includeEnumHmd: false, includeAudioLink: true);
            _exit.ObserveOnly = _app.Automation.ObserveOnly;
            Execute(_exit.ObserveWatch(ObserveRuntime(status), _clock.Elapsed));
        }
        catch (Exception ex)
        {
            _app.Log.Warn("SteamVR exit watch failed: " + ex.Message);
        }
        finally
        {
            SyncExitWatchTimer();
        }
    }

    /// <summary>Carries out one coordinator decision. Only stops and the recovery mutate anything.</summary>
    private void Execute(SteamVrExitDecision decision)
    {
        switch (decision.Kind)
        {
            case SteamVrExitActionKind.None:
                return;
            case SteamVrExitActionKind.HoldAutoLaunch:
                if (!string.IsNullOrWhiteSpace(decision.Message))
                {
                    _app.Log.Info(decision.Message);
                }

                return;
            case SteamVrExitActionKind.NotArmed:
                if (!string.Equals(decision.Message, _lastNotArmedMessage, StringComparison.Ordinal))
                {
                    _lastNotArmedMessage = decision.Message;
                    SessionFlightRecorder.State("steamvr-exit", "NotArmed", decision.Message, nameof(DashToSteamVrService));
                }

                return;
            case SteamVrExitActionKind.StopNeverHealthyRuntime:
            case SteamVrExitActionKind.StopCompositorlessRuntime:
                SessionFlightRecorder.Mutation("steamvr-exit", decision.Kind.ToString(), decision.Message, nameof(DashToSteamVrService));
                StopSteamVrRuntime(decision.Message.TrimEnd('.'));
                return;
            case SteamVrExitActionKind.CircuitOpened:
                SessionFlightRecorder.State("steamvr-exit", "CircuitOpened", decision.Message, nameof(DashToSteamVrService));
                _app.Log.Warn(decision.Message);
                if (_app.Settings.Current.ShowNotifications)
                {
                    _app.TrayNotify("SteamVR exit handling paused", "The tray stopped intervening after repeated SteamVR restarts. See Log.");
                }

                return;
            case SteamVrExitActionKind.BeginOvrRecovery:
                BeginOvrRecovery(decision);
                return;
            default:
                _lastNotArmedMessage = null;
                SessionFlightRecorder.State("steamvr-exit", decision.Kind.ToString(), decision.Message, nameof(DashToSteamVrService));
                _app.Log.Info(decision.Message);
                return;
        }
    }

    private void BeginOvrRecovery(SteamVrExitDecision decision)
    {
        var operationId = decision.OperationId;
        CancelPendingAutoLaunch();
        _ranThisMetaSession = true;
        _wasMetaSession = true;
        _app.Log.Info(decision.Message);
        SessionFlightRecorder.Mutation(
            "steamvr-exit",
            "BeginOvrRecovery",
            $"operation={operationId} holdSeconds={(int)OvrHoldForLinkDrop.TotalSeconds}",
            nameof(DashToSteamVrService));
        _app.HeadsetAnnouncer.AnnounceSteamVrExitBeforeOvrStop();
        _app.AudioWatch?.NotifyPcvrSessionEnded("SteamVR exited over Meta Link — restoring desktop / fallback audio.");
        _ovrDropCts?.Dispose();
        var cts = new CancellationTokenSource();
        _ovrDropCts = cts;
        var token = cts.Token;
        _app.LinkConnection.InvalidateCache();
        // Not started with the token: on cancellation RestartForLinkDrop must still run its restoration.
        _ovrDropTask = Task.Run(() =>
        {
            var started = Stopwatch.GetTimestamp();
            OvrLinkDropResult result;
            try
            {
                result = _app.Oculus.RunLinkDrop(OvrHoldForLinkDrop, token);
            }
            catch (Exception ex)
            {
                result = new OvrLinkDropResult(OvrLinkDropOutcome.StartFailed, "OVRService recovery failed: " + ex.Message);
            }

            _app.LinkConnection.InvalidateCache();
            var elapsed = Stopwatch.GetElapsedTime(started);
            var summary = $"SteamVR exit recovery #{operationId} ({result.Outcome}) finished after {elapsed.TotalSeconds:0.0}s. {result.Summary}";
            _lastRecovery = result;
            if (result.LeftServiceStopped)
            {
                // Written from this thread so the line reaches app.log even when the dispatcher is shutting down.
                _app.Log.Warn(summary);
            }

            try
            {
                _app.Dispatcher.BeginInvoke(() =>
                {
                    _exit.RecoveryCompleted(operationId, _clock.Elapsed);
                    if (!result.LeftServiceStopped)
                    {
                        _app.Log.Info(summary);
                    }

                    if (!token.IsCancellationRequested && _app.Settings.Current.ShowNotifications)
                    {
                        _app.TrayNotify("SteamVR exit", summary);
                    }
                });
            }
            catch
            {
                // Dispatcher already shut down (tray exiting).
            }
        });
    }

    /// <param name="Summary">Notification-safe text.</param>
    /// <param name="Running">SteamVR is running or starting after the call.</param>
    /// <param name="LogDetail">Raw diagnostics for the log (helper and launcher detail), or null.</param>
    private readonly record struct SteamVrStartOutcome(string Summary, bool Running, string? LogDetail);

    private SteamVrStartOutcome LaunchSteamVr(bool restartIfRunning = false)
    {
        var (action, reason) = SteamVrLaunchPolicy.Decide(CaptureLaunchState(), restartIfRunning);
        SessionFlightRecorder.State("steamvr-launch", action.ToString(), reason, nameof(DashToSteamVrService));
        switch (action)
        {
            case SteamVrLaunchAction.AlreadyRunning:
            case SteamVrLaunchAction.AlreadyStarting:
                return new SteamVrStartOutcome(reason, Running: true, LogDetail: null);
            case SteamVrLaunchAction.LeaveSteamLinkRuntime:
                return new SteamVrStartOutcome(reason, Running: false, LogDetail: null);
        }

        var notes = new List<string>();
        if (action is SteamVrLaunchAction.StopLeftoverThenLaunch or SteamVrLaunchAction.RestartThenLaunch)
        {
            if (!_app.Automation.Allows(AutomaticAction.ProcessTermination, "stop SteamVR processes before starting SteamVR (" + reason + ")"))
            {
                return new SteamVrStartOutcome("Observe-only: SteamVR processes were left running; SteamVR was not restarted.", false, null);
            }

            notes.Add(StopSteamVrRuntime(reason));
        }

        // One start path at a time: the steam:// start (helper, or the Explorer-token fallback only when the helper
        // provably did not start it), then vrstartup.exe only if nothing was started.
        var launch = SessionHelperClient.LaunchSteamVr();
        if (launch.Started)
        {
            notes.Add(SteamVrStartSummary.StartLine(launch));
            return new SteamVrStartOutcome(string.Join(" ", notes), true, launch.Warning is null ? null : launch.Detail);
        }

        var paths = TryResolveSteamVrPaths();
        if (paths is not null
            && SessionHelperClient.TryLaunchExe(
                paths.Value.StartupPath,
                arguments: null,
                Path.GetDirectoryName(paths.Value.StartupPath),
                out var exeDetail))
        {
            notes.Add($"Started SteamVR ({Path.GetFileName(paths.Value.StartupPath)}). Warning: the steam:// start did not go through, so vrstartup.exe was started directly.");
            return new SteamVrStartOutcome(string.Join(" ", notes), true, launch.Detail + " | " + exeDetail);
        }

        notes.Add(SteamVrStartSummary.StartLine(launch));
        return new SteamVrStartOutcome(string.Join(" ", notes), false, launch.Detail);
    }

    /// <summary>
    /// Healthy SteamVR needs the compositor (or dashboard). A lone vrserver / vrmonitor leftover is
    /// often invisible in the headset — relaunch instead of reporting "already running".
    /// </summary>
    private static bool IsSteamVrSessionHealthy() =>
        IsProcessRunning("vrserver")
        && (IsProcessRunning("vrcompositor") || IsProcessRunning("vrdashboard"));

    private static bool IsSteamVrRuntimePresent() =>
        SteamVrRuntimeProcessNames.Any(IsProcessRunning);

    private string StopSteamVrRuntime(string reason)
    {
        var killed = 0;
        var skipped = 0;
        // A name match is not proof the process is SteamVR. Stop only processes in this Windows session and,
        // when openvrpaths.vrpath names the runtime, only executables inside that runtime folder.
        var runtimeRoot = TryResolveSteamVrPaths() is { } paths
            ? Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(paths.ServerPath)))
            : null;
        var sessionId = ProcessIdentity.CurrentSessionId;
        foreach (var name in SteamVrRuntimeProcessNames)
        {
            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(name);
            }
            catch
            {
                continue;
            }

            foreach (var process in processes)
            {
                if (!IsSteamVrRuntimeProcess(process.SessionIdOrMinusOne(), ProcessIdentity.TryGetImagePath(process), sessionId, runtimeRoot))
                {
                    skipped++;
                    process.Dispose();
                    continue;
                }

                try
                {
                    process.Kill(entireProcessTree: true);
                    killed++;
                }
                catch
                {
                    try
                    {
                        process.Kill();
                        killed++;
                    }
                    catch
                    {
                        // best-effort
                    }
                }

                try
                {
                    process.WaitForExit(1_500);
                }
                catch
                {
                    // already gone
                }
                finally
                {
                    process.Dispose();
                }
            }
        }

        var summary = killed > 0
            ? $"Stopped {killed} SteamVR process(es) ({reason})."
            : $"No SteamVR processes to stop ({reason}).";
        if (skipped > 0)
        {
            summary += $" Left {skipped} process(es) with a SteamVR name running because they are in another Windows session or outside the SteamVR runtime folder.";
        }
        _app.Log.Info(summary);
        return summary;
    }

    /// <summary>
    /// True when a process found by a SteamVR runtime name may be stopped for a SteamVR restart: it runs in this
    /// Windows session and, when the runtime folder is known and the image path is readable, lives inside it.
    /// </summary>
    internal static bool IsSteamVrRuntimeProcess(int processSessionId, string? imagePath, int currentSessionId, string? runtimeRoot)
    {
        if (processSessionId != currentSessionId)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(runtimeRoot) || string.IsNullOrWhiteSpace(imagePath))
        {
            return true;
        }

        return ProcessIdentity.IsUnderDirectory(imagePath, runtimeRoot);
    }

    private static readonly string[] SteamVrRuntimeProcessNames =
    [
        "vrserver",
        "vrcompositor",
        "vrdashboard",
        "vrmonitor",
        "vrstartup",
        "vrwebhelper",
        "vrcleanup"
    ];

    private static (string StartupPath, string ServerPath)? TryResolveSteamVrPaths()
    {
        var openVrPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "openvr",
            "openvrpaths.vrpath");
        if (!File.Exists(openVrPath))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(openVrPath));
            if (!doc.RootElement.TryGetProperty("runtime", out var runtime)
                || runtime.ValueKind != JsonValueKind.Array
                || runtime.GetArrayLength() == 0)
            {
                return null;
            }

            var root = runtime[0].GetString();
            if (string.IsNullOrWhiteSpace(root))
            {
                return null;
            }

            var startup = Path.Combine(root, "bin", "win64", "vrstartup.exe");
            var server = Path.Combine(root, "bin", "win64", "vrserver.exe");
            if (!File.Exists(startup) || !File.Exists(server))
            {
                return null;
            }

            return (startup, server);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsProcessRunning(string name)
    {
        try
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                return processes.Length > 0;
            }
            finally
            {
                foreach (var process in processes)
                {
                    process.Dispose();
                }
            }
        }
        catch
        {
            return false;
        }
    }
}
