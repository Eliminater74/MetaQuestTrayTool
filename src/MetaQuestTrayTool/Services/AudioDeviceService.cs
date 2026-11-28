using NAudio.CoreAudioApi;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Native;

namespace MetaQuestTrayTool.Services;

public sealed class AudioDeviceService
{
    private static readonly string[] HeadsetNameHints =
    [
        "oculus",
        "quest",
        "rift",
        "meta virtual audio",
        "headphones (oculus",
        "steamvr",
        "vive",
        "index",
        "galaxy xr"
    ];

    /// <summary>
    /// Meta/Oculus installs a virtual audio endpoint that stays Active even when the
    /// headset is offline. Presence alone must never mean "Link is running".
    /// </summary>
    private static readonly string[] PersistentVirtualHeadsetHints =
    [
        "oculus virtual audio",
        "meta virtual audio",
        "headphones (oculus virtual audio"
    ];

    private readonly object _cacheLock = new();
    private IReadOnlyList<AudioDeviceInfo>? _playbackCache;
    private IReadOnlyList<AudioDeviceInfo>? _recordingCache;
    private DateTime _playbackCacheUtc = DateTime.MinValue;
    private DateTime _recordingCacheUtc = DateTime.MinValue;
    private static readonly TimeSpan DeviceListCache = TimeSpan.FromSeconds(3);

    private bool? _linkSessionCached;
    private string? _linkSessionCacheKey;
    private DateTime _linkSessionCachedUtc = DateTime.MinValue;
    private static readonly TimeSpan LinkSessionCache = TimeSpan.FromSeconds(2);

    public IReadOnlyList<AudioDeviceInfo> ListDevices(AudioDeviceKind kind, bool force = false)
    {
        if (!force)
        {
            lock (_cacheLock)
            {
                if (kind == AudioDeviceKind.Playback
                    && _playbackCache is not null
                    && DateTime.UtcNow - _playbackCacheUtc < DeviceListCache)
                {
                    return _playbackCache;
                }

                if (kind == AudioDeviceKind.Recording
                    && _recordingCache is not null
                    && DateTime.UtcNow - _recordingCacheUtc < DeviceListCache)
                {
                    return _recordingCache;
                }
            }
        }

        using var enumerator = new MMDeviceEnumerator();
        var dataFlow = kind == AudioDeviceKind.Playback ? DataFlow.Render : DataFlow.Capture;
        var devices = enumerator.EnumerateAudioEndPoints(dataFlow, DeviceState.Active);

        string? defaultMultimedia = null;
        string? defaultCommunications = null;
        try
        {
            defaultMultimedia = enumerator.GetDefaultAudioEndpoint(dataFlow, Role.Multimedia).ID;
        }
        catch
        {
            // No default device.
        }

        try
        {
            defaultCommunications = enumerator.GetDefaultAudioEndpoint(dataFlow, Role.Communications).ID;
        }
        catch
        {
            // No default communications device.
        }

        var list = devices
            .Select(device => new AudioDeviceInfo
            {
                Id = device.ID,
                Name = device.FriendlyName,
                Kind = kind,
                IsDefaultMultimedia = string.Equals(device.ID, defaultMultimedia, StringComparison.OrdinalIgnoreCase),
                IsDefaultCommunications = string.Equals(device.ID, defaultCommunications, StringComparison.OrdinalIgnoreCase)
            })
            .OrderBy(device => device.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        lock (_cacheLock)
        {
            if (kind == AudioDeviceKind.Playback)
            {
                _playbackCache = list;
                _playbackCacheUtc = DateTime.UtcNow;
            }
            else
            {
                _recordingCache = list;
                _recordingCacheUtc = DateTime.UtcNow;
            }
        }

        return list;
    }

    public AudioDeviceInfo? GetDefault(AudioDeviceKind kind, bool communications = false)
    {
        return ListDevices(kind).FirstOrDefault(device =>
            communications ? device.IsDefaultCommunications : device.IsDefaultMultimedia);
    }

    public bool IsDeviceActive(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        return ListDevices(AudioDeviceKind.Playback)
            .Concat(ListDevices(AudioDeviceKind.Recording))
            .Any(device => device.Id.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
    }

    public bool LooksLikeHeadset(AudioDeviceInfo device) =>
        HeadsetNameHints.Any(hint => device.Name.Contains(hint, StringComparison.OrdinalIgnoreCase));

    public bool IsPersistentVirtualHeadsetDriver(AudioDeviceInfo device) =>
        PersistentVirtualHeadsetHints.Any(hint => device.Name.Contains(hint, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// True when Link / headset audio should be treated as the active session for auto-switch.
    /// Persistent Meta/Oculus virtual drivers stay in the device list forever — those only count
    /// when Windows is actually using them as the default multimedia output (Meta sets that when
    /// you enter Link). Removable headset endpoints still count by presence.
    /// </summary>
    public bool IsLinkAudioSessionActive(AudioSwitchSettings settings)
    {
        var cacheKey = settings.VrPlaybackDeviceId ?? string.Empty;
        lock (_cacheLock)
        {
            if (_linkSessionCached is not null
                && string.Equals(_linkSessionCacheKey, cacheKey, StringComparison.Ordinal)
                && DateTime.UtcNow - _linkSessionCachedUtc < LinkSessionCache)
            {
                return _linkSessionCached.Value;
            }
        }

        var playback = ListDevices(AudioDeviceKind.Playback);
        bool active;
        if (!string.IsNullOrWhiteSpace(settings.VrPlaybackDeviceId))
        {
            var configured = playback.FirstOrDefault(device =>
                device.Id.Equals(settings.VrPlaybackDeviceId, StringComparison.OrdinalIgnoreCase));
            if (configured is null)
            {
                active = false;
            }
            else
            {
                active = IsPersistentVirtualHeadsetDriver(configured)
                    ? configured.IsDefaultMultimedia
                    : true;
            }
        }
        else
        {
            var headsets = playback.Where(LooksLikeHeadset).ToList();
            if (headsets.Count == 0)
            {
                active = false;
            }
            else if (headsets.Any(device => !IsPersistentVirtualHeadsetDriver(device)))
            {
                // Removable / non-virtual headset endpoints appearing still mean "session".
                active = true;
            }
            else
            {
                // Only always-present Meta/Oculus virtual drivers: require Windows default output.
                active = headsets.Any(device => device.IsDefaultMultimedia);
            }
        }

        lock (_cacheLock)
        {
            _linkSessionCached = active;
            _linkSessionCacheKey = cacheKey;
            _linkSessionCachedUtc = DateTime.UtcNow;
        }

        return active;
    }

    public bool IsCurrentPlaybackHeadset()
    {
        var current = GetDefault(AudioDeviceKind.Playback);
        return current is not null && LooksLikeHeadset(current);
    }

    public string DescribeLinkAudioState(AudioSwitchSettings settings)
    {
        var active = IsLinkAudioSessionActive(settings);
        var playbackDefault = GetDefault(AudioDeviceKind.Playback)?.Name ?? "none";
        var virtualPresent = ListDevices(AudioDeviceKind.Playback).Any(IsPersistentVirtualHeadsetDriver);
        var note = virtualPresent
            ? " Oculus/Meta virtual audio is installed (always listed — not the same as Link being on)."
            : string.Empty;
        return active
            ? $"Headset is Windows default output (Link may be on). Default playback: {playbackDefault}.{note} Auto-switch only changes devices when a PCVR session starts or ends — not at tray launch."
            : $"Desktop audio. Default playback: {playbackDefault}.{note} Auto-switch leaves this alone until PCVR starts.";
    }

    public string SetDefault(string deviceId, bool includeCommunications)
    {
        try
        {
            PolicyConfig.SetDefaultEndpoint(deviceId, includeCommunications);
            var name = FindName(deviceId) ?? deviceId;
            return $"Default audio device set to '{name}'.";
        }
        catch (Exception ex)
        {
            return $"Could not set default audio device: {ex.Message}";
        }
    }

    public string SetCommunicationsDefault(string deviceId)
    {
        try
        {
            PolicyConfig.SetDefaultEndpoint(deviceId, setMultimedia: false, setCommunications: true);
            var name = FindName(deviceId) ?? deviceId;
            return $"Default communications device set to '{name}'.";
        }
        catch (Exception ex)
        {
            return $"Could not set communications device: {ex.Message}";
        }
    }

    public string ApplyVrDevices(AudioSwitchSettings settings)
    {
        var messages = new List<string>();
        var playbackId = settings.VrPlaybackDeviceId;

        // When the user never picked a VR playback device, use Meta/Oculus virtual (or the
        // current headset default) so auto-switch and headset TTS have a real endpoint.
        if (string.IsNullOrWhiteSpace(playbackId))
        {
            var playback = ListDevices(AudioDeviceKind.Playback, force: true);
            var auto = playback.FirstOrDefault(device => device.IsDefaultMultimedia && LooksLikeHeadset(device))
                       ?? playback.FirstOrDefault(IsPersistentVirtualHeadsetDriver);
            if (auto is not null)
            {
                playbackId = auto.Id;
                messages.Add($"Using headset playback '{auto.Name}' (no VR device was saved on Audio settings).");
            }
        }

        if (!string.IsNullOrWhiteSpace(playbackId))
        {
            if (!IsDeviceActive(playbackId))
            {
                messages.Add("VR playback device is not active yet (headset may still be connecting).");
            }
            else
            {
                messages.Add(SetDefault(playbackId, includeCommunications: false));
            }
        }

        if (!string.IsNullOrWhiteSpace(settings.VrRecordingDeviceId))
        {
            if (IsDeviceActive(settings.VrRecordingDeviceId))
            {
                messages.Add(SetDefault(settings.VrRecordingDeviceId, includeCommunications: false));
            }
        }

        if (settings.AlsoSetCommunicationsRole)
        {
            var commPlayback = settings.VrCommunicationsPlaybackDeviceId ?? playbackId ?? settings.VrPlaybackDeviceId;
            var commRecording = settings.VrCommunicationsRecordingDeviceId ?? settings.VrRecordingDeviceId;
            if (!string.IsNullOrWhiteSpace(commPlayback) && IsDeviceActive(commPlayback))
            {
                messages.Add(SetCommunicationsDefault(commPlayback));
            }

            if (!string.IsNullOrWhiteSpace(commRecording) && IsDeviceActive(commRecording))
            {
                messages.Add(SetCommunicationsDefault(commRecording));
            }
        }

        return messages.Count == 0
            ? "No VR audio devices are configured or active."
            : string.Join(" ", messages);
    }

    /// <summary>Current Windows default endpoint per role.</summary>
    public AudioRoleIds CurrentDefaults() => new(
        GetDefault(AudioDeviceKind.Playback)?.Id,
        GetDefault(AudioDeviceKind.Recording)?.Id,
        GetDefault(AudioDeviceKind.Playback, communications: true)?.Id,
        GetDefault(AudioDeviceKind.Recording, communications: true)?.Id);

    /// <summary>Provider-aware VR audio plan from the current endpoint list (see <see cref="ProviderAudioPlanner"/>).</summary>
    public AudioRoutePlan PlanVrRoute(AudioSwitchSettings settings, PcvrStreamingProvider provider) =>
        ProviderAudioPlanner.Plan(
            provider,
            settings,
            ListDevices(AudioDeviceKind.Playback, force: true),
            ListDevices(AudioDeviceKind.Recording, force: true));

    /// <summary>
    /// Applies a plan for automatic paths. Sets only roles whose target differs from the current default and reports
    /// those as <paramref name="owned"/> (roles the provider already switched are not the tray's to restore).
    /// </summary>
    public string ApplyVrRoute(AudioRoutePlan plan, out AudioRoleIds owned)
    {
        var current = CurrentDefaults();
        var messages = new List<string>(plan.Notes);
        string? Set(string? target, string? currentId, Func<string, string> apply)
        {
            if (target is null || string.Equals(target, currentId, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var result = apply(target);
            messages.Add(result);
            return result.StartsWith("Could not", StringComparison.OrdinalIgnoreCase) ? null : target;
        }

        owned = new AudioRoleIds(
            Set(plan.Targets.Playback, current.Playback, id => SetDefault(id, includeCommunications: false)),
            Set(plan.Targets.Recording, current.Recording, id => SetDefault(id, includeCommunications: false)),
            Set(plan.Targets.CommunicationsPlayback, current.CommunicationsPlayback, SetCommunicationsDefault),
            Set(plan.Targets.CommunicationsRecording, current.CommunicationsRecording, SetCommunicationsDefault));
        if (!plan.LeavesDefaultsAlone && !owned.Any)
        {
            messages.Add("The session's audio endpoints are already the Windows defaults (set by the provider); nothing changed.");
        }

        return string.Join(" ", messages);
    }

    /// <summary>Restores only the roles the tray set and nobody changed since (see <see cref="ProviderAudioPlanner.PlanRestore"/>).</summary>
    public string RestoreOwnedDevices(AudioSwitchSettings settings, AudioRoleIds owned)
    {
        var fallback = new AudioRoleIds(
            settings.FallbackPlaybackDeviceId,
            settings.FallbackRecordingDeviceId,
            settings.AlsoSetCommunicationsRole ? settings.FallbackCommunicationsPlaybackDeviceId ?? settings.FallbackPlaybackDeviceId : null,
            settings.AlsoSetCommunicationsRole ? settings.FallbackCommunicationsRecordingDeviceId ?? settings.FallbackRecordingDeviceId : null);
        var steps = ProviderAudioPlanner.PlanRestore(owned, CurrentDefaults(), fallback, IsDeviceActive);
        var messages = new List<string>();
        foreach (var step in steps)
        {
            if (step.TargetId is null)
            {
                if (step.SkipReason != "not changed by the tray")
                {
                    messages.Add($"{char.ToUpperInvariant(step.Role[0])}{step.Role[1..]}: {step.SkipReason}.");
                }

                continue;
            }

            messages.Add(step.Role.StartsWith("communications", StringComparison.Ordinal)
                ? SetCommunicationsDefault(step.TargetId)
                : SetDefault(step.TargetId, includeCommunications: false));
        }

        return messages.Count == 0
            ? "The tray had not changed any audio role this session; nothing to restore."
            : string.Join(" ", messages);
    }

    public string RestoreFallbackDevices(AudioSwitchSettings settings)
    {
        var messages = new List<string>();

        if (!string.IsNullOrWhiteSpace(settings.FallbackPlaybackDeviceId)
            && IsDeviceActive(settings.FallbackPlaybackDeviceId))
        {
            messages.Add(SetDefault(settings.FallbackPlaybackDeviceId, includeCommunications: false));
        }

        if (!string.IsNullOrWhiteSpace(settings.FallbackRecordingDeviceId)
            && IsDeviceActive(settings.FallbackRecordingDeviceId))
        {
            messages.Add(SetDefault(settings.FallbackRecordingDeviceId, includeCommunications: false));
        }

        if (settings.AlsoSetCommunicationsRole)
        {
            var commPlayback = settings.FallbackCommunicationsPlaybackDeviceId ?? settings.FallbackPlaybackDeviceId;
            var commRecording = settings.FallbackCommunicationsRecordingDeviceId ?? settings.FallbackRecordingDeviceId;
            if (!string.IsNullOrWhiteSpace(commPlayback) && IsDeviceActive(commPlayback))
            {
                messages.Add(SetCommunicationsDefault(commPlayback));
            }

            if (!string.IsNullOrWhiteSpace(commRecording) && IsDeviceActive(commRecording))
            {
                messages.Add(SetCommunicationsDefault(commRecording));
            }
        }

        return messages.Count == 0
            ? "No fallback audio devices are configured or currently available."
            : string.Join(" ", messages);
    }

    public string CaptureCurrentAsFallback(AudioSwitchSettings settings)
    {
        var playback = GetDefault(AudioDeviceKind.Playback);
        var recording = GetDefault(AudioDeviceKind.Recording);
        var commPlayback = GetDefault(AudioDeviceKind.Playback, communications: true);
        var commRecording = GetDefault(AudioDeviceKind.Recording, communications: true);

        // Never store the headset itself, or a streaming provider's virtual endpoint (Steam Link and Virtual
        // Desktop switch the Windows default themselves before the tray sees the session), as the fallback.
        if (playback is not null
            && !IsConfiguredVrDevice(settings, playback.Id)
            && !LooksLikeHeadset(playback)
            && !AudioEndpointClassifier.IsSessionEndpoint(playback.Name))
        {
            settings.FallbackPlaybackDeviceId = playback.Id;
        }

        if (recording is not null
            && !IsConfiguredVrDevice(settings, recording.Id)
            && !LooksLikeHeadset(recording)
            && !AudioEndpointClassifier.IsSessionEndpoint(recording.Name))
        {
            settings.FallbackRecordingDeviceId = recording.Id;
        }

        if (commPlayback is not null
            && !IsConfiguredVrDevice(settings, commPlayback.Id)
            && !LooksLikeHeadset(commPlayback)
            && !AudioEndpointClassifier.IsSessionEndpoint(commPlayback.Name))
        {
            settings.FallbackCommunicationsPlaybackDeviceId = commPlayback.Id;
        }

        if (commRecording is not null
            && !IsConfiguredVrDevice(settings, commRecording.Id)
            && !LooksLikeHeadset(commRecording)
            && !AudioEndpointClassifier.IsSessionEndpoint(commRecording.Name))
        {
            settings.FallbackCommunicationsRecordingDeviceId = commRecording.Id;
        }

        return $"Stored fallback playback='{FindName(settings.FallbackPlaybackDeviceId) ?? "none"}', recording='{FindName(settings.FallbackRecordingDeviceId) ?? "none"}'.";
    }

    public string? FindName(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return null;
        }

        return ListDevices(AudioDeviceKind.Playback)
            .Concat(ListDevices(AudioDeviceKind.Recording))
            .FirstOrDefault(device => device.Id.Equals(deviceId, StringComparison.OrdinalIgnoreCase))
            ?.Name;
    }

    private static bool IsConfiguredVrDevice(AudioSwitchSettings settings, string deviceId) =>
        string.Equals(settings.VrPlaybackDeviceId, deviceId, StringComparison.OrdinalIgnoreCase)
        || string.Equals(settings.VrRecordingDeviceId, deviceId, StringComparison.OrdinalIgnoreCase)
        || string.Equals(settings.VrCommunicationsPlaybackDeviceId, deviceId, StringComparison.OrdinalIgnoreCase)
        || string.Equals(settings.VrCommunicationsRecordingDeviceId, deviceId, StringComparison.OrdinalIgnoreCase);
}
