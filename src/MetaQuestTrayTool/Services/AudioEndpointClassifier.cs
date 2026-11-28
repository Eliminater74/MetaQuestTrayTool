namespace MetaQuestTrayTool.Services;

/// <summary>Which product an audio endpoint belongs to, judged from its Windows friendly name.</summary>
public enum AudioEndpointFamily
{
    /// <summary>Not recognized as a VR or streaming endpoint (speakers, USB/Bluetooth headsets, interfaces, cables).</summary>
    Desktop,

    /// <summary>Meta / Oculus Link audio (Oculus Virtual Audio, Rift, Quest headphones).</summary>
    MetaHeadset,

    /// <summary>Steam Link's virtual endpoints (Steam Streaming Speakers / Microphone).</summary>
    SteamStreaming,

    /// <summary>Virtual Desktop's virtual endpoints.</summary>
    VirtualDesktop,

    /// <summary>Another VR headset's endpoint (Vive, Index, Galaxy XR, SteamVR).</summary>
    OtherVrHeadset
}

/// <summary>
/// Classifies audio endpoints by friendly-name product hints. The hints are product names that drivers report in
/// every Windows language ("Steam Streaming Speakers", "Oculus Virtual Audio"); the localized part of a name, such as
/// "Speakers (…)", is not used. A renamed endpoint falls back to <see cref="AudioEndpointFamily.Desktop"/>, which only
/// means the tray will not pick it automatically for a provider; explicit device choices are stored by endpoint ID.
/// </summary>
public static class AudioEndpointClassifier
{
    private static readonly string[] SteamStreamingHints = ["steam streaming"];
    private static readonly string[] VirtualDesktopHints = ["virtual desktop"];
    private static readonly string[] MetaHints = ["oculus", "meta virtual audio", "rift", "quest"];
    private static readonly string[] OtherVrHints = ["steamvr", "vive", "valve index", "galaxy xr"];

    public static AudioEndpointFamily Classify(string? friendlyName)
    {
        if (string.IsNullOrWhiteSpace(friendlyName))
        {
            return AudioEndpointFamily.Desktop;
        }

        if (Contains(friendlyName, SteamStreamingHints))
        {
            return AudioEndpointFamily.SteamStreaming;
        }

        if (Contains(friendlyName, VirtualDesktopHints))
        {
            return AudioEndpointFamily.VirtualDesktop;
        }

        if (Contains(friendlyName, MetaHints))
        {
            return AudioEndpointFamily.MetaHeadset;
        }

        return Contains(friendlyName, OtherVrHints)
            ? AudioEndpointFamily.OtherVrHeadset
            : AudioEndpointFamily.Desktop;
    }

    /// <summary>
    /// Steam Link evidence: a Steam Streaming playback endpoint is the Windows default. Steam installs these endpoints
    /// once and they usually stay listed while nothing streams, so their presence alone proves nothing; Steam Link
    /// makes its speakers the default when a session starts.
    /// </summary>
    public static bool SteamLinkOwnsDefaultPlayback(IEnumerable<Models.AudioDeviceInfo> playback) =>
        playback.Any(device => device.IsDefaultMultimedia && Classify(device.Name) == AudioEndpointFamily.SteamStreaming);

    /// <summary>True for endpoints that exist only for a VR or streaming session. Never a desktop fallback.</summary>
    public static bool IsSessionEndpoint(string? friendlyName) =>
        Classify(friendlyName) != AudioEndpointFamily.Desktop;

    private static bool Contains(string name, string[] hints) =>
        hints.Any(hint => name.Contains(hint, StringComparison.OrdinalIgnoreCase));
}
