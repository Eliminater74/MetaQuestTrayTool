using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Bridge.Transport;

namespace MetaQuestTrayTool.Bridge.Recovery;

// This is a private bootstrap and lifetime channel. It has no privileged operation messages.
public static class RecoveryLaunchWire
{
    public const string ExeName = "MetaQuestTrayTool.Recovery.exe";
    public const string DirectoryName = "recovery";
    public const string TrayExeName = "MetaQuestTrayTool.exe";
    public const string LaunchRequired = "PureFusion VR Update Recovery Center is an integrated module of MetaQuestTrayTool. Please launch this feature from the main MetaQuestTrayTool application.";
    public const byte Focus = 1;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(12);
    private const int MaxFrame = 512;

    public static string BuildOf(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? throw new InvalidOperationException("Missing build identity.");

    public static Task WriteAsync(Stream stream, RecoveryLaunchTicket ticket, CancellationToken token) =>
        BridgeFraming.WriteFrameAsync(stream, JsonSerializer.SerializeToUtf8Bytes(ticket), MaxFrame, Timeout, token);

    public static async Task<RecoveryLaunchTicket?> ReadAsync(Stream stream, TimeSpan timeout, CancellationToken token)
    {
        var frame = await BridgeFraming.ReadFrameAsync(stream, MaxFrame, timeout, token).ConfigureAwait(false);
        if (frame.Error != FrameReadError.None)
            return null;
        try { return JsonSerializer.Deserialize<RecoveryLaunchTicket>(frame.Payload!); }
        catch (JsonException) { return null; }
    }

    public static byte[] ServerProof(string secret) => HMACSHA256.HashData(
        Convert.FromHexString(secret), "MetaQuestTrayTool.Recovery host proof v1"u8);
}

public sealed record RecoveryLaunchTicket(int Protocol, string Build, int HostPid, int SessionId,
    DateTimeOffset IssuedAtUtc, Guid PipeId, string Secret)
{
    private const int ProtocolVersion = 1;
    public string PipeName => "MetaQuestTrayTool.Recovery." + PipeId.ToString("N");

    public static RecoveryLaunchTicket Issue(string build, int hostPid, int sessionId, DateTimeOffset now) =>
        new(ProtocolVersion, build, hostPid, sessionId, now, Guid.NewGuid(), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    public bool IsUsable(string build, int sessionId, DateTimeOffset now) =>
        Protocol == ProtocolVersion && Build == build && Build is { Length: > 0 and <= 128 }
        && HostPid > 0 && SessionId == sessionId && PipeId != Guid.Empty
        && now >= IssuedAtUtc && now - IssuedAtUtc < RecoveryLaunchWire.Timeout
        && Secret is { Length: 64 } && Secret.All(char.IsAsciiHexDigit);

    public override string ToString() => "Recovery Center launch authorization";
}

public sealed class RecoveryLaunchAuthorization(RecoveryLaunchTicket issued, int expectedPid, string expectedImage,
    BridgeTokenIdentity host)
{
    private int _redeemed;

    public bool TryAccept(BridgeClientFacts peer, RecoveryLaunchTicket? submitted, DateTimeOffset now)
    {
        if (submitted is null || !submitted.IsUsable(issued.Build, host.SessionId, now)
            || submitted.HostPid != issued.HostPid || submitted.PipeId != issued.PipeId || submitted.IssuedAtUtc != issued.IssuedAtUtc
            || peer.ProcessId != expectedPid || peer.Token is not { Elevated: false, IntegrityRid: < IntegrityLevels.High }
            || BridgeClientAuthorization.Evaluate(peer, host, image => BridgeEndpointVerifier.SamePath(image, expectedImage)) != BridgeClientRejection.None
            || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(issued.Secret), Convert.FromHexString(submitted.Secret)))
            return false;
        return Interlocked.Exchange(ref _redeemed, 1) == 0;
    }
}
