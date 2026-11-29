using System.Windows.Threading;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// Logs PCVR session connect / disconnect and what the tray will apply or skip.
/// </summary>
public sealed class LinkSessionWatchService : IDisposable
{
    private readonly App _app;
    private readonly DispatcherTimer _timer;
    private readonly PcvrSessionTracker _tracker = new();

    /// <summary>Generation whose connect actions ran (a confirmed session); 0 when none.</summary>
    private long _confirmedGeneration;
    private string? _lastFingerprint;
    private int _pollGate;
    private DateTime _resumeQuietUntilUtc = DateTime.MinValue;
    private bool _syncAdbAfterResumeQuiet;
    private int _deferAutomaticAdb;

    public bool IsResumeQuiet => DateTime.UtcNow < _resumeQuietUntilUtc;

    /// <summary>
    /// True during the post-sleep quiet window and until the settled probe has updated ADB.
    /// Headset polling must not run in that gap.
    /// </summary>
    public bool DeferAutomaticAdb => IsResumeQuiet || Volatile.Read(ref _deferAutomaticAdb) == 1;

    /// <summary>Ignore connect/disconnect edges while Windows audio / DeviceCache settle after sleep.</summary>
    private static readonly TimeSpan ResumeQuiet = TimeSpan.FromSeconds(20);

    public LinkSessionWatchService(App app)
    {
        _app = app;
        _timer = new DispatcherTimer { Interval = IdleCadence.Quiet };
        _timer.Tick += (_, _) => BeginPoll();
    }

    public void Start()
    {
        if (_timer.IsEnabled)
        {
            return;
        }

        _timer.Start();
        BeginPoll();
    }

    public void Dispose() => _timer.Stop();

    /// <summary>
    /// PC woke from sleep — DeviceCache / OVRService / audio often blip. Re-baseline quietly
    /// so we do not toast “Link session ended” for a ghost drop.
    /// </summary>
    public void NotifySystemResumed()
    {
        _resumeQuietUntilUtc = DateTime.UtcNow + ResumeQuiet;
        _syncAdbAfterResumeQuiet = true;
        Volatile.Write(ref _deferAutomaticAdb, 1);
        _app.LinkConnection.InvalidateCache();
        try
        {
            var status = _app.LinkConnection.Probe(includeEnumHmd: false);
            _lastFingerprint = BuildFingerprint(status);
            _tracker.Rebaseline(PcvrSessionState.From(status, steamLinkEvidence: HasSteamStreamingAudio(status)));
            ApplyCadence(status.SessionActive);
            _app.Log.Info(
                "System resumed — ignoring Link connect/disconnect edges for "
                + $"{(int)ResumeQuiet.TotalSeconds}s (probe: {status.InfoBanner}).");
        }
        catch (Exception ex)
        {
            _lastFingerprint = null;
            _app.Log.Warn($"Resume Link baseline failed: {ex.Message}");
        }
    }

    private void ApplyCadence(bool sessionActive)
    {
        IdleCadence.Set(_timer, sessionActive ? IdleCadence.Watching : IdleCadence.Quiet);
    }

    private void BeginPoll()
    {
        if (_app.IsShuttingDown || Interlocked.Exchange(ref _pollGate, 1) != 0)
        {
            return;
        }

        Task.Run(() =>
        {
            try
            {
                Poll();
            }
            catch (Exception ex)
            {
                if (!IsResumeQuiet)
                {
                    Volatile.Write(ref _deferAutomaticAdb, 0);
                }

                _app.Dispatcher.BeginInvoke(() =>
                    _app.Log.Warn($"Link session watcher failed: {ex.Message}"));
            }
            finally
            {
                Interlocked.Exchange(ref _pollGate, 0);
            }
        });
    }

    private void Poll()
    {
        var status = _app.LinkConnection.Probe(includeEnumHmd: false);
        var live = IsLivePcvrSession(status);
        SessionFlightRecorder.ObserveLink(status, caller: nameof(LinkSessionWatchService));
        _app.Dispatcher.BeginInvoke(() => ApplyCadence(live || status.SessionActive));
        var fingerprint = BuildFingerprint(status);
        var state = PcvrSessionState.From(status, steamLinkEvidence: live && HasSteamStreamingAudio(status));

        if (DateTime.UtcNow < _resumeQuietUntilUtc)
        {
            _lastFingerprint = fingerprint;
            _tracker.Rebaseline(state);
            if (state.Live && state.Provider != PcvrStreamingProvider.SteamVrUnconfirmed)
            {
                _confirmedGeneration = _tracker.Generation;
            }

            return;
        }

        if (_syncAdbAfterResumeQuiet)
        {
            _syncAdbAfterResumeQuiet = false;
            var syncStatus = status;
            var syncLive = live;
            _app.Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    SyncAdbToSettledSession(syncStatus, syncLive);
                }
                finally
                {
                    Volatile.Write(ref _deferAutomaticAdb, 0);
                }
            });
        }

        var previousFingerprint = _lastFingerprint;
        _lastFingerprint = fingerprint;
        var update = _tracker.Observe(state);
        var effect = PcvrSessionEffects.For(update, _confirmedGeneration);
        switch (effect)
        {
            case PcvrSessionEffect.Connect:
            case PcvrSessionEffect.Confirmed:
                _confirmedGeneration = update.Generation;
                SessionFlightRecorder.State(
                    "link-session",
                    effect == PcvrSessionEffect.Confirmed ? "confirmed" : "started",
                    $"generation={update.Generation} provider={state.Provider} runtime={state.Runtime} transport={state.Transport} kind={status.Kind}",
                    nameof(LinkSessionWatchService));
                _app.Dispatcher.BeginInvoke(() =>
                {
                    if (effect == PcvrSessionEffect.Confirmed)
                    {
                        _app.Log.Info($"{state.Describe()} confirmed for session #{update.Generation} (Steam Streaming is now the default audio device).");
                    }

                    RunConnectActions(status, update);
                });
                return;

            case PcvrSessionEffect.Unconfirmed:
            case PcvrSessionEffect.PreviousEndedNowUnconfirmed:
                SessionFlightRecorder.State(
                    "link-session",
                    "unconfirmed",
                    $"generation={update.Generation} provider={state.Provider} runtime={state.Runtime} kind={status.Kind} previous={update.Previous?.Provider}",
                    nameof(LinkSessionWatchService));
                _app.Dispatcher.BeginInvoke(() =>
                {
                    if (effect == PcvrSessionEffect.PreviousEndedNowUnconfirmed)
                    {
                        LogSessionEnded(update.Previous?.Kind, status, update.Generation - 1);
                    }

                    _app.Log.Info(
                        $"SteamVR is running but no headset stream is confirmed (no Steam Link, Meta Link or Virtual Desktop evidence; session #{update.Generation}). "
                        + "Headset ADB, overlay closing, announcements and audio switching stay off until one is detected.");
                });
                return;

            case PcvrSessionEffect.Handoff:
                _confirmedGeneration = update.Generation;
                SessionFlightRecorder.State(
                    "link-session",
                    "provider-changed",
                    $"generation={update.Generation} from={update.Previous?.Provider} to={state.Provider} runtime={state.Runtime} kind={status.Kind}",
                    nameof(LinkSessionWatchService));
                _app.Dispatcher.BeginInvoke(() =>
                {
                    _app.Log.Info(
                        $"PCVR provider changed: {update.Previous?.Describe() ?? "none"} → {state.Describe()} "
                        + $"(session #{update.Generation}, no idle gap).");
                    _app.AudioWatch?.NotifyPcvrProviderChanged(state);
                    RunConnectActions(status, update);
                });
                return;

            case PcvrSessionEffect.QuietEnd:
                SessionFlightRecorder.State(
                    "link-session",
                    "ended-unconfirmed",
                    $"generation={update.Generation} previousProvider={update.Previous?.Provider}",
                    nameof(LinkSessionWatchService));
                _app.Dispatcher.BeginInvoke(() =>
                {
                    _app.Log.Info($"SteamVR closed (session #{update.Generation}); no PCVR stream had been confirmed for it, so nothing to restore.");
                    _app.HeadsetWatch?.NotifyPcvrSessionEnded();
                });
                return;
        }

        switch (update.Transition)
        {
            case PcvrSessionTransition.RuntimeChanged when effect == PcvrSessionEffect.RuntimeChange:
                SessionFlightRecorder.State(
                    "link-session",
                    "runtime-changed",
                    $"generation={update.Generation} from={update.Previous?.Runtime} to={state.Runtime} provider={state.Provider}",
                    nameof(LinkSessionWatchService));
                _app.Dispatcher.BeginInvoke(() =>
                {
                    _app.Log.Info(
                        $"PCVR runtime changed on {state.Describe()}: {update.Previous?.Runtime} → {state.Runtime} "
                        + $"(same session #{update.Generation}; nothing re-applied, not announced).");
                    _app.HeadsetWatch?.NotifyPcvrSession(status);
                });
                return;

            case PcvrSessionTransition.RuntimeChanged:
            case PcvrSessionTransition.MetadataChanged:
            case PcvrSessionTransition.ProviderChangePending:
                SessionFlightRecorder.State(
                    "link-session",
                    update.Transition == PcvrSessionTransition.MetadataChanged ? "metadata-changed" : "provider-change-pending",
                    $"generation={update.Generation} provider={update.Previous?.Provider}->{state.Provider} "
                    + $"transport={update.Previous?.Transport}->{state.Transport} kind={update.Previous?.Kind}->{status.Kind} "
                    + "(same session; not a new connection)",
                    nameof(LinkSessionWatchService));
                return;

            case PcvrSessionTransition.EndPending when effect == PcvrSessionEffect.EndPending:
                _app.Log.Info(
                    $"Link drop suspected ({update.PendingPolls}/{PcvrSessionTracker.EndConfirmPollsRequired}) — "
                    + $"{status.InfoBanner}; waiting before treating as session end.");
                return;

            case PcvrSessionTransition.Ended:
                SessionFlightRecorder.State(
                    "link-session",
                    "ended",
                    $"generation={update.Generation} previousProvider={update.Previous?.Provider} previousKind={update.Previous?.Kind} banner={status.InfoBanner}",
                    nameof(LinkSessionWatchService));
                _app.Dispatcher.BeginInvoke(() => LogSessionEnded(update.Previous?.Kind, status, update.Generation));
                return;
        }

        // Not live and no session to end. Meta Wi-Fi auto-connect without Link UI: informational, not an error.
        if (!live
            && !string.Equals(fingerprint, previousFingerprint, StringComparison.Ordinal)
            && status.Kind is VrConnectionKind.MetaAirLink or VrConnectionKind.MetaWiredLink
            && status.Summary.Contains("auto-connect", StringComparison.OrdinalIgnoreCase))
        {
            _app.Dispatcher.BeginInvoke(() => _app.Log.Info(
                $"Meta DeviceCache — {status.InfoBanner}. "
                + "Headset is on the network without a Link stream (normal if you use Steam Link / VD)."));
        }
    }

    private void RunConnectActions(VrConnectionStatus status, PcvrSessionUpdate update)
    {
        _app.SessionRecover.NotifySessionStarted();
        // Only confirmed sessions reach this point (connect, Steam Link confirmation, provider handoff).
        _app.MonitorSleep?.NotifySessionConfirmed(update.Current, update.Generation);
        LogConnected(status, update);
        _app.HeadsetWatch?.NotifyPcvrSession(status);
        _app.HeadsetAnnouncer.AnnounceSessionConnected(status, update.Generation);
    }

    /// <summary>Steam Link makes its Steam Streaming speakers the default; only checked while a SteamVR session is live.</summary>
    private bool HasSteamStreamingAudio(VrConnectionStatus status)
    {
        if (status.Kind != VrConnectionKind.SteamLinkOrSteamVr)
        {
            return false;
        }

        try
        {
            return AudioEndpointClassifier.SteamLinkOwnsDefaultPlayback(_app.Audio.ListDevices(AudioDeviceKind.Playback));
        }
        catch
        {
            return false;
        }
    }

    private void LogSessionEnded(VrConnectionKind? previousActive, VrConnectionStatus status, long generation)
    {
        var ended = previousActive switch
        {
            VrConnectionKind.SteamLinkOrSteamVr => "Steam Link / SteamVR session ended",
            VrConnectionKind.VirtualDesktop => "Virtual Desktop session ended",
            VrConnectionKind.MetaAirLink => "Meta Air Link session ended",
            VrConnectionKind.MetaWiredLink => "Meta wired Link session ended",
            _ => "Link session ended"
        };

        _app.HeadsetWatch?.NotifyPcvrSessionEnded();
        _app.MonitorSleep?.NotifySessionEnded(ended);
        if (status.Summary.Contains("auto-connect", StringComparison.OrdinalIgnoreCase))
        {
            _app.Log.Info($"{ended} (session #{generation}) — Meta DeviceCache still shows auto-connect (headset on Wi-Fi).");
            _app.SessionRecover.NotifySessionEnded(previousActive, ended);
            // Speak while headset audio may still be default — restore speakers after.
            _app.HeadsetAnnouncer.AnnounceSessionDisconnected(previousActive, generation);
            _app.AudioWatch?.NotifyPcvrSessionEnded($"{ended} — restoring desktop / fallback audio.");
            return;
        }

        _app.Log.Info($"{ended} (session #{generation}) — {status.InfoBanner}");
        _app.SessionRecover.NotifySessionEnded(previousActive, ended);
        _app.HeadsetAnnouncer.AnnounceSessionDisconnected(previousActive, generation);
        _app.AudioWatch?.NotifyPcvrSessionEnded($"{ended} — restoring desktop / fallback audio.");
    }

    /// <summary>
    /// After the post-sleep quiet window, align ADB with the settled Link probe.
    /// One reading is enough here because the quiet window already absorbed the blip.
    /// </summary>
    private void SyncAdbToSettledSession(VrConnectionStatus status, bool live)
    {
        if (live && IsLivePcvrSession(status))
        {
            _app.HeadsetWatch?.NotifyPcvrSession(status);
            return;
        }

        _app.HeadsetWatch?.NotifyPcvrSessionEnded();
    }

    /// <summary>Current session generation and state (diagnostics).</summary>
    public (long Generation, PcvrSessionState? Active) CurrentSession => (_tracker.Generation, _tracker.Active);

    private void LogConnected(VrConnectionStatus status, PcvrSessionUpdate update)
    {
        var caps = VrSessionCapabilities.From(status);
        var serial = string.IsNullOrWhiteSpace(status.HeadsetSerial) ? "unknown serial" : status.HeadsetSerial;
        _app.Log.Info(
            $"Link connected (session #{update.Generation}: provider {update.Current.Describe()}, runtime "
            + $"{update.Current.Runtime}, transport {update.Current.Transport}) — {status.InfoBanner}");
        if (!string.IsNullOrWhiteSpace(status.Detail))
        {
            _app.Log.Info($"Link detail — {status.Detail}");
        }

        _app.Log.Info(
            $"Link session — serial {serial}; Meta Link registry {(caps.AllowsMetaLinkRegistry ? "allowed" : "skipped")}; "
            + $"ODT SS/ASW {(caps.AllowsOculusDebugTool ? "allowed" : "skipped")}; "
            + $"ADB tweaks {(caps.AllowsHeadsetAdb ? "allowed" : "skipped")}; "
            + $"OpenXR switch {(caps.AllowsOpenXrSwitch ? "allowed" : "skipped")}.");

        if (_app.Settings.Current.CloseOverlaysOnLinkConnect
            && !_app.Automation.Allows(AutomaticAction.OverlayClose, "close the configured overlay programs on Link connect"))
        {
            return;
        }

        var overlays = _app.OverlayClose.CloseConfiguredOverlays(status.InfoBanner);
        if (!string.IsNullOrWhiteSpace(overlays))
        {
            _app.Log.Info(overlays);
        }
    }

    internal static string BuildFingerprint(VrConnectionStatus status)
    {
        if (!IsLivePcvrSession(status))
        {
            if (status.Summary.Contains("auto-connect", StringComparison.OrdinalIgnoreCase)
                || status.Summary.Contains("inoperable", StringComparison.OrdinalIgnoreCase))
            {
                return $"broken:{status.Kind}:{status.HeadsetSerial}:{status.DeviceCacheConnectionState}";
            }

            return $"idle:{status.Kind}:{status.IsUsingAirLink}";
        }

        return $"active:{status.Kind}:{status.HeadsetSerial}:{status.DeviceCacheConnectionState}:{status.IsUsingAirLink}";
    }

    /// <summary>
    /// Real PCVR stream — not DeviceCache Wi‑Fi auto-connect / EnumHmd ghosts that flip on sleep/wake.
    /// </summary>
    internal static bool IsLivePcvrSession(VrConnectionStatus status)
    {
        if (!status.SessionActive)
        {
            return false;
        }

        return status.Kind switch
        {
            VrConnectionKind.SteamLinkOrSteamVr => true,
            VrConnectionKind.VirtualDesktop => true,
            _ => status.MetaLinkStreaming
        };
    }
}
