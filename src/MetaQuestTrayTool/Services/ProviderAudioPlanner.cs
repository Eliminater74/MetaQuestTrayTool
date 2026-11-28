using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

/// <summary>Endpoint IDs per Windows audio role. Playback/Recording cover the console and multimedia roles.</summary>
public sealed record AudioRoleIds(
    string? Playback,
    string? Recording,
    string? CommunicationsPlayback,
    string? CommunicationsRecording)
{
    public static readonly AudioRoleIds None = new(null, null, null, null);

    public bool Any =>
        Playback is not null || Recording is not null || CommunicationsPlayback is not null || CommunicationsRecording is not null;

    /// <summary>Roles set in <paramref name="newer"/> replace this record's; unset roles keep their value.</summary>
    public AudioRoleIds Merge(AudioRoleIds newer) => new(
        newer.Playback ?? Playback,
        newer.Recording ?? Recording,
        newer.CommunicationsPlayback ?? CommunicationsPlayback,
        newer.CommunicationsRecording ?? CommunicationsRecording);
}

public sealed record AudioRoutePlan(PcvrStreamingProvider Provider, AudioRoleIds Targets, IReadOnlyList<string> Notes)
{
    /// <summary>No role has a target: the provider is ambiguous or has no endpoint here. Windows defaults stay.</summary>
    public bool LeavesDefaultsAlone => !Targets.Any;
}

public sealed record AudioRoleRestore(string Role, string? TargetId, string? SkipReason);

/// <summary>
/// Chooses VR audio endpoints from the streaming provider (Phase 3, AUDIO-001). Pure: device lists in, plan out.
/// <list type="bullet">
/// <item>Meta Link: Meta / Oculus headset audio (the previous behavior).</item>
/// <item>Steam Link: Steam Streaming Speakers / Microphone.</item>
/// <item>Virtual Desktop: Virtual Desktop's endpoints.</item>
/// <item>Ambiguous (SteamVR without Steam Link evidence, unknown): leave Windows defaults alone.</item>
/// </list>
/// An explicitly configured VR device is the user's override for every provider (USB or Bluetooth headset,
/// speakers, a virtual cable) unless it is another provider's endpoint, which cannot carry this session's audio:
/// then the session's provider endpoint is used and the reason is noted.
/// </summary>
public static class ProviderAudioPlanner
{
    public static PcvrStreamingProvider Effective(
        PcvrStreamingProvider provider,
        IReadOnlyList<AudioDeviceInfo> playback,
        IReadOnlyList<AudioDeviceInfo> recording)
    {
        _ = recording;
        return provider == PcvrStreamingProvider.SteamVrUnconfirmed && AudioEndpointClassifier.SteamLinkOwnsDefaultPlayback(playback)
            ? PcvrStreamingProvider.SteamLink
            : provider;
    }

    public static AudioRoutePlan Plan(
        PcvrStreamingProvider provider,
        AudioSwitchSettings settings,
        IReadOnlyList<AudioDeviceInfo> playback,
        IReadOnlyList<AudioDeviceInfo> recording)
    {
        provider = Effective(provider, playback, recording);
        var notes = new List<string>();
        if (provider == PcvrStreamingProvider.SteamVrUnconfirmed)
        {
            // Phase 4 (scenario D): SteamVR running without Steam Link, Meta Link or Virtual Desktop evidence is not a
            // PCVR stream; even configured VR devices are not switched to.
            notes.Add("SteamVR is running without a confirmed headset stream — leaving Windows audio defaults alone.");
            return new AudioRoutePlan(provider, AudioRoleIds.None, notes);
        }

        var expected = ExpectedFamily(provider);
        if (expected is null)
        {
            var explicitTargets = ExplicitOnly(settings, playback, recording, notes);
            if (!explicitTargets.Any)
            {
                notes.Add($"PCVR provider is not confirmed ({Describe(provider)}) — leaving Windows audio defaults alone.");
            }

            return new AudioRoutePlan(provider, explicitTargets, notes);
        }

        // Steam Streaming endpoints stay installed between sessions: target them only while Steam Link has made its
        // speakers the default, never by presence (a native SteamVR headset user would get a silent device).
        var steamLinkLive = expected != AudioEndpointFamily.SteamStreaming || AudioEndpointClassifier.SteamLinkOwnsDefaultPlayback(playback);
        var playbackTarget = Pick(settings.VrPlaybackDeviceId, playback, "playback", expected.Value, provider, notes,
            () => steamLinkLive ? ProviderDefault(expected.Value, playback, preferDefault: true) : null);
        var recordingTarget = Pick(settings.VrRecordingDeviceId, recording, "recording", expected.Value, provider, notes,
            () => expected == AudioEndpointFamily.MetaHeadset || !steamLinkLive
                ? null
                : ProviderDefault(expected.Value, recording, preferDefault: false));
        string? commPlayback = null;
        string? commRecording = null;
        if (settings.AlsoSetCommunicationsRole)
        {
            commPlayback = Pick(settings.VrCommunicationsPlaybackDeviceId, playback, "communications playback", expected.Value, provider, notes,
                () => playbackTarget);
            commRecording = Pick(settings.VrCommunicationsRecordingDeviceId, recording, "communications recording", expected.Value, provider, notes,
                () => recordingTarget);
        }

        if (playbackTarget is null && recordingTarget is null)
        {
            notes.Add($"No {Describe(provider)} audio endpoint is active yet.");
        }

        return new AudioRoutePlan(provider, new AudioRoleIds(playbackTarget, recordingTarget, commPlayback, commRecording), notes);
    }

    /// <summary>
    /// Restore only roles this tray changed and nobody changed since; never invent a fallback.
    /// </summary>
    /// <param name="owned">Endpoints the tray set at session start (null roles were not changed by the tray).</param>
    /// <param name="current">Current Windows defaults.</param>
    /// <param name="fallback">Desktop fallback per role.</param>
    /// <param name="isActive">Whether an endpoint ID is present and active now.</param>
    public static IReadOnlyList<AudioRoleRestore> PlanRestore(
        AudioRoleIds owned,
        AudioRoleIds current,
        AudioRoleIds fallback,
        Func<string, bool> isActive)
    {
        return
        [
            Role("playback", owned.Playback, current.Playback, fallback.Playback, isActive),
            Role("recording", owned.Recording, current.Recording, fallback.Recording, isActive),
            Role("communications playback", owned.CommunicationsPlayback, current.CommunicationsPlayback, fallback.CommunicationsPlayback, isActive),
            Role("communications recording", owned.CommunicationsRecording, current.CommunicationsRecording, fallback.CommunicationsRecording, isActive)
        ];
    }

    private static AudioRoleRestore Role(string role, string? owned, string? current, string? fallback, Func<string, bool> isActive)
    {
        if (owned is null)
        {
            return new(role, null, "not changed by the tray");
        }

        if (!string.Equals(owned, current, StringComparison.OrdinalIgnoreCase))
        {
            return new(role, null, "changed during the session by you or another app — left as it is");
        }

        if (string.IsNullOrWhiteSpace(fallback))
        {
            return new(role, null, "no desktop fallback is known — left as it is");
        }

        if (!isActive(fallback))
        {
            return new(role, null, "the desktop fallback device is not connected — left as it is");
        }

        return string.Equals(fallback, current, StringComparison.OrdinalIgnoreCase)
            ? new(role, null, "already the desktop fallback")
            : new(role, fallback, null);
    }

    private static AudioRoleIds ExplicitOnly(
        AudioSwitchSettings settings,
        IReadOnlyList<AudioDeviceInfo> playback,
        IReadOnlyList<AudioDeviceInfo> recording,
        List<string> notes)
    {
        string? Neutral(string? id, IReadOnlyList<AudioDeviceInfo> devices)
        {
            var device = Find(id, devices);
            return device is not null && !IsProviderSpecific(Family(device)) ? device.Id : null;
        }

        var playbackId = Neutral(settings.VrPlaybackDeviceId, playback);
        var recordingId = Neutral(settings.VrRecordingDeviceId, recording);
        var commPlayback = settings.AlsoSetCommunicationsRole ? Neutral(settings.VrCommunicationsPlaybackDeviceId, playback) ?? playbackId : null;
        var commRecording = settings.AlsoSetCommunicationsRole ? Neutral(settings.VrCommunicationsRecordingDeviceId, recording) ?? recordingId : null;
        if (playbackId is not null || recordingId is not null)
        {
            notes.Add("Using the VR audio devices you configured.");
        }

        return new AudioRoleIds(playbackId, recordingId, commPlayback, commRecording);
    }

    private static string? Pick(
        string? explicitId,
        IReadOnlyList<AudioDeviceInfo> devices,
        string role,
        AudioEndpointFamily expected,
        PcvrStreamingProvider provider,
        List<string> notes,
        Func<string?> providerDefault)
    {
        if (string.IsNullOrWhiteSpace(explicitId))
        {
            return providerDefault();
        }

        var device = Find(explicitId, devices);
        if (device is null)
        {
            notes.Add($"Configured VR {role} device is not active yet (headset may still be connecting).");
            return null;
        }

        var family = Family(device);
        if (IsProviderSpecific(family) && family != expected)
        {
            notes.Add($"Configured VR {role} '{device.Name}' is {FamilyName(family)} audio; this session is "
                      + $"{Describe(provider)}, so its endpoint is used instead.");
            return providerDefault();
        }

        return device.Id;
    }

    private static string? ProviderDefault(AudioEndpointFamily family, IReadOnlyList<AudioDeviceInfo> devices, bool preferDefault)
    {
        var matches = devices.Where(device => Family(device) == family).ToList();
        if (matches.Count == 0)
        {
            return null;
        }

        if (preferDefault && matches.FirstOrDefault(device => device.IsDefaultMultimedia) is { } current)
        {
            return current.Id;
        }

        // Meta's persistent virtual driver ("Oculus Virtual Audio") is the Link endpoint when nothing is default yet.
        return matches
            .OrderByDescending(device => device.Name.Contains("virtual audio", StringComparison.OrdinalIgnoreCase))
            .First()
            .Id;
    }

    private static AudioDeviceInfo? Find(string? id, IReadOnlyList<AudioDeviceInfo> devices) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : devices.FirstOrDefault(device => device.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private static AudioEndpointFamily Family(AudioDeviceInfo device) => AudioEndpointClassifier.Classify(device.Name);

    private static bool IsProviderSpecific(AudioEndpointFamily family) =>
        family is AudioEndpointFamily.MetaHeadset or AudioEndpointFamily.SteamStreaming or AudioEndpointFamily.VirtualDesktop;

    private static AudioEndpointFamily? ExpectedFamily(PcvrStreamingProvider provider) => provider switch
    {
        PcvrStreamingProvider.MetaLink => AudioEndpointFamily.MetaHeadset,
        PcvrStreamingProvider.SteamLink => AudioEndpointFamily.SteamStreaming,
        PcvrStreamingProvider.VirtualDesktop => AudioEndpointFamily.VirtualDesktop,
        _ => null
    };

    private static string FamilyName(AudioEndpointFamily family) => family switch
    {
        AudioEndpointFamily.MetaHeadset => "Meta Link",
        AudioEndpointFamily.SteamStreaming => "Steam Link",
        AudioEndpointFamily.VirtualDesktop => "Virtual Desktop",
        _ => "other"
    };

    private static string Describe(PcvrStreamingProvider provider) => provider switch
    {
        PcvrStreamingProvider.MetaLink => "Meta Link",
        PcvrStreamingProvider.SteamLink => "Steam Link",
        PcvrStreamingProvider.VirtualDesktop => "Virtual Desktop",
        PcvrStreamingProvider.SteamVrUnconfirmed => "SteamVR without Steam Link evidence",
        PcvrStreamingProvider.None => "no session",
        _ => "unknown provider"
    };
}
