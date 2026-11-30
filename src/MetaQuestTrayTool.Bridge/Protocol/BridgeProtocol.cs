namespace MetaQuestTrayTool.Bridge.Protocol;

/// <summary>
/// Fixed protocol constants. Every value a client could use to change the backend's behaviour is either fixed here or
/// validated by the backend; nothing in a request selects a pipe, a type, a path, a registry key or a service.
/// </summary>
public static class BridgeProtocol
{
    /// <summary>Endpoint of the tray backend. The name is not a secret and is not trusted: see BridgeEndpointVerifier.</summary>
    public const string PipeName = "MetaQuestTrayTool.PrivilegedBridge.v1";

    /// <summary>
    /// Version this build speaks. A request outside [<see cref="MinimumSupportedVersion"/>, this] is refused.
    /// 2 added StartRuntimeService, StopRuntimeService and the OvrServiceStartup / PreventDashLaunch / CoreChannel
    /// settings; version 1 clients keep working unchanged.
    /// </summary>
    public const int CurrentVersion = 2;

    public const int MinimumSupportedVersion = 1;

    /// <summary>
    /// Preamble the client writes immediately after connecting: magic "MQTB", protocol version (UInt16 LE),
    /// two reserved zero bytes. The backend must read before Windows lets it inspect the client token
    /// (ImpersonateNamedPipeClient needs data read from the pipe), so the only bytes read before authorization are
    /// these eight, and they are compared, not parsed.
    /// </summary>
    public static ReadOnlySpan<byte> PreambleMagic => "MQTB"u8;

    public const int PreambleLength = 8;

    /// <summary>Largest request frame the backend reads. Requests carry identifiers and short values only.</summary>
    public const int MaxRequestBytes = 16 * 1024;

    /// <summary>Largest response frame either side accepts.</summary>
    public const int MaxResponseBytes = 256 * 1024;

    /// <summary>Longest free-text field (messages, setting values) after which a payload is invalid.</summary>
    public const int MaxTextLength = 4096;

    /// <summary>A connected client has this long to send its preamble and request.</summary>
    public static readonly TimeSpan RequestReadTimeout = TimeSpan.FromSeconds(5);

    /// <summary>The backend gives up writing a response the client does not read after this long.</summary>
    public static readonly TimeSpan ResponseWriteTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Pipe instances the backend creates at start. All are created up front so none can be added later.</summary>
    public const int ServerInstances = 4;

    /// <summary>
    /// Builds the preamble for <paramref name="version"/>. The version field lets a newer client learn that an older
    /// backend is incompatible before it sends anything else.
    /// </summary>
    public static byte[] BuildPreamble(int version)
    {
        if (version is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(version));
        }

        var bytes = new byte[PreambleLength];
        PreambleMagic.CopyTo(bytes);
        bytes[4] = (byte)(version & 0xFF);
        bytes[5] = (byte)(version >> 8);
        return bytes;
    }

    /// <summary>Parses a preamble. False for anything but the exact magic and zero reserved bytes.</summary>
    public static bool TryParsePreamble(ReadOnlySpan<byte> bytes, out int version)
    {
        version = 0;
        if (bytes.Length != PreambleLength || !bytes[..4].SequenceEqual(PreambleMagic) || bytes[6] != 0 || bytes[7] != 0)
        {
            return false;
        }

        version = bytes[4] | (bytes[5] << 8);
        return true;
    }

    public static bool IsSupported(int version) => version >= MinimumSupportedVersion && version <= CurrentVersion;
}
