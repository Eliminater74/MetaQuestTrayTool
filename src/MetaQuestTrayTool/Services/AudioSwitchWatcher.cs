using System.Windows.Threading;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// Audio policy (user boot settings stay until PCVR, then restore after):
/// 1. App / Windows start — never call SetDefault (leave desktop audio alone).
/// 2. PCVR session starts — switch to the streaming provider's endpoints (Meta Link, Steam Link, Virtual Desktop)
///    or the user's configured VR devices; an ambiguous provider leaves Windows defaults alone.
/// 3. Provider handoff without an idle gap (Steam Link to Air Link) — re-target VR audio, keep the desktop fallback.
/// 4. PCVR session ends — restore only the roles the tray set and nobody changed since.
/// Idle polls are slow; active VR latch polls faster for a clean restore.
/// Timer stops entirely when auto-switch is disabled.
/// </summary>
public sealed class AudioSwitchWatcher : IDisposable
{
    private readonly App _app;
    private readonly DispatcherTimer _timer;
    private bool _armed;
    private bool _baselineHardware;
    private bool _baselineHeadsetAudio;
    private bool _vrDevicesApplied;
    private int _deadSessionHits;
    private DateTime _lastFallbackCaptureUtc = DateTime.MinValue;
    private AudioRoleIds _owned = AudioRoleIds.None;
    private PcvrStreamingProvider _provider = PcvrStreamingProvider.None;
    private string? _lastNotLatchedNote;

    /// <summary>Provider the current VR audio latch was made for (None when not latched).</summary>
    public PcvrStreamingProvider LatchedProvider => _vrDevicesApplied ? _provider : PcvrStreamingProvider.None;

    /// <summary>Roles the tray changed for the current session.</summary>
    public AudioRoleIds OwnedRoles => _owned;

    public AudioSwitchWatcher(App app)
    {
        _app = app;
        _timer = new DispatcherTimer
        {
            Interval = IdleCadence.Quiet
        };
        _timer.Tick += (_, _) => Poll();
    }

    public void Start() => SyncTimer();

    public void Dispose()
    {
        _timer.Stop();
        if (_vrDevicesApplied)
        {
            RestoreFallback("Audio watcher stopped — restoring desktop / fallback audio.");
        }
    }

    /// <summary>Start/stop from settings changes (tray / audio window).</summary>
    public void SyncTimer()
    {
        if (_app.Settings.Current.Audio.AutoSwitchEnabled)
        {
            if (!_timer.IsEnabled)
            {
                _armed = false;
                _timer.Start();
            }

            IdleCadence.Set(_timer, _vrDevicesApplied ? IdleCadence.Active : IdleCadence.Quiet);
        }
        else
        {
            _timer.Stop();
            if (_vrDevicesApplied)
            {
                RestoreFallback("Audio switching disabled — restoring desktop / fallback audio.");
            }

            _armed = false;
            _deadSessionHits = 0;
        }
    }

    /// <summary>Immediate restore when Link / SteamVR session drop is detected elsewhere.</summary>
    public void NotifyPcvrSessionEnded(string reason)
    {
        if (!_vrDevicesApplied)
        {
            return;
        }

        SessionFlightRecorder.State("audio", "NotifyPcvrSessionEnded", reason, nameof(AudioSwitchWatcher));

        _deadSessionHits = 0;
        _baselineHardware = false;
        _baselineHeadsetAudio = false;
        RestoreFallback(reason);
        SyncTimer();
    }

    /// <summary>
    /// A live session handed off to another provider without an idle gap. Re-target VR audio for the new provider;
    /// the desktop fallback is not re-captured (the current defaults are the previous session's streaming endpoints).
    /// </summary>
    public void NotifyPcvrProviderChanged(PcvrSessionState state)
    {
        if (!_vrDevicesApplied || !_app.Settings.Current.Audio.AutoSwitchEnabled || state.Provider == _provider)
        {
            return;
        }

        if (!_app.Automation.Allows(AutomaticAction.AudioSwitching, $"re-target VR audio to {state.Describe()}"))
        {
            return;
        }

        var audio = _app.Settings.Current.Audio;
        var plan = _app.Audio.PlanVrRoute(audio, state.Provider);
        SessionFlightRecorder.State("audio", "NotifyPcvrProviderChanged", $"from={_provider} to={plan.Provider}", nameof(AudioSwitchWatcher));
        if (plan.LeavesDefaultsAlone)
        {
            _app.Log.Info($"PCVR provider changed to {state.Describe()} — {string.Join(" ", plan.Notes)} VR audio left as it is.");
            _provider = plan.Provider;
            return;
        }

        var result = _app.Audio.ApplyVrRoute(plan, out var owned);
        _owned = _owned.Merge(owned);
        _provider = plan.Provider;
        _deadSessionHits = 0;
        SessionFlightRecorder.Mutation("audio", "RetargetVr", result, nameof(AudioSwitchWatcher));
        _app.Log.Info($"PCVR provider changed to {state.Describe()} — VR audio re-targeted, desktop fallback kept. {result}");
    }

    private void Poll()
    {
        var settings = _app.Settings.Current.Audio;
        if (!settings.AutoSwitchEnabled)
        {
            SyncTimer();
            return;
        }

        // While latched we switched output to the headset — do not treat "headset is still
        // default" as session-alive or audio never restores after PCVR exit.
        var hardware = IsPcvrSessionActive(settings, forExitWhileLatched: _vrDevicesApplied);
        var headsetAudio = !_vrDevicesApplied
                           && settings.Trigger == AudioSwitchTrigger.LinkAudioDevice
                           && _app.Audio.IsLinkAudioSessionActive(settings);
        var sessionAlive = hardware
                           || (settings.Trigger == AudioSwitchTrigger.LinkAudioDevice && headsetAudio);

        // Rarely remember desktop defaults — MMDevice enumeration is not free.
        if (!_vrDevicesApplied
            && !sessionAlive
            && DateTime.UtcNow - _lastFallbackCaptureUtc > TimeSpan.FromMinutes(2))
        {
            RememberDesktopFallback(settings);
            _lastFallbackCaptureUtc = DateTime.UtcNow;
        }

        // First poll after enable: snapshot baselines only — never SetDefault on launch.
        if (!_armed)
        {
            _armed = true;
            _baselineHardware = hardware;
            _baselineHeadsetAudio = headsetAudio;
            _vrDevicesApplied = false;
            _deadSessionHits = 0;
            _app.Log.Info(
                "Audio watcher: armed — leaving boot audio alone until a new PCVR session starts "
                + $"(hardware={(hardware ? "yes" : "no")}, headsetDefault={(headsetAudio ? "yes" : "no")}).");
            SyncTimer();
            return;
        }

        if (!_vrDevicesApplied)
        {
            // Rising edge only — leftover Meta virtual / sticky DeviceCache at boot is ignored.
            var hardwareStarted = hardware && !_baselineHardware;
            var headsetAudioStarted = headsetAudio && !_baselineHeadsetAudio;
            // Meta virtual becoming default alone used to latch with empty VR device IDs, then
            // immediately restore (no live stream yet) in a loop — that killed headset TTS.
            var liveStream = IsLivePcvrStream();
            var hasVrTargets = !string.IsNullOrWhiteSpace(settings.VrPlaybackDeviceId)
                               || !string.IsNullOrWhiteSpace(settings.VrRecordingDeviceId)
                               || _app.Audio.ListDevices(AudioDeviceKind.Playback)
                                   .Any(_app.Audio.IsPersistentVirtualHeadsetDriver);
            if (hardwareStarted || (headsetAudioStarted && (liveStream || hasVrTargets)))
            {
                SwitchToVr(
                    hardwareStarted
                        ? "PCVR session started."
                        : "Headset became Windows default (Link audio) — treating as PCVR start.",
                    CurrentProvider(settings));
            }
            else
            {
                if (!hardware)
                {
                    _baselineHardware = false;
                }

                if (!headsetAudio)
                {
                    _baselineHeadsetAudio = false;
                }
            }

            SyncTimer();
            return;
        }

        // Latched: only live PCVR stream signals (SteamVR / Link streaming / VD) — not our own VR default.
        if (sessionAlive)
        {
            _deadSessionHits = 0;
            SyncTimer();
            return;
        }

        // Link often flips Meta virtual as default a few seconds before SteamVR / streaming
        // looks "alive". Stay latched while headset audio is still the Windows default.
        if (_app.Audio.IsCurrentPlaybackHeadset() && IsLivePcvrStream() == false)
        {
            var stillLink = false;
            try
            {
                stillLink = _app.LinkConnection.Probe(includeEnumHmd: false, includeAudioLink: true).SessionActive;
            }
            catch
            {
                // ignore
            }

            if (stillLink || _app.Audio.IsLinkAudioSessionActive(settings))
            {
                _deadSessionHits = 0;
                SyncTimer();
                return;
            }
        }

        _deadSessionHits++;
        if (_deadSessionHits < 2)
        {
            SyncTimer();
            return;
        }

        _deadSessionHits = 0;
        _baselineHardware = false;
        _baselineHeadsetAudio = false;
        RestoreFallback("PCVR session ended — restoring desktop / fallback audio.");
        SyncTimer();
    }

    private bool IsPcvrSessionActive(AudioSwitchSettings settings, bool forExitWhileLatched)
    {
        _ = forExitWhileLatched;

        if (settings.Trigger == AudioSwitchTrigger.OculusService)
        {
            _app.Oculus.Refresh();
            return _app.Oculus.IsServiceRunning;
        }

        // Entry and exit both require a live stream — SessionActive alone includes EnumHmd /
        // DeviceCache Wi‑Fi ghosts that would steal desktop audio while Link is not up.
        return IsLivePcvrStream();
    }

    /// <summary>
    /// True while a real PCVR stream is up — used to release the VR-audio latch on exit.
    /// Ignores DeviceCache auto-connect, ADB, and headset-as-default (we set that ourselves).
    /// </summary>
    private bool IsLivePcvrStream()
    {
        try
        {
            var status = _app.LinkConnection.Probe(includeEnumHmd: false, includeAudioLink: true);
            if (status.SteamVrRunning || status.VirtualDesktopRunning)
            {
                return true;
            }

            return status.MetaLinkStreaming;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Streaming provider of the live session; the OVRService trigger means Meta Link.</summary>
    private PcvrStreamingProvider CurrentProvider(AudioSwitchSettings settings)
    {
        try
        {
            var state = PcvrSessionState.From(_app.LinkConnection.Probe(includeEnumHmd: false, includeAudioLink: true));
            if (!state.Live && settings.Trigger == AudioSwitchTrigger.OculusService)
            {
                return PcvrStreamingProvider.MetaLink;
            }

            // Headset-audio trigger without a live stream yet: Meta Link sets its virtual endpoint first.
            return state.Live ? state.Provider : PcvrStreamingProvider.MetaLink;
        }
        catch
        {
            return PcvrStreamingProvider.Unknown;
        }
    }

    private void RememberDesktopFallback(AudioSwitchSettings audio)
    {
        var beforePlayback = audio.FallbackPlaybackDeviceId;
        var beforeRecording = audio.FallbackRecordingDeviceId;
        _app.Audio.CaptureCurrentAsFallback(audio);
        if (!string.Equals(beforePlayback, audio.FallbackPlaybackDeviceId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(beforeRecording, audio.FallbackRecordingDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            _app.Settings.Save();
        }
    }

    private void SwitchToVr(string reason, PcvrStreamingProvider provider)
    {
        if (!_app.Automation.Allows(AutomaticAction.AudioSwitching, $"switch Windows audio to the {PcvrSessionStateLabel(provider)} endpoints"))
        {
            return;
        }

        var audio = _app.Settings.Current.Audio;
        var plan = _app.Audio.PlanVrRoute(audio, provider);
        if (plan.LeavesDefaultsAlone)
        {
            // Do not latch — otherwise we restore desktop immediately and flap forever. Retry on the next poll
            // (Steam Link's endpoints appear a few seconds after SteamVR). Log each distinct reason once.
            var note = $"{reason} Not switching audio: {string.Join(" ", plan.Notes)}";
            if (!string.Equals(note, _lastNotLatchedNote, StringComparison.Ordinal))
            {
                _lastNotLatchedNote = note;
                _app.Log.Info(note + " Will retry while the session is live.");
                if (plan.Provider is PcvrStreamingProvider.MetaLink or PcvrStreamingProvider.SteamLink or PcvrStreamingProvider.VirtualDesktop)
                {
                    _app.HeadsetAnnouncer.AnnounceAudioRouting("VR audio is unavailable. Check Audio settings.");
                }
            }

            return;
        }

        _lastNotLatchedNote = null;
        if (audio.CaptureFallbackOnEachLinkSession
            || (string.IsNullOrWhiteSpace(audio.FallbackPlaybackDeviceId)
                && string.IsNullOrWhiteSpace(audio.FallbackRecordingDeviceId)))
        {
            // Streaming endpoints the provider already made default are never stored (AudioEndpointClassifier).
            var captured = _app.Audio.CaptureCurrentAsFallback(audio);
            _app.Settings.Save();
            _app.Log.Info(captured);
        }

        var result = _app.Audio.ApplyVrRoute(plan, out var owned);
        _vrDevicesApplied = true;
        _owned = owned;
        _provider = plan.Provider;
        _deadSessionHits = 0;
        _baselineHardware = true;
        _baselineHeadsetAudio = true;
        SessionFlightRecorder.Mutation("audio", "SwitchToVr", $"provider={plan.Provider} {result}", nameof(AudioSwitchWatcher));
        _app.Log.Info($"{reason} VR audio for {PcvrSessionStateLabel(plan.Provider)}. {result}");
    }

    private static string PcvrSessionStateLabel(PcvrStreamingProvider provider) => provider switch
    {
        PcvrStreamingProvider.MetaLink => "Meta Link",
        PcvrStreamingProvider.SteamLink => "Steam Link",
        PcvrStreamingProvider.VirtualDesktop => "Virtual Desktop",
        _ => "PCVR"
    };

    private void RestoreFallback(string reason)
    {
        var owned = _owned;
        var result = _app.Audio.RestoreOwnedDevices(_app.Settings.Current.Audio, owned);
        _vrDevicesApplied = false;
        _owned = AudioRoleIds.None;
        _provider = PcvrStreamingProvider.None;
        SessionFlightRecorder.Mutation("audio", "RestoreFallback", $"{reason} {result}", nameof(AudioSwitchWatcher));
        _app.Log.Info($"{reason} {result}");
        if (owned.Any
            && (result.Contains("no desktop fallback", StringComparison.OrdinalIgnoreCase)
                || result.Contains("Could not", StringComparison.OrdinalIgnoreCase)))
        {
            _app.HeadsetAnnouncer.AnnounceAudioRouting("Desktop audio restore failed. Check Audio settings.");
        }
    }
}
